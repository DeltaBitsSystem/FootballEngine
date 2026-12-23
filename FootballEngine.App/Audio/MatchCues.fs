namespace FootballEngine.Client.Audio

open System
open System.Numerics
open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Client.Views.Components

[<RequireQualifiedAccess>]
type MatchCue =
    /// A foot moving the ball about: a reception or a dribble.
    | Touch
    | Strike
    | Head
    | Gloves
    | Bounce
    | Post
    | Net
    | Whistle
    | HalfTime
    | FullTime
    | HomeGoal
    | AwayGoal
    /// A chance that came to nothing; the crowd had seen it in.
    | NearMiss
    | Applause

[<Struct>]
type SoundedCue =
    {
        Cue: MatchCue
        /// 0 to 1.
        Strength: float32
        /// Metres on the pitch, height last; crowd and whistle cues have the place that caused them.
        Point: Vector3
    }

/// Hears a match in the frames the viewer draws, so a sound belongs to its picture live, slowed down or in a replay.
[<Sealed>]
type MatchListener() =
    /// A longer gap between two frames is a jump to another moment.
    let longestGap = 0.5

    let cues = ResizeArray<SoundedCue>()
    let mutable last: RenderFrame voption = ValueNone
    let mutable chance = 0f
    let mutable chanceUntil = 0.0
    let mutable heat = 0f

    let half = float Pitch.HalfLength
    let postY = float Pitch.GoalHalfWidth
    let barZ = float Pitch.GoalHeight

    let speedOf (ball: RenderBall) =
        sqrt (ball.Velocity.X ** 2.0 + ball.Velocity.Y ** 2.0 + ball.VelocityZ ** 2.0)

    let changeOf (before: RenderBall) (after: RenderBall) =
        sqrt (
            (after.Velocity.X - before.Velocity.X) ** 2.0
            + (after.Velocity.Y - before.Velocity.Y) ** 2.0
            + (after.VelocityZ - before.VelocityZ) ** 2.0
        )

    let add cue (strength: float) (ball: RenderBall) =
        cues.Add
            { Cue = cue
              Strength = float32 (Math.Clamp(strength, 0.0, 1.0))
              Point = Vector3(float32 ball.Position.X, float32 ball.Position.Y, float32 ball.Height) }

    /// How surely a struck ball is on its way in, from its speed, its distance and where it crosses the line.
    let threat (ball: RenderBall) =
        let vx = ball.Velocity.X
        let ahead = (float (sign vx) * half - ball.Position.X) / vx

        if abs vx < 8.0 || ahead < 0.0 || ahead > 2.0 then
            0.0
        else
            let across = abs (ball.Position.Y + ball.Velocity.Y * ahead)
            let over = ball.Height + ball.VelocityZ * ahead - 4.9 * ahead * ahead

            if speedOf ball < 13.0 || across > postY + 3.0 || over > barZ + 2.0 then
                0.0
            else
                1.0 - 0.35 * ahead

    let resting situation =
        match situation with
        | MatchSituation.Live
        | MatchSituation.Shootout -> false
        | _ -> true

    let whistles (before: RenderFrame) (after: RenderFrame) =
        if before.Situation <> after.Situation then
            match before.Situation, after.Situation with
            | _, MatchSituation.HalfTime
            | _, MatchSituation.ExtraTimeBreak -> add MatchCue.HalfTime 1.0 after.Ball
            | (MatchSituation.FullTimeReview | MatchSituation.Ended), _ -> ()
            | _, MatchSituation.FullTimeReview
            | _, MatchSituation.Ended -> add MatchCue.FullTime 1.0 after.Ball
            | MatchSituation.Live, MatchSituation.Goal
            | MatchSituation.Live, MatchSituation.Injury _
            | MatchSituation.Live, MatchSituation.Restart(Some(FreeKick | IndirectFreeKick | Penalty | DroppedBall)) ->
                add MatchCue.Whistle 0.9 after.Ball
            | MatchSituation.Restart(Some(KickOff | Penalty)), MatchSituation.Live ->
                add MatchCue.Whistle 0.7 after.Ball
            | _ -> ()

    let contact (before: RenderFrame) (after: RenderFrame) =
        match after.Ball.FootMotion with
        | Some motion when
            (let at =
                float motion.ContactAt / float SimulationClock.defaultClock.SubTicksPerSecond

             at > before.TimeSeconds && at <= after.TimeSeconds)
            ->
            let change = changeOf before.Ball after.Ball

            match motion.Kind with
            | FootTouchKind.Carry
            | FootTouchKind.Receive -> add MatchCue.Touch (0.15 + change / 18.0) after.Ball
            | FootTouchKind.Kick StrikeKind.Header -> add MatchCue.Head (0.3 + change / 25.0) after.Ball
            | FootTouchKind.Kick _ ->
                add MatchCue.Strike (0.2 + change / 32.0) after.Ball
                let danger = threat after.Ball

                if danger > 0.0 then
                    chance <- float32 danger
                    chanceUntil <- after.TimeSeconds + 2.5

            true
        | _ -> false

    /// What the ball met when no boot did: the turf, the frame of the goal, the net or a keeper's hands.
    let collisions (before: RenderFrame) (after: RenderFrame) =
        let a, b = before.Ball, after.Ball
        let change = changeOf a b
        let x, y = abs b.Position.X, abs b.Position.Y

        let inside =
            x > half + 0.1 && x < half + 2.6 && y < postY + 0.4 && b.Height < barZ + 0.4

        let atFrame =
            abs (x - half) < 0.45
            && ((abs (y - postY) < 0.4 && b.Height < barZ + 0.3)
                || (abs (b.Height + b.Radius - barZ) < 0.4 && y < postY + 0.3))

        if a.VelocityZ < -1.2 && b.VelocityZ > a.VelocityZ + 1.5 && b.Height < 0.5 then
            add MatchCue.Bounce ((b.VelocityZ - a.VelocityZ) / 14.0) b

        if atFrame && change > 4.0 then
            add MatchCue.Post (0.25 + change / 30.0) b
        elif inside && change > 3.0 then
            add MatchCue.Net (0.2 + change / 22.0) b
        elif speedOf a > 9.0 && speedOf b < 0.45 * speedOf a && x > half - 17.0 && not inside then
            add MatchCue.Gloves (speedOf a / 30.0) b

    let goals (before: RenderFrame) (after: RenderFrame) =
        if after.HomeScore > before.HomeScore then
            chance <- 0f
            add MatchCue.HomeGoal 1.0 after.Ball
        elif after.AwayScore > before.AwayScore then
            chance <- 0f
            add MatchCue.AwayGoal 1.0 after.Ball
        elif chance > 0f then
            let ball = after.Ball
            let speed = speedOf ball

            // In the net the score follows a moment later, so the crowd waits to see.
            let scoring =
                abs ball.Position.X > half && abs ball.Position.Y < postY && ball.Height < barZ

            let gone =
                not scoring
                && (abs ball.Position.X > half + 0.3
                    || speed < 6.0
                    || changeOf before.Ball ball > 0.5 * speed + 4.0
                       && after.TimeSeconds > chanceUntil - 2.4)

            if gone || after.TimeSeconds > chanceUntil then
                add MatchCue.NearMiss (float chance) ball
                chance <- 0f

    /// The crowd warms as the ball nears a goal at pace and cools slowly.
    let feel (after: RenderFrame) elapsed =
        let ball = after.Ball

        let distance = sqrt ((half - abs ball.Position.X) ** 2.0 + ball.Position.Y ** 2.0)

        let target =
            match after.Situation with
            | MatchSituation.Goal -> 1.0
            | MatchSituation.Shootout -> 0.8
            | MatchSituation.Restart(Some Penalty) -> 0.7
            | situation when resting situation -> 0.12
            | _ ->
                let near = Math.Clamp((45.0 - distance) / 35.0, 0.0, 1.0)
                0.12 + 0.75 * near * near + float chance * 0.3

        let seconds = if target > float heat then 0.9 else 3.5
        heat <- heat + float32 ((target - float heat) * (1.0 - exp (-elapsed / seconds)))

    /// 0 is a ground at rest, 1 the roar of a goal.
    member _.Heat = heat

    /// What was heard since the previous frame. The list is reused by the next call.
    member _.Hear(frame: RenderFrame) : ResizeArray<SoundedCue> =
        cues.Clear()

        match last with
        | ValueSome before when
            frame.TimeSeconds > before.TimeSeconds
            && frame.TimeSeconds - before.TimeSeconds < longestGap
            ->
            if not (contact before frame) then
                collisions before frame

            goals before frame
            whistles before frame
            feel frame (frame.TimeSeconds - before.TimeSeconds)
        | ValueSome before when frame.TimeSeconds = before.TimeSeconds -> ()
        | _ -> chance <- 0f

        last <- ValueSome frame
        cues

    member _.Forget() =
        last <- ValueNone
        chance <- 0f
        heat <- 0f
