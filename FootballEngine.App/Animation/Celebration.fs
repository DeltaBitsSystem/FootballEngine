namespace FootballEngine.Client.Animation

open System
open FootballEngine

/// What a goal is to a player: his own, his side's, or the other side's.
[<Struct>]
type GoalShare =
    | Scored
    | SideScored
    | Conceded

/// A looped gesture of the trunk, head and arms, worn over whatever the legs are doing.
[<Struct>]
type MoodLayer =
    { Clip: int
      Seconds: float32
      Weight: float32 }

/// The gesture he starts with, the one he passes to (on the move, or once the shock is over), and how far (m) a jump has him off the grass.
[<Struct>]
type Mood =
    { Then: MoodLayer
      First: MoodLayer
      Lift: float32 }

    static member None =
        let nothing =
            { Clip = 0
              Seconds = 0.0f
              Weight = 0.0f }

        { Then = nothing
          First = nothing
          Lift = 0.0f }

type CelebrationConfig =
    { ReactSeconds: float32
      ReactSpreadSeconds: float32
      RaiseSeconds: float32
      JoySeconds: float32
      GriefSeconds: float32
      ShockSeconds: float32
      ResignSeconds: float32
      SpreadSeconds: float32
      LowerSeconds: float32
      WalkSpeed: float32
      RunSpeed: float32
      HuddleMeters: float32
      JumpFromSeconds: float32
      JumpUntilSeconds: float32
      JumpEverySeconds: float32
      JumpSpeed: float32
      JumpingGoals: float32
      TempoSpread: float32 }

/// How each player takes a goal, for as long as Core lets the celebration run. It is a function of the goal, the player and
/// the time since, so a replay, a seek and a second viewer all show the same thing and the match's own randomness is
/// never touched.
module Celebration =
    /// The clips of author_mood.py, which a gesture names by its place here.
    let clips =
        [| "cheer_01"
           "cheer_02"
           "cheer_03"
           "cheer_04"
           "cheer_05"
           "cheer_06"
           "lament_01"
           "lament_02"
           "lament_03"
           "lament_04"
           "lament_05" |]

    let private wide, private point, private pump, private sky, private applaud, private shoulder =
        0, 1, 2, 3, 4, 5

    let private onHead, private onHips, private slumped, private protest, private onFace =
        6, 7, 8, 9, 10

    let private scorerMoving = [| wide; wide; point; pump |]
    let private scorerStill = [| sky; sky; pump |]
    let private matesMoving = [| wide; pump; point; pump |]
    let private matesHuddled = [| shoulder; shoulder; sky; shoulder; pump |]
    let private matesApart = [| applaud; pump; sky; applaud |]

    let private concededLater = [| onHips; slumped; slumped |]

    let private concededStill =
        [| onHead; onHips; slumped; protest; onHips; onFace; onHead; slumped |]

    let defaultConfig =
        { // Nobody reacts at once, nor all together.
          ReactSeconds = 0.12f
          ReactSpreadSeconds = 0.6f
          // An arm goes up over the head in about half a second without looking thrown.
          RaiseSeconds = 0.5f
          // Core breaks the celebration up at 8 s; the last arms come down as the run back starts.
          JoySeconds = 7.4f
          // The beaten side is still at it while it walks back.
          GriefSeconds = 8.0f
          // Then the shock wears off, hands come down from heads and faces, and he only looks at the grass.
          ShockSeconds = 2.8f
          ResignSeconds = 1.1f
          SpreadSeconds = 3.0f
          LowerSeconds = 0.9f
          // Between a walk and a jog he passes from the standing gesture to the running one.
          WalkSpeed = 1.2f
          RunSpeed = 3.0f
          // A little more than the ring Core forms round the scorer.
          HuddleMeters = 2.4f
          // The first men have reached the scorer by then, and stop before the huddle breaks.
          JumpFromSeconds = 3.6f
          JumpUntilSeconds = 7.0f
          // 1.7 m/s takes him 15 cm up and lands him 0.35 s later: the small hops of men holding each other.
          JumpEverySeconds = 0.6f
          JumpSpeed = 1.7f
          // Not every goal is worth jumping about.
          JumpingGoals = 0.6f
          TempoSpread = 0.12f }

    let validate config =
        let positive (value: float32) = Single.IsFinite value && value > 0.0f

        let share (value: float32) =
            Single.IsFinite value && value >= 0.0f && value < 1.0f

        positive config.ReactSeconds
        && positive config.ReactSpreadSeconds
        && positive config.RaiseSeconds
        && positive config.JoySeconds
        && positive config.GriefSeconds
        && positive config.ShockSeconds
        && positive config.ResignSeconds
        && positive config.SpreadSeconds
        && positive config.LowerSeconds
        && positive config.WalkSpeed
        && config.RunSpeed > config.WalkSpeed
        && positive config.HuddleMeters
        && config.JumpUntilSeconds > config.JumpFromSeconds
        // Nobody lowers his arms while the huddle is still jumping.
        && config.JoySeconds >= config.JumpUntilSeconds
        && positive config.JumpSpeed
        // He has landed before the next hop.
        && config.JumpEverySeconds > 2.0f * config.JumpSpeed / 9.81f
        && share config.JumpingGoals
        && share config.TempoSpread

    let private eased (u: float32) =
        let u = Math.Clamp(u, 0.0f, 1.0f)
        u * u * (3.0f - 2.0f * u)

    /// A number in [0, 1) that belongs to this player, this goal and this question.
    let private chanceOf (PlayerId player) (goal: int) (question: int) =
        let mutable h =
            uint64 (uint32 player) * 0x9E3779B97F4A7C15UL
            ^^^ uint64 (uint32 goal) * 0xC2B2AE3D27D4EB4FUL
            ^^^ uint64 (uint32 question) * 0x165667B19E3779F9UL

        h <- (h ^^^ (h >>> 30)) * 0xBF58476D1CE4E5B9UL
        h <- (h ^^^ (h >>> 27)) * 0x94D049BB133111EBUL
        float32 ((h ^^^ (h >>> 31)) >>> 40) / 16777216.0f

    /// How this player takes the goal at `seconds` after it, moving at `speed` (m/s) with the scorer `away` metres from him,
    /// or the nearest team-mate when he is the scorer. `goal` tells one goal of the match from another.
    let mood config player goal share seconds speed away =
        let chance = chanceOf player goal

        let among (choices: int[]) question =
            choices[int (chance question * float32 choices.Length)]

        let running =
            eased ((speed - config.WalkSpeed) / (config.RunSpeed - config.WalkSpeed))

        let starts = config.ReactSeconds + config.ReactSpreadSeconds * chance 0

        let ends =
            (if share = Conceded then
                 config.GriefSeconds
             else
                 config.JoySeconds)
            + config.SpreadSeconds * chance 1 * (if share = Conceded then 1.0f else 0.5f)

        let worn =
            eased ((seconds - starts) / config.RaiseSeconds)
            * (1.0f - eased ((seconds - ends) / config.LowerSeconds))

        if worn <= 0.0f then
            ValueNone
        else
            let huddled = share <> Conceded && away < config.HuddleMeters

            let moving, still =
                match share with
                | Scored -> among scorerMoving 2, among scorerStill 3
                | SideScored -> among matesMoving 2, among (if huddled then matesHuddled else matesApart) 3
                | Conceded -> among concededLater 2, among concededStill 3

            let tempo = 1.0f + config.TempoSpread * (2.0f * chance 4 - 1.0f)

            let layer clip weight =
                { Clip = clip
                  // Each starts somewhere of his own in the loop, or a whole side would clap in step.
                  Seconds = seconds * tempo + 8.0f * chance 5
                  Weight = weight }

            // The share of the second gesture: for joy the one he makes on the move. A beaten man needs his arms to run;
            // his second is what he does once the shock has worn off.
            let struct (worn, second) =
                if share = Conceded then
                    let resigned = starts + config.ShockSeconds + config.SpreadSeconds * chance 6
                    struct (worn * (1.0f - running), eased ((seconds - resigned) / config.ResignSeconds))
                else
                    struct (worn, running)

            let lift =
                if
                    huddled
                    && seconds >= config.JumpFromSeconds
                    && seconds < config.JumpUntilSeconds
                    // The huddle jumps or does not as one, and together.
                    && chanceOf (PlayerId 0) goal 6 < config.JumpingGoals
                then
                    let since = (seconds - config.JumpFromSeconds) % config.JumpEverySeconds
                    max 0.0f (since * (config.JumpSpeed - 0.5f * 9.81f * since)) * (1.0f - running)
                else
                    0.0f

            ValueSome
                { Then = layer moving (worn * second)
                  First = layer still (worn * (1.0f - second))
                  Lift = lift }
