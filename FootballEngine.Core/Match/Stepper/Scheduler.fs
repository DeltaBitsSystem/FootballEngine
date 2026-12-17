namespace FootballEngine.Core.Match

type SystemContext =
    { Ctx: MatchContext
      Clock: SimulationClock }

/// All systems share this signature. No system mutates anything outside World/EventBuffer.
/// No system reads global state. No system calls another system.
type SystemStep = SystemContext -> Rng -> World -> EventBuffer -> Rng

type Trigger =
    | EveryTick
    | EveryN of int<tickDelta>
    | EveryMinute of period: int<matchMin> * offset: int<matchMin>
    | OnEvent of EventFlags
    | OnEventOrEveryN of EventFlags * int<tickDelta>
    | OnTransitionOrGeometry of EventFlags
    | WhenLive of Trigger
    | WhenMovementAllowed of Trigger
    /// Goal pauses and VAR reviews: play is stopped but a scored ball still travels into the net.
    | WhenBallDead of Trigger
    /// A goal pause, its VAR review or a break between periods: no restart is being set up, so the players move on
    /// their own.
    | WhenPlayStopped of Trigger

/// Which half of the tick a system belongs to. Cognition reads the world as the tick began and writes only
/// what it owns; the body reads only what the latch handed it. The two halves can therefore run at once.
[<RequireQualifiedAccess>]
type SystemSide =
    | Cognition
    | Body

type SystemSpec =
    { Name: string
      Side: SystemSide
      Triggers: Trigger list
      Step: SystemStep }

/// What a compiled trigger tests once its flow gate has passed.
type TriggerKind =
    | Always = 0
    | EveryN = 1
    | EveryMinute = 2
    | OnEvent = 3
    | OnEventOrEveryN = 4
    /// The cadence comes from the defensive-transition config at run time, so Period is not fixed at compile time.
    | OnTransitionOrGeometry = 5

/// One flattened trigger: the nested When* gates are intersected into FlowMask (bit = MatchFlow case tag), so the
/// tick loop tests the flow with one AND and the leaf with one compare instead of walking a tree.
[<Struct>]
type CompiledTrigger =
    { FlowMask: int
      Kind: TriggerKind
      Flags: uint64
      Period: int
      Minutes: int<matchMin>
      Offset: int<matchMin> }

module FlowGate =
    let all = 0x7FF
    // Bit numbers are fixed by bitOf below; the three gates only name the flows the old When* wrappers allowed.
    let live = 1 <<< 1
    // Players keep moving through an injury stoppage, so those beside the fall walk clear of the body instead of
    // standing frozen on it until the restart.
    let movementAllowed = (1 <<< 1) ||| (1 <<< 4) ||| (1 <<< 5)
    // A decided shootout kick still travels into the net or away during the pause before the next.
    let ballDead = (1 <<< 2) ||| (1 <<< 3) ||| (1 <<< 9)
    // The shootout is left out: its players stand where the kick sequence puts them, between kicks as during them.
    let playStopped = (1 <<< 2) ||| (1 <<< 3) ||| (1 <<< 6) ||| (1 <<< 7) ||| (1 <<< 8)

    let bitOf (flow: MatchFlow) : int =
        match flow with
        | MatchFlow.PreMatch -> 1 <<< 0
        | MatchFlow.Live -> 1 <<< 1
        | MatchFlow.GoalPause _ -> 1 <<< 2
        | MatchFlow.VARReview _ -> 1 <<< 3
        | MatchFlow.InjuryPause _ -> 1 <<< 4
        | MatchFlow.Restart _ -> 1 <<< 5
        | MatchFlow.HalfTime _ -> 1 <<< 6
        | MatchFlow.ExtraTimeBreak _ -> 1 <<< 7
        | MatchFlow.FullTimeReview _ -> 1 <<< 8
        | MatchFlow.Shootout -> 1 <<< 9
        | MatchFlow.MatchEnded -> 1 <<< 10

/// Direct uncurried delegate so the tick loop invokes systems without allocating/currying per step.
type SystemStepFn = delegate of SystemContext * Rng * World * EventBuffer -> Rng

type CompiledSystem =
    {
        Name: string
        Side: SystemSide
        /// Keys the system's own random stream; derived from the name so adding or reordering systems does not
        /// reassign another system's numbers.
        StreamKey: uint64
        Triggers: CompiledTrigger[]
        PrimaryTrigger: CompiledTrigger
        HasPrimary: bool
        ExtraTriggers: CompiledTrigger[]
        Step: SystemStep
        StepFn: SystemStepFn
    }

/// Per-tick values the two half loops read. One instance lives as long as the schedule so the loop closures are
/// built once instead of every tick; the tick owner fills the fields before it runs either half.
[<AllowNullLiteral>]
type TickScratch(cognition: CompiledSystem[], body: CompiledSystem[]) =
    let mutable context: SystemContext = Unchecked.defaultof<SystemContext>
    let mutable world: World = Unchecked.defaultof<World>
    let mutable buffer: EventBuffer = Unchecked.defaultof<EventBuffer>
    let mutable seen: World = Unchecked.defaultof<World>
    let mutable cognitionBuffer: EventBuffer = Unchecked.defaultof<EventBuffer>
    let mutable stepKey = 0UL
    let mutable tick = 0
    let mutable playClock = PlayClock.ofSubTicks 0<subtick>
    let mutable flags = 0UL
    let mutable cadence = 1
    let mutable cognitionMask = 0UL

    let heavyCognitionMask =
        let mutable m = 0UL

        for i = 0 to cognition.Length - 1 do
            match cognition[i].Name with
            | "PlayerDeliberation"
            | "PlayerReflex"
            | "RestartPlanning" -> ()
            | _ -> m <- m ||| (1UL <<< i)

        m

    let restartPlanningBit =
        let mutable b = 0UL

        for i = 0 to cognition.Length - 1 do
            if cognition[i].Name = "RestartPlanning" then
                b <- b ||| (1UL <<< i)

        b

    let triggerMatches (flowBit: int) (t: CompiledTrigger) : bool =
        if t.FlowMask &&& flowBit <> 0 then
            match t.Kind with
            | TriggerKind.Always -> true
            | TriggerKind.EveryN -> tick % t.Period = 0
            | TriggerKind.EveryMinute ->
                PlayClock.value playClock % SimulationClock.minuteSubticks = 0<subtick>
                && PlayClock.toMatchMinute playClock % t.Minutes = t.Offset
            | TriggerKind.OnEvent -> flags &&& t.Flags <> 0UL
            | TriggerKind.OnEventOrEveryN -> flags &&& t.Flags <> 0UL || tick % t.Period = 0
            | _ -> flags &&& t.Flags <> 0UL || tick % cadence = 0
        else
            false

    let fires (flowBit: int) (spec: CompiledSystem) : bool =
        if spec.HasPrimary && triggerMatches flowBit spec.PrimaryTrigger then
            true
        else
            let extra = spec.ExtraTriggers
            let mutable index = 0
            let mutable matched = false

            while index < extra.Length && not matched do
                if triggerMatches flowBit extra[index] then
                    matched <- true

                index <- index + 1

            matched

    // Each half runs its systems in table order; within a half a system may read what an earlier one wrote.
    let runCognition () =
        let ctx = context
        let seenWorld = seen
        let events = cognitionBuffer
        let mutable pending = cognitionMask

        while pending <> 0UL do
            let i = System.Numerics.BitOperations.TrailingZeroCount pending
            pending <- pending &&& (pending - 1UL)
            let spec = cognition[i]

            spec.StepFn.Invoke(ctx, Rng.stream stepKey spec.StreamKey, seenWorld, events)
            |> ignore

    let runBody () =
        let ctx = context
        let live = world
        let events = buffer

        for i = 0 to body.Length - 1 do
            let spec = body[i]

            if fires (FlowGate.bitOf live.State.Flow) spec then
                spec.StepFn.Invoke(ctx, Rng.stream stepKey spec.StreamKey, live, events)
                |> ignore

    let cognitionAction: unit -> unit = runCognition
    let bodyAction: unit -> unit = runBody

    member _.PrepareCognition
        (simTick: int<subtick>, clock: PlayClock, eventFlags: uint64, transitionCadence: int, flowBit: int)
        : bool =
        tick <- int simTick
        playClock <- clock
        flags <- eventFlags
        cadence <- transitionCadence
        let mutable mask = 0UL

        for i = 0 to cognition.Length - 1 do
            if fires flowBit cognition[i] then
                mask <- mask ||| (1UL <<< i)

        cognitionMask <- mask
        mask <> 0UL

    member _.ShouldOffloadCognition(isRestartFlow: bool) : bool =
        (cognitionMask &&& heavyCognitionMask) <> 0UL
        || (isRestartFlow && (cognitionMask &&& restartPlanningBit) <> 0UL)

    member _.Begin
        (
            ctx: SystemContext,
            key: uint64,
            simTick: int<subtick>,
            clock: PlayClock,
            eventFlags: uint64,
            transitionCadence: int,
            liveWorld: World,
            liveBuffer: EventBuffer,
            seenWorld: World,
            seenBuffer: EventBuffer
        ) =
        context <- ctx
        stepKey <- key
        tick <- int simTick
        playClock <- clock
        flags <- eventFlags
        cadence <- transitionCadence
        world <- liveWorld
        buffer <- liveBuffer
        seen <- seenWorld
        cognitionBuffer <- seenBuffer

    /// Cognition has to run before the body on one thread and beside it on two; the caller picks the order.
    member _.CognitionAction = cognitionAction
    member _.BodyAction = bodyAction
    member _.RunCognition() = runCognition ()
    member _.RunBody() = runBody ()

[<Struct>]
type CompiledSchedule =
    { Systems: CompiledSystem[]
      Cognition: CompiledSystem[]
      Body: CompiledSystem[]
      Scratch: TickScratch }

module ScheduleCompiler =
    let private leaf mask kind flags period minutes offset =
        { FlowMask = mask
          Kind = kind
          Flags = flags
          Period = period
          Minutes = minutes
          Offset = offset }

    let rec private compileTrigger (mask: int) trigger : CompiledTrigger =
        match trigger with
        | Trigger.EveryTick -> leaf mask TriggerKind.Always 0UL 1 1<matchMin> 0<matchMin>
        | Trigger.EveryN period -> leaf mask TriggerKind.EveryN 0UL (int period) 1<matchMin> 0<matchMin>
        | Trigger.EveryMinute(period, offset) -> leaf mask TriggerKind.EveryMinute 0UL 1 period offset
        | Trigger.OnEvent flags -> leaf mask TriggerKind.OnEvent flags.Bits 1 1<matchMin> 0<matchMin>
        | Trigger.OnEventOrEveryN(flags, period) ->
            leaf mask TriggerKind.OnEventOrEveryN flags.Bits (int period) 1<matchMin> 0<matchMin>
        | Trigger.OnTransitionOrGeometry flags ->
            leaf mask TriggerKind.OnTransitionOrGeometry flags.Bits 1 1<matchMin> 0<matchMin>
        | Trigger.WhenLive nested -> compileTrigger (mask &&& FlowGate.live) nested
        | Trigger.WhenMovementAllowed nested -> compileTrigger (mask &&& FlowGate.movementAllowed) nested
        | Trigger.WhenBallDead nested -> compileTrigger (mask &&& FlowGate.ballDead) nested
        | Trigger.WhenPlayStopped nested -> compileTrigger (mask &&& FlowGate.playStopped) nested

    /// Compilation is cold; the tick loop receives only arrays and precomputed
    /// trigger values.
    let compile (systems: SystemSpec list) : CompiledSchedule =
        let compiled =
            systems
            |> List.map (fun system ->
                let triggers =
                    system.Triggers |> List.map (compileTrigger FlowGate.all) |> Array.ofList

                let hasPrimary = triggers.Length > 0

                let primary =
                    if hasPrimary then
                        triggers[0]
                    else
                        Unchecked.defaultof<CompiledTrigger>

                let extra = if triggers.Length > 1 then triggers[1..] else [||]
                let step = system.Step

                { Name = system.Name
                  Side = system.Side
                  StreamKey = Rng.keyOf system.Name
                  Triggers = triggers
                  PrimaryTrigger = primary
                  HasPrimary = hasPrimary
                  ExtraTriggers = extra
                  Step = step
                  StepFn = SystemStepFn(fun ctx rng world buf -> step ctx rng world buf) })
            |> Array.ofList

        let cognition =
            compiled |> Array.filter (fun system -> system.Side = SystemSide.Cognition)

        let body = compiled |> Array.filter (fun system -> system.Side = SystemSide.Body)

        { Systems = compiled
          Cognition = cognition
          Body = body
          Scratch = TickScratch(cognition, body) }
