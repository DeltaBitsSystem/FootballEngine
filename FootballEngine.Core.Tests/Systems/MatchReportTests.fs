namespace FootballEngine.Core.Tests.Systems

open FootballEngine

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// The match report is the only place statistics are counted, so each number is checked against a record built by
/// hand where the right answer is known, and against a real match where it must agree with the score.
module MatchReportTests =

    let private second = 40<subtick>

    let private at (seconds: int) data =
        { Tick = seconds * second; Data = data }

    let private sideOf (PlayerId id) =
        if id <= 0 then None
        elif id < 100 then Some ClubSide.Home
        else Some ClubSide.Away

    let private build = MatchReport.build sideOf

    let private shot seconds player result x y =
        at seconds (EventData.Shot(PlayerId player, result, 0.2, 20.0<meterPerSecond>, x * 1.0<meter>, y * 1.0<meter>))

    let private touch seconds player x y =
        at
            seconds
            (EventData.FootContact(
                PlayerId player,
                ContactFoot.Right,
                FootTouchKind.Carry,
                x * 1.0<meter>,
                y * 1.0<meter>,
                0.1<meter>
            ))

    let private contact seconds actor action kind =
        let snapshot =
            { Kind = ContactControlKind.UncontrolledBall
              Side = ValueNone
              Player = ValueNone }

        at
            seconds
            (EventData.PhysicalContact
                { Id = ContactId 1UL
                  Actor = PlayerId actor
                  ActorGeneration = 0
                  Other = ValueNone
                  OtherGeneration = ValueNone
                  Action = ValueSome(ActionId action)
                  ActionKind = ValueSome kind
                  Tick = seconds * second
                  Fraction = 0.5
                  PointX = 0.0<meter>
                  PointY = 0.0<meter>
                  PointZ = 0.2<meter>
                  NormalX = -1.0
                  NormalY = 0.0
                  NormalZ = 0.0
                  SurfaceA = ContactSurface.ContactLeg
                  SurfaceB = ContactSurface.ContactBall
                  RelativeVelocityX = 0.0<meterPerSecond>
                  RelativeVelocityY = 0.0<meterPerSecond>
                  RelativeVelocityZ = 0.0<meterPerSecond>
                  NormalImpulse = 1.0
                  TangentialImpulse = 0.0
                  SupportBefore = BodySupport.DoubleFootSupport
                  SupportAfter = BodySupport.DoubleFootSupport
                  BallTouched = true
                  BallTouchOrder = ValueSome 1
                  ControlBefore = snapshot
                  ControlAfter = snapshot })

    let private unwrap result =
        match result with
        | Ok value -> value
        | Error error -> failtestf "unexpected error: %A" error

    let tests =
        testList
            "FootballEngine.Core.Systems.MatchReportTests"
            [ testCase "possession is the share of live time each side had the ball"
              <| fun () ->
                  let events =
                      [ at 0 (EventData.Possession(ClubSide.Home, PlayerId 5))
                        at 30 (EventData.SetPiece(SetPieceKind.ThrowIn, ClubSide.Away))
                        // The ten seconds the ball is dead belong to nobody.
                        at 40 (EventData.Possession(ClubSide.Away, PlayerId 105))
                        at 50 EventData.FullTime ]

                  let report = build events
                  Expect.floatClose Accuracy.high report.Home.Possession 0.75 "30 of 40 live seconds"
                  Expect.floatClose Accuracy.high report.Away.Possession 0.25 "10 of 40 live seconds"

              testCase "each shot keeps its outcome and is drawn on its own side's pitch"
              <| fun () ->
                  let events =
                      [ shot 10 5 (ShotResult.OnTarget false) 40.0 5.0
                        at 10 (EventData.Goal(ClubSide.Home, Some(PlayerId 5), Some(PlayerId 6), 0.2))
                        shot 20 105 (ShotResult.OnTarget true) -40.0 -5.0
                        at
                            29
                            (EventData.Woodwork(ClubSide.Away, GoalFramePart.Post, 52.5<meter>, 3.6<meter>, 1.0<meter>))
                        shot 30 6 ShotResult.OffTarget 30.0 0.0
                        shot 40 106 ShotResult.Blocked -20.0 0.0 ]

                  let report = build events

                  Expect.equal
                      (report.Shots |> List.map _.Outcome)
                      [ ShotOutcome.Scored
                        ShotOutcome.Saved
                        ShotOutcome.HitWoodwork
                        ShotOutcome.Blocked ]
                      "goal, save, post, block"

                  let awayShot = report.Shots[1]
                  Expect.equal (awayShot.X, awayShot.Y) (40.0<meter>, 5.0<meter>) "away turned to attack +X"
                  Expect.equal (report.Home.Shots, report.Home.OnTarget, report.Home.Goals) (2, 1, 1) "home"
                  Expect.equal (report.Away.Shots, report.Away.OnTarget) (2, 1) "away"
                  Expect.equal (report.Home.Saves, report.Away.Saves) (1, 0) "the home keeper stopped the away shot"
                  Expect.floatClose Accuracy.high report.Home.XG 0.4 "xG summed per side"

                  let scorer = report.Players |> List.find (fun l -> l.Player = PlayerId 5)
                  let assister = report.Players |> List.find (fun l -> l.Player = PlayerId 6)
                  Expect.equal (scorer.Goals, scorer.Shots) (1, 1) "scorer line"
                  Expect.equal (assister.Assists, assister.Shots) (1, 1) "assister line"

              testCase "a goal off a defender is the scoring side's shot and an own goal, not the defender's"
              <| fun () ->
                  let events =
                      [ shot 10 3 (ShotResult.OnTarget false) -50.0 1.0
                        at 10 (EventData.Goal(ClubSide.Away, Some(PlayerId 3), None, 0.1)) ]

                  let report = build events
                  Expect.equal (report.Away.Shots, report.Away.OnTarget, report.Away.Goals) (1, 1, 1) "away's goal"
                  Expect.equal report.Home.Shots 0 "the home defender did not shoot"

                  Expect.equal
                      (report.Shots.Head.Side, report.Shots.Head.Outcome)
                      (ClubSide.Away, ShotOutcome.Scored)
                      "drawn as away's"

                  Expect.equal (report.Timeline |> List.map _.Kind) [ TimelineKind.OwnGoal(PlayerId 3) ] "own goal"
                  Expect.isFalse (report.Players |> List.exists (fun l -> l.Goals > 0)) "nobody is credited with it"

              testCase "touches fill the heat map of the toucher's own pitch"
              <| fun () ->
                  let events =
                      [ touch 1 5 50.0 30.0; touch 2 105 -50.0 -30.0; touch 3 105 -50.0 -30.0 ]

                  let report = build events
                  let corner = MatchReport.heatRows * MatchReport.heatColumns - 1
                  Expect.equal report.Home.Touches[corner] 1 "home touch in the attacking corner"
                  Expect.equal report.Away.Touches[corner] 2 "away touches mirrored into the same corner"

                  Expect.equal
                      (Array.sum report.Home.Touches + Array.sum report.Away.Touches)
                      3
                      "every touch binned once"

              testCase "a player's touches are receptions and strikes, and a tackle counts once however long it lasts"
              <| fun () ->
                  let foot seconds kind =
                      at
                          seconds
                          (EventData.FootContact(
                              PlayerId 5,
                              ContactFoot.Right,
                              kind,
                              0.0<meter>,
                              0.0<meter>,
                              0.1<meter>
                          ))

                  let report =
                      build
                          [ foot 1 FootTouchKind.Receive
                            foot 2 FootTouchKind.Carry
                            foot 3 FootTouchKind.Carry
                            foot 4 (FootTouchKind.Kick StrikeKind.Pass)
                            contact 5 101 7UL ContactActionKind.ContactSlidingTackle
                            contact 6 101 7UL ContactActionKind.ContactSlidingTackle
                            contact 7 101 8UL ContactActionKind.ContactStandingTackle
                            contact 8 102 9UL ContactActionKind.ContactShoulderChallenge
                            at 9 (EventData.Tackle(PlayerId 100, PlayerId 5)) ]

                  let lineOf id =
                      report.Players |> List.find (fun l -> l.Player = PlayerId id)

                  Expect.equal (lineOf 5).Touches 2 "received and passed; the dribble steps are not touches"
                  Expect.equal (Array.sum report.Home.Touches) 4 "the heat map keeps every contact"
                  Expect.equal (lineOf 101).Tackles 2 "two tackle actions"
                  Expect.equal report.Away.Tackles 2 "a shoulder challenge and a keeper's smother are not tackles"

              testCase "passes, cards, corners and substitutions land on the right side"
              <| fun () ->
                  let pass seconds player completed =
                      at
                          seconds
                          (EventData.Pass(
                              PlayerId player,
                              None,
                              10.0<meter>,
                              0.8,
                              completed,
                              0.0<meter>,
                              0.0<meter>,
                              10.0<meter>,
                              0.0<meter>
                          ))

                  let events =
                      [ pass 1 5 true
                        pass 2 5 false
                        pass 3 105 true
                        at 4 (EventData.Card(PlayerId 105, CardColor.Yellow))
                        at 5 (EventData.RedCardIssued(PlayerId 7))
                        at 6 (EventData.SetPiece(SetPieceKind.Corner, ClubSide.Away))
                        at 7 (EventData.SubstitutionApplied(PlayerId 8, PlayerId 20)) ]

                  let report = build events
                  Expect.equal (report.Home.Passes, report.Home.PassesCompleted) (2, 1) "home passes"
                  Expect.equal (report.Away.Passes, report.Away.PassesCompleted) (1, 1) "away passes"

                  Expect.equal
                      (report.Away.Yellows, report.Home.Reds, report.Away.Corners)
                      (1, 1, 1)
                      "discipline and corners"

                  Expect.equal
                      (report.Timeline |> List.map (fun t -> t.Side, t.Kind))
                      [ ClubSide.Away, TimelineKind.Booked(PlayerId 105)
                        ClubSide.Home, TimelineKind.SentOff(PlayerId 7)
                        ClubSide.Home, TimelineKind.Substituted(PlayerId 8, PlayerId 20) ]
                      "timeline in order"

              testCase
                  "a tick reads as the scoreboard minute: the clock stops with the ball and adds time past each half"
              <| fun () ->
                  let minute = 2400<subtick>

                  let events =
                      [ { Tick = 0<subtick>
                          Data = EventData.PlayClockChanged(true, 0<subtick>) }
                        // A one-minute goal pause at 10:00 of play.
                        { Tick = 10 * minute
                          Data = EventData.PlayClockChanged(false, 10 * minute) }
                        { Tick = 11 * minute
                          Data = EventData.PlayClockChanged(true, 10 * minute) }
                        { Tick = 48 * minute
                          Data = EventData.HalfTime }
                        { Tick = 48 * minute
                          Data = EventData.PlayClockChanged(false, 47 * minute) }
                        { Tick = 63 * minute
                          Data = EventData.PlayClockChanged(true, 47 * minute) } ]

                  let clock = MatchReport.clockOf events
                  Expect.equal (MatchReport.minute clock 0<subtick>) (1, 0) "kick-off is the first minute"
                  Expect.equal (MatchReport.minute clock (10 * minute + 600<subtick>)) (11, 0) "stopped for the goal"

                  Expect.equal
                      (MatchReport.minute clock (21 * minute))
                      (21, 0)
                      "a minute behind the sim after the pause"

                  Expect.equal (MatchReport.minute clock (47 * minute + 10<subtick>)) (45, 2) "45+2 before the whistle"
                  Expect.equal (MatchReport.minute clock (63 * minute)) (48, 0) "the second half resumes the clock"
                  Expect.equal (MatchReport.minute clock (110 * minute)) (90, 5) "90+5 late on"

              testCase "minutes played are the scoreboard's, whoever comes on or goes off late"
              <| fun () ->
                  let minute = 2400<subtick>
                  let defaults = TestBuilders.defaultCtx ()

                  let input =
                      { MatchId = 5UL
                        Context = defaults
                        Seed = 5UL
                        EffectiveConfig = EffectiveConfig.fromBalance defaults.Config |> unwrap
                        EngineVersion = "tests" }

                  let session =
                      MatchSession.create Scheduler.systems input MatchRunMode.Fast |> unwrap

                  let world = session.World
                  let wentOff = defaults.HomeLineup.Profiles[1].Id
                  let cameOn = defaults.HomeLineup.Profiles[2].Id
                  let whole = defaults.HomeLineup.Profiles[3].Id

                  // 47 minutes of play, 15 of half-time, and the change 18 minutes into the second half.
                  let change = 80 * minute

                  let events =
                      [ { Tick = 0<subtick>
                          Data = EventData.PlayClockChanged(true, 0<subtick>) }
                        { Tick = 47 * minute
                          Data = EventData.PlayClockChanged(false, 47 * minute) }
                        { Tick = 62 * minute
                          Data = EventData.PlayClockChanged(true, 47 * minute) }
                        { Tick = 110 * minute
                          Data = EventData.PlayClockChanged(false, 95 * minute) } ]

                  ParticipationBook.stop world.Home.Participation wentOff change
                  ParticipationBook.stop world.Home.Participation cameOn 0<subtick>
                  ParticipationBook.start world.Home.Participation cameOn defaults.HomeLineup.Profiles[2].Role change
                  world.State.Tick <- 110 * minute

                  world.State.Clock <-
                      { world.State.Clock with
                          Tick = 95 * minute }

                  let home, _ =
                      FootballEngine.World.Phases.MatchOutcome.extractPlayerStatsFromWorld defaults world events

                  let minutesOf player =
                      home
                      |> Array.find (fun (stats: MatchPlayerStats) -> stats.PlayerId = player)
                      |> _.MinutesPlayed

                  Expect.equal (minutesOf wentOff) 65 "he went off in minute 65 of the scoreboard"
                  Expect.equal (minutesOf cameOn) 30 "the man for him played the last 30"
                  Expect.equal (minutesOf whole) 95 "half-time is nobody's playing time"

              testCase "a real match's report agrees with its own record"
              <| fun () ->
                  let defaults = TestBuilders.defaultCtx ()

                  let input =
                      { MatchId = 5UL
                        Context = defaults
                        Seed = 5UL
                        EffectiveConfig = EffectiveConfig.fromBalance defaults.Config |> unwrap
                        EngineVersion = "tests" }

                  let session =
                      MatchSession.create Scheduler.systems input MatchRunMode.Fast |> unwrap

                  while session.World.State.Flow <> MatchFlow.MatchEnded do
                      MatchSession.advanceTo (session.World.State.Tick + 4000<subtick>) session
                      |> unwrap
                      |> ignore

                  let events = List.ofSeq session.Events
                  let report = MatchReport.build (MatchReport.sidesOf events) events

                  let goals side =
                      events
                      |> List.filter (fun e ->
                          match e.Data with
                          | EventData.Goal(s, _, _, _) -> s = side
                          | _ -> false)
                      |> List.length

                  Expect.equal report.Home.Goals (goals ClubSide.Home) "home goals"
                  Expect.equal report.Away.Goals (goals ClubSide.Away) "away goals"
                  Expect.floatClose Accuracy.high (report.Home.Possession + report.Away.Possession) 1.0 "shares"
                  Expect.isTrue (report.Home.Possession > 0.2 && report.Home.Possession < 0.8) "a contested match"
                  Expect.isGreaterThan (Array.sum report.Home.Touches) 300 "a match of touches on the map"
                  Expect.isGreaterThan report.Home.Passes 50 "passes counted"
                  Expect.isGreaterThan (report.Home.Corners + report.Away.Corners) 0 "corners counted"
                  Expect.isLessThan (report.Home.Possession + 0.0) 1.0 "dead ball time is nobody's"

                  let lastMinute, _ = MatchReport.minute report.Clock (events |> List.last).Tick

                  Expect.equal lastMinute 90 "the final whistle reads as 90+, not as minutes of half-time or pauses"

                  let goalsInShots side =
                      report.Shots
                      |> List.filter (fun s -> s.Side = side && s.Outcome = ShotOutcome.Scored)
                      |> List.length

                  // The shot event records where the ball ended, on the goal line for most of them.
                  Expect.isNonEmpty report.Shots "the match has shots"

                  // The spot is the shooter's own strike, read from the events rather than bounded by distance: a
                  // ball struck from the byline is drawn there, and the goal line the shot event records never is.
                  // Only his latest kick can be that strike; when it was not a strike at goal (a throw-in, a pass)
                  // the ball went in off a later touch, and the shot is drawn at that touch, never at a strike he
                  // made minutes before.
                  let expectedSpot (shot: ShotMark) =
                      let before = events |> List.filter (fun e -> e.Tick <= shot.At)

                      let latestKick =
                          before
                          |> List.choose (fun e ->
                              match e.Data with
                              | EventData.FootContact(player, _, FootTouchKind.Kick strike, x, y, _) when
                                  player = shot.Shooter
                                  ->
                                  Some(strike, (x, y))
                              | _ -> None)
                          |> List.tryLast

                      let latestTouch =
                          before
                          |> List.choose (fun e ->
                              match e.Data with
                              | EventData.PhysicalContact contact when
                                  contact.Actor = shot.Shooter && contact.BallTouched
                                  ->
                                  Some(contact.PointX, contact.PointY)
                              | _ -> None)
                          |> List.tryLast

                      match latestKick with
                      | Some((StrikeKind.Shot | StrikeKind.Header | StrikeKind.Restart SetPieceKind.Penalty | StrikeKind.Restart SetPieceKind.FreeKick),
                             spot) -> Some(true, spot)
                      | _ -> latestTouch |> Option.map (fun spot -> false, spot)

                  let placed =
                      report.Shots
                      |> List.choose (fun shot -> expectedSpot shot |> Option.map (fun spot -> shot, spot))

                  Expect.isTrue
                      (placed |> List.exists (fun (_, (struck, _)) -> struck))
                      "the match has shots struck at goal"

                  for shot, (struck, (x, y)) in placed do
                      let ownX, ownY = if shot.Side = ClubSide.Home then x, y else -x, -y

                      let how =
                          if struck then
                              "where it was struck"
                          else
                              "at the touch that sent it in"

                      Expect.isTrue
                          (shot.X = ownX && shot.Y = ownY && shot.X > 0.0<meter>)
                          $"shot at {shot.At} is drawn {how}, in the attacking half: {shot.X} vs {ownX}"

                  // An own goal is no one's shot, as the scorers count it; every other goal is one.
                  let ownGoals side =
                      events
                      |> List.filter (fun e ->
                          match e.Data with
                          | EventData.Goal(s, Some scorer, _, _) when s = side ->
                              MatchWorld.sideOfPlayer defaults scorer <> ValueSome side
                          | _ -> false)
                      |> List.length

                  Expect.equal
                      (goalsInShots ClubSide.Home)
                      (report.Home.Goals - ownGoals ClubSide.Home)
                      "every home goal but an own goal is a shot"

                  Expect.equal
                      (goalsInShots ClubSide.Away)
                      (report.Away.Goals - ownGoals ClubSide.Away)
                      "every away goal but an own goal is a shot"

                  Expect.equal
                      (report.Home.OnTarget - (report.Home.Goals - ownGoals ClubSide.Home),
                       report.Away.OnTarget - (report.Away.Goals - ownGoals ClubSide.Away))
                      (report.Away.Saves, report.Home.Saves)
                      "every shot on target that did not score was saved" ]
