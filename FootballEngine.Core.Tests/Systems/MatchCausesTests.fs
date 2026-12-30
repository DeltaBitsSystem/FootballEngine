namespace FootballEngine.Core.Tests.Systems

open FootballEngine

open Expecto
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.Infrastructure

/// The post-match causes are readings of the record: each one must appear exactly when the events prove it,
/// and never from events that only look alike.
module MatchCausesTests =

    let private second = 40<subtick>

    let private at (seconds: int) data =
        { Tick = seconds * second; Data = data }

    // Home players are 1..49, away players 100 and up, as in the test lineups.
    let private sideOf (PlayerId id) =
        if id <= 0 then None
        elif id < 100 then Some ClubSide.Home
        else Some ClubSide.Away

    let private analyse = MatchCauses.analyse sideOf
    let private causes events = analyse events |> List.map _.Cause

    let private shot seconds player xG =
        at
            seconds
            (EventData.Shot(PlayerId player, ShotResult.OffTarget, xG, 20.0<meterPerSecond>, 40.0<meter>, 0.0<meter>))

    let private goal seconds side scorer xG =
        [ shot seconds scorer xG
          at seconds (EventData.Goal(side, Some(PlayerId scorer), None, xG)) ]

    let private award id kind side =
        EventData.RestartPlanned
            { Id = RestartId id
              Cause = RestartCause.MatchStart
              Kind = kind
              Side = side
              Spot = { X = 0.0<meter>; Y = 0.0<meter> }
              Executor = PlayerId 9
              Targets = [||]
              Action = RestartAction.RestartPass(PlayerId 10)
              AwardTick = 0<subtick> }

    let private unwrap result =
        match result with
        | Ok value -> value
        | Error error -> failtestf "unexpected error: %A" error

    let private matchEvents (signal: float) =
        let defaults = TestBuilders.defaultCtx ()

        let balance =
            { defaults.Config with
                Movement =
                    { defaults.Config.Movement with
                        FatigueSignalCondition = signal } }

        let input =
            { MatchId = 11UL
              Context = { defaults with Config = balance }
              Seed = 11UL
              EffectiveConfig = EffectiveConfig.fromBalance balance |> unwrap
              EngineVersion = "tests" }

        let session =
            MatchSession.create Scheduler.systems input MatchRunMode.Fast |> unwrap

        let limit = 20 * 60 * 40 * 1<subtick>

        while session.World.State.Flow <> MatchFlow.MatchEnded
              && session.World.State.Tick < limit do
            MatchSession.advanceTo (session.World.State.Tick + 400<subtick>) session
            |> unwrap
            |> ignore

        session, List.ofSeq session.Events

    let tests =
        testList
            "FootballEngine.Core.Systems.MatchCausesTests"
            [ testCase "an exhausted player left on explains the goals conceded after he tired"
              <| fun () ->
                  let events =
                      [ at 100 (EventData.ConditionCritical(ClubSide.Home, PlayerId 3, 58))
                        yield! goal 50 ClubSide.Away 101 0.4
                        yield! goal 200 ClubSide.Away 102 0.4 ]

                  let ranked = analyse events

                  let tired =
                      ranked
                      |> List.find (fun c ->
                          match c.Cause with
                          | TiredAndKept _ -> true
                          | _ -> false)

                  // Only the goal after he tired counts, and the clip is that goal.
                  Expect.equal tired.Cause (TiredAndKept(ClubSide.Home, PlayerId 3, 100 * second, 1)) "cause"
                  Expect.equal tired.At (200 * second) "shown at the goal conceded after"

              testCase "an exhausted player who was replaced explains nothing"
              <| fun () ->
                  let events =
                      [ at 100 (EventData.ConditionCritical(ClubSide.Home, PlayerId 3, 58))
                        at 150 (EventData.SubstitutionApplied(PlayerId 3, PlayerId 20))
                        yield! goal 200 ClubSide.Away 102 0.4 ]

                  Expect.isFalse
                      (causes events
                       |> List.exists (function
                           | TiredAndKept _ -> true
                           | _ -> false))
                      "the manager fixed it before the goal"

              testCase "a defender beaten again and again explains the goals conceded while he stayed on"
              <| fun () ->
                  let beatenAt player =
                      [ at 100 (EventData.DefenderBeaten(ClubSide.Home, PlayerId player, 8))
                        at 160 (EventData.DefenderBeaten(ClubSide.Home, PlayerId player, 16)) ]

                  let conceded =
                      [ yield! goal 50 ClubSide.Away 101 0.4; yield! goal 200 ClubSide.Away 102 0.4 ]

                  Expect.contains
                      (causes (beatenAt 3 @ conceded))
                      (BeatenAndKept(ClubSide.Home, PlayerId 3, 100 * second, 1))
                      "once, from the first report, with the goal that came after it"

                  let named events =
                      causes events
                      |> List.exists (function
                          | BeatenAndKept _ -> true
                          | _ -> false)

                  Expect.isFalse
                      (named (
                          beatenAt 3
                          @ conceded
                          @ [ at 170 (EventData.SubstitutionApplied(PlayerId 3, PlayerId 20)) ]
                      ))
                      "replaced before the goal, he explains nothing"

                  Expect.isFalse
                      (named (
                          beatenAt 3
                          @ conceded
                          @ [ at 90 (EventData.ConditionCritical(ClubSide.Home, PlayerId 3, 60)) ]
                      ))
                      "exhausted, he is told by the reason and not twice"

              testCase "a coach's answer takes the goals that follow until his next change"
              <| fun () ->
                  let events =
                      [ at
                            100
                            (EventData.ManagerAnswer(ClubSide.Away, ManagerAnswer.AttackTiredDefender, Some(PlayerId 3)))
                        yield! goal 200 ClubSide.Away 101 0.6
                        at 300 (EventData.ManagerShift(ClubSide.Away, ManagerShift.ProtectLead))
                        yield! goal 400 ClubSide.Away 101 0.6 ]

                  let found = causes events

                  Expect.contains
                      found
                      (RivalRead(ClubSide.Away, ManagerAnswer.AttackTiredDefender, Some(PlayerId 3), 1))
                      "the goal between the answer and the shift"

                  Expect.contains found (PlanChange(ClubSide.Away, ManagerShift.ProtectLead, 1)) "the goal after it"

              testCase "finishing is named only when goals and xG differ by a goal"
              <| fun () ->
                  let clinical =
                      [ yield! goal 10 ClubSide.Home 5 0.05
                        yield! goal 20 ClubSide.Home 6 0.3
                        shot 30 7 0.2 ]

                  let ranked = analyse clinical

                  let finishing =
                      ranked
                      |> List.pick (fun c ->
                          match c.Cause with
                          | Finishing(side, goals, xG) -> Some(side, goals, xG, c.At)
                          | _ -> None)

                  let side, goals, xG, shownAt = finishing
                  Expect.equal (side, goals) (ClubSide.Home, 2) "two goals"
                  Expect.floatClose Accuracy.high xG 0.55 "xG of every home shot"
                  Expect.equal shownAt (10 * second) "the least likely goal is the one shown"

                  let ordinary = [ yield! goal 10 ClubSide.Home 5 0.5; shot 30 7 0.3 ]
                  Expect.isEmpty (causes ordinary) "0.8 xG for one goal is ordinary finishing"

              testCase "own goals are the rival's error, never the scoring side's finishing"
              <| fun () ->
                  // Two away goals off home players, from loose balls with no shot: 0 xG and nothing finished.
                  let events =
                      [ at 10 (EventData.Goal(ClubSide.Away, Some(PlayerId 4), None, 0.0))
                        at 20 (EventData.Goal(ClubSide.Away, Some(PlayerId 5), None, 0.0))
                        shot 30 101 0.2 ]

                  let finishing =
                      causes events
                      |> List.filter (function
                          | Finishing _ -> true
                          | _ -> false)

                  Expect.isEmpty finishing "own goals do not make the away side clinical"

              testCase "wasteful finishing is shown at the best chance missed"
              <| fun () ->
                  let events = [ shot 10 101 0.3; shot 20 102 0.7; shot 30 103 0.4 ]

                  match analyse events with
                  | [ { Cause = Finishing(ClubSide.Away, 0, xG)
                        At = shownAt } ] ->
                      Expect.floatClose Accuracy.high xG 1.4 "xG"
                      Expect.equal shownAt (20 * second) "best miss"
                  | other -> failtestf "expected one wasteful-finishing cause, got %A" other

              testCase "only goals straight from a corner, free kick or penalty are set-piece goals"
              <| fun () ->
                  let events =
                      [ at 0 (award 1UL SetPieceKind.Corner ClubSide.Home)
                        at 10 (EventData.RestartCompleted(RestartId 1UL))
                        yield! goal 15 ClubSide.Home 9 0.3
                        at 100 (award 2UL SetPieceKind.ThrowIn ClubSide.Home)
                        at 110 (EventData.RestartCompleted(RestartId 2UL))
                        yield! goal 112 ClubSide.Home 9 0.3
                        at 200 (award 3UL SetPieceKind.FreeKick ClubSide.Home)
                        at 210 (EventData.RestartCompleted(RestartId 3UL))
                        yield! goal 240 ClubSide.Home 9 0.3 ]

                  Expect.contains (causes events) (SetPieceGoals(ClubSide.Home, 1)) "only the corner goal"

              testCase "a red card explains the goals the ten conceded"
              <| fun () ->
                  let events =
                      [ yield! goal 50 ClubSide.Away 101 0.6
                        at 100 (EventData.RedCardIssued(PlayerId 4))
                        yield! goal 300 ClubSide.Away 101 0.6 ]

                  Expect.contains (causes events) (ManDown(ClubSide.Home, PlayerId 4, 1)) "one goal after the card"

              testCase "a change of plan takes the goals until the side's next change"
              <| fun () ->
                  let events =
                      [ at 100 (EventData.ManagerShift(ClubSide.Away, ManagerShift.ChaseGame))
                        yield! goal 200 ClubSide.Away 101 0.6
                        at 300 (EventData.ManagerShift(ClubSide.Away, ManagerShift.ProtectLead))
                        yield! goal 400 ClubSide.Away 101 0.6
                        yield! goal 500 ClubSide.Away 101 0.6 ]

                  let found = causes events
                  Expect.contains found (PlanChange(ClubSide.Away, ManagerShift.ChaseGame, 1)) "first plan"
                  Expect.contains found (PlanChange(ClubSide.Away, ManagerShift.ProtectLead, 2)) "second plan"

              testCase "a substitute's goal or assist decided the match"
              <| fun () ->
                  let events =
                      [ at 100 (EventData.SubstitutionApplied(PlayerId 8, PlayerId 21))
                        shot 200 21 0.6
                        at 200 (EventData.Goal(ClubSide.Home, Some(PlayerId 21), None, 0.6))
                        shot 300 9 0.6
                        at 300 (EventData.Goal(ClubSide.Home, Some(PlayerId 9), Some(PlayerId 21), 0.6)) ]

                  Expect.contains
                      (causes events)
                      (SubstituteDecided(ClubSide.Home, PlayerId 21, 1, 1))
                      "goal and assist"

              testCase "the woodwork belongs to the side that attacked the goal struck"
              <| fun () ->
                  let events =
                      [ at
                            10
                            (EventData.Woodwork(ClubSide.Away, GoalFramePart.Post, 52.5<meter>, 3.6<meter>, 1.0<meter>)) ]

                  Expect.equal (causes events) [ MatchCause.Woodwork(ClubSide.Home, 1) ] "home hit the away goal's post"

              testCase "two cross goals from one wing are a pattern, one from each wing is not"
              <| fun () ->
                  let cross seconds y =
                      at seconds (EventData.CrossAttempt(PlayerId 2, 30.0<meter>, y * 1.0<meter>))

                  let sameWing =
                      [ cross 98 30.0
                        yield! goal 100 ClubSide.Home 9 0.3
                        cross 298 28.0
                        yield! goal 300 ClubSide.Home 9 0.3 ]

                  Expect.contains (causes sameWing) (WingCrosses(ClubSide.Home, 2)) "same wing"

                  let bothWings =
                      [ cross 98 30.0
                        yield! goal 100 ClubSide.Home 9 0.3
                        cross 298 -28.0
                        yield! goal 300 ClubSide.Home 9 0.3 ]

                  Expect.isFalse
                      (causes bothWings
                       |> List.exists (function
                           | WingCrosses _ -> true
                           | _ -> false))
                      "one goal per wing"

              testCase "at most three causes, strongest first"
              <| fun () ->
                  let events =
                      [ at 0 (award 1UL SetPieceKind.Corner ClubSide.Home)
                        at 5 (EventData.RestartCompleted(RestartId 1UL))
                        yield! goal 8 ClubSide.Home 9 0.05
                        at 0 (award 2UL SetPieceKind.Corner ClubSide.Home)
                        at 500 (EventData.RestartCompleted(RestartId 2UL))
                        yield! goal 505 ClubSide.Home 9 0.05
                        at
                            20
                            (EventData.Woodwork(
                                ClubSide.Home,
                                GoalFramePart.Crossbar,
                                -52.5<meter>,
                                0.0<meter>,
                                2.4<meter>
                            ))
                        at 40 (EventData.RedCardIssued(PlayerId 101))
                        yield! goal 600 ClubSide.Home 10 0.05 ]

                  let ranked = analyse events
                  Expect.equal ranked.Length MatchCauses.maxCauses "truncated"

                  Expect.isTrue
                      (ranked |> List.pairwise |> List.forall (fun (a, b) -> a.Weight >= b.Weight))
                      "sorted by weight"

                  Expect.equal
                      ranked.Head.Cause
                      (Finishing(ClubSide.Home, 3, 0.15000000000000002))
                      "the biggest gap leads"

              testCase "a player's side comes from the record, and a substitute inherits it"
              <| fun () ->
                  let events =
                      [ at 10 (EventData.Possession(ClubSide.Away, PlayerId 7))
                        at 20 (EventData.ConditionCritical(ClubSide.Home, PlayerId 8, 55))
                        at 30 (EventData.SubstitutionApplied(PlayerId 7, PlayerId 30)) ]

                  let sideOf = MatchReport.sidesOf events
                  Expect.equal (sideOf (PlayerId 7)) (Some ClubSide.Away) "had the ball for away"
                  Expect.equal (sideOf (PlayerId 8)) (Some ClubSide.Home) "reported tired for home"
                  Expect.equal (sideOf (PlayerId 30)) (Some ClubSide.Away) "replaced an away player"
                  Expect.equal (sideOf (PlayerId 99)) None "never in the record"

              testCase "the engine reports a player once each time his condition falls below the signal"
              <| fun () ->
                  // A signal just under full condition makes every starter cross it in the opening minutes.
                  let session, events = matchEvents 0.995

                  let reports =
                      events
                      |> List.choose (fun e ->
                          match e.Data with
                          | EventData.ConditionCritical(side, player, condition) -> Some(side, player, condition)
                          | _ -> None)

                  Expect.isGreaterThanOrEqual reports.Length 22 "every starter crossed it"

                  for side, player, condition in reports do
                      let team = MatchWorld.team session.World side
                      Expect.isTrue (Array.contains player team.RosterIds) $"{player} reported for his own side"
                      Expect.isLessThan condition 100 "reported below the signal"

                  // Condition only falls during play, so without a half-time recovery nobody crosses twice.
                  Expect.equal
                      (reports |> List.distinctBy (fun (_, p, _) -> p) |> List.length)
                      reports.Length
                      "once per player in the first twenty minutes"

                  let _, quiet = matchEvents 0.01

                  Expect.isFalse
                      (quiet
                       |> List.exists (fun e ->
                           match e.Data with
                           | EventData.ConditionCritical _ -> true
                           | _ -> false))
                      "nobody reaches a signal at 1% condition"

              testCase
                  "multiple exhausted players on the same side consolidate into SquadFatigue instead of duplicate blame"
              <| fun () ->
                  let events =
                      [ at 100 (EventData.ConditionCritical(ClubSide.Home, PlayerId 3, 55))
                        at 160 (EventData.ConditionCritical(ClubSide.Home, PlayerId 4, 58))
                        yield! goal 200 ClubSide.Away 101 0.4
                        yield! goal 300 ClubSide.Away 102 0.4 ]

                  let found = causes events

                  Expect.isFalse
                      (found
                       |> List.exists (function
                           | TiredAndKept _ -> true
                           | _ -> false))
                      "no duplicate single-player TiredAndKept rows"

                  Expect.contains
                      found
                      (SquadFatigue(ClubSide.Home, [ PlayerId 3; PlayerId 4 ], 100 * second, 2))
                      "single consolidated SquadFatigue cause"

              testCase
                  "GoalChain reconstructs A -> B -> C -> D and only blames an exhausted defender when his lane is attacked"
              <| fun () ->
                  // Home defender #3 operates on Home's RightFlank (+Y > 11m), which is Away's LeftFlank (-Y < -11m).
                  // Away attacks down Away's LeftFlank (which in world coordinates is +Y = +22m for Away? Wait: ownPitch Away negates y,
                  // so world y = +22m => Home ownPitch y = +22m (RightFlank), Away ownPitch y = -22m (LeftFlank)!).
                  let events =
                      [ at
                            10
                            (EventData.FootContact(
                                PlayerId 3,
                                ContactFoot.Right,
                                FootTouchKind.Receive,
                                -30.0<meter>,
                                22.0<meter>,
                                0.0<meter>
                            ))
                        at 20 (EventData.ConditionCritical(ClubSide.Home, PlayerId 3, 52))
                        // Away intercepts in Home's half (world x = -25m => Away ownPitch x = +25m >= 5m => HighTurnover)
                        at
                            95
                            (EventData.FootContact(
                                PlayerId 108,
                                ContactFoot.Right,
                                FootTouchKind.Receive,
                                -25.0<meter>,
                                20.0<meter>,
                                0.0<meter>
                            ))
                        at 95 (EventData.Interception(PlayerId 108, PlayerId 6))
                        at
                            96
                            (EventData.DefensiveTransition(
                                ClubSide.Home,
                                EventId 1UL,
                                TransitionChange.ModeSelected(TransitionMode.Retreat, TransitionReason.MissingCover)
                            ))
                        at 98 (EventData.CrossAttempt(PlayerId 107, -38.0<meter>, 24.0<meter>))
                        at
                            100
                            (EventData.FootContact(
                                PlayerId 109,
                                ContactFoot.Right,
                                FootTouchKind.Kick StrikeKind.Header,
                                -44.0<meter>,
                                2.0<meter>,
                                1.8<meter>
                            ))
                        at
                            100
                            (EventData.Shot(
                                PlayerId 109,
                                ShotResult.OnTarget false,
                                0.38,
                                18.0<meterPerSecond>,
                                -52.5<meter>,
                                0.0<meter>
                            ))
                        at 100 (EventData.Goal(ClubSide.Away, Some(PlayerId 109), Some(PlayerId 107), 0.38)) ]

                  let chains = MatchStory.goalChains sideOf events
                  Expect.equal chains.Length 1 "one goal chain"
                  let c = chains.Head
                  Expect.equal (c.HomeScoreAfter, c.AwayScoreAfter) (0, 1) "running score"

                  Expect.equal
                      c.Context
                      (Some(GoalContext.ExhaustedDefenderExposed(PlayerId 3, 20 * second, PitchLane.RightFlank)))
                      "A: exhausted defender exposed on his actual flank"

                  Expect.equal
                      c.Origin
                      (GoalOrigin.HighTurnover(PlayerId 108, Some(PlayerId 6), PitchLane.LeftFlank))
                      "B: high turnover origin with winner and victim"

                  Expect.isTrue
                      (c.Breaks
                       |> List.exists (function
                           | GoalBreak.WingDelivery(PlayerId 107, PitchLane.LeftFlank) -> true
                           | _ -> false))
                      "C: wing delivery break captured"

                  Expect.equal
                      c.Finish
                      (GoalFinish.CleanStrike(
                          Some(PlayerId 109),
                          Some(PlayerId 107),
                          ShotZone.BoxCenter,
                          0.38,
                          true,
                          false
                      ))
                      "D: header finish with zone, assist, and xG"

                  // A goal attacked down the opposite flank (world y = -24m => Home's LeftFlank) must NOT blame #3.
                  let oppositeFlank =
                      [ at
                            10
                            (EventData.FootContact(
                                PlayerId 3,
                                ContactFoot.Right,
                                FootTouchKind.Receive,
                                -30.0<meter>,
                                22.0<meter>,
                                0.0<meter>
                            ))
                        at 20 (EventData.ConditionCritical(ClubSide.Home, PlayerId 3, 52))
                        at 98 (EventData.CrossAttempt(PlayerId 111, -38.0<meter>, -24.0<meter>))
                        yield! goal 100 ClubSide.Away 109 0.35 ]

                  let oppChain = (MatchStory.goalChains sideOf oppositeFlank).Head

                  Expect.equal
                      oppChain.Context
                      None
                      "exhausted right-back is not blamed for a goal from the opposite flank"

              testCase "TeamAssessment captures strengths and weaknesses for both teams from match events"
              <| fun () ->
                  let events =
                      [ at 10 (EventData.ConditionCritical(ClubSide.Away, PlayerId 103, 54))
                        at 20 (EventData.ConditionCritical(ClubSide.Away, PlayerId 104, 57))
                        at
                            40
                            (EventData.DefensiveTransition(
                                ClubSide.Away,
                                EventId 1UL,
                                TransitionChange.Finished TransitionEnd.PressureBeaten
                            ))
                        yield! goal 45 ClubSide.Home 9 0.12
                        at
                            80
                            (EventData.DefensiveTransition(
                                ClubSide.Away,
                                EventId 2UL,
                                TransitionChange.Finished TransitionEnd.PressureBeaten
                            ))
                        yield! goal 85 ClubSide.Home 10 0.14
                        yield! goal 120 ClubSide.Home 9 0.15 ]

                  let review = MatchReview.build sideOf events

                  Expect.isTrue
                      (review.HomeAssessment.Strengths
                       |> List.exists (function
                           | TeamStrength.ClinicalFinishing(3, _) -> true
                           | _ -> false))
                      "home clinical finishing recognized"

                  Expect.isTrue
                      (review.HomeAssessment.Strengths
                       |> List.exists (function
                           | TeamStrength.LethalTransitions _ -> true
                           | _ -> false))
                      "home lethal transitions recognized"

                  Expect.isTrue
                      (review.AwayAssessment.Weaknesses
                       |> List.exists (function
                           | TeamWeakness.PhysicalCollapse(2, _) -> true
                           | _ -> false))
                      "away physical collapse recognized"

                  Expect.isTrue
                      (review.AwayAssessment.Weaknesses
                       |> List.exists (function
                           | TeamWeakness.BluntAttack _ -> true
                           | _ -> false))
                      "away blunt attack recognized"

              testCase "VAR overturned goals are excluded from report score, timeline, causes and goal chains"
              <| fun () ->
                  let events =
                      [ yield! goal 40 ClubSide.Home 9 0.45
                        at 42 (EventData.VARDecision VARResult.GoalOverturned)
                        yield! goal 80 ClubSide.Home 10 0.50
                        at 82 (EventData.VARDecision VARResult.GoalStands) ]

                  let review = MatchReview.build sideOf events
                  Expect.equal review.Report.Home.Goals 1 "only the standing goal counts in report"
                  Expect.equal review.Goals.Length 1 "only the standing goal gets a GoalChain"
                  Expect.equal review.Goals.Head.HomeScoreAfter 1 "running score reflects only standing goals"
                  Expect.equal review.Report.Timeline.Length 1 "timeline excludes overturned goal"

              testCase "second phase after a defender clearance names the clearance instead of generic loose ball"
              <| fun () ->
                  let events =
                      [ at
                            90
                            (EventData.Pass(
                                PlayerId 6,
                                Some(PlayerId 8),
                                12.0<meter>,
                                0.8,
                                true,
                                10.0<meter>,
                                0.0<meter>,
                                22.0<meter>,
                                5.0<meter>
                            ))
                        at
                            92
                            (EventData.Pass(
                                PlayerId 8,
                                Some(PlayerId 9),
                                15.0<meter>,
                                0.8,
                                true,
                                22.0<meter>,
                                5.0<meter>,
                                37.0<meter>,
                                4.0<meter>
                            ))
                        at
                            95
                            (EventData.FootContact(
                                PlayerId 104,
                                ContactFoot.Right,
                                FootTouchKind.Kick StrikeKind.Clearance,
                                40.0<meter>,
                                2.0<meter>,
                                0.0<meter>
                            ))
                        yield! goal 98 ClubSide.Home 9 0.35 ]

                  let chains = MatchStory.goalChains sideOf events
                  Expect.equal chains.Length 1 "one goal"

                  match chains.Head.Origin with
                  | GoalOrigin.SecondPhaseAfterClearance(Some(PlayerId 104), 2, _) -> ()
                  | other -> failtestf "expected SecondPhaseAfterClearance(Some 104, 2, _), got %A" other

              testCase "a striker beaten upfield is not flagged as an exposed defender"
              <| fun () ->
                  let events =
                      [ at
                            10
                            (EventData.FootContact(
                                PlayerId 9,
                                ContactFoot.Right,
                                FootTouchKind.Receive,
                                30.0<meter>,
                                0.0<meter>,
                                0.0<meter>
                            ))
                        at 60 (EventData.DefenderBeaten(ClubSide.Home, PlayerId 9, 16))
                        yield! goal 70 ClubSide.Away 101 0.4
                        yield! goal 80 ClubSide.Away 102 0.4 ]

                  let review = MatchReview.build sideOf events

                  Expect.isFalse
                      (review.HomeAssessment.Weaknesses
                       |> List.exists (function
                           | TeamWeakness.DefenderExposed(PlayerId 9, _) -> true
                           | _ -> false))
                      "forward operating at +30m is not flagged as an exposed defender" ]
