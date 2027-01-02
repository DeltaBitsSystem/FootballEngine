namespace FootballEngine

open System
open System.Threading
open FootballEngine.Core.Match
open FootballEngine.LiveMatch
open FootballEngine.Settings

/// Viewer pacing: decides when the match is shown in real time and when it is fast-forwarded. It reads what the
/// runtime already knows after an advance and never feeds anything back into the simulation, so no value here is
/// simulation balance.
module KeyMoments =

    type Pace =
        | Cruise
        | Watch

    /// Watching continues this long after the last highlight event so the finish and reaction are seen cleanly.
    let watchHoldSeconds = 3

    /// How far ahead the director reads the forecast, giving every shot, save, woodwork and goal a full build-up.
    let lookAheadSeconds = 5

    /// A goal stops the match only after the finish and the celebration have been seen.
    let goalStopDelaySeconds = 4

    /// A tiring player is a signal for the manager, not an emergency; below this the choice of a substitution is open.
    /// It is the condition at which the match reports him, so the rival coach never learns it before the manager. A
    /// fresh starter ends a match near 0.74, so this points at who arrived tired or ran more than the rest.
    let tiredCondition = BalanceConfig.defaultConfig.Movement.FatigueSignalCondition

    /// A whole side tires within a few minutes; one stop per player would turn the last half hour into a list of
    /// interruptions, so the next name waits until the manager has had time to act on the last one.
    let tiredAlertSpacingSeconds = 600

    type OnPitchPlayer =
        {
            Id: PlayerId
            Name: string
            /// 0.0 exhausted .. 1.0 fresh.
            Condition: float
        }

    type PendingRestart =
        {
            Kind: SetPieceKind
            Side: ClubSide
            X: float
            Y: float
            /// False while the taker and the players are still getting into place; the restart is then not yet a chance.
            Authorized: bool
            /// The earliest tick the restart can be authorized: its award plus the kind's preparation time.
            DueTick: int<subtick>
        }

    /// What the runtime knows after one advance.
    type SliceInput =
        {
            Tick: int<subtick>
            SubticksPerSecond: int
            Events: MatchEvent[]
            BallX: float
            BallY: float
            /// Ball velocity over the ground, m/s: it tells a clearance leaving the box from a ball dropping into it.
            BallVX: float
            BallVY: float
            Possession: ClubSide option
            HomeAttacksPositiveX: bool
            PendingRestart: PendingRestart option
            /// Events the match will produce in the next `lookAheadSeconds`, read from a forecast copy of it.
            Upcoming: MatchEvent[]
            /// False during goal pauses, reviews and other flow states where a loose ball is not play.
            InPlay: bool
            UserSide: ClubSide
            UserPlayers: OnPitchPlayer list
            IsUserPlayer: PlayerId -> bool
            NameOf: PlayerId -> string
        }

    type Director =
        {
            Pace: Pace
            WatchUntilTick: int<subtick>
            TiredAlerted: Set<int>
            /// The next tiring player is not announced before this tick.
            NextTiredAlert: int<subtick>
            /// Reasons waiting to be shown, with the tick from which they may stop the match.
            Queue: (int<subtick> * KeyMomentReason) list
        }

    let init: Director =
        { Pace = Watch
          WatchUntilTick = 0<subtick>
          TiredAlerted = Set.empty
          NextTiredAlert = 0<subtick>
          Queue = [] }

    /// Reads the slice's facts off the world. Attack direction is fixed (home attacks +X for the whole match), so
    /// it is a constant of the pitch rather than something read per half.
    let inputOf
        (world: World)
        (userSide: ClubSide)
        (nameOf: PlayerId -> string)
        (events: MatchEvent[])
        (tick: int<subtick>)
        : SliceInput =
        let team = if userSide = ClubSide.Home then world.Home else world.Away
        let frame = team.Frame

        let userPlayers =
            [ for slot in 0 .. team.RosterIds.Length - 1 do
                  if MatchWorld.isActiveSlot frame.Occupancy[slot] then
                      let id = team.RosterIds[slot]

                      yield
                          { Id = id
                            Name = nameOf id
                            Condition = float frame.Condition[slot] } ]

        let ball = world.State.Ball

        { Tick = tick
          SubticksPerSecond = SimulationClock.defaultClock.SubTicksPerSecond
          Events = events
          BallX = float ball.Position.X
          BallY = float ball.Position.Y
          BallVX = float ball.Position.Vx
          BallVY = float ball.Position.Vy
          Possession =
            match ball.Control with
            | Controlled(side, _)
            | Receiving(side, _, _) -> Some side
            | _ -> None
          HomeAttacksPositiveX = true
          PendingRestart =
            match world.State.Flow with
            | MatchFlow.Restart restart ->
                Some
                    { Kind = restart.Kind
                      Side = restart.Side
                      X = float restart.Spot.X
                      Y = float restart.Spot.Y
                      Authorized =
                        match restart.Phase with
                        | RestartPhase.Awarded
                        | RestartPhase.Positioning -> false
                        | RestartPhase.Authorized
                        | RestartPhase.AwaitingContact
                        | RestartPhase.Completed -> true
                      DueTick =
                        match restart.Plan with
                        | Some plan ->
                            let preparation =
                                RestartController.preparationOf BalanceConfig.defaultConfig.SetPiece plan

                            restart.AwardTick
                            + int (round (float preparation * float SimulationClock.defaultClock.SubTicksPerSecond))
                              * 1<subtick>
                        | None -> restart.AwardTick }
            | _ -> None
          Upcoming = [||]
          InPlay = (world.State.Flow = MatchFlow.Live)
          UserSide = userSide
          UserPlayers = userPlayers
          IsUserPlayer = fun id -> Array.contains id team.RosterIds
          NameOf = nameOf }

    let private priority reason =
        match reason with
        | GoalScored _ -> 0
        | RedCardShown _ -> 1
        | RivalChange _
        | RivalShift _
        | RivalAnswer _ -> 2
        | DefenderBeatenOften _
        | PlayerTiring _ -> 3

    let private idOf (PlayerId id) = id

    let isPlayEvent (event: MatchEvent) =
        match event.Data with
        | EventData.Shot _
        | EventData.Save _
        | EventData.Woodwork _
        | EventData.Goal _
        | EventData.VARDecision VARResult.GoalOverturned
        | EventData.RedCardIssued _
        | EventData.SetPiece(SetPieceKind.Penalty, _)
        | EventData.SetPieceAt(SetPieceKind.Penalty, _, _, _) -> true
        | _ -> false

    let isGoalEvent (event: MatchEvent) =
        match event.Data with
        | EventData.Goal _
        // Skipping it would take a goal off the scoreboard with no word of why.
        | EventData.VARDecision VARResult.GoalOverturned
        | EventData.SetPiece(SetPieceKind.Penalty, _)
        | EventData.SetPieceAt(SetPieceKind.Penalty, _, _, _) -> true
        | _ -> false

    let isJumpTrigger (filter: HighlightFilter) (userSide: ClubSide) (event: MatchEvent) =
        match filter with
        | HighlightFilter.All -> true
        | HighlightFilter.GoalsOnly ->
            isGoalEvent event
            || match event.Data with
               | EventData.HalfTime
               | EventData.FullTime -> true
               | _ -> false
        | HighlightFilter.KeyMoments ->
            isPlayEvent event
            || match event.Data with
               | EventData.HalfTime
               | EventData.FullTime
               | EventData.SubstitutionApplied _ -> true
               | EventData.ManagerShift(side, shift) when side <> userSide && shift <> ManagerShift.BackToPlan -> true
               | EventData.ManagerAnswer(side, _, _) -> side <> userSide
               | EventData.DefenderBeaten(side, _, _) -> side = userSide
               | _ -> false

    /// True when the coach of `side` said in this slice what his instruction was for.
    let private explained (input: SliceInput) (side: ClubSide) =
        input.Events
        |> Array.exists (fun event ->
            match event.Data with
            | EventData.ManagerShift(s, _)
            | EventData.ManagerAnswer(s, _, _) -> s = side
            | _ -> false)

    let private reasonOf (input: SliceInput) (event: MatchEvent) : (int<subtick> * KeyMomentReason) option =
        let after seconds =
            event.Tick + seconds * input.SubticksPerSecond * 1<subtick>

        match event.Data with
        | EventData.Goal(side, _, _, _) -> Some(after goalStopDelaySeconds, GoalScored(side = input.UserSide))
        | EventData.RedCardIssued player ->
            Some(event.Tick, RedCardShown(input.NameOf player, input.IsUserPlayer player))
        | EventData.SubstitutionApplied(outgoing, incoming) when not (input.IsUserPlayer outgoing) ->
            Some(event.Tick, RivalChange $"{input.NameOf outgoing} → {input.NameOf incoming}")
        // Going back to the base plan undoes a move the viewer already stopped for; a second stop to say "he is
        // back" is noise, and the instruction change that carries it is dropped below for the same reason.
        | EventData.ManagerShift(_, ManagerShift.BackToPlan) -> None
        | EventData.ManagerShift(side, shift) when side <> input.UserSide -> Some(event.Tick, RivalShift shift)
        | EventData.ManagerAnswer(side, answer, target) when side <> input.UserSide ->
            Some(event.Tick, RivalAnswer(answer, target |> Option.map input.NameOf |> Option.defaultValue ""))
        | EventData.DefenderBeaten(side, player, times) when side = input.UserSide ->
            Some(event.Tick, DefenderBeatenOften(input.NameOf player, times))
        // Every rival move emits a TeamInstruction on the same tick as its shift or answer; that is the stop and
        // says what he did, so only an instruction change without one (a scripted or legacy change) stops on its own.
        // The user's own changes never reach here because they are the manager's own doing.
        | EventData.TeamInstruction side when side <> input.UserSide ->
            if explained input side then
                None
            else
                Some(event.Tick, RivalChange "")
        | _ -> None

    /// `All` is the full-match option: it never fast-forwards and never stops, so the manager sees every minute.
    let step (mode: HighlightFilter) (input: SliceInput) (director: Director) : Director * KeyMomentReason option =
        match mode with
        | HighlightFilter.All ->
            { director with
                Pace = Watch
                Queue = [] },
            None
        | HighlightFilter.KeyMoments
        | HighlightFilter.GoalsOnly ->
            let isHighlight =
                match mode with
                | HighlightFilter.GoalsOnly -> isGoalEvent
                | _ -> isPlayEvent

            let watching =
                (input.Events |> Array.exists isHighlight)
                || (input.Upcoming |> Array.exists isHighlight)

            let watchUntil =
                if watching then
                    max director.WatchUntilTick (input.Tick + watchHoldSeconds * input.SubticksPerSecond * 1<subtick>)
                else
                    director.WatchUntilTick

            let admitted reason =
                match mode, reason with
                | HighlightFilter.GoalsOnly, GoalScored _ -> true
                | HighlightFilter.GoalsOnly, _ -> false
                | _ -> true

            let fromEvents =
                input.Events
                |> Array.choose (reasonOf input)
                |> Array.filter (fun (_, reason) -> admitted reason)
                |> List.ofArray

            // Marked on queueing, not on showing, so a tiring player is announced once even if a goal goes first.
            let tiring =
                if input.Tick >= director.NextTiredAlert && admitted (PlayerTiring("", 0)) then
                    input.UserPlayers
                    |> List.filter (fun (p: OnPitchPlayer) ->
                        p.Condition < tiredCondition && not (director.TiredAlerted.Contains(idOf p.Id)))
                    |> List.sortBy _.Condition
                    |> List.truncate 1
                else
                    []

            let tiredAlerted =
                tiring
                |> List.fold (fun (set: Set<int>) (p: OnPitchPlayer) -> set.Add(idOf p.Id)) director.TiredAlerted

            let queued =
                director.Queue
                @ fromEvents
                @ (tiring
                   |> List.map (fun p -> input.Tick, PlayerTiring(p.Name, int (p.Condition * 100.0))))

            let ready, waiting =
                queued |> List.partition (fun (readyAt, _) -> readyAt <= input.Tick)

            let stop =
                match ready with
                | [] -> None
                | _ -> Some(ready |> List.minBy (fun (readyAt, reason) -> priority reason, readyAt))

            let leftover =
                match stop with
                | Some chosen ->
                    waiting
                    @ (ready |> List.filter (fun item -> not (obj.ReferenceEquals(item, chosen))))
                | None -> waiting

            // A stop still to come belongs to the play on screen; cutting away first would announce a goal over
            // another move.
            { Pace =
                if input.Tick < watchUntil || not leftover.IsEmpty then
                    Watch
                else
                    Cruise
              WatchUntilTick = watchUntil
              TiredAlerted = tiredAlerted
              NextTiredAlert =
                if tiring.IsEmpty then
                    director.NextTiredAlert
                else
                    input.Tick + input.SubticksPerSecond * tiredAlertSpacingSeconds * 1<subtick>
              Queue = leftover },
            stop |> Option.map snd

/// What the scout knows about the next moment worth stopping the jump for.
[<RequireQualifiedAccess>]
type NextMoment =
    /// Not found yet; the match goes on being watched meanwhile.
    | Searching
    /// So close that a jump would skip nothing.
    | Near
    | JumpTo of int<subtick>

/// Plays a copy of the match ahead of the one being shown, on a thread of its own, so the next moment is known before
/// it is asked for and looking for it never holds the picture. The engine is deterministic, so a copy given the same
/// commands produces exactly the events the shown match will; a new command makes the copy stale, and it starts again
/// from the kickoff. It never touches the shown session, so the sporting record is the same with or without it.
[<Sealed>]
type KeyMomentScout(systems: SystemSpec list, input: MatchInput, userSide: ClubSide) =
    let lead =
        KeyMoments.lookAheadSeconds
        * SimulationClock.defaultClock.SubTicksPerSecond
        * 1<subtick>

    /// A shorter jump is not worth the cut.
    let minimumJump = 120<subtick>
    /// Twenty minutes: a stretch this quiet is jumped even with nothing in sight.
    let horizon = 48000<subtick>
    /// Ten seconds of play between two looks at what was asked.
    let stride = 400<subtick>

    // Everything mutable here is read and written under `gate`; the copy itself belongs to the thread.
    let gate = obj ()
    let mutable thread: Thread option = None
    let mutable disposed = false
    let mutable failed = false
    let mutable filter = HighlightFilter.All
    let mutable commands: MatchCommand list = []
    let mutable generation = 0
    let mutable now = 0<subtick>
    let mutable reached = -1<subtick>
    let mutable ended = false
    /// Events after `now`, in order.
    let ahead = ResizeArray<MatchEvent>()
    /// Strides, by their last tick, in which the play stops for a break or for good.
    let breaks = ResizeArray<int<subtick>>()

    /// Where to land for the next moment after `now`.
    let nextLanding () =
        let moment =
            ahead
            |> Seq.tryFind (fun event -> event.Tick > now && KeyMoments.isJumpTrigger filter userSide event)
            |> Option.map (fun event -> event.Tick - lead)

        // The stride says that the break is in it, not where, so the landing is at its start.
        let pause =
            breaks
            |> Seq.tryFind (fun tick -> tick > now)
            |> Option.map (fun tick -> tick - stride)

        match moment, pause with
        | Some moment, Some pause -> Some(min moment pause)
        | found, None
        | None, found -> found

    let hasWork () =
        filter <> HighlightFilter.All
        && not failed
        && not ended
        && (reached < now + lead || (reached < now + horizon && (nextLanding ()).IsNone))

    let startCopy (orders: MatchCommand list) =
        MatchSession.create systems input MatchRunMode.Fast
        |> Result.bind (fun copy ->
            orders
            |> List.fold (fun state order -> state |> Result.bind (fun () -> MatchSession.receive order copy)) (Ok())
            |> Result.map (fun () -> copy))

    let advance (copy: MatchSession) (owner: int) =
        let before = copy.World.State.Flow
        let known = copy.Events.Count

        let result =
            MatchSession.advanceSilentlyTo (min MatchSession.maxTicks (copy.World.State.Tick + stride)) copy

        let flow = copy.World.State.Flow
        let tick = copy.World.State.Tick

        lock gate (fun () ->
            if owner = generation then
                match result with
                | Error _ -> failed <- true
                | Ok _ ->
                    for index in known .. copy.Events.Count - 1 do
                        if copy.Events[index].Tick > now then
                            ahead.Add copy.Events[index]

                    match before, flow with
                    | MatchFlow.HalfTime _, MatchFlow.HalfTime _
                    | MatchFlow.ExtraTimeBreak _, MatchFlow.ExtraTimeBreak _ -> ()
                    | _, MatchFlow.HalfTime _
                    | _, MatchFlow.ExtraTimeBreak _
                    | _, MatchFlow.MatchEnded -> breaks.Add tick
                    | _ -> ()

                    ended <- flow = MatchFlow.MatchEnded || tick >= MatchSession.maxTicks
                    reached <- tick

                Monitor.PulseAll gate)

    let run () =
        let mutable copy: MatchSession option = None
        let mutable copyOf = -1
        let mutable alive = true

        while alive do
            let order =
                lock gate (fun () ->
                    while not disposed && not (hasWork ()) do
                        Monitor.Wait gate |> ignore

                    if disposed then None else Some(generation, commands))

            match order with
            | None -> alive <- false
            | Some(owner, orders) ->
                let refuse () =
                    lock gate (fun () ->
                        failed <- true
                        Monitor.PulseAll gate)

                try
                    if copyOf <> owner then
                        copy <- startCopy orders |> Result.toOption
                        copyOf <- owner

                    match copy with
                    | Some copy -> advance copy owner
                    | None -> refuse ()
                with _ ->
                    // Without a scout the match is watched from end to end, which is no reason to stop it.
                    refuse ()

    /// Tells the scout where the shown match is. Called after every stretch of it.
    member _.Follow(live: MatchSession, highlights: HighlightFilter) =
        lock gate (fun () ->
            now <- live.World.State.Tick
            filter <- highlights

            if not (obj.ReferenceEquals(commands, live.Commands)) then
                commands <- live.Commands
                generation <- generation + 1
                reached <- -1<subtick>
                ended <- false
                ahead.Clear()
                breaks.Clear()
            else
                ahead.RemoveAll(fun event -> event.Tick <= now) |> ignore
                breaks.RemoveAll(fun tick -> tick <= now) |> ignore

            if thread.IsNone && filter <> HighlightFilter.All then
                let worker =
                    Thread(run, IsBackground = true, Name = "Key moments", Priority = ThreadPriority.BelowNormal)

                thread <- Some worker
                worker.Start()

            Monitor.PulseAll gate)

    /// The events the shown match will produce in the next `lookAheadSeconds`, as far as they are known.
    member _.Upcoming: MatchEvent[] =
        lock gate (fun () -> ahead |> Seq.takeWhile (fun event -> event.Tick <= now + lead) |> Seq.toArray)

    /// The next tick worth landing at: a few seconds before a highlight or a break.
    member _.Next: NextMoment =
        lock gate (fun () ->
            let landing =
                match nextLanding () with
                | Some tick -> Some tick
                | None when reached >= now + horizon -> Some(reached - lead)
                | None -> None

            match landing with
            | Some tick when tick - now >= minimumJump -> NextMoment.JumpTo tick
            | Some _ -> NextMoment.Near
            | None when failed || ended -> NextMoment.Near
            | None -> NextMoment.Searching)

    /// Waits until everything that can be known from here is known.
    member _.Settle() =
        lock gate (fun () ->
            while hasWork () && not disposed do
                Monitor.Wait gate |> ignore)

    interface IDisposable with
        member _.Dispose() =
            lock gate (fun () ->
                disposed <- true
                Monitor.PulseAll gate)
