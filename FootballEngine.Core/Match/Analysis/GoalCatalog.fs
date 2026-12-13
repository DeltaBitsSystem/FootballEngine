namespace FootballEngine.Core.Match

open FootballEngine

/// How the scoring side came to have the ball that led to a goal.
type MoveOrigin =
    /// A pass of the opponents cut out.
    | Intercepted
    /// The ball taken off an opponent in a tackle.
    | Tackled
    /// Lost and won back at once by the side's counterpress.
    | Counterpressed
    /// A restart of this kind awarded to the scoring side.
    | FromRestart of SetPieceKind
    /// A loose ball or a contest the record does not attribute.
    | LooseBall

/// One goal read back from the event record as the move that produced it.
type GoalMove =
    {
        Side: ClubSide
        Tick: int<subtick>
        Scorer: PlayerId option
        Assist: PlayerId option
        XG: float
        /// Tick of the first event of the scoring side after the opponents last held the ball.
        MoveStart: int<subtick>
        Origin: MoveOrigin
        /// Completed passes of the scoring side within the move.
        Passes: int
        /// Distinct players of the scoring side who passed, received, dribbled or shot in the move.
        Players: int
        /// Metres from the goal attacked where the move began.
        StartDistance: float
        /// Metres from the goal attacked where the scoring shot was struck.
        ShotDistance: float
        /// Successful dribbles of the scoring side within the move.
        Dribbles: int
        /// A cross of the scoring side in the last seconds before the goal.
        Crossed: bool
        /// Collective attack patterns of the scoring side that connected or were exploited within the move.
        Patterns: AttackPattern list
        /// The kind of the scorer's last kick; a cross or a pass that went in was not a finish.
        Finish: StrikeKind option
        /// Ranking for picking clips to record; it orders goals of one corpus, it is not a measure of quality.
        Interest: float
    }

/// Reads every goal of a match as a move: where it started, who took part and what the team did together. Used to
/// find goals worth recording; it never feeds back into the simulation.
module GoalCatalog =

    /// A cross this close before the goal is part of the finish rather than of the build-up.
    let crossWindowSeconds = 6.0

    /// A move that crosses most of the pitch this quickly is a counter attack.
    let counterSeconds = 12.0

    /// Starting farther than this from the goal attacked means the move began in the scoring side's own half.
    let ownHalfDistance = 55.0

    /// Winning the ball this close to the goal attacked is a regain from a high press.
    let highRegainDistance = 40.0

    /// A strike from beyond this distance is a long shot.
    let longShotDistance = 20.0

    /// Passes and players beyond these caps add nothing: a slow sideways circulation is not more interesting.
    let passCap = 10

    let playerCap = 8

    // Interest weights. They only rank goals of one corpus against each other, so their scale is free; the ratios
    // say a pattern the team built together or a counter is worth about three passes, and a penalty or a cross that
    // drifts in is the least interesting goal to watch.
    let passWeight = 1.0
    let playerWeight = 1.5
    let progressWeightPerMetre = 0.08
    let counterBonus = 3.0
    let highRegainBonus = 3.0
    let patternBonus = 2.5
    let dribbleWeight = 1.5
    let longShotBonus = 3.0
    let flukePenalty = 4.0
    let penaltyPenalty = 4.0

    let private ticks (seconds: float) =
        SimulationClock.secondsToSubTicks SimulationClock.defaultClock (seconds * 1.0<second>)

    let private secondsBetween (a: int<subtick>) (b: int<subtick>) =
        float (b - a) / float SimulationClock.defaultClock.SubTicksPerSecond

    let private stageRank =
        function
        | AttackStage.Preparing -> 0
        | AttackStage.Connected -> 1
        | AttackStage.Exploiting -> 2

    let private interest (move: GoalMove) =
        let duration = secondsBetween move.MoveStart move.Tick
        let progress = max 0.0 (move.StartDistance - move.ShotDistance)

        let counter = duration <= counterSeconds && move.StartDistance >= ownHalfDistance

        let highRegain =
            move.StartDistance <= highRegainDistance
            && (match move.Origin with
                | Intercepted
                | Tackled
                | Counterpressed -> true
                | _ -> false)

        float (min passCap move.Passes) * passWeight
        + float (min playerCap move.Players) * playerWeight
        + progress * progressWeightPerMetre
        + (if counter then counterBonus else 0.0)
        + (if highRegain then highRegainBonus else 0.0)
        + float move.Patterns.Length * patternBonus
        + float move.Dribbles * dribbleWeight
        + (if move.ShotDistance >= longShotDistance then
               longShotBonus
           else
               0.0)
        - (match move.Finish with
           | Some StrikeKind.Shot
           | Some StrikeKind.Header -> 0.0
           | _ -> flukePenalty)
        - (if move.Origin = FromRestart SetPieceKind.Penalty then
               penaltyPenalty
           else
               0.0)

    let private moveOf (sideOf: PlayerId -> ClubSide option) (events: MatchEvent[]) (goalIndex: int) =
        let goal = events[goalIndex]

        match goal.Data with
        | EventData.Goal(side, scorer, assist, xG) ->
            let ours player = sideOf player = Some side

            // The move starts after the opponents last held the ball; a restart they took also ends their spell.
            let mutable start = 0

            for i in 0 .. goalIndex - 1 do
                match events[i].Data with
                | EventData.Possession(holder, _) when holder <> side -> start <- i + 1
                // A header or clearance does not give the opponents the ball, but it does break the move.
                | EventData.FootContact(player, _, FootTouchKind.Kick _, _, _, _) when not (ours player) ->
                    start <- i + 1
                | EventData.RestartPlanned plan when plan.Side <> side -> start <- i + 1
                | EventData.Goal _ -> start <- i + 1
                | _ -> ()

            let window = events[start .. goalIndex - 1]

            // The opponents may still touch the ball after their last spell; the move begins with the first event
            // that gives it to the scoring side.
            let origin, moveStart =
                window
                |> Array.tryPick (fun e ->
                    let found =
                        match e.Data with
                        | EventData.Interception(interceptor, _) when ours interceptor -> Some Intercepted
                        | EventData.Tackle(winner, _) when ours winner -> Some Tackled
                        | EventData.DefensiveTransition(s, _, TransitionChange.Finished TransitionEnd.Recovered) when
                            s = side
                            ->
                            Some Counterpressed
                        | EventData.RestartPlanned plan when plan.Side = side -> Some(FromRestart plan.Kind)
                        | EventData.Possession(holder, _) when holder = side -> Some LooseBall
                        // A second ball picked up straight after the opponents' touch emits no possession change.
                        | EventData.FootContact(player, _, _, _, _, _) when ours player -> Some LooseBall
                        | EventData.Pass(passer, _, _, _, _, _, _, _, _) when ours passer -> Some LooseBall
                        | _ -> None

                    found |> Option.map (fun origin -> origin, e.Tick))
                |> Option.defaultValue (LooseBall, goal.Tick)

            let window = window |> Array.filter (fun e -> e.Tick >= moveStart)

            let passes =
                window
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.Pass(passer, receiver, _, _, true, fx, fy, _, _) when ours passer ->
                        Some(passer, receiver, fx, fy)
                    | _ -> None)

            let dribblers =
                window
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.Dribble(player, true, x, y) when ours player -> Some(player, x, y)
                    | _ -> None)

            let shot =
                window
                |> Array.tryFindBack (fun e ->
                    match e.Data with
                    | EventData.Shot(shooter, _, _, _, _, _) -> ours shooter
                    | _ -> false)
                |> Option.bind (fun e ->
                    match e.Data with
                    | EventData.Shot(shooter, _, _, _, x, y) -> Some(shooter, x, y)
                    | _ -> None)

            // A shot event is written where its flight ends; the strike itself is the shooter's last kick at goal.
            // A shot event is written where its flight ends; the strike is the scorer's last kick, which also says
            // whether the goal was a finish or a cross or pass that went in.
            let finisher =
                match scorer with
                | Some s when ours s -> fun player -> player = s
                | _ -> ours

            let strike =
                window
                |> Array.tryFindBack (fun e ->
                    match e.Data with
                    | EventData.FootContact(player, _, FootTouchKind.Kick _, _, _, _) -> finisher player
                    | _ -> false)
                |> Option.bind (fun e ->
                    match e.Data with
                    | EventData.FootContact(_, _, FootTouchKind.Kick kind, x, y, _) -> Some(kind, x, y)
                    | _ -> None)

            let finish = strike |> Option.map (fun (kind, _, _) -> kind)

            let strike =
                strike
                |> Option.map (fun (_, x, y) -> x, y)
                |> Option.orElse (shot |> Option.map (fun (_, x, y) -> x, y))

            let shotDistance =
                strike
                |> Option.map (fun (x, y) -> MatchMath.distanceToGoal side x y)
                |> Option.defaultValue 0.0

            // The engine names the scorer only; the assist is the last team-mate whose completed pass reached him.
            let assist =
                assist
                |> Option.orElse (
                    match scorer with
                    | Some s ->
                        passes
                        |> Array.tryFindBack (fun (passer, receiver, _, _) -> receiver = Some s && passer <> s)
                        |> Option.map (fun (passer, _, _, _) -> passer)
                    | None -> None
                )

            let startDistance =
                match passes |> Array.tryHead, dribblers |> Array.tryHead with
                | Some(_, _, x, y), _ -> MatchMath.distanceToGoal side x y
                | None, Some(_, x, y) -> MatchMath.distanceToGoal side x y
                | None, None -> shotDistance

            let players =
                [ for passer, receiver, _, _ in passes do
                      yield passer

                      match receiver with
                      | Some r when ours r -> yield r
                      | _ -> ()
                  for player, _, _ in dribblers do
                      yield player
                  match shot with
                  | Some(shooter, _, _) -> yield shooter
                  | None -> ()
                  match scorer with
                  | Some s when ours s -> yield s
                  | _ -> () ]
                |> List.distinct

            let crossFrom = goal.Tick - ticks crossWindowSeconds

            let crossed =
                window
                |> Array.exists (fun e ->
                    e.Tick >= crossFrom
                    && (match e.Data with
                        | EventData.CrossAttempt(crosser, _, _) -> ours crosser
                        | _ -> false))

            // An episode names its pattern once, when it starts, which may be before the move began.
            let patternOf =
                events[0 .. goalIndex - 1]
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.CollectiveAttack(s, episode, AttackChange.Started pattern) when s = side ->
                        Some(episode, pattern)
                    | _ -> None)
                |> Map.ofArray

            let patterns =
                window
                |> Array.choose (fun e ->
                    match e.Data with
                    | EventData.CollectiveAttack(s, episode, AttackChange.Advanced(stage, _)) when
                        s = side && stageRank stage >= stageRank AttackStage.Connected
                        ->
                        Map.tryFind episode patternOf
                    | EventData.CollectiveAttack(s, episode, AttackChange.Ended(AttackEnd.Completed, _, _)) when
                        s = side
                        ->
                        Map.tryFind episode patternOf
                    | _ -> None)
                |> Array.distinct
                |> List.ofArray

            let move =
                { Side = side
                  Tick = goal.Tick
                  Scorer = scorer
                  Assist = assist
                  XG = xG
                  MoveStart = moveStart
                  Origin = origin
                  Passes = passes.Length
                  Players = players.Length
                  StartDistance = startDistance
                  ShotDistance = shotDistance
                  Dribbles = dribblers.Length
                  Crossed = crossed
                  Patterns = patterns
                  Finish = finish
                  Interest = 0.0 }

            Some { move with Interest = interest move }
        | _ -> None

    /// Every goal of the record as a move, in match order. Shootout kicks are not goals of the match.
    let ofEvents (sideOf: PlayerId -> ClubSide option) (events: MatchEvent list) : GoalMove list =
        let events = events |> List.sortBy _.Tick |> Array.ofList

        [ for i in 0 .. events.Length - 1 do
              match events[i].Data with
              | EventData.Goal _ ->
                  match moveOf sideOf events i with
                  | Some move -> yield move
                  | None -> ()
              | _ -> () ]

    /// Which side a player of the match context plays for, starters and substitutes alike.
    let sideIn (context: MatchContext) (player: PlayerId) : ClubSide option =
        let has (lineup: MatchLineupBoundary) =
            lineup.Roles.ContainsKey player
            || lineup.Starters |> Array.exists (fun p -> p.Id = player)
            || lineup.Substitutes |> Array.exists (fun p -> p.Id = player)

        if has context.HomeParticipants then Some ClubSide.Home
        elif has context.AwayParticipants then Some ClubSide.Away
        else None
