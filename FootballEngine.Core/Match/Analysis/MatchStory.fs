namespace FootballEngine.Core.Match

open FootballEngine
open FootballEngine.Domain

/// Horizontal corridor on a side's own pitch (attacking +X).
[<RequireQualifiedAccess>]
type PitchLane =
    | LeftFlank
    | Center
    | RightFlank

/// Where a scoring shot was struck from, in the scoring side's own pitch coordinates.
[<RequireQualifiedAccess>]
type ShotZone =
    | SixYardBox
    | BoxCenter
    | BoxWide
    | OutsideBox

/// Tactical or physical backdrop already active before a scoring move began.
[<RequireQualifiedAccess>]
type GoalContext =
    | ConcedingManDown of sentOff: PlayerId
    | RivalPlanApplied of answer: ManagerAnswer * target: PlayerId option
    | ExhaustedDefenderExposed of defender: PlayerId * tiredAt: int<subtick> * lane: PitchLane
    | BeatenDefenderExposed of defender: PlayerId * beatenAt: int<subtick> * lane: PitchLane
    | ManagerShiftActive of shift: ManagerShift

/// Step A/B: how the scoring possession began.
[<RequireQualifiedAccess>]
type GoalOrigin =
    | SetPiece of kind: SetPieceKind * routine: AttackingRoutine option * taker: PlayerId option
    | HighTurnover of winner: PlayerId * loser: PlayerId option * lane: PitchLane
    | Turnover of winner: PlayerId * loser: PlayerId option * lane: PitchLane
    | CounterPressRegain of lane: PitchLane
    | FastCounter of passes: int * lane: PitchLane
    | CollectiveMove of pattern: AttackPattern * passes: int * lane: PitchLane
    | OpenBuildUp of passes: int * lane: PitchLane
    | SecondPhaseAfterClearance of clearer: PlayerId option * priorPasses: int * lane: PitchLane
    | SecondPhaseSetPiece of kind: SetPieceKind
    | ReboundScramble of lane: PitchLane
    | LooseBall of lane: PitchLane

/// Step C: the concrete breakdown or creative action that opened the goal.
[<RequireQualifiedAccess>]
type GoalBreak =
    | TransitionBroken of reason: TransitionReason option
    | DribbleElimination of dribbler: PlayerId * lane: PitchLane
    | LineBrokenByPass of passer: PlayerId * receiver: PlayerId option * misreadBy: PlayerId option
    | WingDelivery of crosser: PlayerId * lane: PitchLane
    | AerialDominance of winner: PlayerId * loser: PlayerId
    | KeeperRebound of keeper: PlayerId
    | WoodworkRebound

/// Step D: the decisive strike that put the ball in the net.
[<RequireQualifiedAccess>]
type GoalFinish =
    | CleanStrike of
        scorer: PlayerId option *
        assist: PlayerId option *
        zone: ShotZone *
        xG: float *
        isHeader: bool *
        isSub: bool
    | ClinicalStrike of
        scorer: PlayerId option *
        assist: PlayerId option *
        zone: ShotZone *
        xG: float *
        isHeader: bool *
        isSub: bool
    | PenaltyStrike of scorer: PlayerId option
    | CrossIntoNet of scorer: PlayerId option * lane: PitchLane
    | ScrambleFinish of scorer: PlayerId option * zone: ShotZone * isSub: bool
    | OwnGoalError of defender: PlayerId

/// Full A -> B -> C -> D causal chain of one goal, reconstructed strictly from the match event log.
type GoalChain =
    { At: int<subtick>
      MoveStart: int<subtick>
      Side: ClubSide
      HomeScoreAfter: int
      AwayScoreAfter: int
      Scorer: PlayerId option
      Assist: PlayerId option
      XG: float
      Context: GoalContext option
      Origin: GoalOrigin
      Breaks: GoalBreak list
      Finish: GoalFinish }

/// Evidence-backed positive aspect of one team's performance.
[<RequireQualifiedAccess>]
type TeamStrength =
    | ChanceCreation of xG: float * onTarget: int * shots: int
    | ClinicalFinishing of goals: int * xG: float
    | PossessionControl of possessionPct: int * passAccuracyPct: int * collectiveCompleted: int
    | HighPressing of recoveries: int * highRegainGoals: int
    | LethalTransitions of counterGoals: int * transitionBreaks: int
    | FlankThreat of lane: PitchLane * crosses: int * crossGoals: int
    | SetPieceThreat of goals: int * corners: int
    | AerialControl of wonPct: int * won: int * total: int
    | KeeperWall of saves: int * preventedXG: float
    | BenchImpact of goals: int * assists: int
    | SolidDefence of oppShots: int * oppXG: float
    | PhysicalEndurance of rivalExhausted: int

/// Evidence-backed flaw or breakdown of one team's performance.
[<RequireQualifiedAccess>]
type TeamWeakness =
    | BluntAttack of shots: int * onTarget: int * xG: float
    | WastefulFinishing of goals: int * xG: float
    | SloppyPassing of passAccuracyPct: int * turnovers: int
    | TransitionVulnerability of brokenTransitions: int * goalsFromTransitions: int
    | FlankExposed of lane: PitchLane * crossesAllowed: int * goalsFromFlank: int
    | SetPieceVulnerability of conceded: int
    | AerialWeakness of wonPct: int * lost: int * total: int
    | PhysicalCollapse of exhaustedCount: int * firstAt: int<subtick>
    | DisciplineCost of reds: int * yellows: int * fouls: int
    | DefenderExposed of player: PlayerId * beatenTimes: int

/// Objective post-match balance for one team: what worked and what broke down.
type TeamAssessment =
    { Strengths: TeamStrength list
      Weaknesses: TeamWeakness list }

/// Reconstructs per-goal causal chains (A -> B -> C -> D) and side-by-side team assessments purely from MatchEvent.
module MatchStory =

    let private maxAssessmentItems = 3
    let private maxBreaksPerGoal = 2
    let private clinicalStrikeMaxXG = 0.16
    let private flankThreshold = 11.0
    let private setPieceWindowSeconds = 14.0
    let private crossWindowSeconds = 6.0
    let private breakWindowSeconds = 12.0
    let private passBreakWindowSeconds = 8.0
    let private aerialWindowSeconds = 5.0
    let private reboundWindowSeconds = 4.0
    let private counterMaxSeconds = 12.0
    let private ownHalfStartDistance = 55.0

    let private ticks (secondsValue: float) =
        SimulationClock.secondsToSubTicks SimulationClock.defaultClock (secondsValue * 1.0<second>)

    let private secondsBetween (a: int<subtick>) (b: int<subtick>) =
        float (b - a) / float SimulationClock.defaultClock.SubTicksPerSecond

    let private other side =
        if side = ClubSide.Home then
            ClubSide.Away
        else
            ClubSide.Home

    /// Converts pitch coordinates into `side`'s own attacking frame (+X toward rival goal).
    let private ownPitch side (x: float<meter>) (y: float<meter>) =
        if side = ClubSide.Home then
            float x, float y
        else
            float -x, float -y

    let private laneOfY (oy: float) =
        if oy < -flankThreshold then PitchLane.LeftFlank
        elif oy > flankThreshold then PitchLane.RightFlank
        else PitchLane.Center

    let private flipLane =
        function
        | PitchLane.LeftFlank -> PitchLane.RightFlank
        | PitchLane.RightFlank -> PitchLane.LeftFlank
        | PitchLane.Center -> PitchLane.Center

    let private distanceToGoal side (x: float<meter>) (y: float<meter>) =
        let ox, oy = ownPitch side x y
        let dx = float Pitch.HalfLength - ox
        sqrt (dx * dx + oy * oy)

    let private shotZoneOf (ox: float) (oy: float) =
        let depth = float Pitch.HalfLength - ox
        let wide = abs oy

        if depth <= 7.0 && wide <= float Pitch.GoalAreaHalfWidth then
            ShotZone.SixYardBox
        elif depth <= float Pitch.PenaltyAreaDepth && wide <= float Pitch.GoalAreaHalfWidth then
            ShotZone.BoxCenter
        elif
            depth <= float Pitch.PenaltyAreaDepth
            && wide <= float Pitch.PenaltyAreaHalfWidth
        then
            ShotZone.BoxWide
        else
            ShotZone.OutsideBox

    let private stageRank =
        function
        | AttackStage.Preparing -> 0
        | AttackStage.Connected -> 1
        | AttackStage.Exploiting -> 2

    /// Average operating position (ox, lane) of each player in his own side's frame, derived from ball & contact events.
    let internal playerProfiles
        (sideOf: PlayerId -> ClubSide option)
        (events: MatchEvent[])
        : Map<PlayerId, float * PitchLane> =
        let sums = System.Collections.Generic.Dictionary<PlayerId, float * float * int>()

        let record player (x: float<meter>) (y: float<meter>) =
            match sideOf player with
            | Some side ->
                let ox, oy = ownPitch side x y

                match sums.TryGetValue player with
                | true, (accX, accY, count) -> sums[player] <- (accX + ox, accY + oy, count + 1)
                | _ -> sums[player] <- (ox, oy, 1)
            | None -> ()

        for e in events do
            match e.Data with
            | EventData.FootContact(player, _, _, x, y, _) -> record player x y
            | EventData.PhysicalContact contact -> record contact.Actor contact.PointX contact.PointY
            | EventData.Pass(passer, _, _, _, _, fx, fy, _, _) -> record passer fx fy
            | EventData.Dribble(player, _, x, y) -> record player x y
            | _ -> ()

        sums
        |> Seq.map (fun kv ->
            let accX, accY, count = kv.Value
            kv.Key, (accX / float count, laneOfY (accY / float count)))
        |> Map.ofSeq

    let private leftPitchAt (events: MatchEvent[]) (player: PlayerId) : int<subtick> option =
        events
        |> Array.tryPick (fun e ->
            match e.Data with
            | EventData.SubstitutionApplied(out, _) when out = player -> Some e.Tick
            | EventData.RedCardIssued sent when sent = player -> Some e.Tick
            | _ -> None)

    let private wasOnPitch (events: MatchEvent[]) (player: PlayerId) (tick: int<subtick>) =
        match leftPitchAt events player with
        | Some leftAt -> tick < leftAt
        | None -> true

    let private buildGoalChain
        (sideOf: PlayerId -> ClubSide option)
        (lanes: Map<PlayerId, PitchLane>)
        (usedBackdrops: System.Collections.Generic.HashSet<string>)
        (events: MatchEvent[])
        (goalIndex: int)
        (homeScoreAfter: int)
        (awayScoreAfter: int)
        : GoalChain option =
        let goal = events[goalIndex]

        match goal.Data with
        | EventData.Goal(side, scorer, assist, xG) ->
            let ours player = sideOf player = Some side
            let conceding = other side
            let isOwnGoal = scorer |> Option.exists (fun p -> sideOf p = Some conceding)

            // Clean move start (resets on opponent kick/clearance) + broader possession start (survives half-clearances/blocks).
            let mutable startIdx = 0
            let mutable broadStartIdx = 0
            let mutable lastOppClearer: (int<subtick> * PlayerId) option = None

            for i in 0 .. goalIndex - 1 do
                match events[i].Data with
                | EventData.Possession(holder, _) when holder <> side ->
                    startIdx <- i + 1
                    broadStartIdx <- i + 1
                | EventData.FootContact(player, _, FootTouchKind.Kick _, _, _, _) when not (ours player) ->
                    startIdx <- i + 1
                    lastOppClearer <- Some(events[i].Tick, player)
                | EventData.RestartPlanned plan when plan.Side <> side ->
                    startIdx <- i + 1
                    broadStartIdx <- i + 1
                | EventData.Goal _ ->
                    startIdx <- i + 1
                    broadStartIdx <- i + 1
                | _ -> ()

            let preWindow = events[startIdx .. goalIndex - 1]
            let broadWindow = events[broadStartIdx .. goalIndex - 1]
            let priorEvents = events[0 .. goalIndex - 1]

            // Map restart plans and attacking routines so set-piece goals name the exact set piece and routine.
            let restartPlans =
                priorEvents
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.RestartPlanned plan -> Some(plan.Id, plan)
                    | _ -> None)
                |> Map.ofArray

            let attackingRoutines =
                priorEvents
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.RoutineCalled(id, s, RoutineCall.Attack routine) when s = side -> Some(id, routine)
                    | _ -> None)
                |> Map.ofArray

            let recentSetPiece =
                let spFrom = goal.Tick - ticks setPieceWindowSeconds

                priorEvents
                |> Array.tryFindBack (fun e ->
                    e.Tick >= spFrom
                    && (match e.Data with
                        | EventData.RestartCompleted id ->
                            match Map.tryFind id restartPlans with
                            | Some plan when plan.Side = side ->
                                match plan.Kind with
                                | SetPieceKind.Corner
                                | SetPieceKind.FreeKick
                                | SetPieceKind.IndirectFreeKick
                                | SetPieceKind.Penalty -> true
                                | _ -> false
                            | _ -> false
                        | _ -> false))
                |> Option.bind (fun e ->
                    match e.Data with
                    | EventData.RestartCompleted id ->
                        Map.tryFind id restartPlans
                        |> Option.map (fun plan -> e.Tick, plan, Map.tryFind id attackingRoutines)
                    | _ -> None)

            // Determine moveStart and raw possession origin.
            let rawOrigin, moveStart =
                match recentSetPiece with
                | Some(spTick, plan, routine) when plan.Kind = SetPieceKind.Penalty || spTick >= goal.Tick - ticks 12.0 ->
                    GoalOrigin.SetPiece(plan.Kind, routine, Some plan.Executor), min spTick plan.AwardTick
                | _ ->
                    // Check explicit possession-winning events first so a same-tick FootContact(Receive) never masks
                    // an Interception, Tackle, Counterpress regain, or SetPiece restart.
                    let explicitOrigin =
                        preWindow
                        |> Array.tryPick (fun e ->
                            let found =
                                match e.Data with
                                | EventData.Interception(interceptor, passer) when ours interceptor ->
                                    Some(Choice1Of4(interceptor, Some passer))
                                | EventData.Tackle(winner, loser) when ours winner ->
                                    Some(Choice1Of4(winner, Some loser))
                                | EventData.DefensiveTransition(s, _, TransitionChange.Finished TransitionEnd.Recovered) when
                                    s = side
                                    ->
                                    Some(Choice2Of4())
                                | EventData.RestartPlanned plan when plan.Side = side ->
                                    match plan.Kind with
                                    | SetPieceKind.Corner
                                    | SetPieceKind.FreeKick
                                    | SetPieceKind.IndirectFreeKick
                                    | SetPieceKind.Penalty ->
                                        Some(Choice3Of4(plan, Map.tryFind plan.Id attackingRoutines))
                                    | _ -> None
                                | _ -> None

                            found |> Option.map (fun tag -> tag, e.Tick))

                    let fallbackOrigin () =
                        preWindow
                        |> Array.tryPick (fun e ->
                            match e.Data with
                            | EventData.Possession(holder, _) when holder = side -> Some(Choice4Of4(), e.Tick)
                            | EventData.FootContact(player, _, _, _, _, _) when ours player ->
                                Some(Choice4Of4(), e.Tick)
                            | EventData.Pass(passer, _, _, _, _, _, _, _, _) when ours passer ->
                                Some(Choice4Of4(), e.Tick)
                            | EventData.RestartPlanned plan when plan.Side = side -> Some(Choice4Of4(), e.Tick)
                            | _ -> None)

                    explicitOrigin
                    |> Option.orElseWith fallbackOrigin
                    |> function
                        | Some(Choice3Of4(plan, routine), tick) ->
                            GoalOrigin.SetPiece(plan.Kind, routine, Some plan.Executor), tick
                        | Some(Choice2Of4(), tick) -> GoalOrigin.CounterPressRegain PitchLane.Center, tick
                        | Some(Choice1Of4(winner, loser), tick) ->
                            // Locate where the regain happened using winner's nearest touch/pass/contact.
                            let spot =
                                priorEvents
                                |> Array.tryFindBack (fun ev ->
                                    ev.Tick <= tick + ticks 1.5
                                    && ev.Tick >= tick - ticks 1.5
                                    && (match ev.Data with
                                        | EventData.FootContact(p, _, _, _, _, _) when p = winner -> true
                                        | EventData.PhysicalContact c when c.Actor = winner -> true
                                        | EventData.Pass(p, _, _, _, _, _, _, _, _) when p = winner -> true
                                        | _ -> false))
                                |> Option.bind (fun ev ->
                                    match ev.Data with
                                    | EventData.FootContact(_, _, _, x, y, _) -> Some(ownPitch side x y)
                                    | EventData.PhysicalContact c -> Some(ownPitch side c.PointX c.PointY)
                                    | EventData.Pass(_, _, _, _, _, fx, fy, _, _) -> Some(ownPitch side fx fy)
                                    | _ -> None)

                            let ox, oy = spot |> Option.defaultValue (0.0, 0.0)
                            let lane = laneOfY oy

                            if ox >= 16.0 then
                                GoalOrigin.HighTurnover(winner, loser, lane), tick
                            else
                                GoalOrigin.Turnover(winner, loser, lane), tick
                        | Some(Choice4Of4(), tick) -> GoalOrigin.LooseBall PitchLane.Center, tick
                        | None -> GoalOrigin.LooseBall PitchLane.Center, goal.Tick

            let moveWindow = preWindow |> Array.filter (fun e -> e.Tick >= moveStart)

            let passes =
                moveWindow
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.Pass(passer, receiver, distance, _, true, fx, fy, tx, ty) when ours passer ->
                        Some(e.Tick, passer, receiver, float distance, fx, fy, tx, ty)
                    | _ -> None)

            let dribbles =
                moveWindow
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.Dribble(player, true, x, y) when ours player -> Some(e.Tick, player, x, y)
                    | _ -> None)

            let crossOpt =
                let crossFrom = goal.Tick - ticks crossWindowSeconds

                moveWindow
                |> Array.tryFindBack (fun e ->
                    e.Tick >= crossFrom
                    && (match e.Data with
                        | EventData.CrossAttempt(crosser, _, _) -> ours crosser
                        | _ -> false))
                |> Option.bind (fun e ->
                    match e.Data with
                    | EventData.CrossAttempt(crosser, x, y) ->
                        let _, oy = ownPitch side x y
                        Some(e.Tick, crosser, laneOfY oy)
                    | _ -> None)

            // Refine start coordinates and dominant attack lane.
            let startPoint =
                match passes |> Array.tryHead, dribbles |> Array.tryHead with
                | Some(_, _, _, _, fx, fy, _, _), _ -> Some(fx, fy)
                | None, Some(_, _, x, y) -> Some(x, y)
                | None, None -> None

            let attackLane =
                match crossOpt with
                | Some(_, _, lane) -> lane
                | None ->
                    match dribbles |> Array.tryLast, passes |> Array.tryLast with
                    | Some(_, _, x, y), _ -> ownPitch side x y |> snd |> laneOfY
                    | None, Some(_, _, _, _, _, _, tx, ty) -> ownPitch side tx ty |> snd |> laneOfY
                    | None, None ->
                        startPoint
                        |> Option.map (fun (x, y) -> ownPitch side x y |> snd |> laneOfY)
                        |> Option.defaultValue PitchLane.Center

            // Collective attack patterns active inside the move.
            let patternMap =
                priorEvents
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.CollectiveAttack(s, episode, AttackChange.Started pattern) when s = side ->
                        Some(episode, pattern)
                    | _ -> None)
                |> Map.ofArray

            let collectivePattern =
                moveWindow
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.CollectiveAttack(s, episode, AttackChange.Advanced(stage, _)) when
                        s = side && stageRank stage >= stageRank AttackStage.Connected
                        ->
                        Map.tryFind episode patternMap
                    | EventData.CollectiveAttack(s, episode, AttackChange.Ended(AttackEnd.Completed, _, _)) when
                        s = side
                        ->
                        Map.tryFind episode patternMap
                    | _ -> None)
                |> Array.tryLast

            // Upgrade LooseBall / CounterPressRegain / OpenBuildUp with FastCounter or CollectiveMove when proven.
            let duration = secondsBetween moveStart goal.Tick

            let startDist =
                startPoint
                |> Option.map (fun (x, y) -> distanceToGoal side x y)
                |> Option.defaultValue 0.0

            let finalOrigin =
                match rawOrigin with
                | GoalOrigin.SetPiece _
                | GoalOrigin.HighTurnover _ -> rawOrigin
                | GoalOrigin.CounterPressRegain _ -> GoalOrigin.CounterPressRegain attackLane
                | GoalOrigin.Turnover(w, l, lane) ->
                    if duration <= counterMaxSeconds && startDist >= ownHalfStartDistance then
                        GoalOrigin.FastCounter(passes.Length, attackLane)
                    else
                        GoalOrigin.Turnover(w, l, lane)
                | GoalOrigin.LooseBall _ ->
                    if duration <= counterMaxSeconds && startDist >= ownHalfStartDistance then
                        GoalOrigin.FastCounter(passes.Length, attackLane)
                    else
                        match collectivePattern with
                        | Some pattern -> GoalOrigin.CollectiveMove(pattern, passes.Length, attackLane)
                        | None when passes.Length >= 2 -> GoalOrigin.OpenBuildUp(passes.Length, attackLane)
                        | None ->
                            // Before calling it a generic loose ball, look back into the broader possession window
                            // (up to 16s) to explain what created the scramble: a set-piece second phase, a prior
                            // shot/rebound, or an interrupted build-up / failed clearance by a defender.
                            let secondPhaseFrom = goal.Tick - ticks 16.0

                            let priorSetPiece =
                                priorEvents
                                |> Array.tryFindBack (fun e ->
                                    e.Tick >= goal.Tick - ticks 22.0
                                    && (match e.Data with
                                        | EventData.RestartCompleted id ->
                                            match Map.tryFind id restartPlans with
                                            | Some plan when plan.Side = side ->
                                                match plan.Kind with
                                                | SetPieceKind.Corner
                                                | SetPieceKind.FreeKick
                                                | SetPieceKind.IndirectFreeKick -> true
                                                | _ -> false
                                            | _ -> false
                                        | _ -> false))
                                |> Option.bind (fun e ->
                                    match e.Data with
                                    | EventData.RestartCompleted id -> Map.tryFind id restartPlans |> Option.map _.Kind
                                    | _ -> None)

                            let priorShotOrSave =
                                priorEvents
                                |> Array.exists (fun e ->
                                    e.Tick < goal.Tick
                                    && e.Tick >= goal.Tick - ticks 6.0
                                    && (match e.Data with
                                        | EventData.Shot(sh, _, _, _, _, _) when ours sh -> true
                                        | EventData.Save(gk, _) when sideOf gk = Some conceding -> true
                                        | EventData.Woodwork(gs, _, _, _, _) when gs = conceding -> true
                                        | _ -> false))

                            let broadPasses =
                                broadWindow
                                |> Array.filter (fun e ->
                                    e.Tick >= secondPhaseFrom
                                    && (match e.Data with
                                        | EventData.Pass(passer, _, _, _, true, _, _, _, _) -> ours passer
                                        | _ -> false))
                                |> Array.length

                            let recentClearer =
                                lastOppClearer
                                |> Option.filter (fun (t, p) ->
                                    t >= goal.Tick - ticks 8.0 && (not isOwnGoal || Some p <> scorer))
                                |> Option.map snd

                            match priorSetPiece with
                            | Some spKind -> GoalOrigin.SecondPhaseSetPiece spKind
                            | None when priorShotOrSave ->
                                if broadPasses >= 2 then
                                    GoalOrigin.OpenBuildUp(broadPasses, attackLane)
                                else
                                    GoalOrigin.ReboundScramble attackLane
                            | None when recentClearer.IsSome || broadPasses >= 2 ->
                                GoalOrigin.SecondPhaseAfterClearance(recentClearer, broadPasses, attackLane)
                            | None -> GoalOrigin.LooseBall attackLane
                | otherOrigin -> otherOrigin

            // ── Step C: Breaks (up to 2 concrete turning links in chronological order) ──
            let breakFrom = goal.Tick - ticks breakWindowSeconds
            let passBreakFrom = goal.Tick - ticks passBreakWindowSeconds
            let aerialFrom = goal.Tick - ticks aerialWindowSeconds
            let reboundFrom = goal.Tick - ticks reboundWindowSeconds

            let transitionBreak =
                priorEvents
                |> Array.filter (fun e -> e.Tick >= breakFrom)
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.DefensiveTransition(s, _, TransitionChange.ModeSelected(_, reason)) when s = conceding ->
                        match reason with
                        | TransitionReason.Outnumbered
                        | TransitionReason.MissingCover
                        | TransitionReason.DepthThreat
                        | TransitionReason.PressureBroken
                        | TransitionReason.ArrivalTooLate -> Some(e.Tick, GoalBreak.TransitionBroken(Some reason))
                        | _ -> None
                    | EventData.DefensiveTransition(s, _, TransitionChange.Finished TransitionEnd.PressureBeaten) when
                        s = conceding
                        ->
                        Some(e.Tick, GoalBreak.TransitionBroken(Some TransitionReason.PressureBroken))
                    | _ -> None)
                |> Array.tryLast

            let dribbleBreak =
                dribbles
                |> Array.filter (fun (t, _, _, _) -> t >= breakFrom)
                |> Array.tryLast
                |> Option.map (fun (t, dribbler, x, y) ->
                    let _, oy = ownPitch side x y
                    t, GoalBreak.DribbleElimination(dribbler, laneOfY oy))

            let misreadOpt =
                priorEvents
                |> Array.filter (fun e -> e.Tick >= passBreakFrom)
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.Misread(s, passer, opponent, _) when s = side -> Some(e.Tick, passer, opponent)
                    | _ -> None)
                |> Array.tryLast

            let passBreak =
                match crossOpt with
                | Some _ -> None // WingDelivery will describe the final ball instead.
                | None ->
                    match misreadOpt with
                    | Some(t, passer, opponent) ->
                        let receiver =
                            passes
                            |> Array.tryFindBack (fun (pt, p, _, _, _, _, _, _) ->
                                p = passer && abs (int (pt - t)) <= int (ticks 2.0))
                            |> Option.bind (fun (_, _, r, _, _, _, _, _) -> r)

                        Some(t, GoalBreak.LineBrokenByPass(passer, receiver, Some opponent))
                    | None ->
                        passes
                        |> Array.filter (fun (t, _, _, _, fx, fy, tx, ty) ->
                            if t < passBreakFrom then
                                false
                            else
                                let fox, _ = ownPitch side fx fy
                                let tox, _ = ownPitch side tx ty
                                // Penetrating forward pass (>= 14m forward or entering the penalty box from outside).
                                (tox - fox >= 14.0) || (tox >= 35.0 && fox < 35.0))
                        |> Array.tryLast
                        |> Option.map (fun (t, passer, receiver, _, _, _, _, _) ->
                            t, GoalBreak.LineBrokenByPass(passer, receiver, None))

            let wingBreak =
                crossOpt
                |> Option.map (fun (t, crosser, lane) -> t, GoalBreak.WingDelivery(crosser, lane))

            let aerialBreak =
                priorEvents
                |> Array.filter (fun e -> e.Tick >= aerialFrom)
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.AerialDuel(winner, loser) when ours winner ->
                        Some(e.Tick, GoalBreak.AerialDominance(winner, loser))
                    | _ -> None)
                |> Array.tryLast

            let reboundBreak =
                priorEvents
                |> Array.filter (fun e -> e.Tick >= reboundFrom)
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.Save(gk, _) when sideOf gk = Some conceding -> Some(e.Tick, GoalBreak.KeeperRebound gk)
                    | EventData.Woodwork(goalSide, _, _, _, _) when goalSide = conceding ->
                        Some(e.Tick, GoalBreak.WoodworkRebound)
                    | _ -> None)
                |> Array.tryLast

            // Keep at most 2 highest-signal breaks in chronological order.
            // Skip generic ArrivalTooLate if we already have a concrete on-ball break (pass, cross, dribble, aerial, rebound).
            let hasConcreteBreak =
                reboundBreak.IsSome
                || aerialBreak.IsSome
                || wingBreak.IsSome
                || passBreak.IsSome
                || dribbleBreak.IsSome

            let filteredTransitionBreak =
                match transitionBreak with
                | Some(_, GoalBreak.TransitionBroken(Some TransitionReason.ArrivalTooLate)) when hasConcreteBreak ->
                    None
                | otherBreak -> otherBreak

            let scoredBreaks =
                [ match reboundBreak with
                  | Some(t, b) -> yield (10, t, b)
                  | None -> ()
                  match aerialBreak with
                  | Some(t, b) -> yield (8, t, b)
                  | None -> ()
                  match wingBreak with
                  | Some(t, b) -> yield (7, t, b)
                  | None -> ()
                  match passBreak with
                  | Some(t, b) -> yield (6, t, b)
                  | None -> ()
                  match dribbleBreak with
                  | Some(t, b) -> yield (5, t, b)
                  | None -> ()
                  match filteredTransitionBreak with
                  | Some(t, b) -> yield (4, t, b)
                  | None -> () ]
                |> List.sortByDescending (fun (prio, _, _) -> prio)
                |> List.truncate maxBreaksPerGoal
                |> List.sortBy (fun (_, t, _) -> t)
                |> List.map (fun (_, _, b) -> b)

            // ── Step A: Tactical/physical context actually linked to this goal ──
            let concedingLane = flipLane attackLane

            let involvedConcedingPlayers =
                [ match misreadOpt with
                  | Some(_, _, opp) -> yield opp
                  | None -> ()
                  match aerialBreak with
                  | Some(_, GoalBreak.AerialDominance(_, loser)) -> yield loser
                  | _ -> ()
                  match rawOrigin with
                  | GoalOrigin.HighTurnover(_, Some loser, _)
                  | GoalOrigin.Turnover(_, Some loser, _) -> yield loser
                  | _ -> () ]
                |> Set.ofList

            let manDown =
                priorEvents
                |> Array.tryPick (fun e ->
                    match e.Data with
                    | EventData.RedCardIssued sent when sideOf sent = Some conceding -> Some(e.Tick, sent)
                    | _ -> None)

            // Latest meaningful tactical adjustment by the scoring side before this goal (ignore neutral BackToPlan).
            let latestCoachAction =
                priorEvents
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.ManagerAnswer(s, answer, target) when s = side ->
                        Some(e.Tick, Choice1Of2(answer, target))
                    | EventData.ManagerShift(s, shift) when s = side && shift <> ManagerShift.BackToPlan ->
                        Some(e.Tick, Choice2Of2 shift)
                    | _ -> None)
                |> Array.tryLast

            let coachWindowTicks = ticks (20.0 * 60.0)

            let exposedTired =
                priorEvents
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.ConditionCritical(s, p, _) when s = conceding && wasOnPitch events p goal.Tick ->
                        Some(p, e.Tick)
                    | _ -> None)
                |> Array.distinctBy fst
                |> Array.tryFind (fun (p, _) ->
                    let inLane =
                        Map.tryFind p lanes
                        |> Option.exists (fun lane -> lane = concedingLane && lane <> PitchLane.Center)

                    inLane || Set.contains p involvedConcedingPlayers)

            let exposedBeaten =
                priorEvents
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.DefenderBeaten(s, p, _) when s = conceding && wasOnPitch events p goal.Tick ->
                        Some(p, e.Tick)
                    | _ -> None)
                |> Array.distinctBy fst
                |> Array.tryFind (fun (p, _) ->
                    let inLane =
                        Map.tryFind p lanes
                        |> Option.exists (fun lane -> lane = concedingLane && lane <> PitchLane.Center)

                    inLane || Set.contains p involvedConcedingPlayers)

            let isSetPieceGoal =
                match finalOrigin with
                | GoalOrigin.SetPiece _ -> true
                | _ -> false

            // Match-wide backdrops (red card, coach shift/answer) annotate the FIRST goal after they occurred,
            // instead of copy-pasting the same line verbatim onto 4-6 consecutive goals.
            let tryOnce (key: string) (value: GoalContext) =
                if usedBackdrops.Add key then Some value else None

            let context =
                match manDown with
                | Some(cardTick, sent) -> tryOnce $"red:{int sent}:{int cardTick}" (GoalContext.ConcedingManDown sent)
                | None -> None
                |> Option.orElseWith (fun () ->
                    match latestCoachAction with
                    | Some(actTick, Choice1Of2(answer, target)) when
                        not isSetPieceGoal && goal.Tick - actTick <= coachWindowTicks
                        ->
                        tryOnce $"ans:{side}:{int actTick}" (GoalContext.RivalPlanApplied(answer, target))
                    | _ -> None)
                |> Option.orElseWith (fun () ->
                    match exposedTired with
                    | Some(def, tiredAt) when not isSetPieceGoal ->
                        Some(GoalContext.ExhaustedDefenderExposed(def, tiredAt, concedingLane))
                    | _ -> None)
                |> Option.orElseWith (fun () ->
                    match exposedBeaten with
                    | Some(def, beatenAt) when not isSetPieceGoal ->
                        Some(GoalContext.BeatenDefenderExposed(def, beatenAt, concedingLane))
                    | _ -> None)
                |> Option.orElseWith (fun () ->
                    match latestCoachAction with
                    | Some(actTick, Choice2Of2 shift) when
                        not isSetPieceGoal && goal.Tick - actTick <= coachWindowTicks
                        ->
                        tryOnce $"shift:{side}:{int actTick}" (GoalContext.ManagerShiftActive shift)
                    | _ -> None)

            // ── Step D: Finish details ──
            let finisherMatch =
                match scorer with
                | Some s when ours s -> fun p -> p = s
                | _ -> ours

            let lastStrike =
                moveWindow
                |> Array.tryFindBack (fun e ->
                    match e.Data with
                    | EventData.FootContact(p, _, FootTouchKind.Kick _, _, _, _) -> finisherMatch p
                    | _ -> false)
                |> Option.bind (fun e ->
                    match e.Data with
                    | EventData.FootContact(_, _, FootTouchKind.Kick kind, x, y, _) -> Some(kind, x, y)
                    | _ -> None)

            let shotSpot =
                lastStrike
                |> Option.map (fun (_, x, y) -> ownPitch side x y)
                |> Option.orElseWith (fun () ->
                    priorEvents
                    |> Array.tryFindBack (fun e ->
                        e.Tick = goal.Tick
                        && (match e.Data with
                            | EventData.Shot _ -> true
                            | _ -> false))
                    |> Option.bind (fun e ->
                        match e.Data with
                        | EventData.Shot(_, _, _, _, x, y) -> Some(ownPitch side x y)
                        | _ -> None))
                |> Option.defaultValue (42.0, 0.0)

            let zone = shotZoneOf (fst shotSpot) (snd shotSpot)

            let isHeader =
                match lastStrike with
                | Some(StrikeKind.Header, _, _) -> true
                | _ -> false

            let resolvedAssist =
                assist
                |> Option.orElseWith (fun () ->
                    match scorer with
                    | Some s when ours s ->
                        passes
                        |> Array.tryFindBack (fun (_, passer, receiver, _, _, _, _, _) ->
                            receiver = Some s && passer <> s)
                        |> Option.map (fun (_, passer, _, _, _, _, _, _) -> passer)
                    | _ -> None)

            let isSubScorer =
                scorer
                |> Option.exists (fun s ->
                    priorEvents
                    |> Array.exists (fun e ->
                        match e.Data with
                        | EventData.SubstitutionApplied(_, incoming) -> incoming = s
                        | _ -> false))

            let isCrossIntoNet =
                match lastStrike with
                | Some(StrikeKind.Cross, _, _) -> true
                | _ -> false

            let finish =
                match scorer with
                | Some defender when isOwnGoal -> GoalFinish.OwnGoalError defender
                | _ ->
                    match finalOrigin with
                    | GoalOrigin.SetPiece(SetPieceKind.Penalty, _, _) -> GoalFinish.PenaltyStrike scorer
                    | _ when isCrossIntoNet -> GoalFinish.CrossIntoNet(scorer, attackLane)
                    | _ when xG <= 0.005 -> GoalFinish.ScrambleFinish(scorer, zone, isSubScorer)
                    | _ ->
                        if xG <= clinicalStrikeMaxXG then
                            GoalFinish.ClinicalStrike(scorer, resolvedAssist, zone, xG, isHeader, isSubScorer)
                        else
                            GoalFinish.CleanStrike(scorer, resolvedAssist, zone, xG, isHeader, isSubScorer)

            let cleanOrigin, cleanBreaks =
                let breaksNoCrossDup =
                    match finish with
                    | GoalFinish.CrossIntoNet _ ->
                        scoredBreaks
                        |> List.filter (function
                            | GoalBreak.WingDelivery _ -> false
                            | _ -> true)
                    | _ -> scoredBreaks

                let hasSpecificRebound =
                    breaksNoCrossDup
                    |> List.exists (function
                        | GoalBreak.KeeperRebound _
                        | GoalBreak.WoodworkRebound -> true
                        | _ -> false)

                match finalOrigin with
                | GoalOrigin.ReboundScramble lane when hasSpecificRebound -> GoalOrigin.LooseBall lane, breaksNoCrossDup
                | _ -> finalOrigin, breaksNoCrossDup

            Some
                { At = goal.Tick
                  MoveStart = moveStart
                  Side = side
                  HomeScoreAfter = homeScoreAfter
                  AwayScoreAfter = awayScoreAfter
                  Scorer = scorer
                  Assist = resolvedAssist
                  XG = xG
                  Context = context
                  Origin = cleanOrigin
                  Breaks = cleanBreaks
                  Finish = finish }
        | _ -> None

    /// Builds the causal event chain for every valid (non-VAR-overturned) goal in match order.
    let goalChains (sideOf: PlayerId -> ClubSide option) (events: MatchEvent list) : GoalChain list =
        let sortedList = events |> List.sortBy _.Tick
        let overturned = MatchReport.overturnedGoalTicks sortedList
        let sorted = Array.ofList sortedList
        let profiles = playerProfiles sideOf sorted
        let lanes = profiles |> Map.map (fun _ (_, lane) -> lane)
        let usedBackdrops = System.Collections.Generic.HashSet<string>()
        let mutable homeScore = 0
        let mutable awayScore = 0
        let chains = ResizeArray<GoalChain>()

        for i in 0 .. sorted.Length - 1 do
            match sorted[i].Data with
            | EventData.Goal(side, _, _, _) when not (overturned.Contains sorted[i].Tick) ->
                if side = ClubSide.Home then
                    homeScore <- homeScore + 1
                else
                    awayScore <- awayScore + 1

                match buildGoalChain sideOf lanes usedBackdrops sorted i homeScore awayScore with
                | Some chain -> chains.Add chain
                | None -> ()
            | _ -> ()

        List.ofSeq chains

    /// Computes what each team did well and what each team did poorly, strictly grounded in events and report numbers.
    let teamAssessments
        (sideOf: PlayerId -> ClubSide option)
        (report: MatchReport)
        (chains: GoalChain list)
        (events: MatchEvent list)
        : TeamAssessment * TeamAssessment =
        let sorted = events |> List.sortBy _.Tick
        let profiles = playerProfiles sideOf (Array.ofList sorted)
        let earlyFatigueCutoff = 75 * SimulationClock.minuteSubticks

        let assess side =
            let opp = other side
            let team = MatchReport.team report side
            let rival = MatchReport.team report opp
            let ourGoals = chains |> List.filter (fun g -> g.Side = side)
            let concededGoals = chains |> List.filter (fun g -> g.Side = opp)

            let passAcc =
                if team.Passes > 0 then
                    int (System.Math.Round(100.0 * float team.PassesCompleted / float team.Passes))
                else
                    0

            let possPct = int (System.Math.Round(team.Possession * 100.0))

            // Collective attacks completed by this side.
            let collectiveCompleted =
                sorted
                |> List.filter (fun e ->
                    match e.Data with
                    | EventData.CollectiveAttack(s, _, AttackChange.Ended(AttackEnd.Completed, _, _)) -> s = side
                    | _ -> false)
                |> List.length

            // Aerial duel stats.
            let aerialWon =
                sorted
                |> List.filter (fun e ->
                    match e.Data with
                    | EventData.AerialDuel(w, _) -> sideOf w = Some side
                    | _ -> false)
                |> List.length

            let aerialLost =
                sorted
                |> List.filter (fun e ->
                    match e.Data with
                    | EventData.AerialDuel(_, l) -> sideOf l = Some side
                    | _ -> false)
                |> List.length

            let aerialTotal = aerialWon + aerialLost

            let aerialPct =
                if aerialTotal > 0 then
                    int (System.Math.Round(100.0 * float aerialWon / float aerialTotal))
                else
                    50

            // Transitions where the side's counter-press was genuinely beaten (distinct per episode).
            let transitionsBrokenFor s =
                sorted
                |> List.choose (fun e ->
                    match e.Data with
                    | EventData.DefensiveTransition(defSide, ep, TransitionChange.Finished TransitionEnd.PressureBeaten) when
                        defSide = s
                        ->
                        Some ep
                    | _ -> None)
                |> List.distinct
                |> List.length

            let ourTransitionsBroken = transitionsBrokenFor side
            let rivalTransitionsBroken = transitionsBrokenFor opp

            let counterGoalsFor =
                ourGoals
                |> List.filter (fun g ->
                    match g.Origin with
                    | GoalOrigin.FastCounter _ -> true
                    | _ ->
                        g.Breaks
                        |> List.exists (function
                            | GoalBreak.TransitionBroken _ -> true
                            | _ -> false))
                |> List.length

            let counterGoalsAgainst =
                concededGoals
                |> List.filter (fun g ->
                    match g.Origin with
                    | GoalOrigin.FastCounter _ -> true
                    | _ ->
                        g.Breaks
                        |> List.exists (function
                            | GoalBreak.TransitionBroken _ -> true
                            | _ -> false))
                |> List.length

            // High press regains and goals.
            let highRegainGoals =
                ourGoals
                |> List.filter (fun g ->
                    match g.Origin with
                    | GoalOrigin.HighTurnover _
                    | GoalOrigin.CounterPressRegain _ -> true
                    | _ -> false)
                |> List.length

            let recoveries = team.Tackles + team.Interceptions
            let rivalRecoveries = rival.Tackles + rival.Interceptions

            // Flank crosses by lane.
            let crossesBySide s =
                sorted
                |> List.choose (fun e ->
                    match e.Data with
                    | EventData.CrossAttempt(crosser, x, y) when sideOf crosser = Some s ->
                        Some(ownPitch s x y |> snd |> laneOfY)
                    | _ -> None)

            let ourCrosses = crossesBySide side
            let rivalCrosses = crossesBySide opp

            let dominantFlank (lanesList: PitchLane list) =
                lanesList
                |> List.filter (fun l -> l <> PitchLane.Center)
                |> List.countBy id
                |> List.sortByDescending snd
                |> List.tryHead

            let ourCrossGoals =
                ourGoals
                |> List.filter (fun g ->
                    g.Breaks
                    |> List.exists (function
                        | GoalBreak.WingDelivery _ -> true
                        | _ -> false))
                |> List.length

            let rivalCrossGoals =
                concededGoals
                |> List.filter (fun g ->
                    g.Breaks
                    |> List.exists (function
                        | GoalBreak.WingDelivery _ -> true
                        | _ -> false))
                |> List.length

            // Set piece goals.
            let spGoalsFor =
                ourGoals
                |> List.filter (fun g ->
                    match g.Origin with
                    | GoalOrigin.SetPiece _ -> true
                    | _ -> false)
                |> List.length

            let spGoalsAgainst =
                concededGoals
                |> List.filter (fun g ->
                    match g.Origin with
                    | GoalOrigin.SetPiece _ -> true
                    | _ -> false)
                |> List.length

            // Bench impact (goals & assists by substitutes).
            let subIds =
                sorted
                |> List.choose (fun e ->
                    match e.Data with
                    | EventData.SubstitutionApplied(_, incoming) when sideOf incoming = Some side -> Some incoming
                    | _ -> None)
                |> Set.ofList

            let subGoals =
                ourGoals
                |> List.filter (fun g -> g.Scorer |> Option.exists subIds.Contains)
                |> List.length

            let subAssists =
                ourGoals
                |> List.filter (fun g -> g.Assist |> Option.exists subIds.Contains)
                |> List.length

            // Exhausted players per side.
            let exhaustedOf s =
                sorted
                |> List.choose (fun e ->
                    match e.Data with
                    | EventData.ConditionCritical(es, p, _) when es = s -> Some(p, e.Tick)
                    | _ -> None)
                |> List.distinctBy fst

            let ourExhausted = exhaustedOf side
            let rivalExhausted = exhaustedOf opp

            let hasPhysicalCollapse (list: (PlayerId * int<subtick>) list) =
                match list with
                | []
                | [ _ ] -> None
                | items ->
                    let firstAt = items |> List.map snd |> List.min

                    if firstAt <= earlyFatigueCutoff || items.Length >= 4 then
                        Some(items.Length, firstAt)
                    else
                        None

            let ourCollapse = hasPhysicalCollapse ourExhausted
            let rivalCollapse = hasPhysicalCollapse rivalExhausted

            // Most beaten defensive-half player on this side (never flag a striker pressing upfield).
            let mostBeatenDefender =
                sorted
                |> List.choose (fun e ->
                    match e.Data with
                    | EventData.DefenderBeaten(bs, p, times) when bs = side ->
                        match Map.tryFind p profiles with
                        | Some(avgOx, _) when avgOx <= 4.0 -> Some(p, times)
                        | _ -> None
                    | _ -> None)
                |> List.groupBy fst
                |> List.map (fun (p, rows) -> p, rows |> List.map snd |> List.max)
                |> List.sortByDescending snd
                |> List.tryHead

            // Turnovers lost (passes intercepted + tackles lost).
            let turnoversLost =
                sorted
                |> List.filter (fun e ->
                    match e.Data with
                    | EventData.Interception(_, passer) -> sideOf passer = Some side
                    | EventData.Tackle(_, loser) -> sideOf loser = Some side
                    | _ -> false)
                |> List.length

            // Non-own-goal count for fair finishing assessment.
            let ownScored =
                ourGoals
                |> List.filter (fun g ->
                    match g.Finish with
                    | GoalFinish.OwnGoalError _ -> false
                    | _ -> true)
                |> List.length

            let strengths =
                [ if team.XG >= 1.5 || team.XG - rival.XG >= 0.55 then
                      yield
                          (2.0 + max 0.0 (team.XG - rival.XG),
                           TeamStrength.ChanceCreation(team.XG, team.OnTarget, team.Shots))

                  if float ownScored - team.XG >= 0.85 && ownScored >= 2 then
                      yield (2.4 + (float ownScored - team.XG), TeamStrength.ClinicalFinishing(ownScored, team.XG))

                  if
                      counterGoalsFor >= 2
                      || (counterGoalsFor >= 1 && rivalTransitionsBroken >= 2)
                      || rivalTransitionsBroken >= 5
                  then
                      yield
                          (1.8 + float counterGoalsFor * 0.9,
                           TeamStrength.LethalTransitions(counterGoalsFor, rivalTransitionsBroken))

                  if
                      highRegainGoals >= 1
                      || (recoveries >= rivalRecoveries + 20 && recoveries >= 100)
                  then
                      yield (1.5 + float highRegainGoals * 1.1, TeamStrength.HighPressing(recoveries, highRegainGoals))

                  if possPct >= 56 && passAcc >= 80 then
                      yield
                          (1.4 + float (possPct - 50) * 0.05,
                           TeamStrength.PossessionControl(possPct, passAcc, collectiveCompleted))

                  match dominantFlank ourCrosses with
                  | Some(lane, count) when ourCrossGoals >= 1 || count >= 14 ->
                      yield
                          (1.3 + float ourCrossGoals * 1.0 + float count * 0.02,
                           TeamStrength.FlankThreat(lane, count, ourCrossGoals))
                  | _ -> ()

                  if spGoalsFor >= 1 then
                      yield (1.6 + float spGoalsFor * 0.8, TeamStrength.SetPieceThreat(spGoalsFor, team.Corners))

                  if team.Saves >= 4 && rival.XG - float rival.Goals >= 0.55 then
                      yield
                          (1.7 + (rival.XG - float rival.Goals),
                           TeamStrength.KeeperWall(team.Saves, rival.XG - float rival.Goals))

                  if subGoals + subAssists >= 1 then
                      yield
                          (1.5 + float subGoals * 0.9 + float subAssists * 0.5,
                           TeamStrength.BenchImpact(subGoals, subAssists))

                  if rival.Shots <= 6 && rival.XG <= 0.65 then
                      yield (1.6 + max 0.0 (0.8 - rival.XG), TeamStrength.SolidDefence(rival.Shots, rival.XG))

                  if aerialTotal >= 6 && aerialPct >= 62 then
                      yield
                          (1.2 + float (aerialPct - 55) * 0.03,
                           TeamStrength.AerialControl(aerialPct, aerialWon, aerialTotal))

                  match ourCollapse, rivalCollapse with
                  | None, Some(rivalCount, _) when ourExhausted.IsEmpty ->
                      yield (1.25, TeamStrength.PhysicalEndurance rivalCount)
                  | _ -> () ]
                |> List.sortByDescending fst
                |> List.truncate maxAssessmentItems
                |> List.map snd

            let weaknesses =
                [ if team.XG < 0.65 && (team.Shots <= 8 || team.OnTarget <= 2) then
                      yield
                          (2.1 + max 0.0 (0.8 - team.XG), TeamWeakness.BluntAttack(team.Shots, team.OnTarget, team.XG))

                  if team.XG >= 1.35 && team.XG - float ownScored >= 1.0 then
                      yield (2.2 + (team.XG - float ownScored), TeamWeakness.WastefulFinishing(ownScored, team.XG))

                  if
                      counterGoalsAgainst >= 2
                      || (counterGoalsAgainst >= 1 && ourTransitionsBroken >= 2)
                      || ourTransitionsBroken >= 5
                  then
                      yield
                          (1.9 + float counterGoalsAgainst * 0.9,
                           TeamWeakness.TransitionVulnerability(ourTransitionsBroken, counterGoalsAgainst))

                  match ourCollapse with
                  | Some(count, firstAt) ->
                      yield (1.8 + float count * 0.25, TeamWeakness.PhysicalCollapse(count, firstAt))
                  | None -> ()

                  match dominantFlank rivalCrosses with
                  | Some(lane, count) when rivalCrossGoals >= 1 || count >= 16 ->
                      yield
                          (1.6 + float rivalCrossGoals * 0.9 + float count * 0.02,
                           TeamWeakness.FlankExposed(flipLane lane, count, rivalCrossGoals))
                  | _ -> ()

                  if spGoalsAgainst >= 1 then
                      yield (1.7 + float spGoalsAgainst * 0.8, TeamWeakness.SetPieceVulnerability spGoalsAgainst)

                  if team.Reds >= 1 || (team.Fouls >= 14 && team.Yellows >= 3) then
                      yield
                          (1.7 + float team.Reds * 1.4, TeamWeakness.DisciplineCost(team.Reds, team.Yellows, team.Fouls))

                  if
                      (team.Passes >= 80 && passAcc < 74)
                      || (team.Passes >= 80 && passAcc < 78 && turnoversLost >= 90)
                  then
                      yield (1.4, TeamWeakness.SloppyPassing(passAcc, turnoversLost))

                  if aerialTotal >= 6 && aerialPct <= 38 then
                      yield (1.3, TeamWeakness.AerialWeakness(aerialPct, aerialLost, aerialTotal))

                  match mostBeatenDefender with
                  | Some(player, times) when times >= 16 || (times >= 8 && rival.Goals >= 2) ->
                      yield (1.45 + float times * 0.03, TeamWeakness.DefenderExposed(player, times))
                  | _ -> () ]
                |> List.sortByDescending fst
                |> List.truncate maxAssessmentItems
                |> List.map snd

            { Strengths = strengths
              Weaknesses = weaknesses }

        assess ClubSide.Home, assess ClubSide.Away
