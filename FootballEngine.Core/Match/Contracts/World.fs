namespace FootballEngine.Core.Match

open FootballEngine

type ParticipationInterval =
    { PlayerId: PlayerId
      Role: SlotRole
      StartAt: int<subtick>
      mutable EndAt: int<subtick> option }

/// Participation is owned by the match so substitutions, dismissals and
/// injuries close the same interval that later becomes the World statistic.
type ParticipationBook() =
    member val Intervals = System.Collections.Generic.List<ParticipationInterval>()

module ParticipationBook =

    let create () = ParticipationBook()

    let generation (book: ParticipationBook) (playerId: PlayerId) =
        book.Intervals
        |> Seq.filter (fun interval -> interval.PlayerId = playerId)
        |> Seq.length

    let start (book: ParticipationBook) (playerId: PlayerId) (role: SlotRole) (at: int<subtick>) =
        if
            book.Intervals
            |> Seq.exists (fun interval -> interval.PlayerId = playerId && interval.EndAt.IsNone)
        then
            ()
        else
            book.Intervals.Add
                { PlayerId = playerId
                  Role = role
                  StartAt = at
                  EndAt = None }

    let stop (book: ParticipationBook) (playerId: PlayerId) (at: int<subtick>) =
        let mutable stopped = false

        for i = book.Intervals.Count - 1 downto 0 do
            if not stopped then
                let interval = book.Intervals.[i]

                if interval.PlayerId = playerId && interval.EndAt.IsNone then
                    interval.EndAt <- Some(max interval.StartAt at)
                    stopped <- true

    let snapshot (book: ParticipationBook) (endAt: int<subtick>) : ParticipationInterval[] =
        book.Intervals
        |> Seq.map (fun interval ->
            { interval with
                EndAt = Some(max interval.StartAt (interval.EndAt |> Option.defaultValue endAt)) })
        |> Array.ofSeq

/// Action proposals cannot share storage with movement commitments or review evidence.
type PlayerActionChoice =
    | DeliverPass of receiverSlot: int
    | TakeShot
    | ContestDuel
    | ClearBall
    | DeliverCross

type PendingPlayerAction =
    { Choice: PlayerActionChoice
      DecidedAt: int<subtick>
      ExpiresAt: int<subtick> }

type OffsideReviewSnapshot =
    { ScorerX: float32<meter>
      DefensiveLineX: float32<meter>
      CapturedAt: int<subtick> }

/// Reviews survive action execution without sharing the movement assignment namespace.
type RefereeReviewBook() =
    member val Offside = System.Collections.Generic.Dictionary<ClubSide * int, OffsideReviewSnapshot>()

/// A committed save: the gloves will be at Hand around ContactAt; Stretch is the share of the maximum dive used.
[<Struct>]
type KeeperDive =
    { KeeperSlot: int
      CommittedAt: int<subtick>
      ContactAt: int<subtick>
      Hand: Vec3
      Stretch: float }

/// A committed block: the defender's boot will be at Foot around ContactAt, stretched to Stretch of his reach.
[<Struct>]
type BlockLunge =
    { BlockerSlot: int
      CommittedAt: int<subtick>
      ContactAt: int<subtick>
      Foot: Vec3
      Stretch: float }

/// Team-level cognition the body reads, as the previous tick left it.
[<Struct>]
type LatchedTeam =
    {
        OurPhase: PhaseKind
        InTransition: bool
        /// The tempo the bench has asked for. A rival coach changes it during play, on cognition's half of the tick.
        Tempo: float32
        /// Slots holding an action the body may still execute, bit per slot.
        PendingSlots: uint64
    }

/// Which kind of player a rival manager wants on and off the pitch when a move comes with a change.
[<RequireQualifiedAccess>]
type SubstitutionIntent =
    | Attack
    | Defend
    | Keep

/// What a rival manager remembers during one match: when he last looked, what he saw, what he did and what he
/// still owes his team. ManagerSystem owns it; the object is shared between the live team and cognition's view
/// of it, so a review made on the cognition thread is never lost at the barrier.
type ManagerBrainState() =
    member val LastReviewMinute = 0 with get, set
    /// Minute a goal, a red card or half-time scheduled a review for; -1 when none is waiting.
    member val PendingReviewMinute = -1 with get, set
    member val LastMoveMinute = -1000 with get, set
    member val LastXgFor = 0.0 with get, set
    member val LastXgAgainst = 0.0 with get, set
    /// Decayed xG of each side: the spell the coach remembers when he judges who is on top.
    member val RecentXgFor = 0.0 with get, set
    member val RecentXgAgainst = 0.0 with get, set
    member val Shift: ManagerShift voption = ValueNone with get, set
    /// How strongly the current shift is applied, so the plan can be composed again when an answer changes.
    member val ShiftIntensity = 0.0 with get, set
    member val Answer: ManagerAnswer voption = ValueNone with get, set
    member val AnswerMinute = -1000 with get, set
    /// The opposing slot the answer goes after, -1 for none.
    member val AnswerTarget = -1 with get, set
    /// The opponent's line height this coach last planned for; negative before he has seen one.
    member val PlannedForLine = -1.0f with get, set
    /// A goal or a red card since the last move: such an event lifts the pause between moves.
    member val EventSinceMove = false with get, set
    member val OwnRedSinceReview = false with get, set
    /// Half-time has passed without a review: the next one may ask hotheads for the double change.
    member val HalfTimeSeen = false with get, set
    /// The plan the coach started with; a shift is always measured from it, so shifts never stack.
    member val BasePlan: TacticsConfig voption = ValueNone with get, set
    /// Changes still to make after the one in flight, because a team holds one substitution at a time.
    member val QueuedChanges = 0 with get, set
    member val QueuedIntent = SubstitutionIntent.Keep with get, set

/// A keeper's commitment to a penalty: the y he dives toward (0 to stay) and whether the kick has been struck, which
/// is what ends the commitment.
type PenaltyGuess = { Y: float; mutable Struck: bool }

/// Per-team SIMD scratch & Pilar B adaptive positioning cache.
/// Owned by cognition; shared by reference in CognitionView.fixedTeamFields.
type TeamPositionCache() =
    member val OwnX: float32[] = Array.create 16 1e9f
    member val OwnY: float32[] = Array.create 16 1e9f
    member val OppX: float32[] = Array.create 16 1e9f
    member val OppY: float32[] = Array.create 16 1e9f
    // Per-tick world-space snapshot written before MatchWorld.bothTeams and read-only during parallel lanes.
    member val WorldAllCount: int = 0 with get, set
    member val WorldAllX: float[] = Array.create 16 1e9
    member val WorldAllY: float[] = Array.create 16 1e9
    member val OutfieldCount: int = 0 with get, set
    member val OutfieldSlot: int[] = Array.create 16 -1
    member val OutfieldX32: float32[] = Array.create 16 1e9f
    member val OutfieldY32: float32[] = Array.create 16 1e9f
    // Per-side scratch owned exclusively by this side's lane during MatchWorld.bothTeams.
    member val DistSqScratch: float32[] = Array.create 16 System.Single.MaxValue
    member val CandX32: float32[] = Array.zeroCreate 16 with get, set
    member val CandY32: float32[] = Array.zeroCreate 16 with get, set
    member val CandX64: float[] = Array.zeroCreate 16 with get, set
    member val CandY64: float[] = Array.zeroCreate 16 with get, set
    member val StencilX: float[] = Array.zeroCreate 8
    member val StencilY: float[] = Array.zeroCreate 8
    member val LastTick: int<subtick> = -100<subtick> with get, set
    member val LastBallX: float32 = 1e9f with get, set
    member val LastBallY: float32 = 1e9f with get, set
    member val LastPhase: PhaseKind = PhaseKind.Defending with get, set
    member val LastDirective: DirectiveKind = DirectiveKind.Balanced with get, set
    member val LastCarrier: int = -2 with get, set
    member val LastRevision: int = -1 with get, set

    member this.EnsureCandidates(count: int) =
        if count > this.CandX32.Length then
            let raw = max count (this.CandX32.Length * 2)
            let size = ((raw + 7) / 8) * 8
            this.CandX32 <- Array.zeroCreate size
            this.CandY32 <- Array.zeroCreate size
            this.CandX64 <- Array.zeroCreate size
            this.CandY64 <- Array.zeroCreate size

type TeamWorld =
    {
        mutable Frame: TeamFrame
        mutable Tactics: TacticsConfig
        RosterIds: PlayerId[]
        mutable Memory: PlayerMemory[]
        mutable Cards: CardsBook
        mutable SubsUsed: int
        mutable Shape: ShapeTargets
        mutable Directive: TeamDirective
        mutable Blackboard: Blackboard
        Defense: DefensiveTransitionState
        mutable Emergent: EmergentState
        mutable Intercept: InterceptState
        mutable Stats: TeamStats
        /// Only the sides the user does not command use it; see ManagerSystem.
        Brain: ManagerBrainState
        mutable CFrame: CognitiveFrame
        mutable EventWindow: EventWindow
        mutable Substitution: SubstitutionState
        Participation: ParticipationBook
        /// Actions cognition proposed this tick; the latch moves them to PendingActions on the next one.
        Proposals: System.Collections.Generic.Dictionary<int, PendingPlayerAction>
        /// Actions the body may execute; owned by the world side.
        PendingActions: System.Collections.Generic.Dictionary<int, PendingPlayerAction>
        mutable Latched: LatchedTeam
        Attack: CollectiveAttackState
        mutable LastCarrierSlot: int
        mutable LastRoleAssignmentTick: int<subtick>
        mutable Dive: KeeperDive voption
        mutable Block: BlockLunge voption
        mutable FormationCache: FormationModel option
        mutable LateralPairs: (int * int)[] option
        mutable GoalkeeperSlot: int option
        mutable PenaltyGuess: PenaltyGuess voption
        mutable OwnPositions: PositionPoint[]
        mutable MirroredPositions: PositionPoint[]
        mutable FormationTargets: PositionPoint[]
        mutable EvaluatorScratch: PositionPoint[]
        PositionCache: TeamPositionCache
    }

[<Struct>]
type RefereeSignal =
    | NoSignal
    | Whistle
    | RestartDirection of SetPieceKind * ClubSide

[<Struct>]
type MatchOfficial =
    {
        X: float<meter>
        Y: float<meter>
        Vx: float<meterPerSecond>
        Vy: float<meterPerSecond>
        /// Radians in the pitch frame, the same convention as a player's body facing.
        Facing: float
        /// Radians a second he is turning at.
        Turning: float
        /// Stride clock in [0, 1), the same contract as a player's gait phase, so the viewer animates him alike.
        Gait: float32
    }

module MatchOfficial =
    let standing (x: float<meter>) (y: float<meter>) =
        { X = x
          Y = y
          Vx = 0.0<meterPerSecond>
          Vy = 0.0<meterPerSecond>
          Facing = 0.0
          Turning = 0.0
          Gait = 0.0f }

[<Struct>]
type OfficialsState =
    { Referee: MatchOfficial
      NearAssistant: MatchOfficial
      FarAssistant: MatchOfficial
      Signal: RefereeSignal }

/// Per-match fixed-capacity storage keeps contact integration allocation-free after creation.
type ContactScratch(capacity: int) =
    let size = max 1 capacity
    let paddedSize = max 24 (((size + 7) / 8) * 8)
    let sides = Array.zeroCreate<ClubSide> size
    let slots = Array.zeroCreate<int> size
    let startX = Array.zeroCreate<float> paddedSize
    let startY = Array.zeroCreate<float> paddedSize
    let startZ = Array.zeroCreate<float> paddedSize
    let velocityX = Array.zeroCreate<float> paddedSize
    let velocityY = Array.zeroCreate<float> paddedSize
    let velocityZ = Array.zeroCreate<float> paddedSize
    let accelerationX = Array.zeroCreate<float> paddedSize
    let accelerationY = Array.zeroCreate<float> paddedSize
    let radius = Array.zeroCreate<float> size
    let height = Array.zeroCreate<float> size
    let airborneAtStart = Array.zeroCreate<bool> size
    let resolvedBodyRows = Array.zeroCreate<uint64> size
    let reach = Array.zeroCreate<float> paddedSize
    let bodyReach = Array.zeroCreate<float> paddedSize
    let endX = Array.zeroCreate<float> paddedSize
    let endY = Array.zeroCreate<float> paddedSize
    let endVx = Array.zeroCreate<float> paddedSize
    let endVy = Array.zeroCreate<float> paddedSize
    let endSpeed = Array.zeroCreate<float> paddedSize
    let travel = Array.zeroCreate<float> paddedSize
    let targetX = Array.zeroCreate<float> paddedSize
    let targetY = Array.zeroCreate<float> paddedSize
    // Non-zero defaults keep padded SIMD tail lanes finite without branches.
    let effTau = Array.create<float> paddedSize 1.0
    let effGrip = Array.create<float> paddedSize 1.0
    let commitScale = Array.create<float> paddedSize 1.0
    let pairCandidates = Array.zeroCreate<uint64> size
    let mayBoot = Array.zeroCreate<bool> size
    // Int32.MinValue is no player id, so the first tick always fills a body's constants.
    let bodyPlayer = Array.create<int> size System.Int32.MinValue
    let tau = Array.zeroCreate<float> size
    let footLength = Array.zeroCreate<float> size
    let morphology = Array.zeroCreate<PhysicalMorphology> size
    let gaitLegScale = Array.zeroCreate<float> size
    let baseBodyReach = Array.zeroCreate<float> size
    let baseReach = Array.zeroCreate<float> size
    let shoulderWidth = Array.zeroCreate<float> size
    // NaN guarantees the first tick computes sinCos and gaitLimited for any finite inputs.
    let cachedFacing = Array.create<float32> size System.Single.NaN
    let cachedSinFacing = Array.zeroCreate<float> size
    let cachedCosFacing = Array.zeroCreate<float> size
    let cachedTargetVx = Array.create<float32> size System.Single.NaN
    let cachedTargetVy = Array.create<float32> size System.Single.NaN
    let cachedGaitFacing = Array.create<float32> size System.Single.NaN
    let cachedGaitX = Array.zeroCreate<float> size
    let cachedGaitY = Array.zeroCreate<float> size
    let startX32 = Array.create<float32> paddedSize 1e9f
    let startY32 = Array.create<float32> paddedSize 1e9f
    let reachCache32 = Array.zeroCreate<float32> paddedSize

    member val Count = 0 with get, set
    member val HomeCount = 0 with get, set
    member val SaturationCount = 0UL with get, set
    member val ResolvedBallMask = 0UL with get, set
    member val BallCandidateMask = 0UL with get, set
    member val PairOuterMask = 0UL with get, set
    member val PairActiveMask = 0UL with get, set
    // Match-level config constants cached once per (BalanceConfig, dt, envGrip) to avoid per-tick pow/cos/sqrt.
    member val CachedConfig: obj voption = ValueNone with get, set
    member val CachedDt = -1.0 with get, set
    member val CachedEnvGrip = -1.0 with get, set
    member val SegmentSpinDecay = 1.0 with get, set
    member val WrongFootCos = 0.0 with get, set
    member val TurfGrip = 0.0 with get, set
    member val FootContactRadius = 0.0 with get, set
    member val LegReach = 0.0 with get, set
    member _.Sides = sides
    member _.Slots = slots
    member _.StartX = startX
    member _.StartY = startY
    member _.StartX32 = startX32
    member _.StartY32 = startY32
    member _.ReachCache32 = reachCache32
    member _.StartZ = startZ
    member _.VelocityX = velocityX
    member _.VelocityY = velocityY
    member _.VelocityZ = velocityZ
    member _.AccelerationX = accelerationX
    member _.AccelerationY = accelerationY
    member _.Radius = radius
    member _.Height = height
    member _.AirborneAtStart = airborneAtStart
    member _.ResolvedBodyRows = resolvedBodyRows
    /// Bound on how far any contact surface of a body extends from its root this step.
    member _.Reach = reach
    /// Horizontal part of Reach that can meet another body: torso and boot, not the head.
    member _.BodyReach = bodyReach
    /// Predicted end of the current sub-step and the horizontal distance travelled to it.
    member _.EndX = endX
    member _.EndY = endY
    member _.EndVx = endVx
    member _.EndVy = endVy
    member _.EndSpeed = endSpeed
    member _.Travel = travel
    member _.TargetX = targetX
    member _.TargetY = targetY
    member _.EffTau = effTau
    member _.EffGrip = effGrip
    member _.CommitScale = commitScale
    /// Bodies that can still meet the ball in what is left of the tick; refreshed after every impact.
    member _.PairCandidates = pairCandidates
    /// Whether the body held a boot challenge when the tick began: within a tick a challenge can end, never start.
    member _.MayBoot = mayBoot
    /// Body constants cached per body index: the player they were computed for (compared by id value), the
    /// acceleration cap before the contact-state scale, and the foot length. They only change when a substitution
    /// or red card puts another player in the slot, so the solver refills an index when its player differs.
    member _.BodyPlayer = bodyPlayer
    member _.Tau = tau
    member _.FootLength = footLength
    /// Reach and BodyReach of the body while it has no action under way.
    member _.Morphology = morphology
    member _.GaitLegScale = gaitLegScale
    member _.BaseBodyReach = baseBodyReach
    member _.BaseReach = baseReach
    member _.ShoulderWidth = shoulderWidth
    member _.CachedFacing = cachedFacing
    member _.CachedSinFacing = cachedSinFacing
    member _.CachedCosFacing = cachedCosFacing
    member _.CachedTargetVx = cachedTargetVx
    member _.CachedTargetVy = cachedTargetVy
    member _.CachedGaitFacing = cachedGaitFacing
    member _.CachedGaitX = cachedGaitX
    member _.CachedGaitY = cachedGaitY

type EventBuffer =
    { mutable Events: ResizeArray<MatchEvent>
      mutable Flags: EventFlags
      mutable Applied: ResizeArray<MatchEvent> }

/// The level-1 options of a decision, in parallel arrays that grow by doubling so a lineup of any size fits.
[<Sealed>]
type PlanOptions() =
    member val Utility: float[] = Array.zeroCreate 16 with get, set
    member val Code: int[] = Array.zeroCreate 16 with get, set
    member val Target: int[] = Array.zeroCreate 16 with get, set
    member val Count = 0 with get, set

    member this.Clear() = this.Count <- 0

    member private this.Grow() =
        let size = this.Utility.Length * 2
        let utility = Array.zeroCreate<float> size
        let code = Array.zeroCreate<int> size
        let target = Array.zeroCreate<int> size
        System.Array.Copy(this.Utility, utility, this.Count)
        System.Array.Copy(this.Code, code, this.Count)
        System.Array.Copy(this.Target, target, this.Count)
        this.Utility <- utility
        this.Code <- code
        this.Target <- target

    member this.Add(utility: float, code: int, target: int) =
        if this.Count = this.Utility.Length then
            this.Grow()

        this.Utility[this.Count] <- utility
        this.Code[this.Count] <- code
        this.Target[this.Count] <- target
        this.Count <- this.Count + 1

    /// A new first option: the carry, the clearance and the cross go ahead of the passes.
    member this.InsertFirst(utility: float, code: int, target: int) =
        this.Add(utility, code, target)
        let utilities, codes, targets = this.Utility, this.Code, this.Target

        // A handful of entries: overlapping Array.Copy calls leave managed code each time and cost more than the shift.
        for i = this.Count - 1 downto 1 do
            utilities[i] <- utilities[i - 1]
            codes[i] <- codes[i - 1]
            targets[i] <- targets[i - 1]

        this.Utility[0] <- utility
        this.Code[0] <- code
        this.Target[0] <- target

    /// Reverses the options from `from` on: passes are found in slot order but listed last found first.
    member this.ReverseFrom(from: int) =
        System.Array.Reverse(this.Utility, from, this.Count - from)
        System.Array.Reverse(this.Code, from, this.Count - from)
        System.Array.Reverse(this.Target, from, this.Count - from)

/// The planner's snapshot of the world when a decision began: both teams' positions and motion in arrays of
/// their own, reused by every decision of the match.
[<Sealed>]
type ChainRoot() =
    member val BallX = 0.0 with get, set
    member val BallY = 0.0 with get, set
    member val CarrierSlot = -1 with get, set
    member val Side = ClubSide.Home with get, set
    member val OffsideLine = 0.0 with get, set
    member val Dir = 1.0 with get, set
    member val Horizon = 0.0 with get, set
    member val Held: float = 0.0 with get, set
    /// The pace the side's passes arrive at, which its tempo sets.
    member val PassArrivalSpeed = 0.0<meterPerSecond> with get, set
    member val Confidence = 0.0 with get, set
    /// Bit per slot, as in `SlotMask`.
    member val GoalkeeperSlots = 0UL with get, set
    member val OurGoalkeeperSlots = 0UL with get, set
    member val OurCount = 0 with get, set
    member val OppCount = 0 with get, set
    /// A state with no opponent motion keeps its offside line instead of projecting it.
    member val HasOppMotion = false with get, set
    member val OurSlot: int[] = Array.zeroCreate 16 with get, set
    member val OurX: float[] = Array.zeroCreate 16 with get, set
    member val OurY: float[] = Array.zeroCreate 16 with get, set
    member val OurVx: float[] = Array.zeroCreate 16 with get, set
    member val OurVy: float[] = Array.zeroCreate 16 with get, set
    member val OurMoves: bool[] = Array.zeroCreate 16 with get, set
    member val OppSlot: int[] = Array.zeroCreate 16 with get, set
    member val OppX: float[] = Array.zeroCreate 16 with get, set
    member val OppY: float[] = Array.zeroCreate 16 with get, set
    member val OppVx: float[] = Array.zeroCreate 16 with get, set
    member val OppVy: float[] = Array.zeroCreate 16 with get, set
    member val OppMoves: bool[] = Array.zeroCreate 16 with get, set

    /// Room for `ours` and `opponents` players; storage is kept when it already fits.
    member this.Ensure(ours: int, opponents: int) =
        if ours > this.OurSlot.Length then
            let size = max ours (this.OurSlot.Length * 2)
            this.OurSlot <- Array.zeroCreate size
            this.OurX <- Array.zeroCreate size
            this.OurY <- Array.zeroCreate size
            this.OurVx <- Array.zeroCreate size
            this.OurVy <- Array.zeroCreate size
            this.OurMoves <- Array.zeroCreate size

        if opponents > this.OppSlot.Length then
            let size = max opponents (this.OppSlot.Length * 2)
            this.OppSlot <- Array.zeroCreate size
            this.OppX <- Array.zeroCreate size
            this.OppY <- Array.zeroCreate size
            this.OppVx <- Array.zeroCreate size
            this.OppVy <- Array.zeroCreate size
            this.OppMoves <- Array.zeroCreate size

/// What a search found, per option and in the options' order. Chains are not kept: only tests read them.
[<Sealed>]
type PlanResult() =
    member val Value: float[] = Array.zeroCreate 16 with get, set
    member val ActionCode: int[] = Array.zeroCreate 16 with get, set
    member val TargetSlot: int[] = Array.zeroCreate 16 with get, set
    member val CandidateEvaluations: int[] = Array.zeroCreate 16 with get, set
    member val Count = 0 with get, set

    member this.Ensure(count: int) =
        if count > this.Value.Length then
            let size = max count (this.Value.Length * 2)
            this.Value <- Array.zeroCreate size
            this.ActionCode <- Array.zeroCreate size
            this.TargetSlot <- Array.zeroCreate size
            this.CandidateEvaluations <- Array.zeroCreate size

/// A carrier's decision while its search runs; one per match, because only one carrier deliberates at a time.
/// PlayerDecision writes the inputs, the search (on the planner's thread when the match has one) writes Result,
/// and the deliberation reads it once the thread is joined. The search is a pure function of the inputs
/// taken when the decision began, so it may run on any thread across ticks.
[<Sealed>]
type PlanSlot() =
    member val Active = false with get, set
    member val Due = 0<subtick> with get, set
    member val Side = ClubSide.Home with get, set
    member val Slot = -1 with get, set
    member val Actor = PlayerId 0 with get, set
    /// The carrier's cognition when the decision began (not the frame's value at the moment it is due).
    member val Cognitive = 0.0 with get, set
    member val Pressure = 0 with get, set
    member val Options = PlanOptions()
    member val Root = ChainRoot()
    member val Result = PlanResult()
    /// Searches this slot; fixed for the match, so handing it to the planner thread allocates nothing.
    member val Search: (unit -> unit) voption = ValueNone with get, set

/// Runs a tick's cognition while the caller runs the body, and waits for it at the barrier.
type ICognitionRunner =
    inherit System.IDisposable
    abstract Start: work: (unit -> unit) -> unit
    abstract Join: unit -> unit

/// What AerialPlay settled for one flight. It outlives the tick it is decided on, since the contact comes later,
/// so it lives on World, owned by AerialPlay alone; the flight it names is the ball's impulse at the decision.
type AerialClaim =
    {
        Flight: ActionId
        Claimant: PlayerId
        ClaimSide: ClubSide
        ClaimSlot: int
        /// Where the claimant meets the ball and when; the contact tick is fixed at the decision.
        Contact: int<subtick>
        MeetX: float<meter>
        MeetY: float<meter>
        /// A catch holds the ball on the contact tick; a strike was already requested as a pending contact.
        Catches: bool
        /// The tick the claimant leaves the ground, when the ball is above his standing head.
        JumpAt: int<subtick> voption
        /// Everyone running to the meeting point, claimant included, so the contest is played out by the body.
        Movers: struct (ClubSide * int)[]
        /// A beaten contender's foul on the claimant (offender, severity), whistled when they meet.
        Foul: struct (PlayerId * FoulSeverity) voption
    }

/// The settle watch of the restart being set up, owned by RestartController. Each target's position is sampled at the
/// start of a window; a target whose player has barely moved across the window is stalled, and counts as set.
[<Struct>]
type RestartSettleWatch =
    {
        Restart: RestartId
        Since: int<subtick>
        /// Sampled position per plan target, in plan order.
        Sampled: Vec2 array
        /// Per plan target: moved less than the stall distance over the last window.
        Stalled: bool array
    }

/// The ball on its way back to the spot of a restart, for the viewer only: see BallReturn.
[<Struct>]
type BallReturnPath =
    {
        FromX: float
        FromY: float
        FromZ: float
        RunX: float
        RunY: float
        Rise: float
        SpotX: float
        SpotY: float
        /// Height of the throw or lob that brings it back; zero when it is rolled.
        Lob: float
        Since: int<subtick>
        RunOnTicks: float
        BackTicks: float
        PerSecond: float
    }

/// What StoppageRoam keeps across the ticks of one stoppage: where each side is going and what it has announced.
/// A goal pause and the VAR review of the same goal are one stoppage; a gap of more than a tick starts a new one.
type StoppageRoamState =
    {
        Since: int<subtick>
        mutable LastTick: int<subtick>
        /// The side whose goal stopped play; none when the stoppage has no scorer to celebrate.
        ScoringSide: ClubSide voption
        /// The scorer's slot on the scoring side, or -1.
        ScorerSlot: int
        /// The slot on the other side that will take the kick-off and goes to the ball, or -1.
        KickerSlot: int
        CelebrationX: float
        CelebrationY: float
        /// Per slot of the scoring side: close enough to the scorer to run to him.
        Joiners: bool[]
        /// Kick-off places per slot, in pitch coordinates.
        HomeAnchorX: float32[]
        HomeAnchorY: float32[]
        AwayAnchorX: float32[]
        AwayAnchorY: float32[]
        /// Where each player waits out a review, fixed when the wait begins.
        HomeHoldX: float32[]
        HomeHoldY: float32[]
        AwayHoldX: float32[]
        AwayHoldY: float32[]
        /// Per body, home slots first: the velocity each one wants this tick. All are chosen from where everyone
        /// stood as the tick began before any body moves, so the order bodies are stepped in changes nothing.
        WantX: float[]
        WantY: float[]
        /// Per body, home slots first: a review hold was fixed for him; one who came on later has none.
        Held: bool[]
        mutable Waiting: bool
        mutable Regrouping: bool
        /// Every body stood still on the last tick and nothing has changed since: the stage, its sub-phase and the
        /// players on the pitch. A long break then costs nothing once everyone is in place.
        mutable Settled: bool
        mutable SettledKey: int
        mutable HomePace: RegroupPace
        mutable AwayPace: RegroupPace
    }

[<Struct>]
type AerialSample =
    { Px: float
      Py: float
      Pz: float
      Pvx: float
      Pvy: float
      Pvz: float }

type AerialFlightCache() =
    /// Twice the window: a tick advances `Offset` instead of shifting the predicted flight, and the window moves
    /// back to the start only once it reaches the end.
    member val Samples: AerialSample[] = Array.zeroCreate 0 with get, set
    member val Offset: int = 0 with get, set
    member val CachedFlight: ActionId = ActionId 0UL with get, set
    member val CachedTick: int<subtick> = -2<subtick> with get, set
    member val CachedValidCount: int = 0 with get, set
    member val CachedSettled: bool = false with get, set
    member val HasEndMotion: bool = false with get, set
    member val EndX: float = 0.0 with get, set
    member val EndY: float = 0.0 with get, set
    member val EndZ: float = 0.0 with get, set
    member val EndVx: float = 0.0 with get, set
    member val EndVy: float = 0.0 with get, set
    member val EndVz: float = 0.0 with get, set
    member val EndWx: float = 0.0 with get, set
    member val EndWy: float = 0.0 with get, set
    member val EndWz: float = 0.0 with get, set

/// What every player of one side remembers of the other bodies on the pitch: where he last saw each one and how it
/// was moving. Written by PlayerPerception alone and read by whoever decides for that player. Team-mates come first
/// in a player's row, opponents after them.
type MentalMap() =
    member val OwnCount = 0 with get, set
    member val Stride = 0 with get, set
    member val X: float32[] = [||] with get, set
    member val Y: float32[] = [||] with get, set
    member val Vx: float32[] = [||] with get, set
    member val Vy: float32[] = [||] with get, set
    /// Tick of the last sight of each body, or -1 before the first one.
    member val SeenAt: int[] = [||] with get, set
    /// Tick each player last looked all round him, or -1 before the first look.
    member val LastScan: int[] = [||] with get, set

    /// Sized for the squads on the pitch; a change of size forgets, because rows no longer name the same players.
    member this.Ensure(own: int, opponents: int) =
        if this.OwnCount <> own || this.Stride <> own + opponents then
            this.OwnCount <- own
            this.Stride <- own + opponents
            let size = own * this.Stride
            this.X <- Array.zeroCreate size
            this.Y <- Array.zeroCreate size
            this.Vx <- Array.zeroCreate size
            this.Vy <- Array.zeroCreate size
            this.SeenAt <- Array.create size -1
            this.LastScan <- Array.create own -1

/// The single object systems see. All arrays/books owned by this match.
type World =
    {
        mutable State: MatchState
        mutable Officials: OfficialsState
        Home: TeamWorld
        Away: TeamWorld
        AppliedEventIds: System.Collections.Generic.HashSet<EventId>
        Observation: ObservationBuffer
        Motion: MotionEvidenceJournal
        Reviews: RefereeReviewBook
        Contact: ContactScratch
        mutable NextRestartId: uint64
        mutable NextContactId: uint64
        Cognition: CognitionSide
        /// Owned by RestartController: the wall of the last direct free kick, sent up on the first live tick.
        mutable WallJumpers: (ClubSide * PlayerId) array
        /// Owned by RestartController: the corner or crossed free kick in the air and not yet touched. Its runs and
        /// marks hold until then, when the restart itself is already over.
        mutable Delivery: RestartPlan voption
        /// The aerial claim on the current flight, if AerialPlay has made one.
        mutable AerialClaim: AerialClaim voption
        /// Owned by RestartController: the settle watch of the restart being set up, empty between restarts.
        mutable RestartSettle: RestartSettleWatch voption
        /// How the last dead ball gets to its spot, shown by the viewer and read by nothing else.
        mutable BallReturn: BallReturnPath voption
        /// The ball as it crossed the line, kept because play stops it there a tick before the restart is awarded.
        mutable BallExit: Spatial voption
        /// Owned by StoppageRoam: the players' movement while a goal or its review holds play, empty in open play.
        mutable Roam: StoppageRoamState voption
        /// Owned by AerialPlay: per-match flight prediction cache so forecast matches never clobber live matches.
        AerialCache: AerialFlightCache
    }

/// What cognition writes through during a tick: its own events, an observation journal and, when it runs on
/// another thread, a view of the world whose bodies are copied at the barrier. Kept per match so the hot path
/// allocates nothing.
and CognitionSide() =
    member val Events = ResizeArray<MatchEvent>()
    member val Buffer: EventBuffer voption = ValueNone with get, set
    /// The world as cognition sees it: the live teams with the observation journal in place of the record.
    member val Direct: World voption = ValueNone with get, set
    /// The world with its own copies of every body, used while cognition runs beside the body.
    member val View: World voption = ValueNone with get, set
    member val Runner: ICognitionRunner voption = ValueNone with get, set
    /// A second thread for the away team's half of a team-by-team cognition system: such a system writes only
    /// its own team's state and reads the other team's bodies, so the two halves run at once.
    member val Lanes: ICognitionRunner voption = ValueNone with get, set
    /// Pre-bound away-side callback and shared predicted ball point for TeamPosition so parallel lanes allocate nothing per tick.
    member val PredBallX: float<meter> = 0.0<meter> with get, set
    member val PredBallY: float<meter> = 0.0<meter> with get, set
    member val PositionAwayCtx: obj = null with get, set
    member val PositionAwayWorld: obj = null with get, set
    member val PositionAwayWork: (unit -> unit) voption = ValueNone with get, set
    member val HomeMap = MentalMap()
    member val AwayMap = MentalMap()
    /// The world as the player now deciding believes it to be, refilled for each decision, and the frames whose
    /// arrays it shares.
    member val Believed: World voption = ValueNone with get, set
    member val BelievedFrom: struct (TeamFrame * TeamFrame) voption = ValueNone with get, set
    /// The carrier's plan still being searched, and the thread it is searched on when the match has one.
    member val Plan = PlanSlot()
    member val Planner: ICognitionRunner voption = ValueNone with get, set
