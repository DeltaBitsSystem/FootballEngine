namespace FootballEngine.Core.Match

open FootballEngine
open System.Collections.Generic

/// Measures the carrier's beliefs against the match. A carrier chooses by expected value: his belief that a shot from
/// here scores (MatchMath.xGFrom) and that a possession from here ends in a goal (DecisionValue.threat). Those beliefs
/// are only right if they agree with what the strikes, keepers and defenders of this engine produce. A recorder follows
/// one match tick by tick and keeps a sample for every belief with the outcome it predicted; the calibration tool fits
/// the beliefs to the samples and the test suite checks the shipped beliefs against them. It reads the world and never
/// writes it, so a recorded match is the same match.
module BeliefAudit =

    /// One possession seen from one distance band: one of the carrier decisions it made there, what the carrier believed
    /// it was worth, and whether the possession ended in a goal for his side. A possession counts once per band it
    /// passed through: its decisions are many and share one outcome.
    [<Struct>]
    type PossessionSample =
        {
            Distance: float
            /// MatchMath.angleShare at the spot.
            Share: float
            /// The spot's own threat, before the men in the way.
            Open: float
            GoalSide: int
            Nearest: float
            Held: float
            Believed: float
            Scored: bool
        }

    /// One open-play shot a carrier decided on: what its believed chance is read from (the goal angle, the shooter's
    /// Finishing, the opponents pressing him and those in the lane), the believed chance and the result.
    [<Struct>]
    type ShotSample =
        {
            Distance: float
            Angle: float
            Finishing: float
            Near: int
            Blocked: int
            /// Radians between where the shooter's body faces and the goal.
            Turn: float
            Believed: float
            Result: ShotResult
        }

    /// One carry a carrier decided on: what its keep belief is read from, the believed chance, and whether his side
    /// still had the ball at his next decision. `Advance` is the metres gained toward goal by then.
    [<Struct>]
    type CarrySample =
        { Dribbling: float
          Tackling: float
          Opponents: int
          Blockers: int
          Believed: float
          Kept: bool
          Advance: float }

    /// One ball taken under control: the nearest opponent and whether a team-mate was in support when it was taken,
    /// the believed chance of losing it, and whether an opponent had it before the holder's next touch.
    [<Struct>]
    type HoldSample =
        { Nearest: float
          Supported: bool
          Believed: float
          Lost: bool }

    /// One cross struck: the crosser's Crossing, the believed chance a team-mate meets it, whether one touched it first,
    /// whether his side scored before the possession it started ended, and, for one nobody met, whether his side
    /// still had the ball after it: its own control, a goal or a restart awarded to it.
    [<Struct>]
    type CrossSample =
        { Crossing: float
          Believed: float
          Met: bool
          Scored: bool
          Retained: bool }

    /// One clearance struck: the opponent's possession threat at the spot it left, the believed chance it concedes a
    /// goal, and whether the opponent scored before the clearing side had the ball back.
    [<Struct>]
    type ClearSample =
        { Concession: float
          Believed: float
          Conceded: bool }

    /// How a pass that did not arrive failed: an opponent controlled it, it stopped before anyone touched it, or its
    /// first touch did not control it (a receiver's lost first touch or a deflection).
    type PassFailure =
        | Arrived = 0
        | Intercepted = 1
        | Stopped = 2
        | TouchedByTeammate = 3
        | TouchedByOpponent = 4

    /// One pass a carrier decided on: the chance he believed it had of arriving and how it ended. `Reach` is how far
    /// along the planned line (PassIntercept.plan, as solved when he decided) the ball was when the pass ended: below
    /// one it was cut out or died short, above one it ran past the point the receiver was led to.
    [<Struct>]
    type PassSample =
        {
            Margin: int
            Lofted: bool
            Reach: float
            /// The closest the receiver came to the ball between the decision and the end of the pass, in metres.
            ReceiverClosest: float
            /// The receiver's first touch of the ball, if he made one: whether a trap was prepared, the ball's speed
            /// relative to him in metres per second, and the part of him it met.
            FirstTouch: struct (bool * float * ContactSurface) voption
            Passing: float
            Believed: float
            Completed: bool
            /// The passer's side has the ball, whoever in it does: what the carrier's belief is about.
            Kept: bool
            Failure: PassFailure
        }

    /// Distance bands, in metres from the goal, that possession samples are counted in.
    let bandEdges = [| 0.0; 6.0; 11.0; 16.5; 20.0; 25.0; 32.0; 40.0; 55.0; 1000.0 |]

    let bandOf (distance: float) : int =
        let mutable band = 0

        while band < bandEdges.Length - 2 && distance >= bandEdges[band + 1] do
            band <- band + 1

        band

    type private PendingCarry =
        { Sample: CarrySample
          Side: ClubSide
          StartDistance: float }

    /// A cross or clearance decided and not yet resolved: `Launched` is its impulse once struck, `Met` once a
    /// team-mate has touched a struck cross, `Touched` once anyone but the crosser has.
    type private PendingStrike =
        { Side: ClubSide
          Skill: float
          Believed: float
          Concession: float
          mutable Launched: ActionId voption
          mutable Met: bool
          mutable Touched: bool }

    type private PendingPass =
        { Margin: int
          Passing: float
          Believed: float
          OriginX: float
          OriginY: float
          TargetX: float
          TargetY: float
          Lofted: bool
          Receiver: int
          ReceiverId: PlayerId
          Side: ClubSide
          mutable Closest: float
          mutable FirstTouch: struct (bool * float * ContactSurface) voption }

    /// Follows one match through an observer callback (world and the events applied this tick).
    type Recorder(ctx: MatchContext) =
        let e = ctx.Config.ExpectedValue
        let possessions = ResizeArray<PossessionSample>()
        let shots = ResizeArray<ShotSample>()
        let seen = HashSet<struct (ClubSide * int * int<subtick>)>()
        // Per side: one of the possession's decisions in each band, until the possession ends.
        let pending =
            [| Dictionary<int, struct (int * PossessionSample)>()
               Dictionary<int, struct (int * PossessionSample)>() |]

        let deciding = Dictionary<PlayerId, ShotSample>()
        let passes = ResizeArray<PassSample>()
        /// Passes a team-mate touched without controlling, until somebody has the ball.
        let loose = ResizeArray<struct (ClubSide * PassSample)>()
        let passing = Dictionary<PlayerId, PendingPass>()
        let carries = ResizeArray<CarrySample>()
        let carrying = Dictionary<PlayerId, PendingCarry>()
        let holds = ResizeArray<HoldSample>()
        let holding = Dictionary<PlayerId, struct (ClubSide * HoldSample)>()
        let crosses = ResizeArray<CrossSample>()
        let crossing = Dictionary<PlayerId, PendingStrike>()
        let clears = ResizeArray<ClearSample>()
        let clearing = Dictionary<PlayerId, PendingStrike>()
        let mutable holder: PlayerId voption = ValueNone
        let mutable lastImpulse: ActionId voption = ValueNone
        let mutable home, away = 0, 0
        let mutable shotEvents = 0

        let index side = if side = ClubSide.Home then 0 else 1

        let resolve side scored =
            for KeyValue(_, struct (_, sample: PossessionSample)) in pending[index side] do
                possessions.Add { sample with Scored = scored }

            pending[index side].Clear()

        let removeWhere (table: Dictionary<PlayerId, 'T>) (settle: PlayerId -> 'T -> bool) =
            let settled = ResizeArray()

            for KeyValue(pid, value) in table do
                if settle pid value then
                    settled.Add pid

            for pid in settled do
                table.Remove pid |> ignore

        let finishStrike (scored: bool) (retained: bool) (strike: PendingStrike) =
            crosses.Add
                { Crossing = strike.Skill
                  Believed = strike.Believed
                  Met = strike.Met
                  Scored = scored
                  Retained = strike.Met || retained }

        /// Settles carries, holds, crosses and clearances on this tick's goal, change of holder, strike and stoppage.
        let resolveActions (world: World) (scoredBy: ClubSide voption) =
            let ball = world.State.Ball
            let live = world.State.Flow = MatchFlow.Live

            let controller =
                match ball.Control with
                | BallControl.Controlled(side, pid) -> ValueSome(struct (side, pid))
                | _ -> ValueNone

            let struck =
                match ball.Impulse with
                | Some impulse when not (ValueOption.contains impulse.ActionId lastImpulse) ->
                    lastImpulse <- ValueSome impulse.ActionId
                    ValueSome impulse
                | _ -> ValueNone

            // Crosses and clearances are launched by their strike, and a decision that was never struck is dropped
            // when its decider strikes something else.
            match struck with
            | ValueSome impulse ->
                for table in [ crossing; clearing ] do
                    match table.TryGetValue impulse.ActorId with
                    | true, strike when strike.Launched.IsNone -> strike.Launched <- ValueSome impulse.ActionId
                    | _ -> ()
            | ValueNone -> ()

            removeWhere crossing (fun _ cross ->
                match cross.Launched with
                | ValueNone -> false
                | ValueSome _ ->
                    match scoredBy, controller with
                    | ValueSome side, _ ->
                        finishStrike (side = cross.Side) (side = cross.Side) cross
                        true
                    | ValueNone, ValueSome(struct (side, _)) when side <> cross.Side ->
                        finishStrike false false cross
                        true
                    // A missed cross his own side gathers is kept; a met one runs on to see whether it scores.
                    | ValueNone, ValueSome _ when not cross.Met ->
                        finishStrike false true cross
                        true
                    | _ when not live ->
                        let restartedBy =
                            match world.State.Flow with
                            | MatchFlow.Restart restart -> restart.Side = cross.Side
                            | _ -> false

                        finishStrike false restartedBy cross
                        true
                    | _ -> false)

            removeWhere clearing (fun _ clear ->
                match clear.Launched with
                | ValueNone -> false
                | ValueSome _ ->
                    let settled conceded =
                        clears.Add
                            { Concession = clear.Concession
                              Believed = clear.Believed
                              Conceded = conceded }

                    match scoredBy, controller with
                    | ValueSome side, _ ->
                        settled (side <> clear.Side)
                        true
                    | ValueNone, ValueSome(struct (side, _)) when side = clear.Side ->
                        settled false
                        true
                    | _ -> false)

            if not live then
                // A carry or a hold cut short by a stoppage has no outcome to compare with its belief.
                carrying.Clear()
                holding.Clear()
                holder <- ValueNone
            else
                match controller with
                | ValueSome(struct (side, pid)) ->
                    removeWhere carrying (fun carrier carry ->
                        if side <> carry.Side then
                            carries.Add
                                { carry.Sample with
                                    Kept = false
                                    Advance =
                                        carry.StartDistance
                                        - float (MatchMath.distanceToGoal carry.Side ball.Position.X ball.Position.Y) }

                            true
                        elif pid <> carrier then
                            carries.Add
                                { carry.Sample with
                                    Kept = true
                                    Advance =
                                        carry.StartDistance
                                        - float (MatchMath.distanceToGoal carry.Side ball.Position.X ball.Position.Y) }

                            true
                        else
                            false)

                    if not (ValueOption.contains pid holder) then
                        holder <- ValueSome pid

                        removeWhere holding (fun _ (struct (holdSide, sample)) ->
                            holds.Add { sample with Lost = holdSide <> side }
                            true)

                        let own = (MatchWorld.team world side).Frame
                        let opponents = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
                        let mutable nearest = System.Double.PositiveInfinity

                        for s in MatchWorld.activeSlots opponents do
                            nearest <-
                                min
                                    nearest
                                    (MatchMath.dist
                                        ball.Position.X
                                        ball.Position.Y
                                        (MatchWorld.posX opponents s)
                                        (MatchWorld.posY opponents s))

                        let supported =
                            MatchWorld.activeSlots own
                            |> Array.exists (fun s ->
                                (MatchWorld.team world side).RosterIds[s] <> pid
                                && MatchMath.dist
                                    ball.Position.X
                                    ball.Position.Y
                                    (MatchWorld.posX own s)
                                    (MatchWorld.posY own s) < float e.SupportDistance)

                        holding[pid] <-
                            struct (side,
                                    { Nearest = nearest
                                      Supported = supported
                                      Believed = DecisionValue.holdLoss e nearest supported
                                      Lost = false })
                | ValueNone -> ()

                match struck with
                | ValueSome impulse ->
                    match holding.TryGetValue impulse.ActorId with
                    | true, struct (_, sample) ->
                        holding.Remove impulse.ActorId |> ignore
                        holds.Add sample
                    | _ -> ()
                | ValueNone -> ()

        member _.Observe(world: World, events: MatchEvent seq) =
            // The first touch on a cross in flight decides it. A header or a volley is a strike, not a body contact,
            // so it arrives as a FootContact; reading body contacts alone counted every headed cross as missed.
            let crossTouchedBy (actor: PlayerId) =
                removeWhere crossing (fun crosser cross ->
                    if cross.Launched.IsSome && not cross.Touched && actor <> crosser then
                        cross.Touched <- true
                        // Touched by an opponent first it is missed, but not yet lost: a header behind is a corner.
                        cross.Met <- MatchWorld.sideOfPlayer ctx actor = ValueSome cross.Side

                    false)

            // Before the passes resolve below: a reception's contact and its Pass event share a tick.
            for event in events do
                match event.Data with
                | EventData.FootContact(actor, _, _, _, _, _) -> crossTouchedBy actor
                | EventData.PhysicalContact record when record.BallTouched ->
                    crossTouchedBy record.Actor

                    for pass in passing.Values do
                        if pass.FirstTouch.IsNone && record.Actor = pass.ReceiverId then
                            let speed =
                                sqrt (
                                    float record.RelativeVelocityX ** 2.0
                                    + float record.RelativeVelocityY ** 2.0
                                    + float record.RelativeVelocityZ ** 2.0
                                )

                            pass.FirstTouch <-
                                ValueSome(
                                    struct (record.ActionKind = Some ContactActionKind.ContactTrap,
                                            speed,
                                            record.SurfaceA)
                                )
                | _ -> ()

            let intercepted, stopped =
                events
                |> Seq.fold
                    (fun (i, s) event ->
                        match event.Data with
                        | EventData.Interception _ -> true, s
                        | EventData.BallLoose _ -> i, true
                        | _ -> i, s)
                    (false, false)

            for event in events do
                match event.Data with
                | EventData.Shot(shooter, result, _, _, _, _) ->
                    shotEvents <- shotEvents + 1

                    match deciding.TryGetValue shooter with
                    | true, sample ->
                        deciding.Remove shooter |> ignore
                        shots.Add { sample with Result = result }
                    | _ -> ()
                | EventData.Pass(passer, _, _, _, completed, _, _, _, _) ->
                    let passerSide = MatchWorld.sideOfPlayer ctx passer
                    let toucher = MatchWorld.lastTouchSide ctx world

                    match passing.TryGetValue passer with
                    | true, pass ->
                        passing.Remove passer |> ignore
                        let lx, ly = pass.TargetX - pass.OriginX, pass.TargetY - pass.OriginY
                        let bx = float world.State.Ball.Position.X - pass.OriginX
                        let by = float world.State.Ball.Position.Y - pass.OriginY

                        let sample =
                            { Margin = pass.Margin
                              Lofted = pass.Lofted
                              Reach = (bx * lx + by * ly) / max 1e-6 (lx * lx + ly * ly)
                              ReceiverClosest = pass.Closest
                              FirstTouch = pass.FirstTouch
                              Passing = pass.Passing
                              Believed = pass.Believed
                              Completed = completed
                              Kept = completed
                              Failure =
                                if completed then PassFailure.Arrived
                                elif intercepted then PassFailure.Intercepted
                                elif stopped then PassFailure.Stopped
                                elif toucher = passerSide then PassFailure.TouchedByTeammate
                                else PassFailure.TouchedByOpponent }

                        match passerSide with
                        | ValueSome side when sample.Failure = PassFailure.TouchedByTeammate ->
                            loose.Add(struct (side, sample))
                        | _ -> passes.Add sample
                    | _ -> ()
                | _ -> ()

            if loose.Count > 0 then
                let settled =
                    match world.State.Flow, world.State.Ball.Control with
                    | MatchFlow.Live, BallControl.Controlled(side, _) -> ValueSome(ValueSome side)
                    | MatchFlow.Live, _ -> ValueNone
                    | _ -> ValueSome ValueNone

                match settled with
                | ValueSome holder ->
                    for struct (side, sample) in loose do
                        passes.Add
                            { sample with
                                Kept = (holder = ValueSome side) }

                    loose.Clear()
                | ValueNone -> ()

            for pass in passing.Values do
                let frame = (MatchWorld.team world pass.Side).Frame
                let ball = world.State.Ball.Position

                pass.Closest <-
                    min
                        pass.Closest
                        (float (
                            MatchMath.dist
                                (MatchWorld.posX frame pass.Receiver)
                                (MatchWorld.posY frame pass.Receiver)
                                ball.X
                                ball.Y
                        ))

            let scoredBy =
                if world.State.HomeScore > home then
                    ValueSome ClubSide.Home
                elif world.State.AwayScore > away then
                    ValueSome ClubSide.Away
                else
                    ValueNone

            resolveActions world scoredBy

            if world.State.HomeScore > home then
                resolve ClubSide.Home true
                resolve ClubSide.Away false
            elif world.State.AwayScore > away then
                resolve ClubSide.Away true
                resolve ClubSide.Home false

            home <- world.State.HomeScore
            away <- world.State.AwayScore

            match world.State.Ball.Control with
            | BallControl.Controlled(side, _) when pending[index (MatchWorld.oppOf side)].Count > 0 ->
                resolve (MatchWorld.oppOf side) false
            | _ -> ()

            for side in [| ClubSide.Home; ClubSide.Away |] do
                let team = MatchWorld.team world side

                for KeyValue(slot, proposal) in team.Proposals do
                    // A decision is read on the tick after it was taken: its proposal is published then.
                    if
                        proposal.DecidedAt >= world.State.Tick - 1<subtick>
                        && seen.Add(struct (side, slot, proposal.DecidedAt))
                    then
                        let x = MatchWorld.posX team.Frame slot
                        let y = MatchWorld.posY team.Frame slot
                        let distance = MatchMath.distanceToGoal side x y
                        let band = bandOf distance

                        let count =
                            match pending[index side].TryGetValue band with
                            | true, struct (n, _) -> n + 1
                            | _ -> 1

                        // One decision per band and possession, each as likely as any other. Taking the first kept only
                        // men arriving there, never one who had been standing in front of a set defence for seconds.
                        let draw = (uint32 (int world.State.Tick) * 2654435761u) >>> 8

                        if draw % uint32 count = 0u then
                            let guard = DecisionValue.guardAt world side x y (MatchWorld.heldFor world)

                            pending[index side][band] <-
                                struct (count,
                                        { Distance = distance
                                          Share = MatchMath.angleShare side x y
                                          Open = DecisionValue.threat e side x y
                                          GoalSide = guard.GoalSide
                                          Nearest = guard.Nearest
                                          Held = guard.Held
                                          Believed = DecisionValue.threatAgainst e side x y guard
                                          Scored = false })
                        else
                            let struct (_, kept) = pending[index side][band]
                            pending[index side][band] <- struct (count, kept)

                        match proposal.Choice with
                        | DeliverPass target ->
                            let pparams =
                                PassIntercept.passParams ctx.Config.Intercept ctx.Config.Movement ctx.Config.Ball

                            let line = MatchWorld.offsideLine world side

                            match PlayerDecision.passMarginTo ctx world side slot pparams line target with
                            | ValueSome margin ->
                                let profile = MatchWorld.profileOf ctx side slot
                                let skill = float profile.Passing
                                let believed = DecisionValue.passCompletion e skill margin

                                let plan =
                                    PassIntercept.plan
                                        ctx.Config
                                        world
                                        side
                                        target
                                        line
                                        (MatchWorld.team world side).Frame.LaneClear

                                passing[profile.Id] <-
                                    { Margin = margin
                                      Passing = skill
                                      Believed = believed
                                      OriginX = float world.State.Ball.Position.X
                                      OriginY = float world.State.Ball.Position.Y
                                      TargetX = float plan.TargetX
                                      TargetY = float plan.TargetY
                                      Lofted = plan.Lofted
                                      Receiver = target
                                      ReceiverId = (MatchWorld.profileOf ctx side target).Id
                                      Side = side
                                      Closest = System.Double.MaxValue
                                      FirstTouch = ValueNone }
                            | ValueNone -> ()
                        | _ -> ()

                        let pid = (MatchWorld.profileOf ctx side slot).Id

                        // A carry lasts until the carrier's next decision: whatever he decides now, the last one kept.
                        match carrying.TryGetValue pid with
                        | true, carry ->
                            carrying.Remove pid |> ignore

                            carries.Add
                                { carry.Sample with
                                    Kept = true
                                    Advance = carry.StartDistance - distance }
                        | _ -> ()

                        if proposal.Choice <> DeliverCross then
                            match crossing.TryGetValue pid with
                            | true, cross when cross.Launched.IsNone -> crossing.Remove pid |> ignore
                            | _ -> ()

                        if proposal.Choice <> ClearBall then
                            match clearing.TryGetValue pid with
                            | true, clear when clear.Launched.IsNone -> clearing.Remove pid |> ignore
                            | _ -> ()

                        match proposal.Choice with
                        | TakeShot ->
                            let struct (shotDistance, angle, finishing, near, blocked, turn) =
                                PlayerDecision.shotInputs ctx world side slot

                            deciding[pid] <-
                                { Distance = shotDistance
                                  Angle = angle
                                  Finishing = finishing
                                  Near = near
                                  Blocked = blocked
                                  Turn = turn
                                  Believed = PlayerDecision.xGValue ctx world side slot
                                  Result = ShotResult.OffTarget }
                        | ContestDuel ->
                            let struct (dribbling, tackling, opponents, blockers) =
                                PlayerDecision.carryInputs ctx world side slot

                            carrying[pid] <-
                                { Sample =
                                    { Dribbling = dribbling
                                      Tackling = tackling
                                      Opponents = opponents
                                      Blockers = blockers
                                      Believed = DecisionValue.carryKeep e dribbling tackling opponents blockers
                                      Kept = false
                                      Advance = 0.0 }
                                  Side = side
                                  StartDistance = distance }
                        | DeliverCross when not (crossing.ContainsKey pid && crossing[pid].Launched.IsSome) ->
                            let skill = float (MatchWorld.profileOf ctx side slot).Crossing

                            crossing[pid] <-
                                { Side = side
                                  Skill = skill
                                  Believed = DecisionValue.crossMet e skill
                                  Concession = 0.0
                                  Launched = ValueNone
                                  Met = false
                                  Touched = false }
                        | ClearBall when not (clearing.ContainsKey pid && clearing[pid].Launched.IsSome) ->
                            let concession = DecisionValue.concession e side x y

                            clearing[pid] <-
                                { Side = side
                                  Skill = 0.0
                                  Believed = e.ClearConcession * concession
                                  Concession = concession
                                  Launched = ValueNone
                                  Met = false
                                  Touched = false }
                        | _ -> ()

        /// Closes the open possessions at the final whistle: none of them scored.
        member _.Finish() =
            resolve ClubSide.Home false
            resolve ClubSide.Away false

            for cross in crossing.Values do
                if cross.Launched.IsSome then
                    finishStrike false false cross

            for clear in clearing.Values do
                if clear.Launched.IsSome then
                    clears.Add
                        { Concession = clear.Concession
                          Believed = clear.Believed
                          Conceded = false }

            crossing.Clear()
            clearing.Clear()

        member _.Carries = carries
        member _.Holds = holds
        member _.Crosses = crosses
        member _.Clears = clears
        member _.Possessions = possessions
        member _.Shots = shots
        member _.Passes = passes
        member _.ShotEvents = shotEvents

    /// Believed against realised over one band: counts, mean believed chance, realised rate and the realised rate's
    /// distance from the belief in binomial standard errors at the believed chance.
    type BandCheck =
        { Low: float
          High: float
          Count: int
          Realised: float
          Believed: float
          Z: float }

    let private check (low: float) (high: float) (believed: float[]) (hits: int) : BandCheck =
        let count = believed.Length
        let mean = if count = 0 then 0.0 else Array.average believed
        let realised = if count = 0 then 0.0 else float hits / float count
        let spread = sqrt (max 1e-12 (mean * (1.0 - mean) / float (max 1 count)))

        { Low = low
          High = high
          Count = count
          Realised = realised
          Believed = mean
          Z = (realised - mean) / spread }

    /// Possession value, band by band.
    let possessionBands (samples: PossessionSample seq) : BandCheck[] =
        let all = Array.ofSeq samples

        [| for band in 0 .. bandEdges.Length - 2 ->
               let inBand = all |> Array.filter (fun s -> bandOf s.Distance = band)

               check
                   bandEdges[band]
                   bandEdges[band + 1]
                   (inBand |> Array.map _.Believed)
                   (inBand |> Array.filter _.Scored |> Array.length) |]

    /// Shot chance over the bands `edges` describes.
    let shotBands (edges: float[]) (samples: ShotSample seq) : BandCheck[] =
        let all = Array.ofSeq samples

        [| for k in 0 .. edges.Length - 2 ->
               let inBand =
                   all
                   |> Array.filter (fun s -> s.Distance >= edges[k] && s.Distance < edges[k + 1])

               check
                   edges[k]
                   edges[k + 1]
                   (inBand |> Array.map _.Believed)
                   (inBand
                    |> Array.filter (fun s -> s.Result = ShotResult.OnTarget false)
                    |> Array.length) |]

    /// Any belief over bands of its believed chance: a reliability table of `believed` against `hits`.
    let reliability (edges: float[]) (believed: float[]) (hits: bool[]) : BandCheck[] =
        [| for k in 0 .. edges.Length - 2 ->
               let inBand =
                   Array.zip believed hits
                   |> Array.filter (fun (b, _) -> b >= edges[k] && b < edges[k + 1])

               check edges[k] edges[k + 1] (Array.map fst inBand) (inBand |> Array.filter snd |> Array.length) |]

    /// Pass completion over bands of believed completion: a reliability table.
    let passBands (edges: float[]) (samples: PassSample seq) : BandCheck[] =
        let all = Array.ofSeq samples

        [| for k in 0 .. edges.Length - 2 ->
               let inBand =
                   all
                   |> Array.filter (fun s -> s.Believed >= edges[k] && s.Believed < edges[k + 1])

               check
                   edges[k]
                   edges[k + 1]
                   (inBand |> Array.map _.Believed)
                   (inBand |> Array.filter _.Kept |> Array.length) |]
