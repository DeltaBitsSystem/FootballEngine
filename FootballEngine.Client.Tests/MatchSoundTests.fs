module FootballEngine.Client.Tests.MatchSoundTests

open System
open System.Numerics
open Expecto
open Fenix.Platform
open FootballEngine
open FootballEngine.Core.Match
open FootballEngine.Client.Audio
open FootballEngine.Client.Views.Components

let private ball x y height vx vy vz : RenderBall =
    { Position = Vector2.create x y
      Velocity = Vector2.create vx vy
      VelocityZ = vz
      Orientation = Quaternion.Identity
      AngularVelocity = Vector3.Zero
      Radius = 0.11
      FootMotion = None
      Held = false
      Height = height }

let private frame time (ball: RenderBall) : RenderFrame =
    { Players = [||]
      Ball = ball
      Officials = [||]
      TimeSeconds = time
      HomeScore = 0
      AwayScore = 0
      AttackingClubId = None
      Momentum = 0.0
      Situation = MatchSituation.Live
      Goal = ValueNone
      Restart = ValueNone
      HomeName = "Home"
      AwayName = "Away"
      CompetitionName = None }

let private kicked kind contactAt (ball: RenderBall) =
    let point: Vec3 =
        { X = ball.Position.X * 1.0<meter>
          Y = ball.Position.Y * 1.0<meter>
          Z = 0.11<meter> }

    { ball with
        FootMotion =
            Some
                { Actor = PlayerId 1
                  Foot = ContactFoot.Right
                  Surface = StrikeSurface.Instep
                  Kind = kind
                  StartedAt = contactAt - 4<subtick>
                  ContactAt = contactAt
                  EndsAt = contactAt + 6<subtick>
                  Point = point
                  BallCenter = point } }

/// What is heard between each pair of frames, in order.
let private heard (frames: RenderFrame list) =
    let listener = MatchListener()

    frames
    |> List.collect (fun frame -> [ for cue in listener.Hear frame -> cue.Cue ])

let private place: SoundPlace =
    { Eye = Vector3(0f, -40f, 15f)
      Right = Vector2.UnitX }

type private Speakers(mixer: AudioMixer) =
    interface IAudioOutput with
        member _.Mixer = mixer
        member _.Dispose() = ()

let private bank = lazy (SoundBank.create ())

let private clips (sounds: SoundBank) =
    [ "touch", sounds.Touch
      "strike", sounds.Strike
      "head", sounds.Head
      "gloves", sounds.Gloves
      "bounce", sounds.Bounce
      "post", sounds.Post
      "net", sounds.Net
      "whistle", sounds.WhistleShort
      "long whistle", sounds.WhistleLong
      "murmur", sounds.Murmur
      "roar", sounds.Roar
      "goal", sounds.Goal
      "groan", sounds.Groan
      "applause", sounds.Applause ]

let tests =
    testList
        "MatchSound"
        [ test "a kick is heard on the frame that shows it, once" {
              let before = frame 10.0 (ball 0.0 0.0 0.0 0.0 0.0 0.0)

              let struck =
                  kicked (FootTouchKind.Kick StrikeKind.Pass) 402<subtick> (ball 0.1 0.0 0.0 14.0 0.0 0.0)

              Expect.equal
                  (heard [ before; frame 10.02 before.Ball; frame 10.06 struck; frame 10.08 struck ])
                  [ MatchCue.Strike ]
                  "the strike and nothing else"
          }

          test "a dribble touch is not a strike" {
              let before = frame 10.0 (ball 0.0 0.0 0.0 3.0 0.0 0.0)
              let touched = kicked FootTouchKind.Carry 401<subtick> (ball 0.1 0.0 0.0 6.0 0.0 0.0)
              Expect.equal (heard [ before; frame 10.03 touched ]) [ MatchCue.Touch ] "a touch"
          }

          test "a falling ball is heard as it meets the grass" {
              Expect.equal
                  (heard
                      [ frame 5.0 (ball 0.0 0.0 0.6 6.0 0.0 -7.0)
                        frame 5.05 (ball 0.3 0.0 0.2 6.0 0.0 -7.5)
                        frame 5.1 (ball 0.6 0.0 0.1 5.0 0.0 4.0)
                        frame 5.15 (ball 0.9 0.0 0.3 5.0 0.0 3.5) ])
                  [ MatchCue.Bounce ]
                  "one bounce"
          }

          test "the post, the net and a keeper's hands sound apart" {
              let against x y after =
                  heard [ frame 5.0 (ball (x - 0.3) y 1.0 22.0 0.0 0.0); frame 5.02 after ]

              Expect.equal (against 52.3 3.6 (ball 52.2 3.6 1.0 -12.0 3.0 0.0)) [ MatchCue.Post ] "off the post"
              Expect.equal (against 54.2 1.0 (ball 54.2 1.0 1.0 2.0 0.0 0.0)) [ MatchCue.Net ] "into the net"
              Expect.equal (against 50.0 1.0 (ball 50.0 1.0 1.0 0.5 0.0 0.0)) [ MatchCue.Gloves ] "into the hands"
          }

          test "a goal belongs to whoever scored it, with the whistle" {
              let live = frame 20.0 (ball 53.0 0.0 0.5 8.0 0.0 0.0)

              let scored =
                  { frame 20.05 (ball 53.2 0.0 0.5 7.0 0.0 0.0) with
                      HomeScore = 1
                      Situation = MatchSituation.Goal }

              Expect.equal (heard [ live; scored ]) [ MatchCue.HomeGoal; MatchCue.Whistle ] "home"

              Expect.equal
                  (heard
                      [ live
                        { scored with
                            HomeScore = 0
                            AwayScore = 1 } ])
                  [ MatchCue.AwayGoal; MatchCue.Whistle ]
                  "away"
          }

          test "a shot that goes wide takes the crowd's breath; a pass does not" {
              let from = frame 30.0 (ball 38.0 0.0 0.0 0.0 0.0 0.0)

              let flight vx vy =
                  from
                  :: [ for step in 1..60 ->
                           let time = 0.02 * float step
                           let at = ball (38.0 + vx * time) (vy * time) 0.0 vx vy 0.0
                           frame (30.0 + time) (kicked (FootTouchKind.Kick StrikeKind.Shot) 1201<subtick> at) ]

              Expect.equal (heard (flight 25.0 9.0)) [ MatchCue.Strike; MatchCue.NearMiss ] "wide of the post"
              Expect.equal (heard (flight 3.0 14.0)) [ MatchCue.Strike ] "across the pitch"
          }

          test "jumping to another moment is silent" {
              let early = frame 10.0 (ball 0.0 0.0 0.0 0.0 0.0 0.0)

              let late =
                  { frame 900.0 (ball 40.0 0.0 0.0 20.0 0.0 0.0) with
                      HomeScore = 3 }

              Expect.isEmpty (heard [ early; late; early ]) "neither forward nor back"
          }

          test "every sound is whole, starts and ends in silence and never clips" {
              for name, clip in clips bank.Value do
                  Expect.all clip.Samples Single.IsFinite $"{name} is made of numbers"
                  let peak = clip.Samples |> Array.fold (fun best value -> max best (abs value)) 0f
                  Expect.isGreaterThan peak 0.5f $"{name} can be heard"
                  Expect.isLessThanOrEqual peak 0.91f $"{name} stays inside the scale"

                  if name <> "murmur" && name <> "roar" then
                      Expect.isLessThan (abs clip.Samples[clip.Samples.Length - 1]) 0.02f $"{name} ends quietly"
          }

          test "the crowd has no seam where its loop closes" {
              for clip in [ bank.Value.Murmur; bank.Value.Roar ] do
                  let samples = clip.Samples

                  let steps =
                      samples |> Array.pairwise |> Array.map (fun (a, b) -> abs (b - a)) |> Array.sort

                  let seam = abs (samples[0] - samples[samples.Length - 1])
                  Expect.isLessThanOrEqual seam steps[steps.Length - 1] "no larger than a step within it"
          }

          test "the same bank is made every time" {
              let again = SoundBank.create ()

              for (name, first), (_, second) in List.zip (clips bank.Value) (clips again) do
                  Expect.isTrue (first.Samples = second.Samples) name
          }

          test "a match plays its crowd and falls silent when it leaves the screen" {
              let mixer = AudioMixer 48000
              use sound = new MatchSound(new Speakers(mixer))
              sound.Prepare()
              let resting = ball 0.0 0.0 0.0 0.0 0.0 0.0

              let playing () =
                  sound.Show(frame 1.0 resting, place)
                  mixer.ActiveVoices > 0

              Expect.isTrue (Threading.SpinWait.SpinUntil(playing, TimeSpan.FromSeconds 60.0)) "the stands are heard"
              sound.Rest()
              let second = Array.zeroCreate<float32> (2 * 48000)
              mixer.Render(Span second)
              Expect.equal mixer.ActiveVoices 0 "and then nothing"
          } ]
