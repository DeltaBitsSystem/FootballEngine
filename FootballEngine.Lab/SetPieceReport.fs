namespace FootballEngine.Lab

open FootballEngine

open System
open System.Collections.Generic
open FootballEngine.Core.Match

/// Set-piece measures of corpus matches, read from the events each match records, and a penalty bench that kicks
/// penalties one at a time from a corpus squad. The bands are the Corpus table of docs/plans/SET_PIECES_PLAN.md.
module SetPieceReport =

    let private ticksPerSecond = float SimulationClock.defaultClock.SubTicksPerSecond

    let private ticksOf (seconds: float) = int (round (seconds * ticksPerSecond))

    /// One planned restart. A restart that was never struck has no timing or outcome.
    type private RestartRow =
        { Seed: uint64
          Kind: SetPieceKind
          Action: string
          Struck: bool
          Seconds: float option
          AuthorizedSeconds: float option
          CommandSeconds: float option
          ApproachSeconds: float option
          Kept: bool
          Shots8: int
          Goals8: int
          FirstContact: string
          HeaderShots: int
          WallFirst: bool
          TakerShot: ShotResult option
          TakerScored: bool
          ReceiverFirst: bool option
          PenaltyOutcome: string }

    type private MatchRow =
        { Goals: int
          Shots: int
          OnTarget: int
          Saves: int
          Duels: int
          Headers: int
          HeaderShots: int
          HeaderGoals: int
          AppealsDenied: int }

    type private Analysis =
        { Restarts: RestartRow list
          Match: MatchRow }

    let private headerTouch (ev: MatchEvent) =
        match ev.Data with
        | EventData.FootContact(actor, _, FootTouchKind.Kick StrikeKind.Header, _, _, _) -> Some actor
        | _ -> None

    let private touchActor (ev: MatchEvent) =
        match ev.Data with
        | EventData.FootContact(actor, _, _, _, _, _) -> Some actor
        | EventData.PhysicalContact record when record.BallTouched -> Some record.Actor
        | _ -> None

    let private actionName (action: RestartAction) =
        match action with
        | RestartAction.RestartPass _ -> "Pass"
        | RestartAction.RestartCross _ -> "Cross"
        | RestartAction.RestartShot _ -> "Shot"
        | RestartAction.RestartClearance _ -> "Clearance"

    let private analyse (seed: uint64) (outcome: MatchOutcome) : Analysis =
        let world = outcome.Final
        let events = Array.ofList outcome.Events
        let tickOf (ev: MatchEvent) = int ev.Tick


        let sideOf (player: PlayerId) =
            if Array.contains player world.Home.RosterIds then
                ClubSide.Home
            else
                ClubSide.Away

        let keeperOf (player: PlayerId) =
            let team = MatchWorld.team world (sideOf player)

            match team.GoalkeeperSlot with
            | Some slot when slot >= 0 && slot < team.RosterIds.Length -> team.RosterIds[slot] = player
            | _ -> false

        let countOf (pred: EventData -> bool) =
            events |> Array.sumBy (fun ev -> if pred ev.Data then 1 else 0)

        // Header shots and header goals: a shot is a header shot when its shooter's last touch was a header just
        // before; a goal is a header goal when its scorer's last touch was a header within 4 s.
        let mutable headers = 0
        let mutable headerShots = 0
        let mutable headerGoals = 0
        let lastTouch = Dictionary<PlayerId, int * bool>()

        for ev in events do
            match ev.Data with
            | EventData.FootContact(actor, _, kind, _, _, _) ->
                let isHeader = (kind = FootTouchKind.Kick StrikeKind.Header)

                if isHeader then
                    headers <- headers + 1

                lastTouch[actor] <- (tickOf ev, isHeader)
            | EventData.Shot(shooter, _, _, _, _, _) ->
                match lastTouch.TryGetValue shooter with
                | true, (t, true) when tickOf ev - t <= ticksOf 2.0 -> headerShots <- headerShots + 1
                | _ -> ()
            | EventData.Goal(_, Some scorer, _, _) ->
                match lastTouch.TryGetValue scorer with
                | true, (t, true) when tickOf ev - t <= ticksOf 4.0 -> headerGoals <- headerGoals + 1
                | _ -> ()
            | _ -> ()

        let matchRow =
            { Goals =
                countOf (function
                    | EventData.Goal _ -> true
                    | _ -> false)
              Shots =
                countOf (function
                    | EventData.Shot _ -> true
                    | _ -> false)
              OnTarget =
                countOf (function
                    | EventData.Shot(_, ShotResult.OnTarget _, _, _, _, _) -> true
                    | _ -> false)
              Saves =
                countOf (function
                    | EventData.Save _ -> true
                    | _ -> false)
              Duels =
                countOf (function
                    | EventData.AerialDuel _ -> true
                    | _ -> false)
              Headers = headers
              HeaderShots = headerShots
              HeaderGoals = headerGoals
              AppealsDenied =
                countOf (function
                    | EventData.PenaltyAppealDenied _ -> true
                    | _ -> false) }

        let planned = Dictionary<uint64, RestartPlan>()
        let struckAt = Dictionary<uint64, int>()
        // The last authorization and command before the kick are the ones that led to it: a restart re-issued after a
        // cancelled approach is measured from its final command.
        let authorizedAt = Dictionary<uint64, int>()
        let commandAt = Dictionary<uint64, int>()

        for ev in events do
            match ev.Data with
            // Shootout kicks are penalties by kind but are measured by `shootouts`; here they would read as match
            // penalties that never score.
            | EventData.RestartPlanned plan when
                (match plan.Cause with
                 | RestartCause.ShootoutKick _ -> false
                 | _ -> true)
                ->
                planned.TryAdd(RestartId.value plan.Id, plan) |> ignore
            | EventData.RestartAuthorized id -> authorizedAt.[RestartId.value id] <- tickOf ev
            | EventData.RestartCommandIssued(id, _) -> commandAt.[RestartId.value id] <- tickOf ev
            | EventData.RestartCompleted id -> struckAt.TryAdd(RestartId.value id, tickOf ev) |> ignore
            | _ -> ()

        let rowOf (plan: RestartPlan) : RestartRow =
            let key = RestartId.value plan.Id
            let award = int plan.AwardTick
            let action = actionName plan.Action

            let empty =
                { Seed = seed
                  Kind = plan.Kind
                  Action = action
                  Struck = false
                  Seconds = None
                  AuthorizedSeconds = None
                  CommandSeconds = None
                  ApproachSeconds = None
                  Kept = false
                  Shots8 = 0
                  Goals8 = 0
                  FirstContact = "none"
                  HeaderShots = 0
                  WallFirst = false
                  TakerShot = None
                  TakerScored = false
                  ReceiverFirst = None
                  PenaltyOutcome = "" }

            match struckAt.TryGetValue key with
            | false, _ -> empty
            | true, c ->
                let within (seconds: float) =
                    events
                    |> Array.filter (fun ev -> tickOf ev >= c && tickOf ev <= c + ticksOf seconds)

                let after = within 8.0

                let firstPossession =
                    after
                    |> Array.tryPick (fun ev ->
                        match ev.Data with
                        | EventData.Possession(side, _) -> Some side
                        | _ -> None)

                let kept = firstPossession = Some plan.Side

                let shots8 =
                    after
                    |> Array.sumBy (fun ev ->
                        match ev.Data with
                        | EventData.Shot(shooter, _, _, _, _, _) when sideOf shooter = plan.Side -> 1
                        | _ -> 0)

                let goals8 =
                    after
                    |> Array.sumBy (fun ev ->
                        match ev.Data with
                        | EventData.Goal(side, _, _, _) when side = plan.Side -> 1
                        | _ -> 0)

                // The first aerial contact is the first duel or header within 4 s of the kick.
                let firstContact =
                    within 4.0
                    |> Array.tryPick (fun ev ->
                        match ev.Data with
                        | EventData.AerialDuel(winner, _) -> Some winner
                        | EventData.Possession(_, player) when keeperOf player -> Some player
                        | _ -> headerTouch ev)
                    |> Option.map (fun player ->
                        if keeperOf player then "keeper"
                        elif sideOf player = plan.Side then "attack"
                        else "defence")
                    |> Option.defaultValue "none"

                let headerShotsAfter =
                    after
                    |> Array.sumBy (fun touch ->
                        match headerTouch touch with
                        | Some actor when sideOf actor = plan.Side ->
                            let shot =
                                after
                                |> Array.exists (fun ev ->
                                    match ev.Data with
                                    | EventData.Shot(shooter, _, _, _, _, _) ->
                                        shooter = actor
                                        && tickOf ev >= tickOf touch
                                        && tickOf ev <= tickOf touch + ticksOf 2.0
                                    | _ -> false)

                            if shot then 1 else 0
                        | _ -> 0)

                // The kicker's own touch is the strike; the first touch after it is the one that matters.
                let firstTouch =
                    after
                    |> Array.tryPick (fun ev ->
                        match touchActor ev with
                        | Some actor when actor <> plan.Executor -> Some actor
                        | _ -> None)

                let wallSet =
                    plan.Targets
                    |> Array.filter (fun target ->
                        target.Side <> plan.Side
                        && (match target.Role with
                            | RestartRole.Wall -> true
                            | _ -> false))
                    |> Array.map _.Player

                let wallFirst =
                    match firstTouch with
                    | Some actor -> Array.contains actor wallSet
                    | None -> false

                let takerShot =
                    after
                    |> Array.tryPick (fun ev ->
                        match ev.Data with
                        | EventData.Shot(shooter, result, _, _, _, _) when shooter = plan.Executor -> Some result
                        | _ -> None)

                let takerScored =
                    after
                    |> Array.exists (fun ev ->
                        match ev.Data with
                        | EventData.Goal(_, Some scorer, _, _) -> scorer = plan.Executor
                        | _ -> false)

                let receiverFirst =
                    match plan.Action with
                    | RestartAction.RestartPass receiver -> firstTouch |> Option.map (fun actor -> actor = receiver)
                    | _ -> None

                let penaltyOutcome =
                    if plan.Kind <> SetPieceKind.Penalty then
                        ""
                    else
                        within 4.0
                        |> Array.tryPick (fun ev ->
                            match ev.Data with
                            | EventData.Goal(side, _, _, _) when side = plan.Side -> Some "scored"
                            | EventData.Save _ -> Some "saved"
                            | EventData.Woodwork _ -> Some "woodwork"
                            | EventData.Shot(_, ShotResult.OffTarget, _, _, _, _) -> Some "off"
                            | _ -> None)
                        |> Option.defaultValue "other"

                { Seed = seed
                  Kind = plan.Kind
                  Action = action
                  Struck = true
                  Seconds = Some(float (c - award) / ticksPerSecond)
                  AuthorizedSeconds =
                    match authorizedAt.TryGetValue key with
                    | true, t -> Some(float (t - award) / ticksPerSecond)
                    | _ -> None
                  CommandSeconds =
                    match authorizedAt.TryGetValue key, commandAt.TryGetValue key with
                    | (true, a), (true, t) -> Some(float (t - a) / ticksPerSecond)
                    | _ -> None
                  ApproachSeconds =
                    match commandAt.TryGetValue key with
                    | true, t -> Some(float (c - t) / ticksPerSecond)
                    | _ -> None
                  Kept = kept
                  Shots8 = shots8
                  Goals8 = goals8
                  FirstContact = firstContact
                  HeaderShots = headerShotsAfter
                  WallFirst = wallFirst
                  TakerShot = takerShot
                  TakerScored = takerScored
                  ReceiverFirst = receiverFirst
                  PenaltyOutcome = penaltyOutcome }

        let restarts =
            planned |> Seq.sortBy _.Key |> Seq.map (fun kv -> rowOf kv.Value) |> List.ofSeq

        { Restarts = restarts
          Match = matchRow }

    let private median (values: float list) =
        match List.sort values with
        | [] -> nan
        | sorted ->
            let arr = Array.ofList sorted
            let n = arr.Length

            if n % 2 = 1 then
                arr[n / 2]
            else
                (arr[n / 2 - 1] + arr[n / 2]) / 2.0

    let private percentile90 (values: float list) =
        match List.sort values with
        | [] -> nan
        | sorted ->
            let arr = Array.ofList sorted
            arr[min (arr.Length - 1) (int (ceil (0.9 * float arr.Length)) - 1)]

    let private ratio (num: int) (den: int) =
        if den = 0 then nan else float num / float den

    let private kindNames =
        [ SetPieceKind.KickOff
          SetPieceKind.ThrowIn
          SetPieceKind.GoalKick
          SetPieceKind.Corner
          SetPieceKind.FreeKick
          SetPieceKind.IndirectFreeKick
          SetPieceKind.Penalty
          SetPieceKind.DroppedBall ]

    /// A measure against its band. A value outside the band, or no sample at all, fails.
    type private Measure =
        { Name: string
          Value: float
          Lo: float
          Hi: float
          Unit: string }

    let private inBand (m: Measure) =
        not (Double.IsNaN m.Value) && m.Value >= m.Lo && m.Value <= m.Hi

    let private measure name value lo hi unit =
        { Name = name
          Value = value
          Lo = lo
          Hi = hi
          Unit = unit }

    let private seedsOf (n: int) (seedBase: uint64) =
        [| for i in 0 .. n - 1 -> seedBase + uint64 i * 1013UL |]

    /// The corpus report: per kind timing and outcome, then the bands of the plan's corpus table.
    let run (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        printfn "setpieces: %d corpus matches, seeds from %d step 1013" n seedBase

        let analyses =
            seedsOf n seedBase
            |> Array.Parallel.map (fun seed ->
                let ctx = SimulatorRunner.corpusContext cfg seed
                analyse seed (SimulatorRunner.runContext ctx seed))

        let rows = analyses |> Array.collect (fun a -> Array.ofList a.Restarts)
        let matches = analyses |> Array.map _.Match

        let perMatch (f: MatchRow -> int) =
            float (matches |> Array.sumBy f) / float n

        let struck = rows |> Array.filter _.Struck

        let ofKind kind =
            struck |> Array.filter (fun r -> r.Kind = kind)

        let ofAction action (rs: RestartRow array) =
            rs |> Array.filter (fun r -> r.Action = action)

        printfn ""

        printfn
            "%-18s %6s %6s %-26s %7s %7s %6s %8s %8s"
            "kind"
            "per m"
            "struck"
            "action mix"
            "median"
            "p90"
            "kept%"
            "shots8/m"
            "goals8/m"

        for kind in kindNames do
            let planned = rows |> Array.filter (fun r -> r.Kind = kind)
            let rs = ofKind kind
            let seconds = rs |> Array.choose _.Seconds |> List.ofArray

            let mix =
                if planned.Length = 0 then
                    "-"
                else
                    let pct a =
                        100.0 * float (planned |> Array.filter (fun r -> r.Action = a) |> Array.length)
                        / float planned.Length

                    sprintf "P%.0f C%.0f S%.0f Cl%.0f" (pct "Pass") (pct "Cross") (pct "Shot") (pct "Clearance")

            printfn
                "%-18s %6.2f %6.2f %-26s %7.1f %7.1f %6.1f %8.3f %8.3f"
                (sprintf "%A" kind)
                (float planned.Length / float n)
                (float rs.Length / float n)
                mix
                (median seconds)
                (percentile90 seconds)
                (100.0 * ratio (rs |> Array.filter _.Kept |> Array.length) rs.Length)
                (float (rs |> Array.sumBy _.Shots8) / float n)
                (float (rs |> Array.sumBy _.Goals8) / float n)

        printfn ""

        printfn
            "%-18s %10s %12s %12s   (median seconds: award to authorized, authorized to command, command to kick)"
            "kind"
            "to auth"
            "to command"
            "to kick"

        for kind in kindNames do
            let rs = ofKind kind

            let phase (pick: RestartRow -> float option) =
                median (rs |> Array.choose pick |> List.ofArray)

            printfn
                "%-18s %10.1f %12.1f %12.1f"
                (sprintf "%A" kind)
                (phase _.AuthorizedSeconds)
                (phase _.CommandSeconds)
                (phase _.ApproachSeconds)

        let corners = ofKind SetPieceKind.Corner
        let directs = ofAction "Shot" (ofKind SetPieceKind.FreeKick)
        let throwIns = ofKind SetPieceKind.ThrowIn
        let shortKicks = ofAction "Pass" (ofKind SetPieceKind.GoalKick)
        let penalties = ofKind SetPieceKind.Penalty

        let penaltyCount outcome =
            penalties |> Array.filter (fun r -> r.PenaltyOutcome = outcome) |> Array.length

        let contacts = corners |> Array.filter (fun r -> r.FirstContact <> "none")

        let contactCount who =
            corners |> Array.filter (fun r -> r.FirstContact = who) |> Array.length

        printfn ""

        printfn
            "penalties (totals over %d matches): struck %d, scored %d, saved %d, woodwork %d, off target %d, other %d"
            n
            penalties.Length
            (penaltyCount "scored")
            (penaltyCount "saved")
            (penaltyCount "woodwork")
            (penaltyCount "off")
            (penaltyCount "other")

        printfn "penalty appeals denied per match: %.2f" (perMatch _.AppealsDenied)

        printfn
            "corners: first aerial contact attack %d, defence %d, keeper %d, none %d (of %d struck)"
            (contactCount "attack")
            (contactCount "defence")
            (contactCount "keeper")
            (contactCount "none")
            corners.Length

        printfn ""

        let measures =
            [ measure "penalties per match" (float penalties.Length / float n) 0.20 0.45 ""
              measure "penalties scored" (100.0 * ratio (penaltyCount "scored") penalties.Length) 68.0 84.0 "%"
              measure
                  "shots within 8 s per corner"
                  (ratio (corners |> Array.sumBy _.Shots8) corners.Length)
                  0.20
                  0.40
                  ""
              measure
                  "goals within 8 s per corner"
                  (ratio (corners |> Array.sumBy _.Goals8) corners.Length)
                  0.02
                  0.05
                  ""
              measure "header shots per corner" (ratio (corners |> Array.sumBy _.HeaderShots) corners.Length) nan nan ""
              measure
                  "corner first contact won by defence or keeper"
                  (100.0 * ratio (contactCount "defence" + contactCount "keeper") contacts.Length)
                  50.0
                  75.0
                  "%"
              measure
                  "direct free kicks on target"
                  (100.0
                   * ratio
                       (directs
                        |> Array.filter (fun r ->
                            match r.TakerShot with
                            | Some(ShotResult.OnTarget _) -> true
                            | _ -> false)
                        |> Array.length)
                       directs.Length)
                  25.0
                  45.0
                  "%"
              measure
                  "direct free kicks scored"
                  (100.0
                   * ratio (directs |> Array.filter _.TakerScored |> Array.length) directs.Length)
                  4.0
                  12.0
                  "%"
              measure
                  "direct free kicks blocked by the wall"
                  (100.0
                   * ratio (directs |> Array.filter _.WallFirst |> Array.length) directs.Length)
                  nan
                  nan
                  "%"
              measure
                  "throw-ins kept"
                  (100.0 * ratio (throwIns |> Array.filter _.Kept |> Array.length) throwIns.Length)
                  65.0
                  85.0
                  "%"
              measure
                  "throw-in first touch is the planned receiver"
                  (100.0
                   * ratio
                       (throwIns |> Array.choose _.ReceiverFirst |> Array.filter id |> Array.length)
                       (throwIns |> Array.choose _.ReceiverFirst |> Array.length))
                  nan
                  nan
                  "%"
              measure
                  "short goal kicks kept"
                  (100.0
                   * ratio (shortKicks |> Array.filter _.Kept |> Array.length) shortKicks.Length)
                  // A short kick is uncontested until it is in play (Law 16: opponents stay outside the area), so near-certain
                  // completion of the first pass is correct; the band must catch a short kick that goes to an opponent.
                  85.0
                  99.0
                  "%"
              measure
                  "throw-in median award to kick"
                  (median (throwIns |> Array.choose _.Seconds |> List.ofArray))
                  5.0
                  9.0
                  "s"
              measure
                  "goal kick median award to kick"
                  (median (ofKind SetPieceKind.GoalKick |> Array.choose _.Seconds |> List.ofArray))
                  8.0
                  14.0
                  "s"
              measure
                  "corner median award to kick"
                  (median (corners |> Array.choose _.Seconds |> List.ofArray))
                  15.0
                  25.0
                  "s"
              measure
                  "direct free kick median award to kick"
                  (median (directs |> Array.choose _.Seconds |> List.ofArray))
                  20.0
                  35.0
                  "s"
              measure
                  "penalty median award to kick"
                  (median (penalties |> Array.choose _.Seconds |> List.ofArray))
                  25.0
                  45.0
                  "s"
              measure "goals per match" (perMatch _.Goals) 2.3 3.0 ""
              measure
                  "header goal share"
                  (ratio (matches |> Array.sumBy _.HeaderGoals) (matches |> Array.sumBy _.Goals))
                  0.12
                  0.28
                  ""
              measure "aerial duels per match" (perMatch _.Duels) 15.0 infinity ""
              measure "headers per match" (perMatch _.Headers) nan nan ""
              measure "header shots per match" (perMatch _.HeaderShots) nan nan ""
              measure "header goals per match" (perMatch _.HeaderGoals) nan nan ""
              measure "shots per match" (perMatch _.Shots) nan nan ""
              measure "on target per match" (perMatch _.OnTarget) nan nan ""
              measure "keeper saves per match" (perMatch _.Saves) nan nan "" ]

        printfn "%-50s %10s  %-16s %s" "measure" "value" "band" ""

        for m in measures do
            let band =
                if Double.IsNaN m.Lo then "-"
                elif Double.IsInfinity m.Hi then sprintf ">= %g" m.Lo
                else sprintf "%g..%g" m.Lo m.Hi

            let verdict =
                if Double.IsNaN m.Lo then ""
                elif inBand m then "PASS"
                else "FAIL"

            printfn "%-50s %10.3f%s  %-16s %s" m.Name m.Value (if m.Unit = "" then "" else " " + m.Unit) band verdict

        let goalsPerMatch = perMatch _.Goals
        printfn ""
        printfn "goals per match %.2f (band 2.3..3.0)" goalsPerMatch

    /// One penalty taken alone: the keeper commits to a side before the kick, and the bench records the outcome
    /// within 4 s of the strike.
    type private Kick =
        {
            Outcome: string
            GuessRight: bool
            /// Where the ball was at resolution: lateral and height at the goal line.
            CrossY: float
            CrossZ: float
            /// Where the strike was aimed, lateral, and its vertical launch speed.
            AimY: float
            LaunchVz: float
        }

    /// The penalty is planned at the spot of the side that takes it, its taker placed on the spot and then sent to
    /// his run-up mark; every other player is parked away from the box, as the layout tests do.
    let private benchKick (cfg: BalanceConfig) (seed: uint64) : Kick option =
        let ctx = SimulatorRunner.corpusContext cfg seed
        let side = if seed % 2UL = 0UL then ClubSide.Home else ClubSide.Away
        let x = (if side = ClubSide.Home then 41.5 else -41.5) * 1.0<meter>

        match Simulator.start Scheduler.systems ctx seed MatchRunMode.Fast with
        | Error error -> failwithf "penalty bench session rejected: %A" error
        | Ok session ->
            let world = session.World

            let planWith () =
                RestartPlanner.plan
                    ctx
                    world
                    (RestartId 1UL)
                    (RestartCause.Foul(None, None))
                    SetPieceKind.Penalty
                    side
                    x
                    0.0<meter>
                    0<subtick>
                |> Result.defaultWith (fun error -> failwithf "penalty plan failed: %A" error)

            let place (targetSide: ClubSide) (slot: int) (px: float) (py: float) =
                let frame = (MatchWorld.team world targetSide).Frame
                frame.PosX[slot] <- float32 px
                frame.PosY[slot] <- float32 py

            for targetSide in [ ClubSide.Home; ClubSide.Away ] do
                let frame = (MatchWorld.team world targetSide).Frame

                for slot in MatchWorld.activeSlots frame do
                    place targetSide slot (if targetSide = ClubSide.Home then 0.0 else 30.0) (-30.0 + float slot * 2.5)

            let first = planWith ()
            let slot = MatchWorld.slotOf ctx side first.Executor |> ValueOption.defaultValue 0
            let spot = MatchMath.restartSpot SetPieceKind.Penalty side x 0.0<meter>
            let spotVec = Vec2.create (fst spot) (snd spot)
            place side slot (float spotVec.X) (float spotVec.Y)
            let plan = planWith ()

            for target in plan.Targets do
                match MatchWorld.slotIndex ctx target.Side target.Player with
                | -1 -> ()
                | targetSlot -> place target.Side targetSlot (float target.Position.X) (float target.Position.Y)

            let restart: RestartState =
                { Id = plan.Id
                  Cause = plan.Cause
                  Kind = plan.Kind
                  Side = plan.Side
                  Spot = plan.Spot
                  AwardTick = world.State.Tick
                  Plan = Some plan
                  Phase = RestartPhase.Positioning
                  CommandIssued = false
                  ContactObserved = false
                  Replanned = false
                  ApproachSince = None
                  AuthorizedTick = None }

            MatchWorld.placeDeadBall world restart.Spot

            world.State <-
                { world.State with
                    Flow = MatchFlow.Restart restart }

            let keeperSide = MatchWorld.oppOf side
            let limit = int world.State.Tick + ticksOf 120.0
            let mutable guessY: float option = None
            let mutable kickedAt = -1
            let mutable outcome: string option = None
            let mutable ballY = 0.0
            let mutable ballZ = 0.0
            let mutable aimY = nan
            let mutable launchVz = nan

            // The ball's position one tick before each step: an exit is recorded after the ball has left the frame.
            let mutable beforeY = 0.0
            let mutable beforeZ = 0.0

            while outcome.IsNone && int session.World.State.Tick < limit do
                let target = session.World.State.Tick + 1<subtick>
                beforeY <- float session.World.State.Ball.Position.Y
                beforeZ <- float session.World.State.Ball.Position.Z

                match MatchSession.advanceTo target session with
                | Error error -> failwithf "penalty bench stopped: %A" error
                | Ok advance ->
                    for ev in advance.Events do
                        if outcome.IsNone then
                            match ev.Data with
                            | EventData.RestartCommandIssued(id, _) when id = plan.Id ->
                                match session.World.State.Ball.PendingStrike with
                                | Some pending ->
                                    aimY <-
                                        pending.Impulse.IntendedTarget
                                        |> Option.map (fun t -> float t.Y)
                                        |> Option.defaultValue nan

                                    launchVz <- float pending.Impulse.LinearVelocity.Z
                                | None -> ()

                                match (MatchWorld.team session.World keeperSide).PenaltyGuess with
                                | ValueSome guess -> guessY <- Some guess.Y
                                | ValueNone -> guessY <- None
                            | EventData.RestartCompleted id when id = plan.Id -> kickedAt <- int ev.Tick
                            | EventData.Goal(s, _, _, _) when kickedAt >= 0 && s = side ->
                                ballY <- float session.World.State.Ball.Position.Y
                                ballZ <- float session.World.State.Ball.Position.Z
                                outcome <- Some "scored"
                            | EventData.Save _ when kickedAt >= 0 ->
                                ballY <- float session.World.State.Ball.Position.Y
                                ballZ <- float session.World.State.Ball.Position.Z
                                outcome <- Some "saved"
                            | EventData.Woodwork(_, _, _wx, wy, wz) when kickedAt >= 0 ->
                                ballY <- float wy
                                ballZ <- float wz
                                outcome <- Some "woodwork"
                            | EventData.Shot(_, ShotResult.OffTarget, _, _, _sx, sy) when kickedAt >= 0 ->

                                ballY <- float sy
                                ballZ <- beforeZ
                                outcome <- Some "off"
                            | _ -> ()

                    if
                        outcome.IsNone
                        && kickedAt >= 0
                        && int session.World.State.Tick > kickedAt + ticksOf 4.0
                    then
                        ballY <- float session.World.State.Ball.Position.Y
                        ballZ <- float session.World.State.Ball.Position.Z
                        outcome <- Some "timeout"

            match outcome, guessY with
            | Some result, Some guess ->
                // A centre guess covers a ball within arm's reach of the keeper's body; a side guess covers the
                // ball that goes to that side.
                let right =
                    if guess = 0.0 then
                        abs ballY <= float ctx.Config.Keeper.ArmReach
                    else
                        sign ballY = sign guess

                Some
                    { Outcome = result
                      GuessRight = right
                      CrossY = ballY
                      CrossZ = ballZ
                      AimY = aimY
                      LaunchVz = launchVz }
            | Some result, None ->
                Some
                    { Outcome = result
                      GuessRight = false
                      CrossY = ballY
                      CrossZ = ballZ
                      AimY = aimY
                      LaunchVz = launchVz }
            | None, _ -> None

    /// Penalties kicked one at a time on corpus squads, from the award to the outcome.
    let penalties (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        let kicks = seedsOf n seedBase |> Array.Parallel.choose (benchKick cfg)
        let total = kicks.Length

        let count (pred: Kick -> bool) =
            kicks |> Array.filter pred |> Array.length

        let outcomeIs name (k: Kick) = k.Outcome = name
        let share (xs: int) = 100.0 * ratio xs total
        let rightKicks = kicks |> Array.filter _.GuessRight
        let wrongKicks = kicks |> Array.filter (fun k -> not k.GuessRight)

        let line (label: string) (ks: Kick array) =
            let k = ks.Length

            let p name =
                100.0 * ratio (ks |> Array.filter (outcomeIs name) |> Array.length) k

            printfn
                "  %-16s n %4d  scored %5.1f  saved %5.1f  off %5.1f  woodwork %5.1f  other %5.1f"
                label
                k
                (p "scored")
                (p "saved")
                (p "off")
                (p "woodwork")
                (p "timeout")

        printfn "penalty bench: %d kicks from %d seeds (seed base %d, keeper guess set at the order)" total n seedBase
        let scored = share (count (outcomeIs "scored"))
        let saved = share (count (outcomeIs "saved"))
        let offWood = share (count (fun k -> k.Outcome = "off" || k.Outcome = "woodwork"))
        printfn "  scored         %5.1f%%   band 72..80" scored
        printfn "  saved          %5.1f%%   band 15..22" saved
        printfn "  off target     %5.1f%%" (share (count (outcomeIs "off")))
        printfn "  woodwork       %5.1f%%" (share (count (outcomeIs "woodwork")))
        printfn "  off+woodwork   %5.1f%%   band 4..10" offWood
        printfn "  timeout/other  %5.1f%%" (share (count (outcomeIs "timeout")))
        printfn "  keeper guessed right %5.1f%%" (share rightKicks.Length)
        line "guessed right" rightKicks
        line "guessed wrong" wrongKicks

        let verdict ok = if ok then "PASS" else "FAIL"
        printfn ""

        let spread (name: string) (ks: Kick array) =
            if ks.Length > 0 then
                let ys = ks |> Array.map (fun k -> abs k.CrossY) |> Array.sort
                let zs = ks |> Array.map (fun k -> k.CrossZ) |> Array.sort

                let at (xs: float array) q =
                    xs[min (xs.Length - 1) (int (q * float xs.Length))]

                let wide = ks |> Array.filter (fun k -> abs k.CrossY > 3.55) |> Array.length
                let high = ks |> Array.filter (fun k -> k.CrossZ > 2.35) |> Array.length

                printfn
                    "  %-12s |y| median %.2f p90 %.2f  z median %.2f p90 %.2f (m)  beyond the posts %d%%  over the bar %d%%"
                    name
                    (at ys 0.5)
                    (at ys 0.9)
                    (at zs 0.5)
                    (at zs 0.9)
                    (100 * wide / ks.Length)
                    (100 * high / ks.Length)

        let aimed = kicks |> Array.filter (fun k -> not (Double.IsNaN k.AimY))

        if aimed.Length > 0 then
            let aimAbs = aimed |> Array.map (fun k -> abs k.AimY) |> Array.sort
            let vz = aimed |> Array.map _.LaunchVz |> Array.sort

            printfn
                "  aim |y| median %.2f p10 %.2f p90 %.2f; launch vz median %.2f p10 %.2f p90 %.2f"
                aimAbs[aimAbs.Length / 2]
                aimAbs[aimAbs.Length / 10]
                aimAbs[9 * aimAbs.Length / 10]
                vz[vz.Length / 2]
                vz[vz.Length / 10]
                vz[9 * vz.Length / 10]

        spread "scored" (kicks |> Array.filter (outcomeIs "scored"))
        spread "saved" (kicks |> Array.filter (outcomeIs "saved"))
        spread "off" (kicks |> Array.filter (outcomeIs "off"))
        spread "woodwork" (kicks |> Array.filter (outcomeIs "woodwork"))

        printfn ""
        printfn "  scored        %s" (verdict (scored >= 72.0 && scored <= 80.0))
        printfn "  saved         %s" (verdict (saved >= 15.0 && saved <= 22.0))
        printfn "  off+woodwork  %s" (verdict (offWood >= 4.0 && offWood <= 10.0))

    /// One shootout from a drawn knockout tie, put in place the way the reducer leaves it at full time:
    /// (kicks, scored, seconds the shootout took), or None when it stalled.
    let private benchShootout (cfg: BalanceConfig) (seed: uint64) : (int * int * float) option =
        let ctx =
            { SimulatorRunner.corpusContext cfg seed with
                TieResolution = MatchTieResolution.PenaltiesAfterRegulation }

        match Simulator.start Scheduler.systems ctx seed MatchRunMode.Fast with
        | Error error -> failwithf "shootout bench session rejected: %A" error
        | Ok session ->
            let world = session.World

            world.State <-
                { world.State with
                    Flow = MatchFlow.Shootout
                    Clock =
                        { world.State.Clock with
                            Phase = ClockPhase.FullTime } }

            let start = world.State.Tick
            let limit = start + 48000<subtick>

            while world.State.Flow <> MatchFlow.MatchEnded && world.State.Tick < limit do
                MatchSession.advanceTo (world.State.Tick + 400<subtick>) session |> ignore

            if world.State.Flow <> MatchFlow.MatchEnded then
                match world.State.Flow with
                | MatchFlow.Restart r ->
                    let v =
                        match r.Plan with
                        | Some plan -> (RestartRules.validate ctx world plan).Violations
                        | None -> []

                    printfn "STALL seed %d phase %A cause %A %A" seed r.Phase r.Cause v
                | other -> printfn "STALL seed %d flow %A inflight %A" seed other world.State.Shootout.InFlight

                None
            else
                let kicks =
                    session.Events
                    |> Seq.choose (fun ev ->
                        match ev.Data with
                        | EventData.ShootoutKick(_, _, scored) -> Some scored
                        | _ -> None)
                    |> Seq.toArray

                Some(kicks.Length, (kicks |> Array.filter id).Length, float (world.State.Tick - start) / 40.0)

    let shootouts (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        let runs = seedsOf n seedBase |> Array.Parallel.map (benchShootout cfg)
        let finished = runs |> Array.choose id
        let kicks = finished |> Array.sumBy (fun (k, _, _) -> k)
        let scored = finished |> Array.sumBy (fun (_, s, _) -> s)
        let seconds = finished |> Array.map (fun (_, _, t) -> t)
        printfn "shootout bench: %d shootouts (seed base %d), %d stalled" n seedBase (n - finished.Length)
        printfn "  kicks per shootout %5.1f" (ratio kicks finished.Length)
        printfn "  scored             %5.1f%%   band 60..85" (100.0 * ratio scored kicks)
        printfn "  minutes per shootout %4.1f" (Array.average seconds / 60.0)

    /// Where the players actually stand when each restart is struck, against the law of its kind: the planner checks
    /// the marks it hands out, this checks the positions the players reached. Half a metre is allowed, the margin a
    /// referee cannot see.
    let private benchLaws (cfg: BalanceConfig) (seed: uint64) =
        let ctx = SimulatorRunner.corpusContext cfg seed
        let tolerance = 0.5
        let distance = 9.15

        match Simulator.start Scheduler.systems ctx seed MatchRunMode.Fast with
        | Error error -> failwithf "law bench session rejected: %A" error
        | Ok session ->
            let world = session.World
            let plans = Dictionary<RestartId, RestartPlan>()
            let rows = ResizeArray<SetPieceKind * float * string>()

            while world.State.Flow <> MatchFlow.MatchEnded
                  && world.State.Tick < MatchSession.maxTicks do
                match MatchSession.advanceTo (world.State.Tick + 1<subtick>) session with
                | Error _ -> ()
                | Ok advance ->
                    for ev in advance.Events do
                        match ev.Data with
                        | EventData.RestartPlanned plan -> plans[plan.Id] <- plan
                        | EventData.RestartContact(id, taker, kind) when plans.ContainsKey id ->
                            let plan = plans[id]
                            let sx, sy = float plan.Spot.X, float plan.Spot.Y
                            let mutable worst = 0.0
                            let mutable rule = "-"
                            let mutable how = "-"
                            let mutable moving = 0.0

                            let breach amount (name: string) =
                                if amount > worst then
                                    worst <- amount
                                    rule <- name
                                    how <- "-"

                            for side in [ ClubSide.Home; ClubSide.Away ] do
                                let team = MatchWorld.team world side
                                let frame = team.Frame
                                let ownGoal = float (MatchMath.ownGoalX side)

                                for slot in MatchWorld.activeSlots frame do
                                    let pid = team.RosterIds[slot]
                                    let x, y = float (MatchWorld.posX frame slot), float (MatchWorld.posY frame slot)
                                    let fromSpot = sqrt ((x - sx) ** 2.0 + (y - sy) ** 2.0)
                                    let opponent = side <> plan.Side
                                    let keeper = team.GoalkeeperSlot = Some slot

                                    if pid <> taker then
                                        match kind with
                                        | SetPieceKind.Corner
                                        | SetPieceKind.FreeKick when opponent ->
                                            let before = worst
                                            breach (distance - fromSpot) "9.15 m"

                                            if worst > before then
                                                let vx, vy = float frame.VelX[slot], float frame.VelY[slot]
                                                moving <- ((x - sx) * vx + (y - sy) * vy) / max fromSpot 0.01
                                        | SetPieceKind.IndirectFreeKick when opponent ->
                                            // Law 13: defenders may stand on their own goal line between the posts.
                                            let onLine =
                                                abs (x - ownGoal) <= tolerance && abs y <= float Pitch.GoalHalfWidth

                                            if not onLine then
                                                let before = worst
                                                breach (distance - fromSpot) "9.15 m"

                                                if worst > before then
                                                    let vx, vy = float frame.VelX[slot], float frame.VelY[slot]
                                                    moving <- ((x - sx) * vx + (y - sy) * vy) / max fromSpot 0.01
                                        | SetPieceKind.GoalKick when opponent ->
                                            if Pitch.isInPenaltyArea side (x * 1.0<meter>) (y * 1.0<meter>) then
                                                breach
                                                    (min
                                                        (float Pitch.PenaltyAreaDepth - abs (x - ownGoal))
                                                        (float Pitch.PenaltyAreaHalfWidth - abs y))
                                                    "out of the area"
                                        | SetPieceKind.ThrowIn when opponent -> breach (2.0 - fromSpot) "2 m"
                                        | SetPieceKind.KickOff ->
                                            // Own half: on the side of the halfway line toward his own goal.
                                            let intoOther = -(x * float (sign ownGoal))
                                            breach intoOther "own half"

                                            if opponent then
                                                breach (distance - fromSpot) "centre circle"
                                        | SetPieceKind.Penalty when opponent && keeper ->
                                            breach (abs (x - ownGoal)) "keeper on the line"
                                        | SetPieceKind.Penalty ->
                                            if Pitch.isInPenaltyArea plan.Side (x * 1.0<meter>) (y * 1.0<meter>) then
                                                breach
                                                    (min
                                                        (float Pitch.PenaltyAreaDepth
                                                         - abs (x - float (MatchMath.goalX plan.Side)))
                                                        (float Pitch.PenaltyAreaHalfWidth - abs y))
                                                    "out of the area"

                                            breach (distance - fromSpot) "9.15 m"
                                        | SetPieceKind.DroppedBall -> breach (4.0 - fromSpot) "4 m"
                                        | _ -> ()

                            if worst > tolerance then
                                let since = float (int ev.Tick - int plan.AwardTick) / 40.0
                                let prep = float (RestartController.preparationOf cfg.SetPiece plan)
                                let cap = prep + float cfg.SetPiece.MaxSetupExtraSeconds

                                let bound = cap + float cfg.SetPiece.RestartLawfulMaxWait

                                how <-
                                    sprintf
                                        "%s %s"
                                        (if since >= bound - 0.05 then "at-bound"
                                         elif since >= cap - 0.05 then "past-setup"
                                         else "settled")
                                        (if moving > 0.3 then "retreating"
                                         elif moving < -0.3 then "approaching"
                                         else "standing")

                            rows.Add(kind, worst, rule + " | " + how)
                        | _ -> ()

            List.ofSeq rows

    /// Law compliance at the kick per kind: the share of restarts with nobody encroaching beyond half a metre.
    let laws (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        let rows = seedsOf n seedBase |> Array.Parallel.map (benchLaws cfg) |> List.concat
        printfn "law bench: %d matches (seed base %d), positions when each restart is struck" n seedBase
        printfn "%-20s %6s %9s %10s  %s" "kind" "n" "lawful%" "worst (m)" "most broken rule"

        for kind, group in
            rows
            |> List.groupBy (fun (k, _, _) -> k)
            |> List.sortBy (fun (k, _) -> string k) do
            let lawful = group |> List.filter (fun (_, w, _) -> w <= 0.5) |> List.length
            let worst = group |> List.map (fun (_, w, _) -> w) |> List.max

            let rule =
                group
                |> List.filter (fun (_, w, _) -> w > 0.5)
                |> List.countBy (fun (_, _, r) -> r)
                |> List.sortByDescending snd
                |> List.tryHead
                |> Option.map (fun (r, c) -> sprintf "%s (%d)" r c)
                |> Option.defaultValue "-"

            printfn
                "%-20s %6d %8.1f%% %10.2f  %s"
                (string kind)
                group.Length
                (100.0 * float lawful / float group.Length)
                (max 0.0 worst)
                rule

            // Each breach by how the referee came to allow it and what the nearest offender was doing.
            for how, count in
                group
                |> List.filter (fun (_, w, _) -> w > 0.5)
                |> List.countBy (fun (_, _, r) -> r)
                |> List.sortByDescending snd do
                printfn "%24s %4d  %s" "" count how

    /// Live flights by strike kind: how many rise above head height and how many someone goes up for. The aerial
    /// duel count depends on both, so this shows which of them is short.
    let private benchAerials (cfg: BalanceConfig) (seed: uint64) =
        let ctx = SimulatorRunner.corpusContext cfg seed

        match Simulator.start Scheduler.systems ctx seed MatchRunMode.Fast with
        | Error error -> failwithf "aerial bench session rejected: %A" error
        | Ok session ->
            let world = session.World

            let flights =
                System.Collections.Generic.Dictionary<ActionId, StrikeKind * float * bool>()

            while world.State.Flow <> MatchFlow.MatchEnded
                  && world.State.Tick < MatchSession.maxTicks do
                MatchSession.advanceTo (world.State.Tick + 1<subtick>) session |> ignore

                match world.State.Ball.Control, world.State.Ball.Impulse with
                | BallControl.Airborne, Some impulse when world.State.Flow = MatchFlow.Live ->
                    let z = float world.State.Ball.Position.Z

                    let claimed =
                        match world.AerialClaim with
                        | ValueSome claim -> claim.Flight = impulse.ActionId
                        | ValueNone -> false

                    match flights.TryGetValue impulse.ActionId with
                    | true, (kind, top, was) -> flights[impulse.ActionId] <- (kind, max top z, was || claimed)
                    | _ -> flights[impulse.ActionId] <- (impulse.StrikeKind, z, claimed)
                | _ -> ()

            let duels =
                session.Events
                |> Seq.filter (fun ev ->
                    match ev.Data with
                    | EventData.AerialDuel _ -> true
                    | _ -> false)
                |> Seq.length

            List.ofSeq flights.Values, duels

    let aerials (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        let runs = seedsOf n seedBase |> Array.Parallel.map (benchAerials cfg)
        let all = runs |> Array.toList |> List.collect fst
        let matches = float n

        printfn
            "aerial bench: %d matches (seed base %d), duels per match %.1f"
            n
            seedBase
            (float (Array.sumBy snd runs) / matches)

        printfn "%-22s %8s %8s %8s" "strike kind" "flights" "over 2m" "claimed"

        for kind, group in all |> List.groupBy (fun (k, _, _) -> k) do
            let high = group |> List.filter (fun (_, top, _) -> top > 2.0) |> List.length
            let claimed = group |> List.filter (fun (_, _, c) -> c) |> List.length

            printfn
                "%-22s %8.1f %8.1f %8.1f"
                (sprintf "%A" kind)
                (float group.Length / matches)
                (float high / matches)
                (float claimed / matches)
