namespace FootballEngine.Core.Match

/// The one exchange between cognition and the body, at the start of every tick. The body's verdict on the
/// intention it followed goes back to cognition, then what cognition decided on the previous tick goes to the
/// body. Neither side touches the other's state outside this step, so they can run side by side.
module CognitionLatch =

    let private returnExits (frame: TeamFrame) =
        let intent, steered = frame.Intent, frame.SteerIntent

        for slot = 0 to frame.SlotCount - 1 do
            let exit = frame.SteerExit.[slot]

            if exit <> ExitTrigger.None then
                frame.SteerExit.[slot] <- ExitTrigger.None

                // A verdict on an intention cognition has since replaced would close the new one unfinished.
                if
                    intent.Kind.[slot] = steered.Kind.[slot]
                    && intent.TargetX.[slot] = steered.TargetX.[slot]
                    && intent.TargetY.[slot] = steered.TargetY.[slot]
                    && intent.CommittedUntil.[slot] = steered.CommittedUntil.[slot]
                then
                    intent.Phase.[slot] <- IntentPhase.Completed
                    intent.ExitTrigger.[slot] <- exit

    /// Events that change what every man on the pitch should be doing: each takes them in after his own latency.
    let salientEvents =
        [ EventKind.PossessionGained
          EventKind.PossessionLost
          EventKind.BallLoose
          EventKind.Interception
          EventKind.PassLaunched
          EventKind.ShotLaunched
          EventKind.Tackle
          EventKind.Save ]
        |> List.fold (fun flags kind -> EventFlags.union flags (EventFlags.ofKind kind)) { Bits = 0UL }

    let private adopt (team: TeamWorld) (slot: int) =
        let frame = team.Frame
        let source, copy = frame.Intent, frame.SteerIntent
        copy.Kind.[slot] <- source.Kind.[slot]
        copy.TargetX.[slot] <- source.TargetX.[slot]
        copy.TargetY.[slot] <- source.TargetY.[slot]
        copy.Phase.[slot] <- source.Phase.[slot]
        copy.CommittedUntil.[slot] <- source.CommittedUntil.[slot]
        frame.SteerShapeX.[slot] <- team.Shape.TargetsX.[slot]
        frame.SteerShapeY.[slot] <- team.Shape.TargetsY.[slot]

        frame.SteerMarks.[slot] <-
            if frame.DefensiveRoles.[slot] = DefensiveRole.Marker then
                team.Shape.Marks.[slot]
            else
                -1

    /// The body takes what cognition decided, man by man. In live play a man still reacting to an event keeps the
    /// plan he had before it, and between events he takes in the play only on his own looks; a dead ball is
    /// arranged by the laws, not read, so every man follows his plan at once.
    let private latch
        (ctx: MatchContext)
        (perSecond: int)
        (world: World)
        (live: bool)
        (salient: bool)
        (side: ClubSide)
        (team: TeamWorld)
        =
        let tick = world.State.Tick
        let frame = team.Frame
        returnExits frame
        System.Array.Copy(frame.Cognitive, frame.SteerCognitive, frame.SteerCognitive.Length)
        System.Array.Copy(frame.LaneClear, frame.SteerLaneClear, frame.SteerLaneClear.Length)
        let reactAt = frame.ReactAt

        if not live then
            System.Array.Clear reactAt
            let source, copy = frame.Intent, frame.SteerIntent
            System.Array.Copy(source.Kind, copy.Kind, source.Kind.Length)
            System.Array.Copy(source.TargetX, copy.TargetX, source.TargetX.Length)
            System.Array.Copy(source.TargetY, copy.TargetY, source.TargetY.Length)
            System.Array.Copy(source.Phase, copy.Phase, source.Phase.Length)
            System.Array.Copy(source.CommittedUntil, copy.CommittedUntil, source.CommittedUntil.Length)
            System.Array.Copy(team.Shape.TargetsX, frame.SteerShapeX, frame.SteerShapeX.Length)
            System.Array.Copy(team.Shape.TargetsY, frame.SteerShapeY, frame.SteerShapeY.Length)

            for slot = 0 to frame.SlotCount - 1 do
                frame.SteerMarks.[slot] <-
                    if frame.DefensiveRoles.[slot] = DefensiveRole.Marker then
                        team.Shape.Marks.[slot]
                    else
                        -1
        else
            let cfg = ctx.Config.Agency
            let perSecond = float perSecond
            let ball = world.State.Ball.Position
            let bx = float ball.X
            let by = float ball.Y
            let eventKey = uint64 (int tick)

            let active = MatchWorld.activeSlots frame
            let owners = frame.AttentionOwner
            let countdown = frame.AttentionPhase
            let roles = frame.SlotRoles

            for index = 0 to active.Length - 1 do
                let slot = active.[index]
                let owner = Agency.ownerKey team.RosterIds.[slot]
                // A man new to the slot has no plan of his own yet: his body takes the current one at once.
                let arrived = owners.[slot] <> owner

                if arrived then
                    let profile = MatchWorld.profileOf ctx side slot
                    let period = Agency.attentionPeriod cfg profile
                    owners.[slot] <- owner
                    frame.AttentionPeriod.[slot] <- period
                    countdown.[slot] <- Agency.attentionPhase period profile

                if salient && reactAt.[slot] <= tick then
                    let profile = MatchWorld.profileOf ctx side slot

                    let seconds =
                        Agency.latency
                            cfg
                            profile
                            (float frame.PosX.[slot])
                            (float frame.PosY.[slot])
                            (float frame.BodyFacing.[slot])
                            (float frame.Cognitive.[slot])
                            bx
                            by
                            eventKey

                    reactAt.[slot] <- tick + max 1 (int (round (seconds * perSecond))) * 1<subtick>

                // His own countdown to his next look at the play: a team never refreshes as one.
                let left = countdown.[slot] - 1
                let looks = left <= 0
                countdown.[slot] <- if looks then frame.AttentionPeriod.[slot] else left

                if
                    arrived
                    || tick >= reactAt.[slot] && (looks || roles.[slot] = SlotRole.Goalkeeper)
                then
                    adopt team slot

        // A newer proposal replaces the one the body had not executed yet, as a fresh decision always has.
        if team.Proposals.Count > 0 then
            for KeyValue(slot, action) in team.Proposals do
                team.PendingActions[slot] <- action

            team.Proposals.Clear()

        let mutable pending = 0UL

        for KeyValue(slot, action) in team.PendingActions do
            if action.ExpiresAt >= tick && slot < 64 then
                pending <- pending ||| (1UL <<< slot)

        let inTransition =
            match team.Defense.Episode with
            | Some episode -> episode.EndedAt.IsNone
            | None -> false

        team.Latched <-
            { OurPhase = team.Blackboard.OurPhase
              InTransition = inTransition
              Tempo = team.Tactics.Tempo
              PendingSlots = pending }

    let latchAll (ctx: MatchContext) (perSecond: int) (world: World) (flags: EventFlags) =
        let live = world.State.Flow = MatchFlow.Live
        let salient = flags.Bits &&& salientEvents.Bits <> 0UL
        latch ctx perSecond world live salient ClubSide.Home world.Home
        latch ctx perSecond world live salient ClubSide.Away world.Away

    /// The barrier as a step, for tests that drive systems one at a time.
    let step: SystemStep =
        fun ctx rng world buffer ->
            latchAll ctx.Ctx ctx.Clock.SubTicksPerSecond world buffer.Flags
            rng
