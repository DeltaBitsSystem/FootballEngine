namespace FootballEngine.Core.Match

open FootballEngine

/// A defender reads a shot or a cross after his reaction time and, if its path passes low and within a leg's reach of
/// him, throws a boot to where it will be. The boot is a surface ContactDynamics resolves like any other, so whether
/// the block holds, deflects the ball wide or misses comes from geometry and timing rather than a block roll.
module ShotBlock =

    [<Struct>]
    type private Approach =
        { Slot: int
          Seconds: float
          X: float
          Y: float
          Z: float
          Distance: float }

    let private blockable (impulse: BallImpulse) =
        match impulse.StrikeKind with
        | StrikeKind.Shot
        | StrikeKind.Cross -> impulse.ExecutionContext <> ExecutionContext.SetPiece SetPieceKind.Penalty
        | _ -> false

    /// The first defender the ball passes within reach of, low enough for a leg, once he has read the strike; the
    /// boot goes to the point of the ball's closest approach to him.
    let private firstApproach (ctx: SystemContext) (world: World) (side: ClubSide) sinceStrike : Approach voption =
        let team = MatchWorld.team world side
        let frame = team.Frame
        let cfg = ctx.Ctx.Config.ContactAction
        let ballCfg = ctx.Ctx.Config.Ball
        let ball = world.State.Ball
        let radius = float ball.Radius
        let dt = float (SimulationClock.dt ctx.Clock)
        let tick = world.State.Tick
        let reach = float cfg.BlockReach
        let lookahead = float cfg.BlockLookahead

        let reactionOf slot =
            let profile = MatchWorld.profileOf ctx.Ctx side slot

            float cfg.BlockReactionBase
            - float cfg.BlockReactionSkill * float profile.Anticipation / 100.0

        let distanceTo slot x y =
            let dx = x - float (MatchWorld.posX frame slot)
            let dy = y - float (MatchWorld.posY frame slot)
            sqrt (dx * dx + dy * dy)

        let mutable state = BallDynamics.motionOf ball
        let mutable elapsed = 0.0
        let mutable found = ValueNone

        let gkSlot =
            match team.GoalkeeperSlot with
            | Some s -> s
            | None -> -1

        let blockHeight = float cfg.BlockHeight
        let reachSq = reach * reach

        while found.IsNone && elapsed < lookahead do
            BallDynamics.advance ballCfg dt tick &state |> ignore
            elapsed <- elapsed + dt

            if state.Z + radius <= blockHeight then
                for slot in 0 .. frame.SlotCount - 1 do
                    if
                        found.IsNone
                        && MatchWorld.isActive frame slot
                        && slot <> gkSlot
                        && sinceStrike + elapsed >= reactionOf slot
                    then
                        let dx = state.X - float (MatchWorld.posX frame slot)
                        let dy = state.Y - float (MatchWorld.posY frame slot)
                        let d2 = dx * dx + dy * dy

                        if d2 <= reachSq then
                            found <-
                                ValueSome
                                    { Slot = slot
                                      Seconds = elapsed
                                      X = state.X
                                      Y = state.Y
                                      Z = state.Z + radius
                                      Distance = sqrt d2 }

        // The ball entered his reach at the edge; he meets it where it passes nearest him, while it is still low.
        match found with
        | ValueSome first ->
            let mutable best = first
            let mutable closing = true

            while closing && elapsed < lookahead do
                BallDynamics.advance ballCfg dt tick &state |> ignore
                elapsed <- elapsed + dt
                let distance = distanceTo first.Slot state.X state.Y

                if distance < best.Distance && state.Z + radius <= float cfg.BlockHeight then
                    best <-
                        { best with
                            Seconds = elapsed
                            X = state.X
                            Y = state.Y
                            Z = state.Z + radius
                            Distance = distance }
                else
                    closing <- false

            ValueSome best
        | ValueNone -> ValueNone

    let private react (ctx: SystemContext) (rng: Rng) (world: World) (buffer: EventBuffer) (side: ClubSide) : Rng =
        let team = MatchWorld.team world side
        let cfg = ctx.Ctx.Config.ContactAction
        let tick = world.State.Tick

        match team.Block with
        | ValueSome block when tick > block.ContactAt + cfg.BlockWindow -> team.Block <- ValueNone
        | _ -> ()

        let ball = world.State.Ball

        match team.Block, ball.Impulse, ball.Control with
        | ValueNone, Some impulse, (BallControl.Free | BallControl.Airborne) when
            blockable impulse
            && MatchWorld.sideOfPlayer ctx.Ctx impulse.ActorId = ValueSome(MatchWorld.oppOf side)
            ->
            let perSecond = float ctx.Clock.SubTicksPerSecond
            let sinceStrike = float (tick - SimTick.value impulse.ContactTick) / perSecond

            match firstApproach ctx world side sinceStrike with
            | ValueSome approach ->
                let stretch =
                    if cfg.BlockReach > 0.0<meter> then
                        MatchMath.clamp01 (approach.Distance / float cfg.BlockReach)
                    else
                        0.0

                // A boot thrown at full stretch is placed less precisely than one at his feet.
                let sigma = float cfg.BlockError * (0.3 + 0.7 * stretch)
                let struct (errorX, rng1) = Rng.normal 0.0 sigma rng
                let struct (errorY, rng2) = Rng.normal 0.0 sigma rng1
                let contactAt = tick + int (round (approach.Seconds * perSecond)) * 1<subtick>

                let foot: Vec3 =
                    { X = (approach.X + errorX) * 1.0<meter>
                      Y = (approach.Y + errorY) * 1.0<meter>
                      Z = max (float ctx.Ctx.Config.Contact.FootRadius) approach.Z * 1.0<meter> }

                team.Block <-
                    ValueSome
                        { BlockerSlot = approach.Slot
                          CommittedAt = tick
                          ContactAt = contactAt
                          Foot = foot
                          Stretch = stretch }

                buffer.Events.Add
                    { Tick = tick
                      Data = EventData.BlockLunge(team.RosterIds[approach.Slot], foot.X, foot.Y, foot.Z, contactAt) }

                rng2
            | ValueNone -> rng
        | _ -> rng

    let step: SystemStep =
        fun ctx rng world buffer ->
            let rng = react ctx rng world buffer ClubSide.Home
            react ctx rng world buffer ClubSide.Away
