namespace FootballEngine.Core.Match

open FootballEngine

/// A reason a match ended as it did, proven by its event record.
type MatchCause =
    /// `player` of `side` was reported exhausted at `tiredAt`, stayed on, and `side` then conceded `conceded`.
    | TiredAndKept of side: ClubSide * player: PlayerId * tiredAt: int<subtick> * conceded: int
    /// Multiple players of `side` hit exhaustion (starting at `firstAt`), stayed on, and `side` then conceded `conceded`.
    | SquadFatigue of side: ClubSide * players: PlayerId list * firstAt: int<subtick> * conceded: int
    /// `player` of `side` was dribbled past again and again (reported at `beatenAt`), stayed on, and `side` then
    /// conceded `conceded`.
    | BeatenAndKept of side: ClubSide * player: PlayerId * beatenAt: int<subtick> * conceded: int
    /// `side` scored `goals` from chances worth `xG` in total.
    | Finishing of side: ClubSide * goals: int * xG: float
    /// `side` hit the woodwork `count` times.
    | Woodwork of side: ClubSide * count: int
    /// `side` scored `goals` straight from its own set pieces.
    | SetPieceGoals of side: ClubSide * goals: int
    /// `side` lost `player` to a red card and conceded `conceded` afterwards.
    | ManDown of side: ClubSide * player: PlayerId * conceded: int
    /// The manager of `side` changed the plan (`shift`) and `side` scored `goals` afterwards.
    | PlanChange of side: ClubSide * shift: ManagerShift * goals: int
    /// The manager of `side` answered what he saw (`answer`, going after `target`) and `side` scored `goals` afterwards.
    | RivalRead of side: ClubSide * answer: ManagerAnswer * target: PlayerId option * goals: int
    /// `player` came off the bench for `side` and scored `goals` and assisted `assists`.
    | SubstituteDecided of side: ClubSide * player: PlayerId * goals: int * assists: int
    /// `side` scored `goals` from crosses swung in from the same wing.
    | WingCrosses of side: ClubSide * goals: int

type RankedCause =
    {
        Cause: MatchCause
        /// Goals the cause accounts for; it only ranks causes against each other.
        Weight: float
        /// The moment that shows the cause.
        At: int<subtick>
    }

/// Reads a finished record into its causes. Nothing here feeds the simulation: the thresholds say how much
/// evidence a reading needs before it is worth telling the manager, they are not balance.
module MatchCauses =

    /// Three reasons are what a manager reads after a match; more turns the page back into a statistics sheet.
    let maxCauses = 3

    /// One goal between goals and xG is the smallest gap a single match shows; below it the finishing was
    /// ordinary and naming it would blame the strikers for noise.
    let finishingGap = 1.0

    /// A goal this soon after a restart is taken came from the set piece itself, not from the play that followed.
    let setPieceGoalSeconds = 12.0

    /// A cross this soon before a goal is the delivery the goal came from.
    let crossGoalSeconds = 6.0

    /// One cross goal is an event; two from the same wing are a pattern the defending side failed to fix.
    let wingGoalsForPattern = 2

    /// A post or a bar is roughly a coin flip from being a goal.
    let woodworkWeight = 0.5

    /// Tiredness, a red card or a change of plan opens the door; the goals that follow are shared with the play
    /// that scored them.
    let contributoryWeight = 0.5

    /// An assist is part of a goal, less than scoring it.
    let assistWeight = 0.7

    let private ticks (secondsValue: float) =
        SimulationClock.secondsToSubTicks SimulationClock.defaultClock (secondsValue * 1.0<second>)

    let private other side =
        if side = ClubSide.Home then
            ClubSide.Away
        else
            ClubSide.Home

    let private sides = [ ClubSide.Home; ClubSide.Away ]

    type private Goal =
        { Tick: int<subtick>
          Side: ClubSide
          Scorer: PlayerId option
          Assist: PlayerId option }

    type private Record =
        { Events: MatchEvent list
          Goals: Goal list
          SideOf: PlayerId -> ClubSide option }

    let private conceded (record: Record) side (after: int<subtick>) (until: int<subtick> option) =
        record.Goals
        |> List.filter (fun g ->
            g.Side = other side
            && g.Tick > after
            && (until |> Option.forall (fun limit -> g.Tick < limit)))

    let private scoredAfter (record: Record) side (after: int<subtick>) =
        record.Goals |> List.filter (fun g -> g.Side = side && g.Tick > after)

    let private leftAt (record: Record) player =
        record.Events
        |> List.tryPick (fun e ->
            match e.Data with
            | EventData.SubstitutionApplied(out, _) when out = player -> Some e.Tick
            | EventData.RedCardIssued sent when sent = player -> Some e.Tick
            | _ -> None)

    /// The first report about each player that left him on the pitch while his side conceded.
    let private keptOn (record: Record) report cause =
        record.Events
        |> List.choose (fun e -> report e.Data |> Option.map (fun (side, player) -> e.Tick, side, player))
        |> List.distinctBy (fun (_, _, player) -> player)
        |> List.choose (fun (since, side, player) ->
            match conceded record side since (leftAt record player) with
            | [] -> None
            | goals ->
                Some
                    { Cause = cause (side, player, since, goals.Length)
                      Weight = contributoryWeight * float goals.Length
                      At = goals.Head.Tick })

    let private exhausted =
        function
        | EventData.ConditionCritical(side, player, _) -> Some(side, player)
        | _ -> None

    let private tired (record: Record) =
        let exposed =
            record.Events
            |> List.choose (fun e -> exhausted e.Data |> Option.map (fun (side, player) -> e.Tick, side, player))
            |> List.distinctBy (fun (_, _, player) -> player)
            |> List.choose (fun (since, side, player) ->
                match conceded record side since (leftAt record player) with
                | [] -> None
                | goals -> Some(side, player, since, goals))

        exposed
        |> List.groupBy (fun (side, _, _, _) -> side)
        |> List.choose (fun (side, entries) ->
            match entries with
            | [] -> None
            | [ (_, player, since, goals) ] ->
                Some
                    { Cause = TiredAndKept(side, player, since, goals.Length)
                      Weight = contributoryWeight * float goals.Length
                      At = goals.Head.Tick }
            | many ->
                let sorted = many |> List.sortBy (fun (_, _, since, _) -> since)
                let players = sorted |> List.map (fun (_, p, _, _) -> p)
                let firstAt = sorted |> List.map (fun (_, _, since, _) -> since) |> List.min

                let uniqueGoals =
                    sorted
                    |> List.collect (fun (_, _, _, gs) -> gs)
                    |> List.distinctBy _.Tick
                    |> List.sortBy _.Tick

                Some
                    { Cause = SquadFatigue(side, players, firstAt, uniqueGoals.Length)
                      Weight = contributoryWeight * float uniqueGoals.Length
                      At = uniqueGoals.Head.Tick })

    let private beaten (record: Record) =
        // Exhaustion is the reason behind being beaten, so a man reported for both is told once, by the reason.
        // Consolidate to the single most exposed defender per side so two defenders never duplicate identical rows.
        let spent =
            record.Events |> List.choose (fun e -> exhausted e.Data |> Option.map snd)

        keptOn
            record
            (function
            | EventData.DefenderBeaten(side, player, _) when not (List.contains player spent) -> Some(side, player)
            | _ -> None)
            BeatenAndKept
        |> List.groupBy (fun c ->
            match c.Cause with
            | BeatenAndKept(side, _, _, _) -> side
            | _ -> ClubSide.Home)
        |> List.choose (fun (_, items) -> items |> List.sortBy (fun c -> -c.Weight, c.At) |> List.tryHead)

    let private finishing (record: Record) =
        // The report decides whose shot each one was, so a goal off a defender counts for the side that scored it.
        let shots =
            (MatchReport.build record.SideOf record.Events).Shots
            |> List.map (fun shot -> shot.At, shot.Side, shot.XG)

        // A goal is resolved on the tick of the shot that scored it.
        let scoredOn side tick =
            record.Goals |> List.exists (fun g -> g.Side = side && g.Tick = tick)

        sides
        |> List.choose (fun side ->
            let own = shots |> List.filter (fun (_, s, _) -> s = side)
            let xG = own |> List.sumBy (fun (_, _, value) -> value)
            // An own goal is the rival's error, not this side's finishing.
            let ownGoal (g: Goal) =
                g.Scorer
                |> Option.exists (fun p -> record.SideOf p |> Option.exists (fun s -> s <> side))

            let goals =
                record.Goals
                |> List.filter (fun g -> g.Side = side && not (ownGoal g))
                |> List.length

            let gap = float goals - xG

            if abs gap < finishingGap then
                None
            else
                let scoring, missing =
                    own |> List.partition (fun (tick, _, _) -> scoredOn side tick)

                // Clinical finishing shows in its least likely goal, wasteful finishing in its best miss.
                let shown =
                    if gap > 0.0 then
                        scoring |> List.sortBy (fun (_, _, value) -> value) |> List.tryHead
                    else
                        missing |> List.sortByDescending (fun (_, _, value) -> value) |> List.tryHead

                shown
                |> Option.map (fun (tick, _, _) ->
                    { Cause = Finishing(side, goals, xG)
                      Weight = abs gap
                      At = tick }))

    let private woodwork (record: Record) =
        let hits =
            record.Events
            |> List.choose (fun e ->
                match e.Data with
                // The event names the goal that was struck, so the side that hit it attacked the other one.
                | EventData.Woodwork(goal, _, _, _, _) -> Some(e.Tick, other goal)
                | _ -> None)

        sides
        |> List.choose (fun side ->
            match hits |> List.filter (fun (_, s) -> s = side) with
            | [] -> None
            | own ->
                Some
                    { Cause = MatchCause.Woodwork(side, own.Length)
                      Weight = woodworkWeight * float own.Length
                      At = fst own.Head })

    let private setPieces (record: Record) =
        let awards =
            record.Events
            |> List.choose (fun e ->
                match e.Data with
                | EventData.RestartPlanned plan -> Some(plan.Id, plan)
                | _ -> None)
            |> Map.ofList

        let taken =
            record.Events
            |> List.choose (fun e ->
                match e.Data with
                | EventData.RestartCompleted id ->
                    match Map.tryFind id awards with
                    | Some award ->
                        match award.Kind with
                        | SetPieceKind.Corner
                        | SetPieceKind.FreeKick
                        | SetPieceKind.IndirectFreeKick
                        | SetPieceKind.Penalty -> Some(e.Tick, award.Side)
                        | _ -> None
                    | None -> None
                | _ -> None)

        let window = ticks setPieceGoalSeconds

        sides
        |> List.choose (fun side ->
            let goals =
                record.Goals
                |> List.filter (fun g ->
                    g.Side = side
                    && taken
                       |> List.exists (fun (tick, s) -> s = side && g.Tick >= tick && g.Tick - tick <= window))

            match goals with
            | [] -> None
            | first :: _ ->
                Some
                    { Cause = SetPieceGoals(side, goals.Length)
                      Weight = float goals.Length
                      At = first.Tick })

    let private redCards (record: Record) =
        record.Events
        |> List.choose (fun e ->
            match e.Data with
            | EventData.RedCardIssued player ->
                record.SideOf player
                |> Option.bind (fun side ->
                    match conceded record side e.Tick None with
                    | [] -> None
                    | goals ->
                        Some
                            { Cause = ManDown(side, player, goals.Length)
                              Weight = contributoryWeight * float goals.Length
                              At = e.Tick })
            | _ -> None)

    let private planChanges (record: Record) =
        let shifts =
            record.Events
            |> List.choose (fun e ->
                match e.Data with
                | EventData.ManagerShift(_, ManagerShift.BackToPlan) -> None
                | EventData.ManagerShift(side, shift) ->
                    Some(e.Tick, side, (fun goals -> PlanChange(side, shift, goals)))
                | EventData.ManagerAnswer(side, answer, target) ->
                    Some(e.Tick, side, (fun goals -> RivalRead(side, answer, target, goals)))
                | _ -> None)

        shifts
        |> List.choose (fun (tick, side, cause) ->
            // A later change of the same side takes the credit for what follows it.
            let until =
                shifts
                |> List.tryPick (fun (t, s, _) -> if s = side && t > tick then Some t else None)

            match
                scoredAfter record side tick
                |> List.filter (fun g -> until |> Option.forall (fun limit -> g.Tick < limit))
            with
            | [] -> None
            | goals ->
                Some
                    { Cause = cause goals.Length
                      Weight = contributoryWeight * float goals.Length
                      At = goals.Head.Tick })

    let private substitutes (record: Record) =
        record.Events
        |> List.choose (fun e ->
            match e.Data with
            | EventData.SubstitutionApplied(_, player) -> Some player
            | _ -> None)
        |> List.distinct
        |> List.choose (fun player ->
            // An own goal is not the substitute's goal, even when he put it in.
            let scored =
                record.Goals
                |> List.filter (fun g -> g.Scorer = Some player && record.SideOf player = Some g.Side)

            let assisted = record.Goals |> List.filter (fun g -> g.Assist = Some player)

            match scored @ assisted |> List.sortBy _.Tick, record.SideOf player with
            | [], _
            | _, None -> None
            | first :: _, Some side ->
                Some
                    { Cause = SubstituteDecided(side, player, scored.Length, assisted.Length)
                      Weight = float scored.Length + assistWeight * float assisted.Length
                      At = first.Tick })

    let private wings (record: Record) =
        let crosses =
            record.Events
            |> List.choose (fun e ->
                match e.Data with
                | EventData.CrossAttempt(crosser, _, y) ->
                    record.SideOf crosser |> Option.map (fun side -> e.Tick, side, sign (float y))
                | _ -> None)

        let window = ticks crossGoalSeconds

        let fromCross (goal: Goal) =
            crosses
            |> List.filter (fun (tick, side, _) -> side = goal.Side && tick <= goal.Tick && goal.Tick - tick <= window)
            |> List.tryLast
            |> Option.map (fun (_, _, wing) -> goal, wing)

        record.Goals
        |> List.choose fromCross
        |> List.groupBy (fun (goal, wing) -> goal.Side, wing)
        |> List.choose (fun ((side, _), goals) ->
            if goals.Length < wingGoalsForPattern then
                None
            else
                Some
                    { Cause = WingCrosses(side, goals.Length)
                      Weight = contributoryWeight * float goals.Length
                      At = (fst goals.Head).Tick })

    /// The causes of a finished match, strongest first. `sideOf` names the side each player played for.
    let analyse (sideOf: PlayerId -> ClubSide option) (events: MatchEvent list) : RankedCause list =
        let events = events |> List.sortBy _.Tick
        let overturned = MatchReport.overturnedGoalTicks events

        let record =
            { Events = events
              SideOf = sideOf
              Goals =
                events
                |> List.choose (fun e ->
                    match e.Data with
                    | EventData.Goal(side, scorer, assist, _) when not (overturned.Contains e.Tick) ->
                        Some
                            { Tick = e.Tick
                              Side = side
                              Scorer = scorer
                              Assist = assist }
                    | _ -> None) }

        [ tired
          beaten
          finishing
          woodwork
          setPieces
          redCards
          planChanges
          substitutes
          wings ]
        |> List.collect (fun detect -> detect record)
        |> List.sortBy (fun c -> -c.Weight, c.At)
        |> List.truncate maxCauses

/// What the post-match page shows. Built once at the final whistle from every event, because the stored record
/// leaves out the touches and restart steps the heat maps, shot origins, goal chains and team assessments read from.
type MatchReview =
    { Report: MatchReport
      Causes: RankedCause list
      Goals: GoalChain list
      HomeAssessment: TeamAssessment
      AwayAssessment: TeamAssessment }

module MatchReview =

    let build (sideOf: PlayerId -> ClubSide option) (events: MatchEvent list) : MatchReview =
        let report = MatchReport.build sideOf events
        let goals = MatchStory.goalChains sideOf events

        let homeAssessment, awayAssessment =
            MatchStory.teamAssessments sideOf report goals events

        { Report = report
          Causes = MatchCauses.analyse sideOf events
          Goals = goals
          HomeAssessment = homeAssessment
          AwayAssessment = awayAssessment }
