namespace FootballEngine.Core.Match

open FootballEngine

[<RequireQualifiedAccess>]
type ShotOutcome =
    | Scored
    | Saved
    | Missed
    | Blocked
    | HitWoodwork

/// A shot drawn on the report's pitch, at the spot it was struck from. Coordinates are the side's own: it always
/// attacks +X.
type ShotMark =
    { At: int<subtick>
      Side: ClubSide
      Shooter: PlayerId
      X: float<meter>
      Y: float<meter>
      XG: float
      Outcome: ShotOutcome }

[<RequireQualifiedAccess>]
type TimelineKind =
    | GoalScored of scorer: PlayerId option * assist: PlayerId option
    | OwnGoal of PlayerId
    | Booked of PlayerId
    | SentOff of PlayerId
    | Substituted of playerOut: PlayerId * playerIn: PlayerId

type TimelineEntry =
    { At: int<subtick>
      Side: ClubSide
      Kind: TimelineKind }

type TeamReport =
    {
        Goals: int
        Shots: int
        OnTarget: int
        XG: float
        /// Share of the time the ball was in play that this side had it, 0..1.
        Possession: float
        Passes: int
        PassesCompleted: int
        Crosses: int
        /// Tackle actions that reached the ball or the carrier. A keeper smothering the ball is a claim, not one.
        Tackles: int
        Interceptions: int
        Saves: int
        Fouls: int
        Yellows: int
        Reds: int
        Corners: int
        Offsides: int
        /// Ball touches binned on the side's own pitch (attacking +X), row-major from -Y and -X.
        Touches: int[]
    }

type PlayerLine =
    {
        Player: PlayerId
        Side: ClubSide
        /// Times he received or struck the ball; the steps of a dribble are not counted.
        Touches: int
        Passes: int
        PassesCompleted: int
        Shots: int
        Goals: int
        Assists: int
        Tackles: int
    }

/// When the play clock stopped and started and when each period ended, so a tick reads as the minute the
/// scoreboard showed.
type ReportClock =
    { Changes: (int<subtick> * bool * int<subtick>) list
      PeriodEnds: int<subtick> list }

type MatchReport =
    { Clock: ReportClock
      Home: TeamReport
      Away: TeamReport
      Shots: ShotMark list
      Timeline: TimelineEntry list
      Players: PlayerLine list }

/// The one reading of a finished (or running) record into the numbers a manager compares. Every screen that shows
/// match statistics reads this instead of counting events itself, so two screens never disagree.
module MatchReport =

    /// 12 x 8 cells of about 9 x 8.5 m: fine enough to tell a wing from a half-space, coarse enough that one match
    /// fills it.
    let heatColumns = 12
    let heatRows = 8

    let private other side =
        if side = ClubSide.Home then
            ClubSide.Away
        else
            ClubSide.Home

    /// The side each player played for, read from the record so a later transfer cannot move him: whoever had the
    /// ball or was reported tired names his side, and a substitute takes the side of the man he replaced.
    let sidesOf (events: MatchEvent list) : PlayerId -> ClubSide option =
        let known =
            events
            |> List.choose (fun e ->
                match e.Data with
                | EventData.Possession(side, player) -> Some(player, side)
                | EventData.ConditionCritical(side, player, _) -> Some(player, side)
                | _ -> None)
            |> List.distinctBy fst
            |> Map.ofList

        let sides =
            events
            |> List.sortBy _.Tick
            |> List.fold
                (fun (acc: Map<PlayerId, ClubSide>) e ->
                    match e.Data with
                    | EventData.SubstitutionApplied(out, incoming) when not (acc.ContainsKey incoming) ->
                        match Map.tryFind out acc with
                        | Some side -> Map.add incoming side acc
                        | None -> acc
                    | _ -> acc)
                known

        fun player -> Map.tryFind player sides

    /// Home attacks +X all match, so the away side is turned round to read its own pitch the same way.
    let private ownPitch side (x: float<meter>) (y: float<meter>) =
        if side = ClubSide.Home then x, y else -x, -y

    let private cell (x: float<meter>) (y: float<meter>) =
        let column =
            int (float heatColumns * (float (x + Pitch.HalfLength) / float Pitch.Length))
            |> max 0
            |> min (heatColumns - 1)

        let row =
            int (float heatRows * (float (y + Pitch.HalfWidth) / float Pitch.Width))
            |> max 0
            |> min (heatRows - 1)

        row * heatColumns + column

    /// Possession is time, not a count of changes: a side that keeps the ball for a minute had it for a minute. The
    /// clock stops while the ball is dead, from the award of a restart to the next touch.
    let private possessionTicks (events: MatchEvent list) =
        let mutable home = 0
        let mutable away = 0
        let mutable holder: (ClubSide * int<subtick>) option = None

        let close (tick: int<subtick>) =
            match holder with
            | Some(side, from) ->
                let span = int (tick - from)

                if side = ClubSide.Home then
                    home <- home + span
                else
                    away <- away + span

                holder <- None
            | None -> ()

        for e in events do
            match e.Data with
            | EventData.Possession(side, _) ->
                close e.Tick
                holder <- Some(side, e.Tick)
            | EventData.SetPiece _
            | EventData.SetPieceAt _
            | EventData.Goal _
            | EventData.HalfTime
            | EventData.FullTime -> close e.Tick
            | _ -> ()

        home, away

    /// The scoreboard minute each period ends at; past it the minute shows as added time.
    let private periodEnds = [ 45; 90; 105; 120 ]

    let clockOf (events: MatchEvent list) : ReportClock =
        { Changes =
            events
            |> List.choose (fun e ->
                match e.Data with
                | EventData.PlayClockChanged(running, reading) -> Some(e.Tick, running, reading)
                | _ -> None)
          PeriodEnds =
            events
            |> List.choose (fun e ->
                match e.Data with
                | EventData.HalfTime
                | EventData.FullTime -> Some e.Tick
                | _ -> None) }

    /// The play clock's reading at a tick: it only runs while the ball is in play or a restart is being taken.
    let playClock (clock: ReportClock) (tick: int<subtick>) : int<subtick> =
        match clock.Changes |> List.filter (fun (at, _, _) -> at <= tick) |> List.tryLast with
        | Some(at, true, reading) -> reading + (tick - at)
        | Some(_, false, reading) -> reading
        | None -> 0<subtick>

    /// The scoreboard minute of a tick, counted from 1, with the minutes added past the end of its period:
    /// 45+2 is `(45, 2)`.
    let minute (clock: ReportClock) (tick: int<subtick>) : int * int =
        let played = int (playClock clock tick / SimulationClock.minuteSubticks) + 1
        // A period only begins when the clock runs again after a whistle; the moments after the final whistle still
        // belong to the last period played.
        let period =
            clock.PeriodEnds
            |> List.filter (fun ended ->
                clock.Changes
                |> List.exists (fun (at, running, _) -> running && at > ended && at <= tick))
            |> List.length

        let boundary = periodEnds |> List.tryItem period |> Option.defaultValue 120

        if played > boundary then
            boundary, played - boundary
        else
            played, 0

    /// The minute as a scoreboard writes it: 63' or 45+2'.
    let minuteLabel (clock: ReportClock) (tick: int<subtick>) : string =
        match minute clock tick with
        | played, 0 -> $"{played}'"
        | boundary, added -> $"{boundary}+{added}'"

    let private emptyTeam () =
        { Goals = 0
          Shots = 0
          OnTarget = 0
          XG = 0.0
          Possession = 0.5
          Passes = 0
          PassesCompleted = 0
          Crosses = 0
          Tackles = 0
          Interceptions = 0
          Saves = 0
          Fouls = 0
          Yellows = 0
          Reds = 0
          Corners = 0
          Offsides = 0
          Touches = Array.zeroCreate (heatColumns * heatRows) }

    /// Ticks of Goal events that VAR subsequently overturned, so report, causes, stats and goal chains agree with the scoreboard.
    let overturnedGoalTicks (events: MatchEvent list) : Set<int<subtick>> =
        let mutable lastGoal: int<subtick> option = None
        let overturned = ResizeArray<int<subtick>>()

        for e in events do
            match e.Data with
            | EventData.Goal _ -> lastGoal <- Some e.Tick
            | EventData.VARDecision VARResult.GoalOverturned ->
                lastGoal |> Option.iter overturned.Add
                lastGoal <- None
            | EventData.VARDecision VARResult.GoalStands -> lastGoal <- None
            | _ -> ()

        Set.ofSeq overturned

    let build (sideOf: PlayerId -> ClubSide option) (events: MatchEvent list) : MatchReport =
        let events = events |> List.sortBy _.Tick
        let overturned = overturnedGoalTicks events
        let mutable home = emptyTeam ()
        let mutable away = emptyTeam ()
        let players = System.Collections.Generic.Dictionary<PlayerId, PlayerLine>()

        let update side change =
            if side = ClubSide.Home then
                home <- change home
            else
                away <- change away

        let byPlayer player change =
            sideOf player |> Option.iter (fun side -> update side change)

        let line player change =
            match sideOf player with
            | Some side ->
                let current =
                    match players.TryGetValue player with
                    | true, value -> value
                    | _ ->
                        { Player = player
                          Side = side
                          Touches = 0
                          Passes = 0
                          PassesCompleted = 0
                          Shots = 0
                          Goals = 0
                          Assists = 0
                          Tackles = 0 }

                players[player] <- change current
            | None -> ()

        // A goal is resolved on the tick of the shot that scored it. The shot is recorded against whoever struck the
        // ball last, a defender when it went in off him, so the goal decides whose shot it was.
        let goalSides =
            events
            |> List.choose (fun e ->
                match e.Data with
                | EventData.Goal(side, _, _, _) when not (overturned.Contains e.Tick) -> Some(e.Tick, side)
                | _ -> None)
            |> Map.ofList

        let woodworkTicks =
            events
            |> List.choose (fun e ->
                match e.Data with
                | EventData.Woodwork _ -> Some e.Tick
                | _ -> None)

        let shots = ResizeArray<ShotMark>()
        let timeline = ResizeArray<TimelineEntry>()
        // A shot event carries where the ball ended, so the spot it was struck from is the shooter's latest kick when
        // that kick was a strike at goal. A scramble that went in off a poke or a deflection was never struck: it is
        // drawn at his last touch of the ball.
        let lastKick =
            System.Collections.Generic.Dictionary<PlayerId, float<meter> * float<meter>>()

        let struckAtGoal = System.Collections.Generic.Dictionary<PlayerId, bool>()

        let lastTouch =
            System.Collections.Generic.Dictionary<PlayerId, float<meter> * float<meter>>()

        // A tackle touches the ball or the carrier over several ticks; each action counts once.
        let tackles = System.Collections.Generic.HashSet<PlayerId * ActionId>()

        for e in events do
            match e.Data with
            | EventData.FootContact(player, _, kind, x, y, _) ->
                match kind with
                | FootTouchKind.Kick strike ->
                    lastKick[player] <- (x, y)

                    struckAtGoal[player] <-
                        match strike with
                        | StrikeKind.Shot
                        | StrikeKind.Header
                        | StrikeKind.Restart SetPieceKind.Penalty
                        | StrikeKind.Restart SetPieceKind.FreeKick -> true
                        | _ -> false
                | _ -> ()

                match sideOf player with
                | Some side ->
                    let ox, oy = ownPitch side x y
                    let team = if side = ClubSide.Home then home else away
                    team.Touches[cell ox oy] <- team.Touches[cell ox oy] + 1

                    // The heat map shows where the ball was played, dribbles included; a player's touches count the
                    // times he received or struck it, as a carry steps the ball every few tenths of a second.
                    match kind with
                    | FootTouchKind.Carry -> ()
                    | _ -> line player (fun l -> { l with Touches = l.Touches + 1 })
                | None -> ()
            | EventData.PhysicalContact contact ->
                if contact.BallTouched then
                    lastTouch[contact.Actor] <- (contact.PointX, contact.PointY)

                match contact.ActionKind, contact.Action with
                | ValueSome(ContactActionKind.ContactStandingTackle | ContactActionKind.ContactSlidingTackle),
                  ValueSome action when tackles.Add((contact.Actor, action)) ->
                    byPlayer contact.Actor (fun t -> { t with Tackles = t.Tackles + 1 })
                    line contact.Actor (fun l -> { l with Tackles = l.Tackles + 1 })
                | _ -> ()
            | EventData.Pass(passer, _, _, _, completed, _, _, _, _) ->
                let done' = if completed then 1 else 0

                byPlayer passer (fun t ->
                    { t with
                        Passes = t.Passes + 1
                        PassesCompleted = t.PassesCompleted + done' })

                line passer (fun l ->
                    { l with
                        Passes = l.Passes + 1
                        PassesCompleted = l.PassesCompleted + done' })
            | EventData.Shot(shooter, result, xG, _, x, y) ->
                let scoredFor = Map.tryFind e.Tick goalSides

                match scoredFor |> Option.orElse (sideOf shooter) with
                | Some side ->
                    let scored = scoredFor.IsSome

                    // A shot that rang off the frame resolves within a second of striking it.
                    let woodwork =
                        woodworkTicks |> List.exists (fun t -> t <= e.Tick && e.Tick - t <= 40<subtick>)

                    let outcome =
                        if scored then
                            ShotOutcome.Scored
                        else
                            match result with
                            | ShotResult.OnTarget true -> ShotOutcome.Saved
                            | ShotResult.Blocked -> ShotOutcome.Blocked
                            | _ when woodwork -> ShotOutcome.HitWoodwork
                            | _ -> ShotOutcome.Missed

                    let onTarget =
                        match outcome with
                        | ShotOutcome.Scored
                        | ShotOutcome.Saved -> 1
                        | _ -> 0

                    update side (fun t ->
                        { t with
                            Shots = t.Shots + 1
                            OnTarget = t.OnTarget + onTarget
                            XG = t.XG + xG })

                    // Several systems report a keeper's stop, so saves are read from the shots they stopped: the
                    // count then always matches the shots on target that did not go in.
                    if outcome = ShotOutcome.Saved then
                        update (other side) (fun t -> { t with Saves = t.Saves + 1 })

                    if sideOf shooter = Some side then
                        line shooter (fun l -> { l with Shots = l.Shots + 1 })

                    let fromX, fromY =
                        match
                            struckAtGoal.TryGetValue shooter,
                            lastKick.TryGetValue shooter,
                            lastTouch.TryGetValue shooter
                        with
                        | (true, true), (true, spot), _ -> spot
                        | _, _, (true, spot) -> spot
                        | _, (true, spot), _ -> spot
                        | _ -> x, y

                    let ox, oy = ownPitch side fromX fromY

                    shots.Add
                        { At = e.Tick
                          Side = side
                          Shooter = shooter
                          X = ox
                          Y = oy
                          XG = xG
                          Outcome = outcome }
                | None -> ()
            | EventData.Goal(side, scorer, assist, _) when not (overturned.Contains e.Tick) ->
                update side (fun t -> { t with Goals = t.Goals + 1 })

                let ownGoal = scorer |> Option.filter (fun p -> sideOf p = Some(other side))

                match ownGoal with
                | Some defender ->
                    timeline.Add
                        { At = e.Tick
                          Side = side
                          Kind = TimelineKind.OwnGoal defender }
                | None ->
                    scorer
                    |> Option.iter (fun p -> line p (fun l -> { l with Goals = l.Goals + 1 }))

                    assist
                    |> Option.iter (fun p -> line p (fun l -> { l with Assists = l.Assists + 1 }))

                    timeline.Add
                        { At = e.Tick
                          Side = side
                          Kind = TimelineKind.GoalScored(scorer, assist) }
            | EventData.CrossAttempt(crosser, _, _) -> byPlayer crosser (fun t -> { t with Crosses = t.Crosses + 1 })
            | EventData.Interception(interceptor, _) ->
                byPlayer interceptor (fun t ->
                    { t with
                        Interceptions = t.Interceptions + 1 })
            | EventData.Foul(fouler, _, _, _, _) -> byPlayer fouler (fun t -> { t with Fouls = t.Fouls + 1 })
            | EventData.Card(player, CardColor.Yellow) ->
                byPlayer player (fun t -> { t with Yellows = t.Yellows + 1 })

                sideOf player
                |> Option.iter (fun side ->
                    timeline.Add
                        { At = e.Tick
                          Side = side
                          Kind = TimelineKind.Booked player })
            | EventData.RedCardIssued player ->
                byPlayer player (fun t -> { t with Reds = t.Reds + 1 })

                sideOf player
                |> Option.iter (fun side ->
                    timeline.Add
                        { At = e.Tick
                          Side = side
                          Kind = TimelineKind.SentOff player })
            | EventData.SetPiece(SetPieceKind.Corner, side) -> update side (fun t -> { t with Corners = t.Corners + 1 })
            | EventData.Offside player -> byPlayer player (fun t -> { t with Offsides = t.Offsides + 1 })
            | EventData.SubstitutionApplied(out, incoming) ->
                sideOf out
                |> Option.orElse (sideOf incoming)
                |> Option.iter (fun side ->
                    timeline.Add
                        { At = e.Tick
                          Side = side
                          Kind = TimelineKind.Substituted(out, incoming) })
            | _ -> ()

        let homeTicks, awayTicks = possessionTicks events
        let total = homeTicks + awayTicks

        if total > 0 then
            home <-
                { home with
                    Possession = float homeTicks / float total }

            away <-
                { away with
                    Possession = float awayTicks / float total }

        { Clock = clockOf events
          Home = home
          Away = away
          Shots = List.ofSeq shots
          Timeline = List.ofSeq timeline
          Players = players.Values |> Seq.sortByDescending _.Touches |> List.ofSeq }

    let team (report: MatchReport) side =
        if side = ClubSide.Home then report.Home else report.Away

    let opponent = other
