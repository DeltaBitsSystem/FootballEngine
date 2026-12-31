namespace FootballEngine.Core.Match

/// Ball behaviour — physics, trajectory, contact, reception. One record so ball
/// tuning never leaks into agent code. (was PhysicsConfig + Interception + part of Pass)
type BallConfig =
    {
        Gravity: float<meterPerSecondSquared>
        /// kg/m³; with Mass and Radius it fixes how strongly the air acts on this ball.
        AirDensity: float
        /// kg
        Mass: float
        DragSubcritical: float
        DragSupercritical: float
        DragCrisisSpeed: float<meterPerSecond>
        DragCrisisWidth: float<meterPerSecond>
        /// Lift coefficient per unit spin parameter (r·ω/v) before saturation.
        LiftSlope: float
        MaxLift: float
        WoodworkRestitution: float
        WoodworkFriction: float
        NetRestitution: float
        NetFriction: float
        Radius: float<meter>
        InertiaRatio: float
        SlipFriction: float
        RollingResistance: float
        FootReach: float<meter>
        FootContactHeight: float<meter>
        /// Highest a boot raised for a first-time clearance meets the ball, above the player's ground point.
        VolleyContactHeight: float<meter>
        KickWindup: int<subtick>
        KickRecovery: int<subtick>
        CarryTouchInterval: int<subtick>
        /// Steps between two touches of a man carrying the ball: one, but a running one lets it go for a stride and a
        /// sprinting one for longer, as long as he has this much room and is not turning faster than this.
        CarryRunSpeed: float<meterPerSecond>
        CarryRunSteps: int
        CarryRunRoom: float<meter>
        CarrySprintSpeed: float<meterPerSecond>
        CarrySprintSteps: int
        CarrySprintRoom: float<meter>
        CarryTurnRate: float
        /// How far a carried ball may run from the man carrying it before it is anybody's.
        CarryLeash: float<meter>
        CarryOffset: float<meter>
        CarryMaxSpeed: float<meterPerSecond>
        CarryTechniqueError: float
        PassRollingSpinRatio: float
        BounceRestitution: float
        BounceFriction: float
        StopSpeedCutoff: float<meterPerSecond>
        SpinDecay: float
        /// Air velocity over the pitch. Drag and Magnus act on the ball's velocity relative to it; a rolling ball
        /// ignores it.
        WindX: float<meterPerSecond>
        WindY: float<meterPerSecond>
        ReceptionGrace: int<subtick>
    }

/// Movement and fatigue — speeds, acceleration, separation, smoothing, decay and
/// recovery, scorer thresholds. (was Movement parts + scorer thresholds)
type MovementConfig =
    {
        SprintSpeed: float<meterPerSecond>
        JogSpeed: float<meterPerSecond>
        WalkSpeed: float<meterPerSecond>
        /// Seconds an average runner's speed needs to close 63% of the way to his top from rest.
        SprintTau: float<second>
        /// Share of SprintSpeed each point of Pace above 60 adds to a player's top speed.
        PacePerPoint: float
        /// Share of SprintTau each point of Agility above 60 takes off a player's sprint time constant.
        AgilityPerPoint: float
        /// Coefficient of friction between studs and a neutral turf: the grip that bounds braking and turning.
        StudFriction: float
        /// Share of his run's time constant a player takes to shed speed or turn: stopping is quicker than starting.
        BrakeTauShare: float
        /// Least acceleration of any change a player makes: one step, not an ever slower approach, ends a stop or a
        /// small correction.
        StepAcceleration: float<meterPerSecondSquared>
        /// Least deceleration or turn of a step, as a share of the grip: a planted foot stops a walking body at once.
        BrakeStepShare: float
        SeparationRadius: float<meter>
        /// Fastest a body turns on the spot, and at SprintSpeed; in between it goes with the speed.
        StandingTurnRate: float<radianPerSecond>
        SprintTurnRate: float<radianPerSecond>
        TurningAcceleration: float<radianPerSecondSquared>
        FacingIntentDistance: float<meter>
        JockeyDistance: float<meter>
        /// Distance within which an off-ball player making a slow positional adjustment keeps his body open toward the ball.
        OffBallWatchDistance: float<meter>
        /// Fastest a player moves backward, against the way his body faces.
        BackpedalSpeed: float<meterPerSecond>
        /// Fastest a player moves square to the way his body faces.
        SidestepSpeed: float<meterPerSecond>
        StandingHeight: float<meter>
        JumpSpeed: float<meterPerSecond>
        /// Share of his force a player loses as his match condition goes from full to empty.
        ConditionForceLoss: float
        /// Share of his force a player loses with his fast reserve empty.
        ReserveForceLoss: float
        /// Critical speed: running above it spends the fast reserve, below it refills it.
        CriticalSpeed: float<meterPerSecond>
        /// Distance above critical speed a full reserve holds (D'): about a dozen hard sprints.
        ReserveDistance: float<meter>
        /// Time constant of the reserve's refill while standing.
        ReserveRefillSeconds: float<second>
        /// How much Stamina changes what running costs: the drain of an average player is scaled by
        /// `1 + StaminaDrainGain * (0.6 - Stamina / 100)`.
        StaminaDrainGain: float
        /// Condition lost per second running at `ConditionEffortSpeed`.
        ConditionDecayPerSecond: float
        /// Speed counted as full effort for the condition a player spends.
        ConditionEffortSpeed: float<meterPerSecond>
        /// Power of the share of full effort that sets the drain: above one, a sprint costs more per metre than a jog.
        ConditionEffortExponent: float
        /// Least share of full-effort drain a player pays, standing included.
        ConditionEffortFloor: float
        RecoveryPerSecond: float
        /// Condition under which a player is reported as exhausted (ConditionCritical), once per match.
        FatigueSignalCondition: float
        ReactiveRadius: float<meter>
        /// Distance from his spot at which a man moving with the shape reaches his running pace. Nearer, he goes from
        /// a walk at `ReactiveRadius` toward it: the shape moves only as fast as the ball, and is kept at a walk.
        PaceEaseDistance: float<meter>
        /// A marker, a man regrouping or one taking his place for a restart reaches his full effort only this far
        /// from where he has to be; nearer, he eases toward a jog (regrouping) or a walk.
        DutyEaseDistance: float<meter>
        /// A set-piece run sidesteps any body closer than this that stands ahead on its path.
        SetPieceAvoidRadius: float<meter>
        /// No player's target lies closer than this to a body lying on the pitch.
        DownedBodyClearance: float<meter>
        /// A defender going to the ball goes round the carrier's body at this distance instead of through it.
        CarrierBodyClearance: float<meter>
        /// A player waiting at his mark for a restart sways around the ball by up to this much, over this period.
        SetPieceIdleSway: float<meter>
        SetPieceIdlePeriod: float<second>
        CommittedRunDuration: int<subtick>
        /// Share of the jog-to-sprint range a carrier uses with the ball at their feet.
        CarryEffort: float
        /// The share he uses with nobody ahead of him for `CarryOpenRoom`; in between it grows with the room.
        CarryOpenEffort: float
        CarryOpenRoom: float<meter>
        /// Share of the jog-to-sprint range at which a man far out of his place goes to it, by what his side is doing:
        /// attacking, breaking after winning the ball, defending, falling back.
        AttackShapeEffort: float
        BreakShapeEffort: float
        DefendShapeEffort: float
        RetreatShapeEffort: float
        /// A carrier with an opponent this close to the ball slows toward `CloseControlSpeed`, reaching it with the
        /// opponent at his boot.
        CloseControlDistance: float<meter>
        /// Fastest a carrier moves with an opponent at the ball: every stride is a touch to keep it from him.
        CloseControlSpeed: float<meterPerSecond>
    }

/// Stride clock. Step frequency rises with speed and falls with leg length (pendulum scaling), so ball touches
/// and the viewer's feet share one cadence.
[<Struct>]
type GaitConfig =
    {
        StepFrequencyBase: float
        StepFrequencyPerSpeed: float
        StepFrequencyMax: float
        ReferenceLegLength: float<meter>
        StandingSpeed: float<meterPerSecond>
        CarryTouchPhase: float
        /// Cycles before a carry touch at which the touching foot leaves the ground to swing to the ball.
        CarrySwingLead: float
    }

/// How one part of the boot shapes a kicked ball. `Spread` is the direction error (radians, one sigma) of a player
/// with no technique. `SideSpinPerSpeed` is the side spin per m/s of launch; its sense belongs to the surface: the
/// inside curls the ball toward the kicking foot's inside, the outside away from it.
[<Struct>]
type StrikeSurfaceConfig =
    { Spread: float
      SideSpinPerSpeed: float }

/// Contact surfaces of the boot. The surface is chosen from the foot, the direction across the body and the launch
/// speed; technique, pressure and balance at contact set how far a delivery strays from its aim.
type StrikeTechniqueConfig =
    {
        Inside: StrikeSurfaceConfig
        Instep: StrikeSurfaceConfig
        Outside: StrikeSurfaceConfig
        /// Angle (radians) toward the kicking foot's outer side beyond which the outside of the boot is used.
        OutsideAngle: float
        InstepSpeed: float<meterPerSecond>
        /// Share of the surface spread a perfect technique removes.
        TechniqueShare: float
        PressureRadius: float<meter>
        PressureSpreadPerOpponent: float
        /// Share of the pressure effect a fully composed player ignores.
        ComposureShield: float
        OffBalanceSpread: float
        /// Angle (radians) between the body and the strike up to which the hips do not get in the way.
        TurnFree: float
        /// How many times its spread a strike straight behind the body adds.
        TurnSpread: float
        /// Share of the boot's speed lost by a strike straight behind the body.
        TurnSpeedCost: float
    }

/// What one contact surface of the body does to a ball it meets. `EffectiveMass` is the mass the ball feels
/// behind the surface at the instant of contact (the boot, the shin that follows it, a share of the body), and
/// `MaxSpeed` is how fast an average player can swing that surface.
[<Struct>]
type SwingSurfaceConfig =
    { EffectiveMass: float<kilogram>
      Restitution: float
      MaxSpeed: float<meterPerSecond> }

/// The strike as a collision between a moving effector and the ball. The decision asks for a ball velocity and
/// spin; the swing that produces it is solved from these constants and then executed with error.
type SwingConfig =
    {
        Instep: SwingSurfaceConfig
        Inside: SwingSurfaceConfig
        Outside: SwingSurfaceConfig
        Head: SwingSurfaceConfig
        /// Coulomb friction between the surface and the ball at contact.
        Friction: float
        /// Share of a surface's `MaxSpeed` a player of Strength 50 and technique 50 reaches; each point of Strength
        /// or technique above 50 adds `SpeedPerStrength` or `SpeedPerTechnique`, each point below takes it away.
        SpeedBase: float
        SpeedPerStrength: float
        SpeedPerTechnique: float
        /// Factor on the swing speed of a player who is off balance.
        OffBalanceSpeed: float
        /// Largest offset of the contact point from the line through the ball's centre, as a share of the radius.
        /// Spin that would need more than this is only partly produced.
        MaxOffset: float
        /// Relative sigma of the foot speed of a player with no technique, and extra sigma when off balance.
        SpeedErrorTechnique: float
        SpeedErrorOffBalance: float
        /// Sigma of the vertical offset of the contact point relative to the lateral one for ordinary strikes.
        VerticalRatio: float
    }

/// Fixed-step collision, balance and recovery controls. Geometry fallbacks are
/// explicit so missing player morphology never silently changes contact reach.
/// One part of the body as the ball meets it. `Restitution` is the bounce of the surface held still; `Friction` the
/// Coulomb grip on the ball; `MaxGive` the fastest the player can draw the surface back along the ball's path to
/// cushion it, so a ball faster than he can give to comes off him.
[<Struct>]
type BallSurfaceConfig =
    { Restitution: float
      Friction: float
      MaxGive: float<meterPerSecond> }

type ContactConfig =
    {
        BodyRadiusFallback: float<meter>
        BodyRadiusScale: float
        CapsuleLowerHeightRatio: float
        CapsuleUpperHeightRatio: float
        HeadRadius: float<meter>
        LegRadius: float<meter>
        FootRadius: float<meter>
        HandRadius: float<meter>
        FallbackMass: float<kilogram>
        BallMass: float<kilogram>
        BodyRestitution: float
        BodyFriction: float
        /// How each part of the body meets the ball. A prepared trap retracts the surface; a passive touch does not.
        BallFoot: BallSurfaceConfig
        BallLeg: BallSurfaceConfig
        BallTorso: BallSurfaceConfig
        BallHead: BallSurfaceConfig
        BallControlSpeed: float<meterPerSecond>
        /// Fastest an opponent's shot can arrive and still be cushioned into control; a faster one is only deflected.
        ShotCushionSpeed: float<meterPerSecond>
        /// Restitution of a braced leg or body a faster shot strikes: the block returns the ball instead of killing it.
        ShotBlockRestitution: float
        /// Within this distance of his own goal a player who controls the ball leaves it no speed toward that goal.
        OwnGoalTrapRange: float<meter>
        /// Share of the ideal give, and of the ball's sliding, a receiver with no touch misses; technique closes it.
        TrapMiss: float
        /// Factor on a trap's lost touch while the receiver is off balance.
        OffBalanceTrapMiss: float
        SupportedInverseMassScale: float
        AirborneInverseMassScale: float
        /// Rate at which a player's steps take back the push on his centre of mass, per second.
        StabilityRecoveryPerSecond: float
        /// Height of the centre of mass as a share of stature: it sets how fast the body topples.
        ComHeightShare: float
        /// Share of the solver's change of velocity that moves the centre of mass over the planted feet; the legs
        /// and the studs take the rest.
        ComPushShare: float
        /// Distance from the centre of mass to the edge of a standing player's base of support.
        SupportBase: float<meter>
        /// Share of that base a runner keeps: at speed he is on one foot most of the time.
        RunningBaseShare: float
        /// Speed from which a player is running on one foot.
        SingleSupportSpeed: float<meterPerSecond>
        /// Furthest a player of no agility catches his centre of mass with a step; agility lengthens it by 2/3.
        StepReach: float<meter>
        /// Balance, as the share of his reach the centre of mass has left, from which a staggered player recovers.
        RecoverStabilityThreshold: float
        StaggerAccelerationScale: float
        FallingAccelerationScale: float
        /// Time a felled body takes to reach the ground; he slides to rest over it.
        FallToGroundSeconds: float<second>
        /// Time he lies on the ground, drawn uniformly in [GroundSecondsMin, GroundSecondsMax].
        GroundSecondsMin: float<second>
        GroundSecondsMax: float<second>
        /// Extra time down after a reckless (yellow-worthy) and an excessive (red-worthy) foul.
        GroundRecklessExtra: float<second>
        GroundExcessiveExtra: float<second>
        GetUpSeconds: float<second>
        /// Length of a stagger that does not put him down.
        StaggerSeconds: float<second>
        /// Chance, per (m/s)^2 of speed the body takes into the ground, that a fall from a fair challenge leaves the
        /// player unable to go on.
        FallInjuryPerEnergy: float
        /// Share of those injuries that are severe (severity 4) rather than major (severity 3).
        FallInjurySevereShare: float
        PositionCorrectionPercent: float
        MaximumPositionCorrection: float<meter>
        VelocitySlop: float<meterPerSecond>
        ToiTolerance: float
        SimultaneousTolerance: float
        MaximumImpactIterations: int
        CurvedPathSegments: int
        /// Ticks after a strike during which the striker's own body cannot touch the departing ball.
        StrikeSeparation: int<subtick>
    }

/// Shot-stopping: how fast a keeper reads a strike, how far a dive carries his hands, and what his hands can hold.
type KeeperConfig =
    {
        /// Seconds before an unanticipating keeper (0) reacts to a strike.
        ReactionBase: float<second>
        /// Seconds a fully anticipating keeper (100) saves off ReactionBase.
        ReactionSkill: float<second>
        /// Shoulder-to-glove reach without a dive.
        ArmReach: float<meter>
        /// Half the width of the keeper's set body (hips, legs, arms by the side) that stops a ball without a dive.
        BodyBlockHalfWidth: float<meter>
        /// How close a keeper must be to a carrier's ball to go down on it.
        SmotherReach: float<meter>
        /// Fastest loose ground ball a keeper gathers in his area instead of letting it run.
        LooseBallGatherSpeed: float<meterPerSecond>
        /// How far out a ball nobody controls, running at his goal, is his to get in the way of, whoever played it.
        GoalboundDistance: float<meter>
        /// Seconds spent loading the push-off before the body leaves the ground.
        DiveSetup: float<second>
        /// Lateral dive speed of an average-agility keeper.
        DiveSpeed: float<meterPerSecond>
        /// Longest body extension a dive adds to arm reach.
        MaxDive: float<meter>
        /// Two gloved hands present a larger, softer surface than one bare hand.
        HandRadius: float<meter>
        /// Error (one standard deviation, radians) in the direction of an unpositioned keeper's push-off; his hands
        /// miss by it times the distance they travel.
        PushOffError: float
        /// Ground he makes with his feet, per second, when a shot gives him more time than a full dive needs.
        StepSpeed: float<meterPerSecond>
        /// Time over which a hand already there corrects its error by e: a ball seen for longer is met truer.
        HandCorrection: float<second>
        /// Ticks either side of the planned contact during which the hands are in place.
        HandWindow: int<subtick>
        /// Fastest ball a set keeper with perfect handling holds rather than parries.
        CatchSpeed: float<meterPerSecond>
        /// Restitution of a parry: the hands absorb most of the shot's energy.
        ParryRestitution: float
        /// Radians a keeper at full stretch turns his palm toward the side he reaches, steering a parry wide.
        ParryTurnAtStretch: float
        /// Seconds a keeper keeps a caught ball before distributing it.
        HoldSeconds: float<second>
    }

/// Aerial play: how high a player reaches, how a header is aimed and struck, and how an aerial contest is decided.
/// Behaviour numbers of heading live here, not in the systems, so the balance can be tuned in one place.
type AerialConfig =
    {
        /// Horizontal distance from the head's centre within which a header meets the ball.
        HeadReach: float<meter>
        /// Share of stature below which a ball is under the chin and cannot be headed.
        HeadBandLowRatio: float
        /// Share of stature above which a standing player cannot head the ball and must jump for it.
        JumpCommitRatio: float
        /// Height a jump adds to a standing head at Jumping Reach 0; a leap at 100 adds JumpReachGain more.
        JumpReachBase: float<meter>
        JumpReachGain: float<meter>
        /// Run speed of a player at Pace 0 and the gain at Pace 100, used to decide who can reach a flight in time.
        AerialPaceBase: float<meterPerSecond>
        AerialPaceGain: float<meterPerSecond>
        /// How far ahead the flight is predicted when a player decides whether he can meet it.
        PredictionHorizon: float<second>
        /// Before anyone can claim a flight, the nearest player of each side reads where it drops through this
        /// height, up to ReadHorizon ahead, and runs there, so the ball does not fall between the two teams.
        ReadHorizon: float<second>
        ReadHeight: float<meter>
        /// Share of the distance a player can cover on his acceleration that counts toward a claim. A body takes a
        /// moment to reach its acceleration, so claiming on the full distance leaves no margin to make the contact.
        ClaimRunShare: float
        /// A player further than this from the point he would meet the ball does not contest it.
        ContestRadius: float<meter>
        /// Candidates who can reach the ball within this margin of each other contest it.
        ContestWindow: float<second>
        /// Timing error of a jump (one standard deviation) by a contender of no heading skill; heading closes it.
        JumpTimingError: float<second>
        /// Head start a defender meeting the ball in his own area has: set, goal-side and facing the flight.
        OwnBoxSetSeconds: float<second>
        /// The same head start in the rest of his own half.
        OwnHalfSetSeconds: float<second>
        /// Time a body of twice the average force wins in the air: the stronger shoulder holds its line.
        StrengthSeconds: float<second>
        /// How much sooner a man running at RunUpFullPace toward the ball meets it than one who leaps from standing.
        RunUpSeconds: float<second>
        RunUpFullPace: float<meterPerSecond>
        /// Most time a higher head reach (stature and jump) buys, at 30 cm over an average man's: meeting the ball
        /// higher on its fall is meeting it sooner.
        ReachSecondsMax: float<second>
        /// One standard deviation of a keeper's claim roll, in attribute points.
        KeeperClaimNoise: float
        /// Keeper roll (handling and aerial reach) below which an outfield contender wins the cross.
        KeeperClaimFloor: float
        /// Chance a keeper who claims a ball holds it rather than punching it, before handling scales it.
        KeeperCatchChance: float
        /// Chance a beaten contender of average Aggression fouls the winner of a contested aerial duel (a push, a
        /// held arm, a leap into his back); Aggression 0 halves it and 100 makes it one and a half times as likely.
        AerialFoulChance: float
        /// Share of aerial fouls that are reckless (an arm or elbow swung into the head), worth a caution.
        AerialFoulRecklessShare: float
        /// Distance from the goal within which an attacker heads at goal rather than setting the ball on.
        HeaderShotRange: float<meter>
        /// Half-width of the goal mouth an attacker can head at (the far post area is still inside it).
        HeaderGoalVisibleY: float<meter>
        /// Heading error (rad, one standard deviation) of a header at Heading 100, and the extra error at 0.
        HeaderErrorBase: float
        HeaderErrorSkill: float
        /// Header speed of a player with no heading, the gain at Heading 100, and the share of the incoming speed kept.
        HeaderSpeedBase: float<meterPerSecond>
        HeaderSpeedHeading: float<meterPerSecond>
        HeaderIncomingShare: float
        /// Height a header at goal is aimed at, down from the crossbar (headers are angled down).
        HeaderAimHeightLow: float<meter>
        HeaderAimHeightHigh: float<meter>
        /// Distance a headed clearance travels upfield, and the lateral shift that takes it toward the wing.
        ClearanceMinDistance: float<meter>
        ClearanceMaxDistance: float<meter>
        ClearanceLateralShift: float<meter>
        /// Growth of a headed clearance's direction error per radian the ball is turned from its incoming line.
        ClearanceTurnError: float
        /// Heading error (rad, one standard deviation) of a headed clearance at Heading 100.
        ClearanceErrorBase: float
        /// Growth of a header at goal's error per radian the ball is turned toward the goal, and its growth when a
        /// rival contests it.
        HeaderTurnError: float
        HeaderContestError: float
        /// Height a headed clearance arrives at, so it is lofted over the second line rather than along the turf.
        ClearanceArrivalMin: float<meter>
        ClearanceArrivalMax: float<meter>
        ClearanceSpeedMin: float<meterPerSecond>
        ClearanceSpeedMax: float<meterPerSecond>
        /// Distance band of a header pass to a teammate ahead of the ball.
        HeaderPassMinDistance: float<meter>
        HeaderPassMaxDistance: float<meter>
        HeaderPassSpeedMin: float<meterPerSecond>
        HeaderPassSpeedMax: float<meterPerSecond>
        /// A header with no teammate to meet it is flicked this far toward the goal attacked.
        FlickDistance: float<meter>
        /// In the attacking box a header that is not a shot is knocked down to a teammate about this far away, or
        /// this far toward the penalty spot when nobody is there.
        KnockDownDistance: float<meter>
        /// The pace of a header cushioned down into the box with nobody to lay it off to.
        KnockDownSpeed: float<meterPerSecond>
    }

/// Temporal commitments are separate from the solver's laws and from team
/// movement controls, so agents can change intent without changing physics.
type ContactActionConfig =
    {
        ContainPreparation: int<subtick>
        ShieldPreparation: int<subtick>
        ShoulderPreparation: int<subtick>
        StandingTacklePreparation: int<subtick>
        SlidingTacklePreparation: int<subtick>
        TrapPreparation: int<subtick>
        StrikePreparation: int<subtick>
        HeaderPreparation: int<subtick>
        CommittedDuration: int<subtick>
        /// Longest a receiver holds his receiving stance past CommittedDuration while the ball is still coming to him.
        TrapHoldLimit: int<subtick>
        RecoveryDuration: int<subtick>
        /// A sliding tackler stays on the ground this long after his move: the body glides to rest, then gets up.
        SlideGroundDuration: int<subtick>
        FootReach: float<meter>
        /// Horizontal reach of a sliding tackle's boot from the hips, the body travelling on the ground behind it.
        SlidingReach: float<meter>
        /// A receiver keeps running to where the pass was aimed while the rolling ball will arrive within this of it;
        /// re-solving the meet point for every small deviation turns him away from a run the passer already led.
        ReceptionTargetTolerance: float<meter>
        /// A tackle is only launched when the carrier's body stays at least this far off the boot's path to the ball;
        /// closer, the boot would go through his legs, which is a trip rather than a challenge.
        TackleBodyClearance: float<meter>
        /// A dribbled ball at least this far from the carrier's body is between touches, off his foot: the moment a
        /// defender facing him goes in.
        LooseTouchDistance: float<meter>
        /// A carrier moving at least this fast has a back to come in from: below it he is turning on the spot.
        RunningCarrierSpeed: float<meterPerSecond>
        /// A defender is behind a running carrier when the cosine between the carrier's run and the line from the
        /// carrier to him is below minus this; only a recovering defender challenges from there.
        BehindCarrierCosine: float
        HeadReach: float<meter>
        MaximumReorientation: float<radian>
        ExecutionErrorScale: float<meter>
        MaximumExecutionError: float<meter>
        /// Closing speed under which two bodies touching without a challenge are resting contact, not an event.
        NewImpactThreshold: float<meterPerSecond>
        CarelessRelativeSpeed: float<meterPerSecond>
        /// Closing speed below which a boot that brushes a leg is incidental contact rather than a trip.
        TripCarelessSpeed: float<meterPerSecond>
        RecklessRelativeSpeed: float<meterPerSecond>
        ExcessiveRelativeSpeed: float<meterPerSecond>
        DangerousBallFirstSpeed: float<meterPerSecond>
        /// Speed at which an opponent who runs into the back of a player shielding or receiving the ball (behind him
        /// by BehindCarrierCosine of his facing) charges him carelessly.
        ChargeCarelessSpeed: float<meterPerSecond>
        /// Seconds an average defender (Anticipation 50 counts half of BlockReactionSkill) needs to read a strike
        /// before he can throw a leg at it.
        BlockReactionBase: float<second>
        /// Seconds a fully anticipating defender (100) saves off BlockReactionBase.
        BlockReactionSkill: float<second>
        /// Horizontal distance from his body a defender's stretched leg covers when he lunges at a passing ball.
        BlockReach: float<meter>
        /// Highest ball a lunging leg meets; above it the ball is over him.
        BlockHeight: float<meter>
        /// Boot placement error (one standard deviation) at full stretch.
        BlockError: float<meter>
        /// Ticks either side of the planned contact during which the boot is in place.
        BlockWindow: int<subtick>
        /// Seconds of a strike's flight a defender reads ahead for a ball he could block.
        BlockLookahead: float<second>
    }

/// Action outcomes — pass, shot, duel, cross, GK and dribble success curves,
/// tunable without touching agent logic. (was PassConfig, ShotConfig, DuelConfig,
/// CrossConfig, DribbleConfig, GKConfig, DecisionConfig + IndividualWeights)
type ActionsConfig =
    {
        /// How far a player sees teammates and opponents when he perceives the pitch.
        PerceptionRadius: float<meter>
        /// An idle carrier with an opponent this close decides at once instead of at the decision cadence.
        ReflexDecisionRadius: float<meter>
        PassBaseQuality: float
        PassDistancePenaltyPerMeter: float
        PassLongThreshold: float<meter>
        PassVisionWeight: float
        PassTechnicalWeight: float
        PassJitterBase: float
        /// Speed a ground pass should still carry at the receiver; launch speed is solved from the roll model.
        PassArrivalSpeed: float<meterPerSecond>
        /// Extra arrival speed per metre: longer passes are driven so defenders get less time to close them.
        PassArrivalSpeedGain: float
        MaxPassExecutionDistance: float<meter>
        /// How far past its receiver a pass is followed when checking it against the passer's own goal area.
        PassOwnGoalAreaOverrun: float<meter>
        /// How far past its man a pass toward his own goal line may still be rolling when he misses it.
        PassOwnLineOverrun: float<meter>
        /// How wide of the posts a pass back to the keeper must run on, should he miss it.
        BackPassPostMargin: float<meter>
        /// How near his own goal line a hurried defender will put the ball behind for a corner.
        ClearBehindDistance: float<meter>
        /// How far past the line he aims it.
        ClearBehindOvershoot: float<meter>
        /// A clearance with the foot: how far up the pitch and how far toward its flank it is sent, the height it
        /// comes down to there, and how hard it is struck.
        FootClearanceMinDistance: float<meter>
        FootClearanceMaxDistance: float<meter>
        FootClearanceLateralShift: float<meter>
        FootClearanceArrivalMin: float<meter>
        FootClearanceArrivalMax: float<meter>
        FootClearanceSpeedMin: float<meterPerSecond>
        FootClearanceSpeedMax: float<meterPerSecond>
        /// A defender meets an opponent's ball first time instead of controlling it when it reaches him within this
        /// distance of his own goal with an opponent within FirstTimeClearancePressure of the point he meets it.
        FirstTimeClearanceRange: float<meter>
        FirstTimeClearancePressure: float<meter>
        /// Angular error of a first-time clearance in radians: a base, a share for the touch he lacks (dribbling and
        /// passing), and a factor per radian the ball is turned from the line it came in on.
        FirstTimeClearanceErrorBase: float
        FirstTimeClearanceErrorSkill: float
        FirstTimeClearanceTurnError: float
        /// Beyond this length a pass only goes through the air. Between LoftedPassMinDistance and it, the passer picks
        /// the delivery he believes in more.
        LoftedPassDistance: float<meter>
        /// A receiver ahead of the ball and at most ThroughBallBand onside of the offside line is played into the
        /// space behind it: ThroughBallDepth past the line, never nearer the goal line than ThroughBallKeeperGap, and
        /// only with at least ThroughBallMinRun of run ahead of him.
        ThroughBallBand: float<meter>
        ThroughBallDepth: float<meter>
        ThroughBallKeeperGap: float<meter>
        ThroughBallMinRun: float<meter>
        /// A shorter pass is chipped over an opponent standing within LoftedPassLaneRadius of its ground line, but
        /// only from LoftedPassMinDistance on: closer than that there is no room for the ball to rise and drop.
        LoftedPassMinDistance: float<meter>
        LoftedPassLaneRadius: float<meter>
        /// Launch speed of a lofted pass, from the shortest to a 60 m ball.
        LoftedPassSpeedMin: float<meterPerSecond>
        LoftedPassSpeedMax: float<meterPerSecond>
        /// Height the lofted ball is aimed to arrive at, at the receiver's lead point.
        LoftedPassArrivalHeight: float<meter>
        /// Steps a lofted pass gives the defence to close while it hangs in the air (see PassIntercept.loftedMargin).
        LoftedPassContestSteps: int
        /// Execution error (rad, one standard deviation) of a world-class finisher striking unopposed.
        ShotErrorBase: float
        /// Extra execution error (rad) for a finisher at 0 rather than 100.
        ShotErrorSkill: float
        /// Vertical error as a share of horizontal: height is controlled by the strike, direction by the body.
        ShotVerticalErrorRatio: float
        /// Gap kept inside the post by a finisher at 0 when picking a corner; better finishers aim tighter.
        ShotPostMargin: float<meter>
        /// Upper bound of the sidespin a shooter can impart to curl the ball around the keeper.
        ShotCurlSpin: float<radianPerSecond>
        /// Strike speed of a finisher with no strength, struck for power rather than placement.
        ShotSpeedBase: float<meterPerSecond>
        /// Extra full-power strike speed of a finisher at Strength 100.
        ShotSpeedStrength: float<meterPerSecond>
        /// Share of strike speed given up to place a finish tight to the post with the side of the foot.
        ShotPlacementSpeedCost: float
        ShotSideFootDistance: float<meter>
        ShotInstepDistance: float<meter>
        ShotPlacementFloor: float
        ShotRangePlacementFloor: float
        /// Share by which four opponents within 6 m widen the shooter's error (the error grows by up to this share).
        ShotPressureError: float
        /// How much of itself the error adds for every ShotSideFootDistance past ShotSideFootDistance: the further out, the
        /// harder a ball has to be hit.
        ShotRangeError: float
        /// Chance that a world-class finisher, unopposed, mis-hits the strike (skews or scuffs it).
        ShotMisHitBase: float
        /// Extra mis-hit chance of a finisher at 0 rather than 100.
        ShotMisHitSkill: float
        /// Extra mis-hit chance with four or more opponents within 6 m.
        ShotMisHitPressure: float
        /// Direction error of a mis-hit as a multiple of the clean strike's.
        ShotMisHitSpread: float
        /// Share of the strike speed a mis-hit keeps.
        ShotMisHitPace: float
        /// Mean extra elevation (rad) of a mis-hit: a ball struck under its centre climbs.
        ShotMisHitLift: float
        CrossArrivalHeight: float<meter>
        /// A cross is offered only from wider than this and within CrossMaxDepth of the goal line.
        CrossMinWidth: float<meter>
        CrossMaxDepth: float<meter>
        /// The delivery zone a cross is aimed into: this near and far from the goal line, this wide either side.
        CrossZoneNear: float<meter>
        CrossZoneFar: float<meter>
        CrossZoneHalfWidth: float<meter>
        /// A team-mate further than this from the delivery zone is not a cross target.
        CrossTargetRadius: float<meter>
        /// Metres of distance to the zone a target's aerial skill at 100 is worth when choosing who to cross to.
        CrossTargetSkillWeight: float<meter>
        /// Delivery quality gained per Crossing point above 60, and the bonus over a ground pass of the same length.
        CrossQualitySkillGain: float
        CrossQualityBonus: float
        /// Delivery speed: a base, a gain per metre of the cross, and the band it is held in.
        CrossSpeedBase: float<meterPerSecond>
        CrossSpeedPerMeter: float
        CrossSpeedMin: float<meterPerSecond>
        CrossSpeedMax: float<meterPerSecond>
        /// Backspin on a cross, and sidespin per metre the ball travels across the pitch.
        CrossBackspin: float<radianPerSecond>
        CrossSideSpinPerMeter: float
        GkDistributionPressureRadius: float<meter>
        DribbleBaseSuccess: float
        TackleBaseSuccess: float
        DecisionSoftmaxTemperature: float
        PerceptionConeAngle: float
        LaneClearBlockRadius: float<meter>
        /// Condition at which half of what tiredness takes from a player's mind is gone.
        CognitiveFatigueMidpoint: float
        CognitiveFatigueSteepness: float
        CognitiveFatigueFloor: float
        MemoryPassFailWeight: float
        MemoryDuelWeight: float
        MemoryMentalDecay: float
    }

/// Who strikes a restart: the weights of the attributes each kind rewards. Each triple sums to one, so a score is
/// a skill-weighted average on the same 0..100 scale as the attributes it blends.
type SetPieceTakerConfig =
    {
        /// A spot kick is decided by nerve more than technique; finishing only shapes where the ball goes.
        PenaltyTakingWeight: float
        PenaltyComposureWeight: float
        PenaltyFinishingWeight: float
        /// A direct free kick is bent over a wall: free-kick technique first, power from range second.
        DirectFreeKickTechniqueWeight: float
        DirectFreeKickLongShotsWeight: float
        /// A corner is a delivery: crossing first, dead-ball technique second.
        CornerCrossingWeight: float
        CornerFreeKickWeight: float
        /// A flank player takes a throw-in only within this distance of the spot; a flank player farther away walks
        /// there for most of the preparation, so the nearest outfielder throws instead.
        ThrowInFlankReach: float<meter>
    }

/// Where every participant stands for a restart. Distances are measured from the spot or from the goal the
/// restarting side attacks; the fields name the shape they set, so a tuning change reads in football terms.
type SetPieceLayoutConfig =
    {
        /// Law 15: the thrower's feet stay on or just beyond the line; the planner accepts up to 1 m beyond.
        ThrowInTakerBeyondLine: float<meter>
        /// The three throw-in options: a run down the line, a pass infield, and a safe pass back to the thrower.
        ThrowInDownLineAhead: float<meter>
        ThrowInDownLineInset: float<meter>
        ThrowInInfieldAhead: float<meter>
        ThrowInInfieldInset: float<meter>
        ThrowInBackBehind: float<meter>
        ThrowInBackInset: float<meter>
        /// An opponent this close to an option's mark is pressing it; the thrower plays the least pressed option.
        ThrowInPressureRadius: float<meter>
        /// A marker stands this far goal-side of the option he marks, close enough to reach a pass to it first.
        ThrowInMarkerDistance: float<meter>
        /// An opponent's mark at a throw-in stands at least this far inside the touchline.
        ThrowInOpponentInset: float<meter>
        /// The receiver's check run: he steps this far toward the thrower as the ball is released, to meet it.
        ThrowInCheckRunDistance: float<meter>
        /// A receiver farther than this from his option does not take it: the restart would wait for him to run there.
        ThrowInMaxOptionWalk: float<meter>
        /// A backward pass from the centre is struck this far into the kicking side's own half.
        KickOffReceiverDepth: float<meter>
        /// Law 8.1 is measured from the halfway line; this margin keeps the players off the line after rounding.
        KickOffHalfMargin: float<meter>
        /// Goal kick: the centre backs stand this deep and this wide, the midfield option sits deep, the full backs wide.
        GoalKickCentreBackDepth: float<meter>
        GoalKickCentreBackWidth: float<meter>
        GoalKickMidfieldDepth: float<meter>
        GoalKickFullBackDepth: float<meter>
        GoalKickFullBackWidth: float<meter>
        /// The two opponents who press the centre backs stand just outside the area and a little wide of the posts.
        GoalKickPressDepth: float<meter>
        GoalKickPressWidth: float<meter>
        /// A centre back is pressed when opponents stand this close to his mark; the goalkeeper plays short when
        /// the less pressed one has at most GoalKickShortMaxPressers opponents within reach.
        GoalKickShortRadius: float<meter>
        GoalKickShortMaxPressers: int
        /// Share of goal kicks a balanced side plays long whatever the press, and its change per unit of Directness
        /// (0..1) away from balanced: building from the back is a choice of style.
        GoalKickLongShare: float
        GoalKickLongShareDirectness: float
        /// A long kick drops this far in front of the opponents' back line; his marker stands this far goal-side.
        GoalKickLongLineGap: float<meter>
        GoalKickLongMarkGap: float<meter>
        /// The long goal kick lands this deep in the opponents' half, no wider than this on either flank.
        GoalKickLongDepth: float<meter>
        GoalKickLongMaxWidth: float<meter>
        /// Aerial threat weights for choosing the target of a long goal kick; a header needs timing and height.
        AerialHeadingWeight: float
        AerialJumpWeight: float
        AerialStrengthWeight: float
        /// The arc line sits this far outside the penalty area; players stand on it, not inside the box.
        PenaltyArcMargin: float<meter>
        /// The penalty taker's run-up mark: this far back from the spot, and this far to the side.
        PenaltyRunUpDepth: float<meter>
        PenaltyRunUpWidth: float<meter>
        /// The direct free-kick taker's run-up mark: this far behind the ball on the line to goal, and to the side.
        DirectFreeKickRunUpDepth: float<meter>
        DirectFreeKickRunUpWidth: float<meter>
        /// A goal kick or free kick sent at least this far is run up to, from this far behind the ball and to the side.
        LongKickDistance: float<meter>
        LongKickRunUpDepth: float<meter>
        LongKickRunUpWidth: float<meter>
        /// The dropped-ball receiver waits this far from the spot on his own side, and steps in once the ball lands.
        DroppedBallStandoff: float<meter>
        /// The arc is spread over this half width either side of the goal's centre line.
        PenaltyArcMaxWidth: float<meter>
        /// Radius of the ring in the centre circle where every player not kicking waits during a shootout (Law 10.3).
        ShootoutCircleRadius: float<meter>
        /// How far outside the penalty area the kicking side's goalkeeper waits on the goal line during a shootout.
        ShootoutKeeperLineOffset: float<meter>
        /// Defenders who stay back for a counter; the count is the shape the penalty layout keeps.
        PenaltyRestDefenders: int
        /// Corners: runners attack the zones; a fifth joins from the late minute when the side is not ahead.
        CornerRunners: int
        CornerLateRunners: int
        CornerLateMinute: int<matchMin>
        /// Runners wait inside the area, this far from goal, spread this far either side of the centre line.
        CornerRunnerStartDepth: float<meter>
        RunnerStartSpread: float<meter>
        /// The corner zones, in the order the runners are ranked: spot and far post, then near post, centre and far edge.
        CornerSpotRunDepth: float<meter>
        CornerFarPostRunDepth: float<meter>
        CornerFarPostRunWidth: float<meter>
        CornerNearPostRunDepth: float<meter>
        CornerNearPostRunWidth: float<meter>
        CornerCentreRunDepth: float<meter>
        CornerCentreRunWidth: float<meter>
        CornerFarEdgeRunDepth: float<meter>
        CornerFarEdgeRunWidth: float<meter>
        /// Shares of the corners swung to the near post, the centre of the six-yard line and the far post; the rest go to
        /// the penalty spot.
        CornerNearPostShare: float
        CornerCentreShare: float
        CornerFarPostShare: float
        /// Second-ball players wait on the edge of the area, spread either side of the centre line.
        CornerSecondBallDepth: float<meter>
        CornerSecondBallWidth: float<meter>
        CornerSecondBallCount: int
        /// The short option stands just off the goal line, 10 m along it from the flag, where a pass is safe.
        CornerShortDepth: float<meter>
        CornerShortInset: float<meter>
        /// Players with no job wait this deep, within this width of the centre line.
        CornerSupportDepth: float<meter>
        SupportWidth: float<meter>
        /// The keeper sits half a metre off his line, a little towards the far post, to reach a flick at either post.
        CornerKeeperDepth: float<meter>
        CornerKeeperFarPost: float<meter>
        /// Zonal defenders stand on the six-yard line; the best header takes the near post.
        CornerZonalDepth: float<meter>
        CornerZonalWidth: float<meter>
        CornerZonalCount: int
        /// The six-yard line of a side that defends corners zonally, and the runners it still marks.
        CornerFullZonalWidth: float<meter>
        CornerFullZonalCount: int
        CornerFullZonalMarkers: int
        /// Men left on the six-yard line when the rest mark man to man, and when two forwards wait for the counter.
        CornerManMarkZonalCount: int
        CornerStayForwardZonalCount: int
        /// A post guard covers the near post, just inside the six-yard line.
        CornerPostGuardDepth: float<meter>
        CornerPostGuardWidth: float<meter>
        /// One defender holds the edge of the area against the second ball.
        CornerEdgeGuardDepth: float<meter>
        /// A forward stays high at this depth from the kicking side's goal, ready for the counter.
        CounterDepth: float<meter>
        /// The forwards who wait when the manager keeps some up, and how far off the centre line they stand.
        StayForwardCount: int
        CounterWidth: float<meter>
        /// A marker stands this much goal-side of his runner, so he meets the runner before the ball does.
        MarkerGoalSideDepth: float<meter>
        /// Share of his runner's pace a marker matches. The runner knows where he is going and the marker answers him, so
        /// below 1 he trails by a step that grows with the run.
        MarkerPaceShare: float
        /// Players who stay back against the counter, on the flanks of the kicking side's own half.
        RestDefenceDepth: float<meter>
        RestDefenceWidth: float<meter>
        RestDefenceCount: int
        /// Free-kick players with no job stay between these depths from the goal they attack.
        LeftoverMinDepth: float<meter>
        LeftoverMaxDepth: float<meter>
        /// The defending line of a crossed free kick stands this far from goal: the spot's depth less the margin, clamped.
        CrossLineMinDepth: float<meter>
        CrossLineMaxDepth: float<meter>
        CrossLineMargin: float<meter>
        /// Players on a line are spread this far either side of the centre line, about the width of the box.
        DefenceLineSpread: float<meter>
        /// Where the keeper waits for a crossed free kick: off his line, a little past the middle toward the far post.
        CrossKeeperDepth: float<meter>
        CrossKeeperFarPost: float<meter>
        /// A crossed free kick is guarded by this many men on the ball's line to the near post.
        CrossedWallPlayers: int
        /// Attacking runners who start on the line, up to the four zones below.
        CrossRunners: int
        /// Crossed runners' zones: spot, far post, near post, centre.
        CrossSpotRunDepth: float<meter>
        CrossFarPostRunDepth: float<meter>
        CrossFarPostRunWidth: float<meter>
        CrossNearPostRunDepth: float<meter>
        CrossNearPostRunWidth: float<meter>
        CrossCentreRunDepth: float<meter>
        /// Men in a wall stand shoulder to shoulder: this far apart across the wall's line.
        WallSpacing: float<meter>
        /// The wall size table: central within WallCentralWidth of the centre line, half-wide to WallWideWidth, wide beyond.
        WallCentralWidth: float<meter>
        WallWideWidth: float<meter>
        /// Outfielders who are never walled, so they stay free to mark.
        WallKeptFree: int
        /// Distances at which the wall size steps down: near inside WallNearRange, the rest inside WallMidRange.
        WallNearRange: float<meter>
        WallMidRange: float<meter>
        WallCentralNear: int
        WallCentralMid: int
        WallCentralFar: int
        WallHalfWideNear: int
        WallHalfWideFar: int
        WallWideNear: int
        WallWideFar: int
        /// The keeper stands this fraction of the way from the centre to the far post, on the goal line.
        DirectKeeperFarPost: float
        /// The decoy stands behind the ball and to one side; behind is at least the ball clearance, so the kick is not cancelled.
        DecoyBehindBall: float<meter>
        DecoyLateral: float<meter>
        /// The attacker beside the wall's end stands this far towards goal from the last wall man.
        WallEndOffset: float<meter>
        /// Attackers wait in the box for rebounds, this deep and spread this wide, and run to the point this deep.
        BoxRunnerDepth: float<meter>
        BoxRunnerWidth: float<meter>
        BoxRunnerRunDepth: float<meter>
        BoxRunnerCount: int
        /// Defenders not in the wall stand on the edge of the area, just outside it.
        DirectZonalDepth: float<meter>
        /// A short free kick is passed to one of the nearest outfielders this far away.
        ShortPassMinDistance: float<meter>
        ShortPassMaxDistance: float<meter>
        ShortPassCandidates: int
    }

/// Dead-ball pacing and geometry: restart delays, wall setup, corner/free-kick targets.
type SetPieceConfig =
    {
        /// Law-driven preparation before a restart may be authorized, measured from the award (see Timing in
        /// docs/plans/SET_PIECES_PLAN.md). Medians sit inside the broadcast ranges for each kind; a restart whose
        /// players never settle is authorized once prep plus MaxSetupExtraSeconds has passed.
        KickOffPrep: float<second>
        ThrowInPrep: float<second>
        CornerPrep: float<second>
        GoalKickPrep: float<second>
        FreeKickPrep: float<second>
        /// Short midfield/own-half free kicks without a wall resume briskly once opponents are clear.
        QuickFreeKickPrep: float<second>
        DirectFreeKickPrep: float<second>
        PenaltyPrep: float<second>
        ShootoutKickPrep: float<second>
        DroppedBallPrep: float<second>
        /// Natural deterministic spread (+/- share) around each kind's prep time so restarts never feel metronomic.
        PrepVariance: float
        /// A trailing side late in the match speeds up set-piece preparation by this factor.
        PrepHurryScale: float
        /// A leading side late in the match stretches set-piece preparation by this factor.
        PrepDelayScale: float
        /// Maximum stagger across attacking box-run starts after authorization so runners do not launch in lockstep.
        RunnerStaggerMaxSeconds: float<second>
        /// Fastest and slowest defensive marker reaction lag after their runner starts, scaled by Anticipation/Marking.
        MarkerReactionMinSeconds: float<second>
        MarkerReactionMaxSeconds: float<second>
        /// Organic positional jitter applied before legal guards so players cluster naturally instead of on a ruler grid.
        LayoutOrganicJitter: float<meter>
        /// The referee stops waiting for the players to settle this long after the preparation time has passed.
        MaxSetupExtraSeconds: float<second>
        /// A restart also waits, up to this much longer, until its law is met where the players stand: own halves and
        /// the centre circle at a kick-off (Law 8), 9.15 m at a free kick or corner (Laws 13, 17), 2 m at a throw-in
        /// (Law 15). RestartLawTolerance is the margin a referee cannot see.
        RestartLawfulMaxWait: float<second>
        RestartLawTolerance: float<meter>
        /// The gate reads an opponent where he will be this long from now, at his current velocity.
        RestartLawLookahead: float<second>
        /// A player within this distance of his mark counts as set; a looser bound lets a restart start while a
        /// defender is still walking, a tighter one stalls it on a player who cannot quite reach his spot.
        SettleTolerance: float<meter>
        /// Team-mates of a thrower within this distance of the spot are waited for; nobody else is.
        ThrowInSettleRadius: float<meter>
        /// The thrower waits until his planned receiver or a short option is at least this far from every opponent.
        ThrowInFreeDistance: float<meter>
        /// A throw-in team-mate is set only once he is this slow on his point.
        ThrowInSettleSpeed: float<meterPerSecond>
        /// How much more room from his nearest opponent a short option needs for the thrower to switch to him.
        ThrowInSwitchMargin: float<meter>
        /// A player who has moved less than StallDistance over the last StallWindowSeconds is blocked by bodies and is
        /// set where he stands, so a restart is not held for a mark he cannot reach.
        StallWindowSeconds: float<second>
        StallDistance: float<meter>
        /// The taker runs at the ball for this long before the restart is cancelled and replanned.
        ApproachTimeoutSeconds: float<second>
        WallDistance: float<meter>
        DirectFreeKickRange: float<meter>
        /// Beyond this far off the centre line the angle is too narrow to shoot from, so a free kick is crossed instead.
        DirectFreeKickLateral: float<meter>
        /// An indirect free kick within this range of goal is crossed into the box, otherwise it is passed short.
        IndirectCrossRange: float<meter>
        /// Within this depth of goal and at least this far wide of the centre, a delivery into the box beats a weak shot.
        CrossedFreeKickMaxDepth: float<meter>
        CrossedFreeKickMinLateral: float<meter>
        /// Chance that a corner offers a short option instead of the cross, drawn from the restart's identity.
        CornerShortChance: float
        /// How far behind the corner spot the taker waits, along the goal line into the pitch.
        CornerTakerOffset: float<meter>
        /// How far every player but the executor stands from the ball before the kick is authorized.
        BallClearance: float<meter>
        TargetTolerance: float<meter>
        MaxTargetDistance: float<meter>
        /// Law 8.2: opponents of the player receiving a dropped ball stand at least this far from the spot.
        DroppedBallDistance: float<meter>
        /// Law 8.2: the referee drops the ball, and it is in play once it touches the ground. It is held this high
        /// until the restart is authorized, and nobody may play it before it lands.
        DroppedBallReleaseHeight: float<meter>
        /// How fast the referee lifts the ball from the ground to that height once he stands at it.
        DroppedBallLiftSpeed: float<meterPerSecond>
        /// Corner and crossed free kick: the arrival height at the runner's point, and the pace of the delivery.
        CrossArrivalMin: float<meter>
        CrossArrivalMax: float<meter>
        CrossSpeedMin: float
        CrossSpeedMax: float
        /// Spin of a delivery at full Crossing, rad/s; the side spin that bends the ball is this times Crossing/100.
        SetPieceCurlSpin: float
        /// Delivery error as a fraction of the distance flown: Base plus Skill times (1 - Crossing / 100).
        CrossErrorBase: float
        CrossErrorSkill: float
        /// Throw-in error as a fraction of the distance thrown: a throw is a short pass, not a delivery.
        ThrowInErrorBase: float
        ThrowInErrorSkill: float
        /// The wall's top is this high, and a jumping wall adds this to it, so a ball under it at the wall is blocked.
        WallTopHeight: float<meter>
        WallJumpHeight: float<meter>
        /// Direct free kick search: each launch (speed m/s, top spin rad/s) is tried in this order and the first
        /// that clears the wall and dips under the bar is taken.
        DirectFreeKickSpeeds: float[]
        DirectFreeKickTopSpins: float[]
        /// Aim height is drawn uniformly in this band, which sits just under the bar.
        DirectFreeKickAimMin: float<meter>
        DirectFreeKickAimMax: float<meter>
        /// Aim is drawn uniformly this far inside the post, then pulled a further DirectFreeKickPostMargin scaled by
        /// (1 - FreeKick / 100): a better taker runs it closer.
        DirectFreeKickPostAimMin: float<meter>
        DirectFreeKickPostAimMax: float<meter>
        DirectFreeKickPostMargin: float<meter>
        FreeKickErrorBase: float
        FreeKickErrorSkill: float
        /// Penalty: side (each of left and right), then the chance of a low strike; the rest of the kicks go centre.
        PenaltySideChance: float
        PenaltyLowChance: float
        /// Penalty aim is pulled inside the post by this times (1 - Penalty / 100).
        PenaltyPostMargin: float<meter>
        /// A low penalty is struck under this height; a high one above it, up to just under the bar.
        PenaltyLowHeightMax: float<meter>
        /// The chance a penalty is scored, which sets the xG a penalty carries in the match statistics.
        PenaltyExpectedGoal: float
        PenaltySpeedMin: float
        PenaltySpeedMax: float
        /// Pace a placed penalty gives up, as a fraction of its power at the post; a standing ball placed in the corner
        /// keeps most of its pace, unlike an open-play shot that is struck on the move.
        PenaltyPlacementSpeedCost: float
        PenaltyErrorBase: float
        PenaltyErrorSkill: float
        /// Keeper guess: the chance of diving to each side; the rest stay. A dive on the wrong side reaches only this
        /// fraction of his arm reach.
        PenaltyKeeperSideChance: float
        PenaltyWrongSideReach: float
        /// A keeper who guessed the side has already pushed off along his line when the ball is struck.
        PenaltyEarlyStride: float<meter>
        /// A keeper who commits to a side dives toward this fraction of the half goal.
        PenaltyKeeperDiveFraction: float
        /// Throw-in: the hands go back for this long before the release, and the follow-through runs after it.
        ThrowInWindUpSeconds: float<second>
        ThrowInFollowThroughSeconds: float<second>
        /// Height of the ball held over the head at the throw; the hands release it from here.
        ThrowInHandHeight: float<meter>
        /// The release arrives at the receiver's chest or feet, within this height band.
        ThrowInArrivalMin: float<meter>
        ThrowInArrivalMax: float<meter>
        ThrowInSpeedMin: float
        ThrowInSpeedMax: float
        ThrowInMaxSpeed: float
        /// A throw beyond this distance is a long throw, which needs this much Strength.
        LongThrowDistance: float<meter>
        LongThrowMinStrength: int
        /// Goal kick long ball: arrival height band and pace.
        GoalKickArrivalMin: float<meter>
        GoalKickArrivalMax: float<meter>
        GoalKickSpeedMin: float
        GoalKickSpeedMax: float
        Takers: SetPieceTakerConfig
        Layout: SetPieceLayoutConfig
    }

/// The collective mind — utility weights, emergent loops, blackboard windows,
/// shape. (was CollectiveWeights + UtilityWeights + MatchSituation + Influence +
/// TeamDirector/Reactive/WinProb weights)
type TeamConfig =
    {
        UtilityAttackingWeight: float
        DirectiveHysteresis: float
        TransitionWindow: int<subtick>
        /// Longest a side goes on breaking after it wins the ball, while the other side is not back yet.
        BreakWindow: int<subtick>
        EmergentCompactnessStep: float
        EmergentPressingStep: float
        EmergentWingplayStep: float
        EmergentSpreadRange: float<meter>
        EmergentEventWindow: int<subtick>
        EmergentPressPerDuel: float
        EmergentWingPerCross: float
        EmergentWidthWeight: float
        EmergentChannelEdge: float<meter>
        EmergentChannelSmoothing: float
        /// Weight of each new look at the back line in LineSeen, and how far from halfway the ball may be for the line to
        /// be read: near either goal it says where the ball is, not where the team defends.
        EmergentLineSmoothing: float
        EmergentLineBallRange: float<meter>
        EmergentPressThreshold: float
        RoleBiasStrength: float
        WinProbGoalDiffWeight: float
        WinProbXgDiffWeight: float
        WinProbMomentumWeight: float
        WinProbMinuteWeight: float
        RiskLateMinute: int<matchMin>
        PatternCenterBias: float
        PatternWingBias: float
        TacticalFamiliarityGain: float
        LooseBallCoverDistance: float<meter>
        WeakSideSeparation: float<meter>
    }

/// Referee behaviour — foul severity, cards, VAR, advantage, home-card bias.
/// (was FoulAnalysis consts + RefereeWeights + HomeAdvantage card parts)
type DefensiveTransitionConfig =
    {
        ReevaluateTicks: int<tickDelta>
        Commitment: int<subtick>
        MaxPressDuration: int<subtick>
        StabilizationHold: int<subtick>
        BaseArrivalWindow: float<second>
        PressArrivalExtension: float<second>
        LocalArrivalWindow: float<second>
        CoverArrivalWindow: float<second>
        HandoffAdvantage: float<second>
        MinimumPressIntensity: float
        MinimumPressCondition: float
        MinimumLocalPlayers: int
        LocalSurplus: int
        ApproachOffset: float<meter>
        /// How far goal-side of the ball the man containing the carrier stands: close enough that a loose touch
        /// reaches him, far enough that one push past him does not beat him.
        ContainDistance: float<meter>
        /// The man on the ball challenges, rather than jockeys, once this many team-mates stand goal-side of the ball
        /// within `EngageSupportRadius` of it, ready to take the carrier if the challenge misses.
        EngageSupportCount: int
        EngageSupportRadius: float<meter>
        CarrierPrediction: float<second>
        CoverDepth: float<meter>
        BeatenMargin: float<meter>
        EscapeProgress: float<meter>
        ThreatGoalDistance: float<meter>
        /// Within this distance of its own goal a retreating side always sends its quickest goal-side defender to the
        /// ball, however far he has to go: a block that leaves the carrier free lets him walk into the box. Further out
        /// it sends one only if he arrives within `LocalArrivalWindow`, so the block is not pulled apart to chase.
        EngageGoalDistance: float<meter>
        CentralHalfWidth: float<meter>
        RetreatBallGap: float<meter>
        DepthConeSlope: float
        DepthSafety: float<meter>
        ScreenFraction: float
        /// Most outfielders still ahead of the ball for a retreat to be over: the block is back and can press again.
        SettledStragglers: int
        /// Men who step onto the lanes to the nearest receivers when a side of neutral intensity presses.
        MaximumScreens: int
        /// Men more who do so at full intensity, each one out of the block behind.
        PressExtraScreens: int
        CoverEffort: float
        /// Share of sprint pace a marker or a lane screen runs at: a man tracked at a jog is a man left free.
        MarkEffort: float
        RecoveryEffort: float
    }

type RefereeConfig =
    {
        /// Chance each physically judged severity is sanctioned: careless fouls are booked only for what the contact
        /// alone cannot show (a promising attack stopped, persistent infringement); reckless means a caution and
        /// excessive force a dismissal (Law 12), short of the referee misjudging it.
        FoulMinorChance: float
        FoulTacticalChance: float
        FoulYellowWorthyChance: float
        FoulRedWorthyChance: float
        SecondYellowSuspension: bool
        VarOffsideMargin: float<meter>
        AdvantageWindow: int<subtick>
        LastManFactor: float
        /// Multiplies the discretionary booking chance (careless fouls and the last-man bonus) of an already booked
        /// player: referees caution a booked player again for a reckless foul, rarely for a careless one.
        BookedLeniency: float
        /// Same for a challenge judged reckless: severity reads the offender's speed only, a proxy referees resolve in
        /// a booked player's favour when it is borderline.
        BookedRecklessLeniency: float
        /// Chance a minor or tactical foul in the box is given as a penalty; the rest are waved away. Contact in
        /// the box is judged against a clearer standard than in midfield; measured 1.83 box fouls a match against
        /// about 0.3 penalties in top leagues, so about one in six box contacts is given.
        BoxContactAwardChance: float
        /// The officials run like players, not teleport: a top speed, and an acceleration that also brakes them
        /// onto their stand.
        OfficialRunSpeed: float<meterPerSecond>
        OfficialAcceleration: float<meterPerSecondSquared>
        /// Under this speed an official faces the ball; above it he faces where he runs.
        OfficialFacePlaySpeed: float<meterPerSecond>
        /// His pace back to the centre spot after a goal: there is no play to follow, so he walks.
        OfficialWalkSpeed: float<meterPerSecond>
        /// Where the referee stands in open play: this far behind the ball along the pitch and this far to its side,
        /// off the line between the ball and the goals.
        RefereeTrailBehind: float<meter>
        RefereeTrailSide: float<meter>
        /// Where he stands for a restart he has signalled: behind the spot and to the side away from the touchline.
        RefereeRestartBehind: float<meter>
        RefereeRestartSide: float<meter>
        /// From the dropped-ball spot to the referee holding it, on the side away from the player receiving it.
        RefereeDropReach: float<meter>
        /// How close to that stand he must be before the dropped ball is authorized: he holds it out, so he has to
        /// be at it.
        RefereeDropTolerance: float<meter>
        /// The assistants run this far outside their touchline.
        AssistantOutside: float<meter>
        /// At a restart an assistant stands at least this far from the ball.
        AssistantRestartClearance: float<meter>
    }

/// How players move while a goal or its VAR review holds play: the celebration, the walk back to the kick-off
/// places and the wait for the verdict. The bodies are moved by StoppageRoam until the restart takes them over.
type StoppageRoamConfig =
    { CelebrationSeconds: float<second>
      CelebrationRunSpeed: float<meterPerSecond>
      CelebrationMaxRun: float<meter>
      CelebrationSpotInset: float<meter>
      CelebrationJoinRadius: float<meter>
      CelebrationJoinSpeed: float<meterPerSecond>
      CelebrationRingRadius: float<meter>
      ConcededStandSeconds: float<second>
      StrollSpeed: float<meterPerSecond>
      HurryMinute: int<matchMin>
      TimeWasteMinute: int<matchMin>
      ArrivalMargin: float<second>
      WaitDriftShare: float
      ArrivalTolerance: float<meter>
      SeparationRadius: float<meter>
      SeparationSpeed: float<meterPerSecond>
      KickOffHalfMargin: float<meter>
      KickerBehindBall: float<meter>
      KeeperLineInset: float<meter>
      TurnSpeed: float<meterPerSecond> }

/// Manager behaviour — substitution windows and thresholds. (was ManagerConfig +
/// TimingConfig parts)
type ManagerConfig =
    {
        MaxSubs: int
        FirstSubWindowMin: int<matchMin>
        SecondSubWindowMin: int<matchMin>
        ThirdSubWindowMin: int<matchMin>
        RedCardCompact: bool
        DrawAttackingMinute: int<matchMin>
        WinningDefensiveMinute: int<matchMin>
        /// Condition (0..1) under which a player is replaced, by the score: a side that is losing changes tired
        /// legs sooner, one that is winning keeps its shape longer.
        ConditionThresholdWinning: float
        ConditionThresholdDrawing: float
        ConditionThresholdLosing: float
    }

/// Match flow — stoppage, pause durations, match importance. (was
/// MatchVolumeConfig + TimingConfig parts)
type MatchConfig =
    {
        StoppageBasePerHalf: float<second>
        StoppagePerGoal: float<second>
        StoppagePerCard: float<second>
        StoppagePerSub: float<second>
        StoppagePerFoul: float<second>
        StoppageMax: float<second>
        HalfTimeDuration: float<second>
        GoalPauseDuration: float<second>
        VarReviewDuration: float<second>
        InjuryPauseDuration: float<second>
        FullTimeReviewDuration: float<second>
        ExtraTimePeriodDuration: float<second>
        /// Pause between normal time and extra time, before the kick-off that starts it.
        ExtraTimeBreakDuration: float<second>
        ShootoutRounds: int
        /// Pause after a shootout kick is decided before the next is awarded: the ball is seen into the net or away.
        ShootoutKickInterval: float<second>
        /// A shootout ball slower than this is dead: it can no longer reach the goal on its own.
        ShootoutDeadSpeed: float<meterPerSecond>
        /// A shootout kick not decided within this time is a miss; a penalty reaches the line in under a second.
        ShootoutAttemptTimeout: float<second>
        /// Events each team remembers for its emergent read of the match (channels, momentum).
        EventWindowCapacity: int
    }

/// The carrier's choice in goal probability: every option is worth what it is expected to add to his side's
/// chance of scoring minus what it gives the opponent, so a shot, a pass and a carry compare on one scale and a
/// player's skill changes how likely each is to work, not how much he likes it.
type ExpectedValueConfig =
    {
        /// Extra chance, over the floor, that a possession at the goal mouth ends in a goal.
        ThreatPeak: float
        /// Distance over which that chance falls by e.
        ThreatDecay: float<meter>
        /// Power of the goal-angle share (MatchMath.angleShare) that discounts a wide spot against a central one.
        ThreatWidthPower: float
        /// Chance a possession anywhere still ends in a goal.
        ThreatFloor: float
        /// What the men in the way make of that chance, on a log scale: the bonus of a ball with nobody goal side and
        /// nobody near, what each outfield opponent goal side takes away, and what one standing on the ball takes away.
        ThreatOpen: float
        ThreatGoalSide: float
        ThreatPressed: float
        /// What the time the ball has been with one man takes away in the end, and how fast: the defence settles around him.
        ThreatHeld: float
        ThreatSettleTime: float<second>
        /// Steps won in the race that take completion half way from the floor to the ceiling.
        PassMarginScale: float
        /// Share of passes that arrive when the race is won by a distance: first touches, deflections and balls that
        /// die short still lose some. Fitted to the engine's passes (Training fit-beliefs).
        PassCompletionCeiling: float
        /// Share of passes that arrive when the race is lost by a distance: the opponent who gets there first still
        /// has to control the ball. Fitted to the engine's passes (Training fit-beliefs).
        PassCompletionFloor: float
        /// Share of that chance left to a pass through the air: the drop is judged by where it lands, and a ball that
        /// falls through head height is still contested there. Fitted (`fit-beliefs`).
        PassAirShare: float
        /// Margin steps an excellent passer (Passing 100) gains over an average one (60): weight and accuracy.
        PassSkillSteps: float
        /// Race margin, in intercept steps, from which completion starts to rise above the floor.
        PassMarginStart: float
        /// Lowest race margin a carrier still considers; below it the pass is not on at all.
        PassMinimumMargin: int
        /// Metres a carry gains before the next decision.
        CarryAdvance: float<meter>
        /// Chance an average dribbler keeps the ball against an average tackler with nobody else near.
        CarryKeepBase: float
        /// Change in that chance per point of Dribbling over the nearest opponent's Tackling (0..100 scale).
        CarrySkillWeight: float
        /// Keep chance lost to one opponent within reach.
        CarryPressurePenalty: float
        /// Power of the number of opponents within reach: 1 adds the same for each, 0 nothing after the first.
        CarryCrowdPower: float
        /// Distance at which an opponent closes a carry or an idle ball.
        PressureRadius: float<meter>
        /// Chance an average finisher (60) scores an unpressed, unblocked shot from the goal line: the believed xG's
        /// scale. Fitted to the shots the engine's strikes and keepers actually convert (Training fit-beliefs).
        ShotChanceScale: float
        /// How fast that chance falls as the goal angle narrows: the chance is ShotChanceScale times the angle in
        /// radians to this power.
        ShotChanceAnglePower: float
        /// Distance over which that chance falls by e besides the angle: the flight the keeper has to read and reach it.
        ShotReach: float<meter>
        /// Share of the chance a finisher of 0 keeps against one of 60; each finishing point moves it linearly.
        ShotFinishingFloor: float
        /// Share of a shot's chance lost when ShotPressureCount opponents are within ShotPressureRadius of the shooter.
        ShotPressureShare: float
        ShotPressureRadius: float<meter>
        ShotPressureCount: int
        /// Share of a shot's chance each outfield opponent inside the ball-to-posts triangle takes away.
        ShotBlockShare: float
        /// How far outside the ball-to-posts triangle a body still blocks: half a defender's width plus the ball.
        ShotBlockBodyWidth: float<meter>
        /// Share of a shot's chance lost with the goal straight behind the shooter; half of it square of his body.
        ShotTurnShare: float
        /// What a shot is worth beyond its own chance: the rebound, the corner, the ball still in the box.
        ShotFollowUp: float
        /// Smallest believed chance at which a shot is an option at all; below it the carrier keeps the ball.
        ShotMinimumChance: float
        /// Lost keep chance per opponent standing in the carrier's path to goal, while one is near enough to take the ball.
        CarryBlockPenalty: float
        /// How far ahead, inside a cone toward goal, an opponent blocks a carry.
        CarryBlockRange: float<meter>
        /// Chance a cross by an average crosser (60) finds a teammate's head.
        CrossBaseSuccess: float
        /// Chance a met cross becomes a goal.
        HeaderConversion: float
        /// Chance the crossing side still has the ball after a cross no team-mate met: a corner, a throw-in or a
        /// second ball won.
        CrossRetention: float
        /// Share of the opponent's threat at the spot a clearance concedes.
        ClearConcession: float
        /// Chance a ball is lost before the next action with nobody near: a heavy touch, a ball run out of play.
        LossFloor: float
        /// Chance a ball idle beside a nearby opponent is lost before the next action, on top of LossFloor.
        LossNear: float
        /// Distance at which that chance is half gone.
        LossRange: float<meter>
        /// Distance beyond which no opponent arrives before the holder's next action.
        LossReach: float<meter>
        /// Share of that loss a teammate within support distance prevents.
        SupportRelief: float
        SupportDistance: float<meter>
        /// What one unit of style (tactics, memory, personality, collective intent, a rehearsed move) is worth, as a
        /// share of what is at stake where the ball is: enough to settle a choice between options of similar value,
        /// never enough to beat a plainly better one, whether the ball is in the box or on the halfway line.
        StyleValue: float
        /// Softmax temperature in goal probability: options closer than this are chosen almost evenly.
        Temperature: float
        /// How far beyond the offside line a receiver must be before the passer sees it: nobody reads the line to
        /// the centimetre, and the runs inside that margin are where real offsides come from.
        OffsideReadMargin: float<meter>
        /// Style terms, in their own units and scaled by StyleValue: a defending phase's reluctance to pass, how
        /// teamwork, concentration and the receiver's consistency favour a pass, bravery and flair a shot, the
        /// side's width a cross, bravery a carry, and a deep line's reluctance to carry.
        StylePhasePenalty: float
        StyleTeamwork: float
        StyleConcentration: float
        StyleConsistency: float
        StyleShotBravery: float
        StyleFlair: float
        StyleCrossWidth: float
        /// Style a pass gains when it goes to the flank the coach sends play to, and loses when it goes to the other.
        StyleFlankFocus: float
        StyleCarryBravery: float
        StyleCarryTempo: float
        /// Finishing assumed for a shot later in a planned chain, whose shooter is not settled yet.
        ChainFinishing: float
        /// Passing assumed for a pass later in a planned chain, whose passer is not on the ball yet.
        ChainPassing: float
        /// Speed at which projected outfield opponents close on the ball before a shot planned later in a chain.
        ChainClosingSpeed: float<meterPerSecond>
    }

/// Bounds individual continuation search independently of collective commitments.
type PlannerConfig =
    { Enabled: bool
      MaxChainLength: int
      MaxEvaluateLimit: int
      BeamWidth: int
      DribbleDuration: float<second>
      MinimumPassDistance: float<meter>
      ShootingRange: float<meter>
      PassTableResolution: float<meter>
      DeliberationTime: int<subtick> }

type CollectiveAttackConfig =
    { Enabled: bool
      Duration: int<subtick>
      Recovery: int<subtick>
      CounterHold: int<subtick>
      SupportDepth: float<meter>
      SupportWidth: float<meter>
      RunDepth: float<meter>
      SwitchWidth: float<meter>
      SecurityDepth: float<meter>
      OffsideMargin: float<meter>
      MaxArrival: float<second>
      LaneRadius: float<meter>
      SpaceScale: float<meter>
      MinimumCondition: float
      MinimumScore: float
      MinimumDutySeparation: float<meter>
      PressureRadius: float<meter>
      PressureCount: int
      LearningEnabled: bool
      LearningWeight: float
      Exploration: float
      PriorStrength: float
      EvidenceCap: float
      SeasonalRetention: float
      CooperationWeight: float
      ProgressReward: float
      SpaceReward: float
      ConnectionReward: float
      ThreatReward: float
      LossPenalty: float
      IdlePenalty: float
      ExposurePenalty: float
      TerritoryBoundary: float<meter>
      AnticipationHorizon: float<second>
      AnticipationConfidence: float }

// ScoutConfig/CounterConfig live in ScoutingConfig.fs: Domain/Scouting.fs must
// compile before Domain/Club.fs (Club carries ScoutingMemory), and this file
// cannot — it needs Domain.TransferConfig from Domain/Manager.fs.

/// AI transfer discipline lives in Domain (SquadPlanner reads it): the
/// bench-warmer invariant and value tolerance.
type TransferConfig = FootballEngine.Domain.TransferConfig

/// Collective positioning (HELIOS formation + Voronoi evaluator + lateral pairs).
type PositioningConfig =
    {
        EvalTeammateWeight: float
        EvalOpponentWeight: float
        EvalGoalWeight: float
        EvalSearchRadius: float<meter>
        EvalCandidateCount: int
        RefineGroups: int
        EvalMinTeammateDist: float<meter>
        EvalOppOurWeight: float
        LateralSwapThreshold: float<meter>
        TargetInset: float<meter>
        CarrySearchRadius: float<meter>
        SupportForwardDistance: float<meter>
        /// Room left to the goal line under which a carrier's lateral carry always cuts inside, toward goal; 0 disables.
        CarryCutInsideDepth: float<meter>
        SupportLateralDistance: float<meter>
        /// Farthest a keeper stands off his line, reached only when play is deep in the other half.
        GkMaxAdvance: float<meter>
        /// Keeper depth per metre of ball distance: close balls pin him to his line, far ones let him sweep.
        GkDepthRatio: float
        /// Ball distance from the goal centre under which a defending keeper leaves his angle to attack the ball.
        GkRushDistance: float<meter>
        /// Closest an outfield player's open-play destination comes to his own goal line. Intents aimed at the ball
        /// itself (pressing, containing, carrying, chasing, receiving) and set pieces are not held back by it.
        OwnGoalStandoff: float<meter>
        /// Distance from a defender's formation anchor within which an opponent is his to mark.
        MarkZoneRadius: float<meter>
        /// Goal-side gap a marker keeps from an opponent standing next to the ball.
        MarkDistance: float<meter>
        /// Extra gap per metre between the marked opponent and the ball.
        MarkSlackPerMeter: float
        /// Share of the marker's offset turned from his own goal toward the ball, so he also stands in the lane.
        MarkBallSide: float
        /// How much further from his own goal than the ball an opponent may stand and still be marked.
        MarkBehindBall: float<meter>
        /// Goal-side gap a man-marker keeps from his man next to the ball.
        ManMarkDistance: float<meter>
        /// Extra gap per metre between a man-marked opponent and the ball.
        ManMarkSlackPerMeter: float
        /// Distance from his own goal within which a side marking mixed holds on to its men like a man-marking side.
        MixedManRange: float<meter>
        /// Deepest outfielders a man-marking side keeps free of a man to sweep behind the markers.
        ManToManSpareMen: int
        /// Distance from his own goal up to which a man-marker follows his man; beyond it he waits in his zone.
        ManToManRange: float<meter>
        /// Forwards, wingers and attacking midfielders who attack the box while the ball is in a crossing position:
        /// the near post, the far post and the cross zone's far edge, in that order of priority.
        BoxRunners: int
        /// Share of the way from his formation place to the last defender's shoulder that a striker stands while his
        /// side has the ball: StrikerLineShare, plus StrikerLineDirectness times the side's directness.
        StrikerLineShare: float
        StrikerLineDirectness: float
        /// Share of the way from his formation place to the ball that a free-moving attacker shifts his anchor.
        FreeBallPull: float
        /// Closest a free-moving attacker's anchor comes to the ball, so support stays a pass away and not on it.
        FreeBallStandoff: float<meter>
        /// Radius a free-moving attacker searches for open space around his anchor.
        FreeSearchRadius: float<meter>
        /// Depth of a defending block from its back line to its forwards.
        BlockLength: float<meter>
        /// Least distance a defending back line keeps behind the ball.
        LineBallGap: float<meter>
        /// Ball distance from goal inside which a defending block closes toward the line from the ball to goal.
        CompactionRange: float<meter>
        /// Share of each defender's distance from that line closed when the ball is at the goal mouth.
        LaneCompaction: float
        /// Distance the last line of a side with the ball keeps behind it.
        AttackLineGap: float<meter>
        /// Nearest its own goal that line stands while the side builds from the back.
        AttackLineDeepest: float<meter>
        /// How far beyond the manager's defensive line it pushes up behind an attack.
        AttackLinePush: float<meter>
        /// The defensive line of a side told nothing about it.
        OrdinaryLine: float<meter>
        /// How much of the difference between the line the manager asks for and the ordinary one holds with the ball.
        AttackLineShare: float
        /// Depth of a side with the ball from its last line to its forwards, who stop at the rival line.
        AttackBlockLength: float<meter>
    }

/// RoboCup InterceptTable horizon: control radius and step budget.
[<Struct>]
type InterceptConfig =
    {
        ControlRadius: float<meter>
        MaxSteps: int
        /// Horizon of the race for a pass, longer than the team table's: how far off the winner is must stay visible.
        PassMaxSteps: int
        /// Launch-speed grid step of the tabulated rolling ball used by races.
        RollTableResolution: float<meterPerSecond>
        /// Fastest launch speed the tabulated roll covers; faster balls are rolled step by step.
        RollTableMaxSpeed: float<meterPerSecond>
    }

/// HELIOS updateSituation: the intercept-step lead that commits the team to a
/// phase.
[<Struct>]
type SituationConfig = { LeadSteps: int }

/// F4 — pass feasibility risk: the step margin the ball needs over the fastest
/// interceptor, plus a bonus when the pass crosses the offside line diagonally.
[<Struct>]
type PassInterceptConfig =
    { BaseRisk: int; OffsideCrossRisk: int }

/// Weekly training: growth curves, plan load profiles, batteries, readiness.
/// The whole triangle (develop / freshness / risk) tunes from here.
type TrainingConfig =
    { // Age curve: growth multiplier while potential gap remains
      AgeMultU18: float
      AgeMultU21: float
      AgeMultU25: float
      AgeMultU28: float
      // Veterans decline instead of growing
      DeclineStartAge: int
      DeclineChance: float
      // Added to the weekly chance for every year past DeclineStartAge
      DeclineChancePerYear: float
      // Share of the distance to his potential a player covers in a year on each kind of plan, before his age
      DevelopRate: float
      PerformRate: float
      // How far recent football moves growth: this much less for a man who never plays, this much more for a regular
      RhythmGrowth: float
      // Weekly share of the rhythm that fades without football
      RhythmDecay: float
      // Share of the growth added when the attribute group matches the team emphasis tilt
      TiltBonus: float
      // Tired players barely learn: below this condition, growth scales down
      TiredConditionThreshold: int
      TiredGrowthPenalty: float
      // Plans: condition/fitness deltas applied weekly
      DevelopConditionCost: int
      DevelopFitnessGain: int
      DevelopInjuryAdd: float
      PerformConditionGain: int
      PerformFitnessGain: int
      RestConditionGain: int
      RestFitnessLoss: int
      RehabConditionGain: int
      // Injuries: base risk while training + scaling when exhausted
      BaseInjuryRisk: float
      TiredInjuryScale: float
      // Readiness: how condition/fitness scale engine physicals in Projection
      ReadinessConditionWeight: float
      ReadinessFloor: float
      // Morale: share the mental attributes move over the whole morale scale, and the morale that moves nothing
      MoraleEffect: float
      NeutralMorale: int
      // Post-match: playing costs condition by the minute, builds sharpness; idleness dulls it
      PostMatchConditionCost: int
      PostMatchStaminaRelief: float
      PostMatchFitnessGain: int
      IdleFitnessLoss: int
      // Recovery emphasis: extra condition for the whole squad that week
      RecoveryConditionGain: int
      WeeklyConditionRecovery: int
      // Coaching staff: best rating per area blends into growth (1.0 = neutral at 10)
      CoachGrowthInfluence: float
      YouthCoachBonus: float
      // Medical staff: injury risk shaved per Physiotherapy point
      PhysioInjuryReduction: float }

/// Tactics UX — deterministic trade-off weights for each instruction option.
/// Every value here is surfaced in the Tactic UI; no hidden behaviour numbers.
type TacticalTradeoffConfig =
    { // Defensive line
        DefensiveLineHighXgBehind: float
        DefensiveLineHighSprintCost: float
        DefensiveLineDeepXgCentral: float
        DefensiveLineDeepCompactness: float
        // Pressing
        PressHighPpdaDelta: float
        PressHighSprintDistance: float
        PressHighConditionCost: float
        PressHighInjuryRisk: float
        PressLowPossessionLoss: float
        // Width
        WidthWideCentralOverloadLoss: float
        WidthWideWingExposure: float
        WidthNarrowWingOverload: float
        WidthNarrowCentralCompactness: float
        // Tempo
        TempoFastPossessionLoss: float
        TempoFastTransitionXg: float
        TempoFastPassCompletionLoss: float
        TempoSlowPossessionGain: float
        TempoSlowPassCompletionGain: float
        // Directness
        DirectnessDirectPassCompletionLoss: float
        DirectnessDirectSecondBallXg: float
        DirectnessShortPassCompletionGain: float
        // Mentality
        MentalityAttackingXgDelta: float
        MentalityAttackingXgConcededDelta: float
        MentalityDefensiveXgConcededDelta: float
        // Grade thresholds
        GradeAThreshold: float
        GradeBThreshold: float
        GradeCThreshold: float
        GradeDThreshold: float
        // Live hooks: these scale live decisions, not just analysis text
        TempoCounterUrgencyShift: float
        /// Share by which a side at full tempo strikes its passes faster than a neutral one, and at the lowest slower.
        TempoPassSpeed: float
        /// Effort added at full tempo to a man taking his place while his side has the ball, and taken off at the lowest.
        TempoSupportEffort: float
        DirectnessLongBallUtility: float
        MentalityRiskThresholdShift: float
    }

/// The single tuning surface: every behavior-affecting number in the engine
/// lives here, nowhere else.
/// A share per lineup role, in SlotRole order.
type QuickRoleWeights =
    { Keeper: float
      CentreBack: float
      Fullback: float
      Holding: float
      Central: float
      Playmaker: float
      Wide: float
      Forward: float }

/// One style's edge over each other one: log change of its scoring rate when the two meet.
type QuickStyleRow =
    { Possession: float
      Pressing: float
      Counter: float
      Direct: float
      Fortress: float
      Fluid: float }

/// Who gives whom trouble, a row per style.
type QuickStyleEdges =
    { Possession: QuickStyleRow
      Pressing: QuickStyleRow
      Counter: QuickStyleRow
      Direct: QuickStyleRow
      Fortress: QuickStyleRow
      Fluid: QuickStyleRow }

/// The background match: a Poisson model of the engine's results, for fixtures outside the competitions the
/// user's club plays in. Every rate is fitted against full-engine matches (Training quick-fit), so a league
/// played this way has the engine's distributions without its ticks.
type QuickMatchConfig =
    {
        GoalsPerTeam: float
        HomeAdvantage: float
        /// Log change of a team's scoring rate per point of mean starter attribute (0..100) over its opponent.
        StrengthSensitivity: float
        /// Log change of a team's scoring rate per unit of mean starter condition (0..1) over its opponent.
        ConditionSensitivity: float
        StyleEdges: QuickStyleEdges
        AssistedShare: float
        ScorerByRole: QuickRoleWeights
        AssistByRole: QuickRoleWeights
        YellowsPerTeam: float
        RedsPerTeam: float
        FoulsPerTeam: float
        InjuriesPerTeam: float
        SubstitutionsPerTeam: float
        FirstSubstitutionMinute: int
        /// Foul and card share of a player with no aggression at all, so calm players are rarely but still booked.
        CalmFoulShare: float
        /// Injury share of a player with no proneness, so robust players can still be hurt.
        RobustInjuryShare: float
    }

type IntelligenceConfig =
    {
        /// Logistic sharpness (seconds) of the pitch-control arrival race between teammates and opponents.
        ArrivalScaleSeconds: float<second>
        /// Weight given to receiver pitch control when evaluating pass destinations and open pockets.
        SpatialControlPassBonus: float
        /// Base half-angle (radians) of a player's directional vision cone (~72 deg each side).
        VisionHalfAngleBase: float
        /// Extra vision half-angle (radians) for elite Vision/Anticipation players.
        VisionSkillSpread: float
        /// Fraction by which direct pressure and fatigue narrow the directional vision cone (tunnel vision).
        TunnelVisionPenalty: float
        /// Scan freshness gained per perception update while unpressed off-ball.
        ScanBuildRate: float
        /// Scan freshness lost per perception update under pressure or ball focus.
        ScanDecayRate: float
        /// Share of the looks around a pressed player still takes: he watches the ball and his man, but not only them.
        PressedScanShare: float
        /// How much of a free man's looking around the man on the ball keeps up while nobody presses him.
        CarrierScanShare: float
        /// Composure/decision penalty when pressed from outside the player's directional vision cone.
        BlindSidePenalty: float
        /// Valuation bonus for completing an armed 1-2 wall pass, third-man layoff, or overlap combination.
        CombinationPassBonus: float
        /// Duration (subticks) an armed micro-combination stays live waiting for the return or layoff.
        CombinationWindowTicks: int<subtick>
        /// Minimum pitch control behind the marker required to arm a 1-2 wall pass.
        WallPassSpaceThreshold: float
        /// Minimum pitch control ahead of the pivot required to arm a third-man run.
        ThirdManSpaceThreshold: float
        /// Blend (0..1) by which the first defender curves toward the carrier's best interior passing lane (cover shadow).
        CoverShadowBlend: float
        /// Temporary pressing intensity boost when a collective pressing trigger fires.
        PressTriggerBoost: float
        /// Duration (subticks) of a triggered collective pressing trap.
        PressTriggerDuration: int<subtick>
        /// Distance (metres) a fullback must be drawn out of line before the remaining back line shifts across in chain.
        BackLineShiftThreshold: float<meter>
        /// Lateral share (0..1) the remaining back-line defenders shift across to cover the vacated flank.
        BackLineShiftFraction: float
        /// Consecutive 1v1 duel losses to the same opponent before a defender adapts his containment cushion.
        DuelAdaptThreshold: int
        /// Containment adjustment applied once a defender has adapted to a winger's preferred side.
        DuelAdaptBonus: float
        /// Bounded cognitive archetype preference weight on the goal-probability scale.
        ArchetypeBiasStrength: float
        /// Time over which a side's memory of shots, crosses and interceptions fades by half; at a steady rate it holds
        /// about one and a half half-lives of them.
        DiagnosisHalfLife: int<subtick>
        /// Play before this minute is too short to diagnose anything.
        DiagnosisMinute: int
        /// Shots conceded lately, with the line at least this high, that read as chances behind it.
        ExposedShots: float
        ExposedLineHeight: float<meter>
        /// Own passes cut out lately, against at least this much pressing, that read as a side choked in buildup.
        ChokedInterceptions: float
        ChokedPressing: float
        /// Crosses conceded lately, with at least this share of play down one side, that read as a flank overrun.
        OverrunCrosses: float
        OverrunChannelShare: float
        /// Own shots lately below which a side that has completed StarvedPasses reads as starved of chances.
        StarvedShots: float
        StarvedPasses: int
        /// A defender is reported beaten each time this many more opponents have dribbled past him.
        BeatenSignalTimes: int
        /// Maximum deterministic judgment evaluation noise for low-DecisionMaking players; ideal 99-stat players approach 0.
        JudgmentNoiseScale: float
        /// How long a misread option keeps being misread by the man on the ball.
        MisreadDuration: int<subtick>
        /// Style a spent mind takes from the bold options (a shot, a take-on), leaving the safe ones ahead.
        FatigueCaution: float
        /// Additional judgment uncertainty under direct pressure for low-Composure players.
        LowComposureNoiseBoost: float
        /// Anticipation threshold above which receivers pre-plan an oriented first touch or one-touch layoff in flight.
        PreReceptionMinAnticipation: float
        /// Utility bonus for first-time passing when ReceptionIntent.OneTouchLayoff was pre-planned before ball arrival.
        OneTouchLayoffBonus: float
        /// Utility bonus for carrying into space when ReceptionIntent.TurnIntoSpace was pre-planned before ball arrival.
        OrientedTurnCarryBonus: float
        /// Style of a pass forward while the opponents are still running back.
        CounterPassBonus: float
        /// Blend weight for SpatialControl off-ball marginal space value in attacking positioning candidates.
        OffBallValueWeight: float
        /// Radius (metres) within which dragging an opponent marker away from the carrier's lane adds decoy-run value.
        DecoyDragRadius: float<meter>
        /// Reward weight for moving out of an opponent's cover shadow into a clear passing lane.
        CoverShadowEscapeWeight: float
        /// Minimum defenders held goal-side of opponent stay-up forwards during open-play attacks (Rest Defense).
        RestDefenseMinDefenders: int
        /// Proximity radius (metres) within which overlapping fullbacks and midfielders or dropping strikers swap vertical anchors.
        RotationSwapRadius: float<meter>
        /// Distance (metres) within which a high-leadership teammate or keeper can shout a callout cancelling blind-side press.
        CalloutRadius: float<meter>
        /// Minimum combined Leadership/Teamwork rating needed to issue an effective tactical callout.
        LeadershipCalloutThreshold: float
        /// Minimum arrival-time advantage (seconds) required for a sweeper keeper to rush out and sweep behind the high line.
        SweeperSweepMargin: float<second>
        /// Maximum distance (metres) from own goal line a sweeper keeper leaves his area to intercept a ball in behind.
        SweeperMaxRange: float<meter>
    }

/// What a player knows of the bodies around him. He sees those inside his vision cone, feels those next to him and
/// brings the rest up to date only when he looks round; in between he remembers where they were.
type PerceptionConfig =
    {
        /// Mean of Vision and Anticipation at which a player reads the pitch worst, and the points above it at which
        /// he reads it perfectly.
        SkillFloor: float
        SkillSpan: float
        /// A body this close is known without being seen.
        FeltRadius: float<meter>
        /// Time between two looks round for the best and the worst reader of the pitch.
        ScanPeriodElite: int<subtick>
        ScanPeriodPoor: int<subtick>
        /// Share by which full pressure, and a spent mind, lengthen that time.
        ScanPressureDelay: float
        ScanFatigueDelay: float
        /// Error of a seen position as a share of its distance, for the worst reader; the best makes none.
        ErrorShare: float
        /// How long one error holds, so that a body seen twice in a row does not jump.
        ErrorHold: int<subtick>
        /// How long a remembered run is carried on before the body is believed to have stopped.
        MemoryRun: float<second>
        /// Distance between where a man stood and where the passer believed him from which the pass is a misreading.
        MisreadGap: float<meter>
    }

/// Individual agency: how late each player perceives a change, how his body commits to a movement it cannot cancel,
/// and how far off his reading of a moving ball is. Nothing here is shared by a team: every value is per man.
type AgencyConfig =
    {
        /// Latency of a man who sees the event straight ahead and close: the shortest human reaction.
        ReactionBase: float<second>
        /// Extra latency when the event happens straight behind him; scaled by how far it is from his gaze.
        ReactionBehind: float<second>
        /// Extra latency at ReactionFarDistance from the event, linear in the distance and capped there.
        ReactionDistance: float<second>
        ReactionFarDistance: float<meter>
        /// Share by which Anticipation shortens (99) or lengthens (1) a latency around 60.
        ReactionAnticipationSpread: float
        /// Share by which a spent mind (cognitive vitality 0) lengthens a latency.
        ReactionFatigueSpread: float
        /// Bounded per-man, per-event spread of a latency, so two men in the same place do not react together.
        ReactionJitter: float
        ReactionMax: float<second>
        /// Between events a man takes in the changing play on his own rhythm: every AttentionPeriodElite ticks with
        /// 99 Anticipation, every AttentionPeriodPoor ticks with 1, each at his own phase.
        AttentionPeriodElite: int<subtick>
        AttentionPeriodPoor: int<subtick>
        /// A wanted direction this far (radians) from the run, at WrongFootSpeed or more, plants him on the wrong foot.
        WrongFootAngle: float
        WrongFootSpeed: float<meterPerSecond>
        /// Length of the plant at sprint speed (scaled by speed), and the share of acceleration left to him in it.
        WrongFootSeconds: float<second>
        WrongFootScale: float
        /// A strike's follow-through and a control's absorption: the body finishes the gesture before it runs again.
        KickCommitSeconds: float<second>
        KickCommitScale: float
        ReceiveCommitSeconds: float<second>
        ReceiveCommitScale: float
        /// Error of a man's reading of where he meets a moving ball, as a share of his distance to it, at
        /// EstimateSpeedReference of ball speed and the worst reading skill; it shrinks as he closes in.
        EstimateErrorShare: float
        EstimateSpeedReference: float<meterPerSecond>
        EstimateMaxError: float<meter>
    }

/// Where a man looks when it is not at the ball. It is published for the viewer and decides nothing: what he knows of the
/// play around him is IntelligenceConfig's scan.
type GazeConfig =
    {
        /// Time is cut in windows and each holds one glance at most, so two are never on top of each other.
        GlanceWindow: int<subtick>
        GlanceShortest: int<subtick>
        GlanceLongest: int<subtick>
        /// Share of the windows with a glance: a man off the ball, one whose team has it near him, and the carrier.
        GlanceShare: float
        GlanceShareReceiver: float
        GlanceShareCarrier: float
        /// How much more often than that the best eyes look round, and how much less the worst.
        GlanceVisionSpread: float
        /// Distance to the ball within which a team-mate of the carrier expects it.
        ReceiverRange: float<meter>
        /// A ball this close, or that will be here this soon, keeps his eyes.
        BallNear: float<meter>
        BallArrives: float<second>
        /// He checks the nearest opponent within the range who is this far round from the ball, or else over a shoulder.
        OpponentRange: float<meter>
        OpponentAngle: float
        ShoulderAngle: float
        /// How far up the pitch a carrier lifts his eyes.
        CarrierAhead: float<meter>
    }

/// When a man goes low and ready. Published for the viewer like GazeConfig; what he does from there is decided elsewhere.
type GuardConfig =
    {
        /// Distance from the goal a keeper guards to the ball within which he is set for a shot.
        KeeperRange: float<meter>
        /// The nearest defender this close to the carrier faces him up.
        DefenderRange: float<meter>
        /// Past this speed he is running, not guarding.
        TopSpeed: float<meterPerSecond>
    }

/// How a ball out of play gets back to where it is played from. Published for the viewer like GazeConfig.
type BallReturnConfig =
    {
        /// It rolls on after the whistle for this long and at most this far.
        RunOnSeconds: float<second>
        RunOn: float<meter>
        /// Then it comes back at this speed, within these times.
        Speed: float<meterPerSecond>
        ShortestSeconds: float<second>
        LongestSeconds: float<second>
        /// From further than this it is thrown rather than rolled, this high for every metre.
        RollRange: float<meter>
        LobRatio: float
        /// From further still another ball is put down.
        Range: float<meter>
    }

type BalanceConfig =
    { Ball: BallConfig
      Movement: MovementConfig
      Gait: GaitConfig
      StrikeTechnique: StrikeTechniqueConfig
      Swing: SwingConfig
      Contact: ContactConfig
      ContactAction: ContactActionConfig
      Keeper: KeeperConfig
      Aerial: AerialConfig
      Actions: ActionsConfig
      SetPiece: SetPieceConfig
      Team: TeamConfig
      DefensiveTransition: DefensiveTransitionConfig
      Positioning: PositioningConfig
      Intercept: InterceptConfig
      Situation: SituationConfig
      PassIntercept: PassInterceptConfig
      Referee: RefereeConfig
      StoppageRoam: StoppageRoamConfig
      Manager: ManagerConfig
      Match: MatchConfig
      Planner: PlannerConfig
      ExpectedValue: ExpectedValueConfig
      CollectiveAttack: CollectiveAttackConfig
      Intelligence: IntelligenceConfig
      Perception: PerceptionConfig
      Agency: AgencyConfig
      Gaze: GazeConfig
      Guard: GuardConfig
      BallReturn: BallReturnConfig
      Scout: ScoutConfig
      Counter: CounterConfig
      RivalManager: RivalManagerConfig
      Transfer: TransferConfig
      World: FootballEngine.Domain.WorldConfig
      TacticalTradeoffs: TacticalTradeoffConfig
      Training: TrainingConfig
      QuickMatch: QuickMatchConfig }

module BalanceConfig =

    let defaultCollectiveAttack: CollectiveAttackConfig =
        // Episodes last several deliveries, but stale geometry and unsupported runs remain costly.
        { Enabled = true
          Duration = 480<subtick>
          Recovery = 80<subtick>
          CounterHold = 60<subtick>
          LearningEnabled = true
          MinimumDutySeparation = 3.0<meter>
          PressureRadius = 8.0<meter>
          PressureCount = 2
          SupportDepth = 6.0<meter>
          SupportWidth = 8.0<meter>
          RunDepth = 13.0<meter>
          SwitchWidth = 24.0<meter>
          SecurityDepth = 9.0<meter>
          // Half a stride: a forward lives on the last defender's shoulder, and a run timed a fraction early is where
          // real offsides come from. Held 1.5 m back, he was flagged about once in three matches against three or four
          // times a match in top leagues.
          OffsideMargin = 0.5<meter>
          MaxArrival = 4.0<second>
          LaneRadius = 2.0<meter>
          SpaceScale = 12.0<meter>
          MinimumCondition = 0.3
          MinimumScore = 0.1
          LearningWeight = 0.45
          Exploration = 0.18
          PriorStrength = 3.0
          EvidenceCap = 48.0
          SeasonalRetention = 0.65
          CooperationWeight = 0.22
          ProgressReward = 0.50
          SpaceReward = 0.15
          ConnectionReward = 0.12
          ThreatReward = 0.5
          LossPenalty = 0.65
          IdlePenalty = 0.18
          ExposurePenalty = 0.15
          // The horizon covers a ~30 m ground pass at real pass speeds (~2.2 s), so the planner can chain the
          // switches and through balls players actually play.
          TerritoryBoundary = 20.0<meter>
          AnticipationHorizon = 2.5<second>
          AnticipationConfidence = 0.65 }

    let defaultDefensiveTransition: DefensiveTransitionConfig =
        // A short commitment tolerates geometry noise; depth danger still overrides it immediately.
        // The team re-reads the pitch on the ticks its players decide on (150 ms), so a decision never rests on an old
        // reading; every event that changes play still wakes it at once.
        { ReevaluateTicks = 6<tickDelta>
          Commitment = 24<subtick>
          MaxPressDuration = 240<subtick>
          StabilizationHold = 24<subtick>
          BaseArrivalWindow = 1.2<second>
          PressArrivalExtension = 0.8<second>
          LocalArrivalWindow = 2.0<second>
          CoverArrivalWindow = 1.8<second>
          HandoffAdvantage = 0.25<second>
          MinimumPressIntensity = 0.3
          MinimumPressCondition = 0.55
          MinimumLocalPlayers = 3
          LocalSurplus = 1
          ApproachOffset = 0.75<meter>
          // Jockeying distance: about one stride, so a dribbler's touch ahead of him lands at the defender's boot.
          ContainDistance = 1.5<meter>
          // One covering team-mate is the textbook second defender.
          EngageSupportCount = 1
          // Close enough to step across before a carrier who beat the first man can get his head up.
          EngageSupportRadius = 6.5<meter>
          CarrierPrediction = 0.15<second>
          CoverDepth = 6.0<meter>
          BeatenMargin = 2.5<meter>
          EscapeProgress = 10.0<meter>
          ThreatGoalDistance = 28.0<meter>
          // The edge of the defensive third: where a low block's line of engagement sits.
          EngageGoalDistance = 35.0<meter>
          CentralHalfWidth = 18.0<meter>
          // Metres of width a deep defender may stand from the post per metre from his goal line: a 45 degree cone.
          DepthConeSlope = 1.0
          // A man running back gets this far goal-side of the ball before he takes up his zone.
          RetreatBallGap = 8.0<meter>
          DepthSafety = 3.0<meter>
          ScreenFraction = 0.45
          // The two forwards may stay up. Asking every man to stand on a mark that moves, a side never finished falling
          // back: rivals had the ball alone in their own third 97 % of the time and nobody ever pressed.
          SettledStragglers = 2
          MaximumScreens = 2
          // With the presser and his cover this sends six at the ball: a full press leaves only the deep men behind.
          PressExtraScreens = 2
          CoverEffort = 0.85
          MarkEffort = 0.85
          RecoveryEffort = 1.0 }

    let defaultBall: BallConfig =
        { Gravity = 9.81<meterPerSecondSquared>
          AirDensity = 1.2
          Mass = 0.43
          // Wind-tunnel ranges for modern 32-or-fewer-panel balls: Cd ≈ 0.45 before the drag crisis, ≈ 0.2 after it,
          // with the transition around 12 m/s. The crisis is why driven shots hold their pace while lobs die.
          DragSubcritical = 0.45
          DragSupercritical = 0.2
          DragCrisisSpeed = 12.0<meterPerSecond>
          DragCrisisWidth = 1.5<meterPerSecond>
          // Measured lift grows roughly linearly with the spin parameter and saturates near 0.3–0.35.
          LiftSlope = 1.0
          MaxLift = 0.33
          // Aluminium goal frames return about two thirds of the normal speed; nets keep almost nothing.
          WoodworkRestitution = 0.65
          WoodworkFriction = 0.25
          NetRestitution = 0.08
          NetFriction = 0.6
          Radius = 0.11<meter>
          // A football is approximately a thin spherical shell, not a solid sphere.
          InertiaRatio = 2.0 / 3.0
          SlipFriction = 0.35
          // FIFA's ball-roll test (1 m ramp, ~3.7 m/s at the foot) must stop in 4-10 m on match turf, i.e. an
          // effective coefficient of ~0.07-0.18; 0.1 sits mid-range. 0.025 rolled the test ball 28 m.
          RollingResistance = 0.1
          FootReach = 1.05<meter>
          FootContactHeight = 0.45<meter>
          // A volleyed clearance is struck with the boot as high as the hip; above it the ball is chested or headed.
          VolleyContactHeight = 1.0<meter>
          KickWindup = 6<subtick>
          KickRecovery = 12<subtick>
          CarryTouchInterval = 7<subtick>
          // Dribblers touch the ball at every step up to a jog and about once a stride running free.
          CarryRunSpeed = 4.5<meterPerSecond>
          CarryRunSteps = 2
          // An opponent this close is a step from the ball.
          CarryRunRoom = 4.0<meter>
          CarrySprintSpeed = 6.5<meterPerSecond>
          CarrySprintSteps = 3
          CarrySprintRoom = 8.0<meter>
          // About 45 degrees a second: turning harder, a ball let go rolls out of his way.
          CarryTurnRate = 0.8
          // A long stride. A dribbler pushes the ball ahead and runs onto it: when it stopped being his at the reach of
          // his boot he lost it 315 times a match with nobody near, and one time in four a rival got it.
          CarryLeash = 2.0<meter>
          CarryOffset = 0.32<meter>
          CarryMaxSpeed = 9.0<meterPerSecond>
          CarryTechniqueError = 0.6
          // Ground passes leave the boot close to rolling; zero spin would lose substantial range while skidding.
          PassRollingSpinRatio = 0.975
          BounceRestitution = 0.6
          BounceFriction = 0.7
          StopSpeedCutoff = 0.06<meterPerSecond>
          SpinDecay = 0.99
          WindX = 0.0<meterPerSecond>
          WindY = 0.0<meterPerSecond>
          ReceptionGrace = 6<subtick> }

    let defaultStrikeTechnique: StrikeTechniqueConfig =
        // A side-foot pass by an average passer (0.6) strays ~1.3 degrees, ~0.45 m over 20 m, a poor one (0.3) twice
        // that: technique has to separate passers, not only the boot. The instep trades precision for pace, and
        // the outside of the boot is the least precise but curls away from the body.
        { Inside =
            { Spread = 0.05
              SideSpinPerSpeed = 0.1 }
          Instep =
            { Spread = 0.08
              SideSpinPerSpeed = 0.0 }
          Outside =
            { Spread = 0.10
              SideSpinPerSpeed = 0.3 }
          // A side-foot pass beyond ~35 degrees toward the kicking foot's outer side needs the hips turned; a
          // player in stride flicks it with the outside instead.
          OutsideAngle = 0.6
          // Side-foot passes rarely exceed ~20 m/s; driven balls and clearances are struck with the laces.
          InstepSpeed = 20.0<meterPerSecond>
          TechniqueShare = 0.9
          // A challenger within ~2.5 m forces a hurried strike.
          PressureRadius = 2.5<meter>
          PressureSpreadPerOpponent = 0.4
          ComposureShield = 0.5
          OffBalanceSpread = 2.0
          // The side of the foot plays a ball square of the body cleanly; past that the hips have to open, and a ball
          // straight behind is a backheel: a few metres of pace and little idea of where it goes. Without the cost a
          // man with his back to goal shot as well as one facing it.
          TurnFree = 1.2
          TurnSpread = 2.5
          TurnSpeedCost = 0.55 }

    let defaultSwing: SwingConfig =
        // An instep drive from an average player is ~21 m/s of boot, which a 0.43 kg ball turns into ~27 m/s; the
        // side of the foot is slower and gentler, and a header is a short, heavy, slow effector.
        { Instep =
            { EffectiveMass = 2.2<kilogram>
              Restitution = 0.55
              MaxSpeed = 27.0<meterPerSecond> }
          Inside =
            { EffectiveMass = 1.8<kilogram>
              Restitution = 0.48
              MaxSpeed = 19.0<meterPerSecond> }
          Outside =
            { EffectiveMass = 1.8<kilogram>
              Restitution = 0.45
              MaxSpeed = 19.0<meterPerSecond> }
          Head =
            { EffectiveMass = 5.0<kilogram>
              Restitution = 0.42
              MaxSpeed = 17.0<meterPerSecond> }
          Friction = 0.5
          SpeedBase = 0.85
          SpeedPerStrength = 0.003
          SpeedPerTechnique = 0.002
          OffBalanceSpeed = 0.85
          MaxOffset = 0.3
          SpeedErrorTechnique = 0.04
          SpeedErrorOffBalance = 0.03
          VerticalRatio = 0.3 }

    let defaultGait: GaitConfig =
        // Running cadence is nearly flat, ~2.7 steps/s at 3 m/s to ~3.2 at 5.5, and climbs toward ~4 at a sprint;
        // the CMU locomotion corpus measures 1.4-1.8 cycles/s between 3 and 5 m/s, matching this within ~10 %.
        { StepFrequencyBase = 2.0
          StepFrequencyPerSpeed = 0.22
          StepFrequencyMax = 4.6
          ReferenceLegLength = 0.9<meter>
          // Below this the player shuffles in place; the phase holds so a restart does not begin mid-swing.
          StandingSpeed = 0.3<meterPerSecond>
          // Phase after the support foot's strike at which the swing foot passes under the hips. CMU runs at
          // 3-6 m/s keep the striking foot down for the first ~0.2 cycle; its middle is where a dribbler meets the
          // ball with the other foot planted.
          CarryTouchPhase = 0.08
          // Toe-off of the touching foot: CMU stance lasts ~0.2 cycle, so the foot lifts ~0.3 cycle before it
          // passes under the hips at mid-swing.
          CarrySwingLead = 0.3 }

    let defaultMovement: MovementConfig =
        { SprintSpeed = 8.5<meterPerSecond>
          // A comfortable jog is 3 to 4 m/s and a purposeful one a little more. At 5 m/s a man on his way to his place
          // was running, and outfielders covered a kilometre more a match.
          JogSpeed = 4.2<meterPerSecond>
          WalkSpeed = 1.5<meterPerSecond>
          // An average player covers 10 m from rest in about 2.0 s and reaches 95% of his top in 3 s.
          SprintTau = 1.0<second>
          PacePerPoint = 0.006
          AgilityPerPoint = 0.008
          // Studs on dry grass hold about 0.8 g: the hardest stop and the tightest cut at pace.
          StudFriction = 0.8
          // A hard stop is bounded by grip; an easing off or a turn takes most of a start's time constant. At 0.4 a
          // defender mirrored every dribble and a match had under two goals.
          BrakeTauShare = 0.85
          // Without a floor the exponential approach never quite arrives and a man next to his spot drifts on it;
          // at 3 m/s^2 the extra closing speed sent the foul count to 35.
          StepAcceleration = 1.5<meterPerSecondSquared>
          // A walking man turns back within half a second; at the start's floor he took 0.6 s.
          BrakeStepShare = 0.5
          SeparationRadius = 1.8<meter>
          // With the acceleration, half a turn on the spot takes 0.7 s, two or three quick steps.
          StandingTurnRate = 6.0<radianPerSecond>
          // A sprinter's turn is a step's worth at a time, some 35 degrees.
          SprintTurnRate = 2.5<radianPerSecond>
          // The hips are up to speed within the step that starts the turn.
          TurningAcceleration = 30.0<radianPerSecondSquared>
          FacingIntentDistance = 0.60<meter>
          // About a stride and a half: near enough to his spot that giving ground facing the carrier keeps pace with him.
          JockeyDistance = 2.5<meter>
          // Short off-ball positional shuffles keep the player's body open toward the ball instead of turning away from play.
          OffBallWatchDistance = 3.5<meter>
          // A footballer backpedals at about half his sprint and shuffles sideways a little faster; beyond that he
          // must turn and run, which is what lets a carrier running at a defender who faces him close the gap.
          BackpedalSpeed = 4.0<meterPerSecond>
          SidestepSpeed = 5.0<meterPerSecond>
          StandingHeight = 1.85<meter>
          JumpSpeed = 3.6<meterPerSecond>
          ConditionForceLoss = 0.4
          // Repeated sprints: an empty fast reserve costs a sixth of the force, so a third sprint in quick succession
          // starts slower than the first, and half a minute at a walk restores most of it.
          ReserveForceLoss = 0.15
          CriticalSpeed = 5.5<meterPerSecond>
          ReserveDistance = 160.0<meter>
          ReserveRefillSeconds = 30.0<second>
          StaminaDrainGain = 0.8
          // Regulars end a match near 0.74 (Lab `fatigue`), so the last half hour is played by tired men and a change made in time shows.
          // At 0.00018 they ended near 0.80, above every threshold a manager reacts to, and fresh legs meant little.
          ConditionDecayPerSecond = 0.00028
          // A sprint, near the top speed of the squad.
          ConditionEffortSpeed = 8.0<meterPerSecond>
          // High-speed running is what tires a footballer, not distance: squared, a sprint costs about three times a
          // jog per metre. Linear, pressing cost the same per metre as walking back, and no style paid for its running.
          ConditionEffortExponent = 2.0
          // Standing and walking still spend a little.
          ConditionEffortFloor = 0.05
          RecoveryPerSecond = 0.01
          // Under the 0.65 at which a manager replaces a tired player in a level game: past it, the player is
          // spent by any manager's standard, so the report never fires on a merely tiring player.
          FatigueSignalCondition = 0.68
          ReactiveRadius = 3.0<meter>
          // A man that far out of place runs; one a few strides off walks back. Running to every spot put each
          // outfielder near 22 km a match, twice the real distance, and made pressing free. At 25 m a side walked up
          // behind its own attack and got there 10 m late, with eight men still behind the ball when it lost it.
          PaceEaseDistance = 15.0<meter>
          // A duty is not a sprint whatever the gap: a marker a stride off his man, a man regrouping from ten metres
          // or one walking to his place at a corner ran at 8 m/s, and outfielders covered about 18 km a match with
          // ten minutes above 5.5 m/s, against 10 to 12 km and two or three minutes in top flights.
          DutyEaseDistance = 15.0<meter>
          // Two bodies meet at ~0.5 m; starting the sidestep a stride earlier lets a defender leaving the corner
          // flag walk round the taker walking in, instead of the two pressing chest to chest until full time.
          SetPieceAvoidRadius = 1.5<meter>
          // A lying body is about 1.8 m long with the root at the hips: 1.2 m keeps a standing player's feet off his
          // head and legs while still letting a team-mate stand beside him.
          DownedBodyClearance = 1.2<meter>
          // Two upright bodies' radii: the closest a defender stands to the carrier, beside him with the ball in reach.
          CarrierBodyClearance = 0.6<meter>
          // Players waiting for a kick shuffle and jockey for position instead of standing as statues; under a
          // metre over several seconds reads as that, and moving round the ball never brings anyone nearer to it.
          SetPieceIdleSway = 0.6<meter>
          SetPieceIdlePeriod = 8.0<second>
          CommittedRunDuration = 240<subtick>
          // Close control caps a carrier near 5.5 m/s: tracking data puts dribbling well below a free sprint, a
          // touch every stride cannot be kept up at full speed, and a defender at full effort can stay in his path.
          CarryEffort = 0.15
          // With grass ahead he knocks the ball on and runs after it, at 6 to 7 m/s for an ordinary man. At close-control
          // pace whatever the room, no attack ever outran the men falling back, and a side that sat deep had nothing to
          // win by it; at 0.75 every break ended in a shot and sides took 38 a match.
          CarryOpenEffort = 0.45
          CarryOpenRoom = 15.0<meter>
          AttackShapeEffort = 0.25
          // The first seconds after winning the ball are when the rival is out of place.
          BreakShapeEffort = 0.6
          DefendShapeEffort = 0.1
          RetreatShapeEffort = 0.2
          // Two strides: inside that a defender can reach a ball pushed ahead at running pace.
          CloseControlDistance = 3.0<meter>
          // A fast walk: the pace of a dribbler touching the ball on every stride.
          CloseControlSpeed = 3.0<meterPerSecond> }

    let defaultContact: ContactConfig =
        { BodyRadiusFallback = 0.31<meter>
          BodyRadiusScale = 0.5
          CapsuleLowerHeightRatio = 0.20
          CapsuleUpperHeightRatio = 0.74
          HeadRadius = 0.12<meter>
          LegRadius = 0.12<meter>
          FootRadius = 0.11<meter>
          HandRadius = 0.10<meter>
          FallbackMass = 75.0<kilogram>
          BallMass = 0.43<kilogram>
          BodyRestitution = 0.02
          BodyFriction = 0.58
          // A boot held firm returns about half the closing speed, a thigh and the chest a little less. A trap draws the
          // surface back; the boot gives fastest, the chest least.
          BallFoot =
            { Restitution = 0.45
              Friction = 0.45
              MaxGive = 7.0<meterPerSecond> }
          BallLeg =
            { Restitution = 0.38
              Friction = 0.42
              MaxGive = 5.0<meterPerSecond> }
          BallTorso =
            { Restitution = 0.38
              Friction = 0.4
              MaxGive = 4.0<meterPerSecond> }
          BallHead =
            { Restitution = 0.42
              Friction = 0.42
              MaxGive = 0.0<meterPerSecond> }
          BallControlSpeed = 2.5<meterPerSecond>
          // A pass is read from the passer's swing and met facing it; a shot from close range gives the blocker only
          // a leg thrown in its path, so only a scuffed one, slower than a firm pass, can be killed dead.
          ShotCushionSpeed = 12.0<meterPerSecond>
          // A ball driven into a braced shin comes off at about half its speed, as a ball dropped on a firm pitch.
          // A braced body returns a shot hard enough to send blocks behind for corners: at 0.5 a match had 6.6, and
          // at 0.7 blocks went into the own net.
          ShotBlockRestitution = 0.6
          // The width of the box: inside it a defender running back kills the ball with his first touch. Cushioned
          // at his own running speed, the ball rolled on into his net from three metres, and one goal in ten was
          // an own goal against one in twenty-five in top leagues.
          OwnGoalTrapRange = 16.5<meter>
          // An average touch (0.5 missing) gives three quarters of the ideal: a 15 m/s pass comes off the boot at
          // about 1.9 m/s, under control speed, while a poor touch leaves it above.
          TrapMiss = 0.5
          OffBalanceTrapMiss = 1.6
          SupportedInverseMassScale = 0.35
          AirborneInverseMassScale = 1.0
          StabilityRecoveryPerSecond = 0.85
          ComHeightShare = 0.55
          // A quarter of the solver's push reaches the centre of mass: an average standing player then needs a step
          // at a change of 2.4 m/s and falls past 5.5 m/s, the stagger and fall the engine was calibrated on.
          ComPushShare = 0.26
          SupportBase = 0.2<meter>
          // At 0.6 a runner went over so easily that a match had more than one injury.
          RunningBaseShare = 0.8
          SingleSupportSpeed = 4.0<meterPerSecond>
          StepReach = 0.18<meter>
          RecoverStabilityThreshold = 0.76
          StaggerAccelerationScale = 0.55
          FallingAccelerationScale = 0.08
          // A toppling body reaches the ground in about half a second.
          FallToGroundSeconds = 0.45<second>
          // A fouled player stays down about a second before he starts to rise.
          GroundSecondsMin = 1.0<second>
          GroundSecondsMax = 1.6<second>
          // A hard foul hurts: the victim stays down longer, which also tells the viewer how bad it was.
          GroundRecklessExtra = 0.6<second>
          GroundExcessiveExtra = 1.2<second>
          // Hands, knees, feet: getting up off the turf takes most of a second.
          GetUpSeconds = 0.9<second>
          // A bump he rides is half a second of lost balance, not a fall.
          StaggerSeconds = 0.5<second>
          // A fall at a jog with a shove (about 30 (m/s)^2) ends his match one time in fifty, one at a sprint three
          // times as often; calibrated so roughly one match in five has a player forced off after a fair challenge.
          FallInjuryPerEnergy = 0.0007
          // Most knocks that end a player's match keep him out for weeks, a quarter for months.
          FallInjurySevereShare = 0.25
          PositionCorrectionPercent = 0.22
          MaximumPositionCorrection = 0.02<meter>
          VelocitySlop = 0.05<meterPerSecond>
          ToiTolerance = 0.000001
          SimultaneousTolerance = 0.00025
          // A pair of bodies, or a body and the ball, meets once a tick, so a heap settles on its own; the bound only
          // guards the loop. At eight, a crowded goalmouth used it up and the ball passed through everyone left.
          MaximumImpactIterations = 64
          // In one tick the hardest curl leaves its chord by under two millimetres, and the passers' and keepers' own
          // predictions step the ball by the same tick, so one segment flies it exactly as they foresaw.
          CurvedPathSegments = 1
          // The kicking leg and body still overlap the ball while it leaves; at even a soft 9 m/s pass it is
          // ~0.9 m clear after 4 ticks, so a later touch by the striker is a genuine second touch.
          StrikeSeparation = 4<subtick> }

    let defaultKeeper: KeeperConfig =
        // Elite keepers react to a strike in ~0.15-0.25 s and move the hands ~3 m in ~0.55 s at full stretch; the
        // slower 0.34 s / 4.2 m/s set saved under a third of shots on target once goals stopped being ruled out.
        { ReactionBase = 0.26<second>
          ReactionSkill = 0.14<second>
          ArmReach = 0.75<meter>
          // A set keeper's stance with arms low spans about 0.9 m; a ball inside it hits him before he can move.
          BodyBlockHalfWidth = 0.45<meter>
          // A keeper spreading at a carrier's feet covers about his body length lying down from where he stood.
          SmotherReach = 1.8<meter>
          // A pass back that missed its man from halfway rolled in with the keeper waiting in his place: four own goals in
          // ten. From here he has over a second to step across.
          GoalboundDistance = 35.0<meter>
          // A trickling ball in the six yard box is picked up; slow deflections rolled in at a goal a match.
          LooseBallGatherSpeed = 8.0<meterPerSecond>
          DiveSetup = 0.06<second>
          DiveSpeed = 5.5<meterPerSecond>
          // The feet leave the ground this far at most; the arm and the steps before the dive do the rest.
          MaxDive = 1.3<meter>
          HandRadius = 0.15<meter>
          // A hand pushed 2 m to his side misses by about 30 cm, one beside him by a few (one sigma, an average keeper).
          // Judged with the reach above by what goes in from each distance (`keepers`): about one shot in five from 6 to
          // 11 m, one in ten to the edge of the box, one in twenty from 20 m and one in thirty-five beyond 25 m.
          PushOffError = 0.23
          // The time a full dive leaves over goes into the steps before it, so a ball from 30 m is reached where one from
          // 15 m is not. Without steps a shot from 30 m brought more than playing on, and players rightly took it.
          StepSpeed = 2.0<meterPerSecond>
          HandCorrection = 1.5<second>
          HandWindow = 3<subtick>
          // Driven shots above ~20 m/s are usually parried even by good handlers.
          CatchSpeed = 20.0<meterPerSecond>
          // A parried shot keeps a little under half its pace. At a quarter it dropped at his feet, he gathered
          // almost every shot he could not catch and saved 78 % of those on target against about 70 % in real football.
          ParryRestitution = 0.45
          // About a third of top-flight saves go behind for a corner; with a square palm none did.
          ParryTurnAtStretch = 1.0
          HoldSeconds = 2.0<second> }

    let defaultAerial: AerialConfig =
        { // A header is attacked with the neck and the whole upper body leaning in, so the forehead meets a ball
          // well beyond the body's centre; at 0.45 m six in ten claimed headers missed a ball a stride away. A
          // challenge adds the step into it: at 0.75 m a marker at the runner's shoulder was out of the contest, and
          // attackers met a quarter of open-play crosses unchallenged with five defenders in the box.
          HeadReach = 1.0<meter>
          // Under the chin a header is not a header: the ball has dropped to the chest.
          HeadBandLowRatio = 0.80
          // Above this height a player cannot head the ball standing, so he has to leave the ground for it.
          JumpCommitRatio = 0.93
          JumpReachBase = 0.25<meter>
          JumpReachGain = 0.45<meter>
          // Pace is on the 0..100 engine scale; the speed a player can reach a flight with is what limits contests.
          AerialPaceBase = 4.0<meterPerSecond>
          AerialPaceGain = 4.0<meterPerSecond>
          // A flight is only contested while it is near the heads that could meet it; the prediction stops there.
          PredictionHorizon = 1.2<second>
          // Players judge a high ball from the moment it leaves the boot; four seconds covers a long goal kick.
          ReadHorizon = 4.0<second>
          // About the top of a jumping player's head: where the ball can first be met on its way down.
          ReadHeight = 2.6<meter>
          ClaimRunShare = 0.6
          // Players this far from the flight's meeting point are not in the contest at all.
          ContestRadius = 25.0<meter>
          // A defender who steps into a flight a quarter second after the first contender still challenges it;
          // at 0.25 s that defender was taken for a clear run and the flight went to the attacker.
          ContestWindow = 0.5<second>
          // The best header mistimes his jump by a tenth of this. The open data ranks heading second among what wins a duel;
          // at 0.12 s ten points of it won 49 % and at 0.3 s 54 % (`aerial-stats 24`).
          JumpTimingError = 0.3<second>
          // In the open data a defender wins 59 % of duels against a man of his height, because he is set and faces the ball.
          // With these two he wins 55 % here and 74 % of first contacts at corners, where 50 to 75 % is usual.
          OwnBoxSetSeconds = 0.13<second>
          // Up to halfway he still faces the ball, and the man it is played to has his back to where he goes.
          OwnHalfSetSeconds = 0.08<second>
          // Strength matters least of jumping, heading and strength in the data.
          StrengthSeconds = 0.03<second>
          // A leap off a run is some ten centimetres higher than one from standing and travels to meet the ball. With
          // nothing for it, men who attacked a corner lost 83 % of first contacts to defenders waiting under the ball.
          RunUpSeconds = 0.4<second>
          RunUpFullPace = 5.0<meterPerSecond>
          // The race already meets the ball earlier for a higher head, so this term only adds to it. A man 10 cm taller wins
          // 69 % here and 68.5 % in the open data; at 0.09 s he won 54 %.
          ReachSecondsMax = 0.22<second>
          KeeperClaimNoise = 12.0
          // A keeper whose hands fail this roll loses his claim, so he cannot win every cross in his box.
          KeeperClaimFloor = 45.0
          // Holding is the better outcome, but a keeper who cannot hold a ball must still get it away.
          KeeperCatchChance = 0.7
          // Top flights whistle about 3 to 5 aerial fouls a match over 30 to 40 contested headers. Without them every
          // foul came from a ground challenge and a match had about half the real count.
          // A match here has some 170 duels, brushes included, so this gives four or five.
          AerialFoulChance = 0.03
          // Most aerial fouls are pushes and holds; an arm into the head is the cautionable minority.
          AerialFoulRecklessShare = 0.15
          // Beyond this range a header is a chance to clear or pass, not a shot at goal: a head cannot put pace on
          // the ball from much past the penalty spot. At 14 m nine in ten headed shots came from 10 to 14 m and
          // headers were 45 % of all shots, against about 15 % in top flights.
          HeaderShotRange = 12.0<meter>
          // Headers aimed outside this width at the goal line are not visible as a goal attempt in the mouth.
          HeaderGoalVisibleY = 12.0<meter>
          // A header is struck from a moving head, so it is less accurate than a planted foot strike (ShotErrorBase
          // 0.30 with skill on top). At 0.08 headers converted 28 % of their shots against about 12 % in top flights;
          // once long balls were contested in the air, 0.22 gave 0.74 header goals a match and 0.28 about 0.5. With
          // aerial duels decided by who meets the ball first, 0.28 gave headers a third of all goals; 0.44 gives 18 %.
          HeaderErrorBase = 0.44
          HeaderErrorSkill = 0.25
          // A header has no backswing, so pace comes from heading skill rather than the leg.
          // An average header leaves the head at ~15 m/s off a firm cross: at 9 m/s base and a 0.3 share of the
          // incoming ball it left at ~19 m/s and headers scored 18 % of their shots against about 11 %.
          HeaderSpeedBase = 7.0<meterPerSecond>
          HeaderSpeedHeading = 7.0<meterPerSecond>
          // A header redirects part of the incoming ball, so a firm delivery leaves the head faster.
          HeaderIncomingShare = 0.2
          // Headers are aimed down: a header aimed high is over the bar and the keeper never has to move.
          HeaderAimHeightLow = 0.2<meter>
          HeaderAimHeightHigh = 1.0<meter>
          // A headed clearance has to clear the box, and a shift toward a wing keeps it away from the middle.
          ClearanceMinDistance = 25.0<meter>
          ClearanceMaxDistance = 35.0<meter>
          ClearanceLateralShift = 10.0<meter>
          // A header sends the ball well only along roughly the line it came in on; turning a cross back the way it
          // came is a glancing contact. Aimed without error, no headed clearance ever went behind for a corner, and a
          // match had under half the real count. At 0.5 a headed clearance went out over the touchline about seven
          // times as often as behind and a match had under 5 corners. Aimed with the flight, 1.0 gave 17 corners a match,
          // 0.7 gave 14 and 0.5 gave 13, against about 10.5 in top flights.
          ClearanceTurnError = 0.4
          // Getting it away asks less of the head than picking a corner of the goal. With the error of a header at goal
          // five clearances a match went behind.
          ClearanceErrorBase = 0.2
          // A cross from the flank has to be turned toward goal off the forehead, and a man at his shoulder unsettles
          // the header: with neither, headers scored one in five on target and over half the goals.
          // At 0.5 and 0.9 headers were 20 to 25 % of goals against about 15 %; 0.8 and 1.3 give about 17 %.
          HeaderTurnError = 0.8
          HeaderContestError = 1.3
          // A lofted clearance arrives above the reach of the players in front of the box.
          ClearanceArrivalMin = 3.0<meter>
          ClearanceArrivalMax = 6.0<meter>
          ClearanceSpeedMin = 14.0<meterPerSecond>
          ClearanceSpeedMax = 20.0<meterPerSecond>
          // A header pass is a short flick, not a long ball, so it can be controlled on arrival.
          HeaderPassMinDistance = 6.0<meter>
          HeaderPassMaxDistance = 18.0<meter>
          HeaderPassSpeedMin = 9.0<meterPerSecond>
          HeaderPassSpeedMax = 12.0<meterPerSecond>
          // With no team-mate to meet it, the header is kept moving toward goal rather than dropping to a marker.
          FlickDistance = 10.0<meter>
          // A header in the box that is not aimed at goal is cushioned down for a man arriving, as a nod-down. Flicked
          // on toward goal it was a shot the keeper never read: with headers at goal held to 11 m, headed goals rose
          // while headed shots fell by half.
          KnockDownDistance = 6.0<meter>
          // Cushioned, not struck: at header-pass pace a knock-down to a spot three metres off bounced and rolled on
          // fourteen metres into the goal.
          KnockDownSpeed = 5.0<meterPerSecond> }

    let defaultContactAction: ContactActionConfig =
        { ContainPreparation = 1<subtick>
          ShieldPreparation = 2<subtick>
          ShoulderPreparation = 3<subtick>
          StandingTacklePreparation = 4<subtick>
          // From the last plant to the boot on the ball a slide takes about a quarter of a second: the hips have to
          // fall some 60 cm. In 0.15 s the viewer dropped a walking player onto the pitch in four frames.
          SlidingTacklePreparation = 10<subtick>
          TrapPreparation = 2<subtick>
          StrikePreparation = 6<subtick>
          HeaderPreparation = 4<subtick>
          CommittedDuration = 4<subtick>
          // A receiver sets his body and waits for the ball. Arrival is predicted at constant speed and a rolling ball
          // slows, so a fixed 0.1 s window closed before most passes arrived and they bounced off a recovering boot.
          // A second covers the slowest ball still worth waiting for.
          TrapHoldLimit = 40<subtick>
          RecoveryDuration = 12<subtick>
          // About 0.3 s of glide to rest and the 0.9 s get-up of a fall: back on his feet in 0.4 s, a slide cost
          // nothing and the viewer had to stand a seated body up in a quarter of a second.
          SlideGroundDuration = 48<subtick>
          // A 0.85 m leg (~0.47 of stature) with the pelvis dropped to ~0.6 m in a lunge reaches ~0.6 m horizontally;
          // the striking surface sits ~0.1 m beyond the ankle. Further than this the body would have to step first.
          FootReach = 0.7<meter>
          // The full 0.95 m leg goes out flat while the hips drop and keep sliding, so the boot meets a ball well beyond
          // a standing lunge; ~1.5 m is what a defender closing from just out of standing range can still reach.
          SlidingReach = 1.5<meter>
          // Beyond a boot-length either side the ball is off the line he is running; he then re-solves the meet point.
          ReceptionTargetTolerance = 1.0<meter>
          // Boot (0.16 m envelope) plus the carrier's leg (0.12 m): the swept contact radius ContactDynamics tests.
          TackleBodyClearance = 0.28<meter>
          // Body radius plus a boot and the ball: closer, it is under the carrier's foot and the boot meets his leg.
          LooseTouchDistance = 0.55<meter>
          // A jog: slower than that the carrier can turn his body to the challenge, so there is no blind side.
          RunningCarrierSpeed = 2.0<meterPerSecond>
          // 60 degrees either side of straight behind: the cone where his trailing legs cover the ball.
          BehindCarrierCosine = 0.5
          HeadReach = 0.28<meter>
          MaximumReorientation = 0.45<radian>
          ExecutionErrorScale = 0.14<meter>
          MaximumExecutionError = 0.65<meter>
          NewImpactThreshold = 0.72<meterPerSecond>
          // Bodies now close at the speed real legs reach in a first step, so a contact under a brisk walk is a
          // contest: at 1.2 m/s a match had 34 fouls against the top-flight ~23.
          // Once men passed more and met more often, 2.5 m/s called 38 a match.
          CarelessRelativeSpeed = 3.5<meterPerSecond>
          // Two players stepping together tangle their feet without either being careless; referees play on, and
          // calling every brush sent the foul count well past the top-flight ~23 per match.
          TripCarelessSpeed = 1.0<meterPerSecond>
          // Read against the offender's own speed. A defender at a jog (3-5 m/s) who catches the leg is careless;
          // reckless needs the momentum of a committed run, and excessive force a high-speed lunge (7.25 m/s after
          // turning drag lowered sprint contact speeds, where 8.2 m/s produced zero straight reds).
          RecklessRelativeSpeed = 5.5<meterPerSecond>
          ExcessiveRelativeSpeed = 7.25<meterPerSecond>
          DangerousBallFirstSpeed = 5.6<meterPerSecond>
          // Read against the charger's own speed into the man on the ball. A defender who steps in at a jog, up to
          // the 5 m/s a quick man jogs at, is contesting; one who runs into his back is careless. Without this rule a
          // match had none of the pushes and charges on a shielding or receiving player that make up much of the
          // top-flight foul count.
          ChargeCarelessSpeed = 5.0<meterPerSecond>
          // A defender reads the shooter's shape as he strikes, so he is quicker to the ball than a keeper reading
          // its flight; at the keeper's quarter second only men ten metres off the shot could ever lunge.
          BlockReactionBase = 0.14<second>
          BlockReactionSkill = 0.08<second>
          // A standing man's leg thrown sideways reaches a little under a metre from his hips.
          BlockReach = 0.9<meter>
          // About hip height: a ball higher than that is over a lunging leg.
          BlockHeight = 1.0<meter>
          BlockError = 0.15<meter>
          BlockWindow = 3<subtick>
          // A ball more than about half a second away is one he can move his feet to, not lunge at.
          BlockLookahead = 0.5<second> }

    let defaultActions: ActionsConfig =
        { // A twenty-five metre picture: what a player takes in with a scan before receiving.
          PerceptionRadius = 25.0<meter>
          // About two strides: a defender this close takes the ball before the next scheduled decision.
          ReflexDecisionRadius = 2.5<meter>
          PassBaseQuality = 0.7
          PassDistancePenaltyPerMeter = 0.004
          PassLongThreshold = 25.0<meter>
          PassVisionWeight = 0.3
          PassTechnicalWeight = 0.3
          PassJitterBase = 0.2
          // Professional ground passes are struck at ~12-20 m/s; a 20 m ball still arrives at ~11 m/s, firm
          // enough that defenders get little time to close it, while a 50 m ground ball is not hit at 35 m/s.
          PassArrivalSpeed = 9.0<meterPerSecond>
          PassArrivalSpeedGain = 0.12
          MaxPassExecutionDistance = 65.0<meter>
          // Players never pass across their own six-yard box or play a ball a miss would roll into their own net: a
          // fumbled reception or a deflection there is a goal. A ball a team-mate fails to control is usually dead
          // or gathered by the keeper within a few strides of him.
          PassOwnGoalAreaOverrun = 10.0<meter>
          // A pass reaches its man at about 9 m/s and rolls on some 20 m. Without this three passes back a match rolled
          // behind for a corner.
          PassOwnLineOverrun = 20.0<meter>
          // About what a pass from 30 m strays by: with 1 m a missed pass back still ran in once every 16 matches.
          BackPassPostMargin = 3.0<meter>
          // The depth of the penalty spot: farther out there is time and room to turn the ball up the pitch. Without it
          // defenders sent everything back into play and a match had 6 corners against about 10.
          ClearBehindDistance = 11.0<meter>
          // Enough that a mis-hit still goes out.
          ClearBehindOvershoot = 5.0<meter>
          // A defender's clearance is hit long and high with the laces, usually 40-55 m and toward the touchline.
          FootClearanceMinDistance = 40.0<meter>
          FootClearanceMaxDistance = 55.0<meter>
          FootClearanceLateralShift = 15.0<meter>
          // It comes down at head height or below, where the forwards and the opponents' back line contest it.
          FootClearanceArrivalMin = 1.0<meter>
          FootClearanceArrivalMax = 2.5<meter>
          FootClearanceSpeedMin = 22.0<meterPerSecond>
          FootClearanceSpeedMax = 28.0<meterPerSecond>
          // The penalty area and a stride beyond: inside it a defender with a forward at his back has no time to
          // control a cross or a ball played across and turn with it, so he puts it away first time.
          FirstTimeClearanceRange = 20.0<meter>
          FirstTimeClearancePressure = 3.0<meter>
          // A boot swung at a moving ball is less exact than a head that only redirects it, and its error grows with
          // the turn the same way a header's does.
          FirstTimeClearanceErrorBase = 0.3
          FirstTimeClearanceErrorSkill = 0.3
          FirstTimeClearanceTurnError = 0.5
          // Struck to arrive at a pace a man can control, a ground ball beyond this gives the defence three seconds.
          LoftedPassDistance = 40.0<meter>
          // A forward on the last defender's shoulder is played in behind rather than to feet, where the man marking
          // him is: a stride or two of band, a ball weighted ten metres into the space, and the box left to the keeper,
          // who comes off his line for anything played into it.
          ThroughBallBand = 4.0<meter>
          ThroughBallDepth = 10.0<meter>
          ThroughBallKeeperGap = 16.5<meter>
          ThroughBallMinRun = 4.0<meter>
          // Shorter chips over a blocked lane made a quarter of all passes lofted (real ~12 %); a body within a
          // stride blocks the ground line.
          LoftedPassMinDistance = 25.0<meter>
          LoftedPassLaneRadius = 1.5<meter>
          // Lofted passes leave the boot at ~17 m/s for a chip and ~26 m/s for a 60 m switch.
          LoftedPassSpeedMin = 17.0<meterPerSecond>
          LoftedPassSpeedMax = 26.0<meterPerSecond>
          // Dropped onto the receiver's thigh or foot, so it falls through head height just before he meets it.
          LoftedPassArrivalHeight = 0.5<meter>
          // Three quarters of a second: a marker two or three strides away still gets up with the receiver. At a third of
          // a second he counted as out of the contest.
          LoftedPassContestSteps = 30
          // A clean strike strays a few degrees (an average finisher ~7 degrees, where one gaussian of 12.5 degrees
          // sent clean, full-pace strikes metres wide); the wide misses come from the mis-hits below, which also lose
          // pace and climb, so a miss looks like a bad contact. The skill share makes a poor finisher (0.3) spray far
          // wider than a good one (0.9). At 5.5 degrees 41 % of the shots were on target against a third in top flights,
          // and one in four went in from 6 to 11 m.
          ShotErrorBase = 0.08
          ShotErrorSkill = 0.14
          ShotVerticalErrorRatio = 0.6
          ShotPostMargin = 1.2<meter>
          // A curled finish carries roughly 5–8 rev/s of sidespin.
          ShotCurlSpin = 40.0<radianPerSecond>
          // Driven top-flight shots reach ~28 m/s and placed side-foot finishes ~15 m/s. 0.45 brings saves to ~70 %
          // of shots on target; 0.35 left keepers stopping under 60 %.
          ShotSpeedBase = 20.0<meterPerSecond>
          ShotSpeedStrength = 9.0<meterPerSecond>
          ShotPlacementSpeedCost = 0.45
          // Inside this distance a finisher places the ball with the side of the foot and pays the full placement cost.
          ShotSideFootDistance = 11.0<meter>
          // From this distance on he strikes through the ball with the instep: a placed side-foot shot from range gives
          // the keeper so long that almost every one on target was saved (94 % from 11 to 25 m).
          ShotInstepDistance = 20.0<meter>
          // Close in a finisher aims anywhere from about halfway to the post outward; from range, nearer the corner. At a
          // quarter of the way keepers saved nine in ten shots on target from 11 to 16 m, about three in four in top
          // flights.
          ShotPlacementFloor = 0.45
          ShotRangePlacementFloor = 0.6
          // A shot with bodies around the shooter is snatched: at 0.3 shots from inside 11 m went in about half the
          // time, against about a third for close-range chances in top flights.
          ShotPressureError = 0.8
          // Without it nearly half the shots from beyond 32 m were on target, and with it only past 20 m so were those
          // from the edge of the box; in top flights it is about one in seven and one in three. At 0.9 one shot in 22 from
          // 16 to 25 m still went in, against about one in thirty, and half of all shots came from there.
          ShotRangeError = 1.3
          // About one strike in six is struck poorly by an average finisher; a crowded snatch at it doubles that.
          ShotMisHitBase = 0.08
          ShotMisHitSkill = 0.3
          ShotMisHitPressure = 0.3
          ShotMisHitSpread = 3.5
          ShotMisHitPace = 0.7
          ShotMisHitLift = 0.06
          // Crosses are aimed at head height: at 0.9 m met crosses were trapped and lost in the box, and about 3 % of
          // them were scored against 5 to 6 % in top flights.
          CrossArrivalHeight = 1.8<meter>
          // Wider than the six-yard box and inside the final third: a ball played in from further back is a long
          // pass, and the earlier rule offered crosses from a player's own half.
          CrossMinWidth = 18.0<meter>
          CrossMaxDepth = 35.0<meter>
          // Between the six-yard line and the penalty spot, inside the posts' width plus a stride: the zone a
          // header can be put on target from and that keepers find hardest to come for.
          CrossZoneNear = 5.5<meter>
          CrossZoneFar = 11.0<meter>
          CrossZoneHalfWidth = 7.0<meter>
          // About what a runner covers at a contest's pace in the second and a half a cross is in the air: at 12 m half
          // the crosses came down untouched and one in seven was met, against about one in four in top flights.
          CrossTargetRadius = 8.0<meter>
          // A strong header of the ball is worth a few metres of position when picking the target.
          CrossTargetSkillWeight = 4.0<meter>
          // The skill gain and bonus of the original delivery model, which put a met cross near real success rates.
          CrossQualitySkillGain = 0.008
          CrossQualityBonus = 0.15
          // Longer deliveries are hit harder so they still arrive before the defence can close.
          CrossSpeedBase = 12.0<meterPerSecond>
          CrossSpeedPerMeter = 0.35
          CrossSpeedMin = 16.0<meterPerSecond>
          CrossSpeedMax = 27.0<meterPerSecond>
          // A whipped cross dips and curls away from the keeper.
          CrossBackspin = 0.4<radianPerSecond>
          CrossSideSpinPerMeter = 0.02
          GkDistributionPressureRadius = 15.0<meter>
          DribbleBaseSuccess = 0.375
          TackleBaseSuccess = 0.5
          DecisionSoftmaxTemperature = 1.0
          // A man on the run sees the passer up to about 140 degrees to either side: the neck turns some 80 and the eyes
          // cover the rest. At 0.6 in all he had to be running straight at the ball to be a target: a carrier had a pass
          // on one moment in ten, and near the box there were three passes a match.
          PerceptionConeAngle = 4.8
          LaneClearBlockRadius = 2.5<meter>
          // Regulars end a match near 0.75 and the spent near 0.6: centred at 0.5 with a gentle slope, the mind of
          // both was within a few points of a fresh one and tired men saw and chose as well as ever.
          CognitiveFatigueMidpoint = 0.6
          CognitiveFatigueSteepness = 6.0
          CognitiveFatigueFloor = 0.5
          MemoryPassFailWeight = 0.25
          MemoryDuelWeight = 0.2
          MemoryMentalDecay = 0.999 }

    let defaultSetPiece: SetPieceConfig =
        { // Medians measured against broadcast footage: the restart is authorized once this much has passed and the
          // players are set, so a kick-off or throw-in is never taken on an empty pitch.
          // Natural pre-kickoff beat so players stretch, bounce and settle before the whistle instead of an instant snap.
          KickOffPrep = 4.6<second>
          ThrowInPrep = 7.0<second>
          CornerPrep = 15.5<second>
          GoalKickPrep = 10.5<second>
          FreeKickPrep = 9.5<second>
          // Short own-half/midfield free kicks with no wall resume briskly once opponents clear 9.15 m.
          QuickFreeKickPrep = 5.4<second>
          // A wall takes a while to form and the referee waits for it.
          DirectFreeKickPrep = 20.5<second>
          // The keeper and the taker walk to their places before the kick; the spot is set after the arc clears.
          // Measured on the calibration corpus: at 18 s the median penalty was struck at 19.5 s, under the 25 s floor of
          // the plan's timing table; at 25 s it is 26.5 s and the penalty bench is unchanged.
          PenaltyPrep = 25.0<second>
          // A shootout taker walks from the centre circle and places the ball; no wall or arc has to form.
          ShootoutKickPrep = 8.0<second>
          DroppedBallPrep = 3.0<second>
          // Natural human spread (+/- 18%) prevents identical metronomic setup times across repeated restarts.
          PrepVariance = 0.18
          // Match urgency: chasing sides hurry restarts late, leading sides manage the clock.
          PrepHurryScale = 0.76
          PrepDelayScale = 1.22
          // Attackers stagger their box-run bursts over 0..0.40 s during the taker's approach rather than marching as one.
          RunnerStaggerMaxSeconds = 0.40<second>
          // Markers react 0.08..0.26 s after their runner moves, inversely scaled by anticipation and marking.
          MarkerReactionMinSeconds = 0.08<second>
          MarkerReactionMaxSeconds = 0.26<second>
          // Subtle half-metre organic jitter breaks up artificial ruler-straight lines while respecting every law.
          LayoutOrganicJitter = 0.45<meter>
          // Law 8.2 and the referee's patience: a restart is not held more than this past its preparation time.
          // Measured on the calibration corpus: at 15 s every corner waits the full cap (median 27.2 s = CornerPrep
          // plus the cap), so some corner players never settle within SettleTolerance. At 6 s the corner median is
          // 18.2 s, but a restart re-issues one kick six times and the restart contract allows five, so the cap stays
          // until the settling players are fixed.
          MaxSetupExtraSeconds = 15.0<second>
          // After a goal the scorers walk back slowly; at the settle cap alone 30 % of kick-offs went with an
          // opponent up to 3 m inside the circle, and 3 % of free kicks with one inside 9.15 m. A referee waits, but
          // a match must never stall on one player.
          RestartLawfulMaxWait = 20.0<second>
          RestartLawTolerance = 0.5<meter>
          // An opponent running in at 3 m/s when the kick was authorized stood 0.7 m inside the distance by the
          // time the taker struck it; reading him half a second ahead holds the kick until he has stopped.
          RestartLawLookahead = 0.5<second>
          // About a stride: a player beyond this is still walking to his spot.
          SettleTolerance = 1.5<meter>
          // The planned receiver is always waited for; other team-mates only this near, the ones the thrower can find
          // at once. Waiting for every option within 15-18 m kept the median throw over 9 s.
          ThrowInSettleRadius = 8.0<meter>
          // About two strides: a defender closer than this reaches a throw to the man's feet before he controls it.
          ThrowInFreeDistance = 3.0<meter>
          // Walking pace: he has pulled up on his point and can take the ball.
          ThrowInSettleSpeed = 1.5<meterPerSecond>
          // Two metres is a visible gap; less and the thrower keeps to the planned man rather than dithering.
          ThrowInSwitchMargin = 2.0<meter>
          // Half a second is about a stride's pause: a blocked player who does not move 0.3 m in it is not coming closer.
          StallWindowSeconds = 0.5<second>
          StallDistance = 0.3<meter>
          // The taker takes about this long to walk his run-up; a longer wait means he cannot reach the ball.
          ApproachTimeoutSeconds = 4.0<second>
          WallDistance = 9.15<meter>
          // Beyond 30 m a direct attempt is rare and mostly wasted; the wall has thinned to 3 men by then.
          DirectFreeKickRange = 30.0<meter>
          // Past 22 m off the centre line the angle to goal is too narrow to shoot from, so the kick is crossed.
          DirectFreeKickLateral = 22.0<meter>
          // An indirect free kick is never struck at goal, so only a close one is worth a delivery into the box.
          IndirectCrossRange = 30.0<meter>
          // Within 40 m of goal and wide of the centre, a cross into the box is the better threat; further out it is passed short.
          CrossedFreeKickMaxDepth = 40.0<meter>
          CrossedFreeKickMinLateral = 8.0<meter>
          // One corner in ten is a short option: enough that the short ball is a real threat, not the main play.
          CornerShortChance = 0.1
          // A real corner kick takes an angled 2.6 m run-up so box runners time their attacks during the approach.
          CornerTakerOffset = 2.6<meter>
          // A body plus leg meets the ball up to ~1 m away; a teammate left standing on the spot touched the ball
          // first, cancelled the kick and restarted the same free kick hundreds of times.
          BallClearance = 2.0<meter>
          TargetTolerance = 1.0<meter>
          MaxTargetDistance = 70.0<meter>
          // Law 8.2: opponents of the player receiving a dropped ball stand at least this far from the spot.
          DroppedBallDistance = 4.0<meter>
          // About hip height: a referee drops the ball from his hands with his arms forward, not from above his head.
          DroppedBallReleaseHeight = 1.0<meter>
          // Picking a ball up and holding it out takes about half a second.
          DroppedBallLiftSpeed = 2.0<meterPerSecond>
          // A corner arrives at head height so a runner can meet it without jumping above his reach.
          CrossArrivalMin = 1.6<meter>
          CrossArrivalMax = 2.4<meter>
          CrossSpeedMin = 20.0
          CrossSpeedMax = 26.0
          // A curled delivery needs ~8 rad/s of side spin at full Crossing to bend a visible amount in flight.
          SetPieceCurlSpin = 8.0
          // A player who crosses poorly drops the ball several metres from the target over a 30 m delivery.
          CrossErrorBase = 0.02
          CrossErrorSkill = 0.06
          // A throw is a short pass: a player who passes well lands it within a few tenths of a metre at 20 m.
          ThrowInErrorBase = 0.03
          ThrowInErrorSkill = 0.08
          // A jumping wall of 1.85 m reaches 2.2 m; a ball higher than that clears it.
          WallTopHeight = 1.85<meter>
          WallJumpHeight = 0.35<meter>
          // Launches are tried fastest first at each spin so a hard drive is kept when the wall is beaten by pace.
          DirectFreeKickSpeeds = [| 22.0; 24.0; 26.0; 28.0 |]
          DirectFreeKickTopSpins = [| 0.0; 4.0; 8.0; 12.0 |]
          // The bar is 2.44 m; aiming just under it leaves room for the drop after the wall. With the wall always
          // formed at 9.15 m before the kick, a floor of 1.0 m sent one kick in five into it and 3.9 % scored.
          DirectFreeKickAimMin = 1.2<meter>
          DirectFreeKickAimMax = 2.1<meter>
          // A taker who aims at the exact corner gives the keeper nothing to cover, so the aim is drawn inside the post by a
          // spread, and a better taker runs it closer by the skill part. Up to 1.0 m inside, keepers saved nearly every
          // kick on target (about 2 % scored); up to 0.6 m, 7 % score over 144 matches and 39 % hit the target.
          DirectFreeKickPostAimMin = 0.3<meter>
          DirectFreeKickPostAimMax = 0.6<meter>
          DirectFreeKickPostMargin = 0.6<meter>
          // Over a wall from 20-30 m about a third of direct kicks hit the target. At 0.12 + 0.12 an average taker
          // strayed 4 m at 25 m and one kick in seven was on it; these put 28 % on target and one in ten in the net.
          FreeKickErrorBase = 0.05
          FreeKickErrorSkill = 0.09
          // Side kicks are the percentage choice; the centre is rare because a keeper who stays covers it.
          PenaltySideChance = 0.45
          PenaltyLowChance = 0.6
          // Shrunk by the taker's penalty skill. At 2.8 m a taker of 50 aimed inside the keeper's dive and a shootout
          // converted 60 %.
          PenaltyPostMargin = 3.0<meter>
          // Shots this low beat a diving keeper on the ground; above it the keeper's hands have time to rise.
          PenaltyLowHeightMax = 0.6<meter>
          // The conversion rate that penalties carry in the expected-goals model.
          PenaltyExpectedGoal = 0.76
          PenaltySpeedMin = 20.0
          PenaltySpeedMax = 26.0
          // A taker who places to the corner still strikes cleanly from a standing ball: the open-play placement cost
          // (0.45) halved a penalty's pace, which made a placed penalty take 0.9 s to reach the line.
          PenaltyPlacementSpeedCost = 0.12
          // Real penalties miss about 7 % of the time. Set on 4,000 kicks: at 0.0175 one in ten missed and 69 % were
          // scored against about 76 %, which a bench of 400 kicks could not tell from the target.
          PenaltyErrorBase = 0.0135
          PenaltyErrorSkill = 0.04
          // A keeper who commits to a side does it on instinct: 45 % each way, 10 % stays.
          PenaltyKeeperSideChance = 0.45
          // A dive to the wrong side reaches only a fraction of an arm's reach, so it saves only balls beside his body.
          PenaltyWrongSideReach = 0.5
          // He leaves as the kicker plants his foot. Without it a keeper whose reach is right for open play saved one
          // guessed penalty in ten, against about one in three.
          PenaltyEarlyStride = 0.8<meter>
          // Keepers commit to the corner, not to the post: 60 % of the half goal is where a save is made.
          PenaltyKeeperDiveFraction = 0.6
          // The hands go back over the head before the release, and follow through after it.
          ThrowInWindUpSeconds = 0.6<second>
          ThrowInFollowThroughSeconds = 0.5<second>
          // Held over the head at the throw, not at the waist, so the release clears the first player in front.
          ThrowInHandHeight = 2.15<meter>
          // A throw is caught at the chest or feet: higher is a lob, which the law allows but a receiver cannot control.
          ThrowInArrivalMin = 0.3<meter>
          ThrowInArrivalMax = 0.8<meter>
          ThrowInSpeedMin = 9.0
          ThrowInSpeedMax = 15.0
          ThrowInMaxSpeed = 19.0
          LongThrowDistance = 20.0<meter>
          LongThrowMinStrength = 70
          // A goal kick landing in a box is caught by a header at this height; the long kick is struck harder than a throw.
          GoalKickArrivalMin = 1.2<meter>
          GoalKickArrivalMax = 2.2<meter>
          GoalKickSpeedMin = 24.0
          GoalKickSpeedMax = 30.0
          Takers =
            { // A penalty is a composure test first; the finish is the smaller part of it.
              PenaltyTakingWeight = 0.6
              PenaltyComposureWeight = 0.3
              PenaltyFinishingWeight = 0.1
              // The wall is beaten by the strike's curl and loft before it is beaten by pure power.
              DirectFreeKickTechniqueWeight = 0.7
              DirectFreeKickLongShotsWeight = 0.3
              CornerCrossingWeight = 0.7
              CornerFreeKickWeight = 0.3
              // A winger 48 m away took the throw and held the restart for the whole walk; at 25 m the walk alone kept
              // the median throw over 9 s (5-9 s in top flights). Beyond 15 m the nearest player takes it.
              ThrowInFlankReach = 15.0<meter> }
          Layout =
            { // Law 15 allows the thrower a stride past the line; 0.25 m keeps him at the line in practice.
              ThrowInTakerBeyondLine = 0.25<meter>
              // A run down the line is the long option, so it sits furthest up the field.
              ThrowInDownLineAhead = 12.0<meter>
              ThrowInDownLineInset = 4.0<meter>
              // The infield pass is the short, safe choice a few metres from the thrower.
              ThrowInInfieldAhead = 3.0<meter>
              ThrowInInfieldInset = 13.0<meter>
              // The pass back to the thrower keeps possession when every forward option is covered.
              ThrowInBackBehind = 8.0<meter>
              ThrowInBackInset = 6.0<meter>
              // A marker within a few strides of the option's mark can intercept a pass to it.
              ThrowInPressureRadius = 5.0<meter>
              // A marker stands goal-side of his man, giving the short throw and guarding the run in behind. At 1.5 m he
              // stood on the receiver; at 2.5 m he was still first to the check run and the throw was kept half the time.
              ThrowInMarkerDistance = 4.0<meter>
              // A mark on the touchline itself puts the walk to it through the thrower standing on that line, and
              // the boundary stops a player going round him on the outside; a metre in lets him pass inside.
              ThrowInOpponentInset = 1.0<meter>
              // A check run toward the thrower gives the receiver a pass to meet, not a static man to aim at.
              ThrowInCheckRunDistance = 3.0<meter>
              // About 2.5 s of running. A player who must cover 30 m to his option delayed the throw by 8 s, so the
              // throw goes to the teammates who are already near an option.
              ThrowInMaxOptionWalk = 13.0<meter>
              // A backward pass to a central midfielder keeps the restart in the kicking side's own half.
              KickOffReceiverDepth = 10.0<meter>
              // Wider than SettleTolerance plus the law's margin: at 0.5 m a player who stopped a stride short of his
              // mark stood a metre over the halfway line, counted as set.
              KickOffHalfMargin = 2.0<meter>
              // The centre backs split the penalty area so a short pass always has an open lane.
              GoalKickCentreBackDepth = 9.0<meter>
              GoalKickCentreBackWidth = 17.0<meter>
              // The midfield option is deep enough to receive a short goal kick without pressing the keeper.
              GoalKickMidfieldDepth = 22.0<meter>
              GoalKickFullBackDepth = 32.0<meter>
              GoalKickFullBackWidth = 28.0<meter>
              // A high press stands just outside the side of the area (20.16 m wide each way, Law 16), about 6 m from
              // the centre back it presses: from 10 m off it never reached a short kick, from 4.5 m it won one in seven.
              GoalKickPressDepth = 13.0<meter>
              GoalKickPressWidth = 21.5<meter>
              // Opponents within a 12 m reach of a centre back can challenge the short pass before it arrives.
              GoalKickShortRadius = 12.0<meter>
              // One presser still leaves a clean short pass; two cut the lane and the long kick is played.
              GoalKickShortMaxPressers = 1
              // Top-flight sides go long with about half their goal kicks; a fully direct side with nearly
              // all of them and a possession side with almost none.
              GoalKickLongShare = 0.5
              GoalKickLongShareDirectness = 1.0
              // Just in front of the line, so the defender has to step up to it rather than wait for the bounce.
              GoalKickLongLineGap = 3.0<meter>
              // A marker stands about a stride goal-side of the man he picks up.
              GoalKickLongMarkGap = 1.0<meter>
              // A long goal kick lands in the far half, where a header can win it.
              GoalKickLongDepth = 55.0<meter>
              GoalKickLongMaxWidth = 20.0<meter>
              // A header wins a long ball on heading and timing; strength decides the duel that follows.
              AerialHeadingWeight = 0.5
              AerialJumpWeight = 0.3
              AerialStrengthWeight = 0.2
              // A metre and a half beyond the area keeps every arc player legal after rounding.
              PenaltyArcMargin = 1.5<meter>
              // Law 14: the taker may run up from anywhere behind the ball; 3.5 m gives a run of about three strides.
              PenaltyRunUpDepth = 3.5<meter>
              PenaltyRunUpWidth = 1.0<meter>
              // A free-kick taker stands 2.5 m behind the ball, outside the decoy's 2 m, so he walks through the ball.
              DirectFreeKickRunUpDepth = 2.5<meter>
              DirectFreeKickRunUpWidth = 1.0<meter>
              // A side-foot pass covers 25 m from a standing start; further, the kick needs the body's speed behind it.
              LongKickDistance = 25.0<meter>
              // Three strides, at the 25 degrees off the line a place kicker comes in from.
              LongKickRunUpDepth = 3.2<meter>
              LongKickRunUpWidth = 1.4<meter>
              // Clear of the referee holding the ball out on the other side, and one step from the ball.
              DroppedBallStandoff = 1.0<meter>
              PenaltyArcMaxWidth = 18.0<meter>
              // Inside the 9.15 m circle with room for twenty players a stride apart.
              ShootoutCircleRadius = 6.0<meter>
              // Clear of the area line so the law's "outside the penalty area" holds with the target tolerance.
              ShootoutKeeperLineOffset = 1.0<meter>
              // Two defenders stay back against a counter; the rest of the box is the rebound.
              PenaltyRestDefenders = 2
              // Four runners attack the zones; a fifth joins late, when a side that is level or behind needs a goal.
              CornerRunners = 4
              CornerLateRunners = 5
              CornerLateMinute = 80<matchMin>
              // Runners wait in the area so they start level with the six-yard box and run into their zone.
              CornerRunnerStartDepth = 12.5<meter>
              // Spread over the width of the six-yard box so the runners are not stacked on one line.
              RunnerStartSpread = 6.0<meter>
              // Runs are timed to where corner goals are scored (penalty spot, far post, near post, centre of the six-yard
              // box, then the far edge), not to the six-yard box itself, where a runner is met by the zonal line first.
              CornerSpotRunDepth = 11.0<meter>
              CornerFarPostRunDepth = 6.0<meter>
              CornerFarPostRunWidth = 3.5<meter>
              CornerNearPostRunDepth = 5.5<meter>
              CornerNearPostRunWidth = 3.0<meter>
              CornerCentreRunDepth = 8.0<meter>
              CornerCentreRunWidth = 0.0<meter>
              CornerFarEdgeRunDepth = 9.5<meter>
              CornerFarEdgeRunWidth = 6.0<meter>
              // Swung to the penalty spot every time, 417 corners gave the keeper nothing to come for and 0.036 headed
              // shots each. Most top-flight deliveries drop between the posts, five to eight metres out.
              CornerNearPostShare = 0.3
              CornerCentreShare = 0.3
              CornerFarPostShare = 0.25
              // Balls that clear the box land on the edge of the area, where a second ball is won.
              CornerSecondBallDepth = 19.0<meter>
              CornerSecondBallWidth = 7.0<meter>
              // Two second-ball men cover both sides of the edge of the box, one each side of the centre line.
              CornerSecondBallCount = 2
              // The short option is close to the flag and off the goal line, so the pass stays on the pitch.
              CornerShortDepth = 1.5<meter>
              CornerShortInset = 10.0<meter>
              // Idle players wait 30 m out, clear of the box and of the delivery.
              CornerSupportDepth = 30.0<meter>
              SupportWidth = 25.0<meter>
              // Half a metre off the line keeps the keeper set for a flick; a touch towards the far post covers the far corner.
              CornerKeeperDepth = 0.5<meter>
              CornerKeeperFarPost = 0.8<meter>
              // The six-yard line is where the cross's arrival is contested, so three zonal defenders hold it.
              CornerZonalDepth = 7.5<meter>
              CornerZonalWidth = 3.0<meter>
              CornerZonalCount = 3
              // With one marker, the post, the edge and the man up the pitch, six on the line use all ten outfielders,
              // little more than two metres apart across the goal and the space beside it.
              CornerFullZonalWidth = 5.5<meter>
              CornerFullZonalCount = 6
              CornerFullZonalMarkers = 1
              // The best header keeps the zone where most deliveries land, whatever the others do.
              CornerManMarkZonalCount = 1
              // The second forward up the pitch is paid for with one man of the zone, never with a marker.
              CornerStayForwardZonalCount = 2
              // The post guard stands 0.8 m off the goal line at the near post, to meet a flick there.
              CornerPostGuardDepth = 0.8<meter>
              CornerPostGuardWidth = 3.4<meter>
              // The edge of the area is where a cleared ball lands, so one defender stands there for it.
              CornerEdgeGuardDepth = 17.0<meter>
              // Near the centre spot is where a counter starts, so a forward waiting there is out of the box's way.
              CounterDepth = 50.0<meter>
              // Two forwards keep at least two defenders back; a third would leave the box short.
              StayForwardCount = 2
              // Far enough apart that one defender cannot watch both.
              CounterWidth = 10.0<meter>
              // A marker stands this far goal-side of his runner, so he meets the run before the ball does.
              MarkerGoalSideDepth = 0.8<meter>
              MarkerPaceShare = 0.5
              // Men holding a line 14 m inside their own half cover a counter without leaving the box to attack alone.
              RestDefenceDepth = 38.0<meter>
              RestDefenceWidth = 10.0<meter>
              // Two men stay back, one on each flank, which covers both wings of a counter.
              RestDefenceCount = 2
              // Players with no job in a free kick stay between 18 and 35 m from the goal they attack.
              LeftoverMinDepth = 18.0<meter>
              LeftoverMaxDepth = 35.0<meter>
              // The crossed defensive line sits between 11 and 20 m from goal: close enough to clear, deep enough to stay onside.
              CrossLineMinDepth = 11.0<meter>
              CrossLineMaxDepth = 20.0<meter>
              // The line stands this far goal-side of the spot, so the cross is struck from behind the defence.
              CrossLineMargin = 2.0<meter>
              // Players on the line spread about the width of the box, either side of the centre.
              DefenceLineSpread = 14.0<meter>
              // Close enough to his line to get back for a header, far enough off it to come for a ball in the six-yard box.
              CrossKeeperDepth = 1.5<meter>
              // Half a metre past the middle: the far post is the longer way for him, the near one the quicker ball.
              CrossKeeperFarPost = 0.5<meter>
              // A wide free kick is walled by two men: enough to block the near post, few enough to leave the line.
              CrossedWallPlayers = 2
              // Four runners start on the line, one for each zone: spot, far post, near post and centre.
              CrossRunners = 4
              // Crossed runners finish where a delivery is struck: the spot, far post, near post and centre.
              CrossSpotRunDepth = 11.0<meter>
              CrossFarPostRunDepth = 6.0<meter>
              CrossFarPostRunWidth = 5.0<meter>
              // Beyond the reach of a keeper coming off his line: at 5 m a free header there went in one time in two.
              CrossNearPostRunDepth = 8.0<meter>
              CrossNearPostRunWidth = 4.0<meter>
              CrossCentreRunDepth = 6.0<meter>
              // Shoulder to shoulder (~0.68 m) keeps a tight wall without triggering body-separation sideways squeezing.
              WallSpacing = 0.68<meter>
              // Within 10 m of the centre line the shot is central and the wall covers the middle of the goal.
              WallCentralWidth = 10.0<meter>
              // Beyond 18 m the shot is at a wide angle, so the keeper covers most of it and the wall shrinks.
              WallWideWidth = 18.0<meter>
              // Two outfielders are kept free to mark, so a wall never strips the defence.
              WallKeptFree = 2
              // Inside 22 m a central shot is strong enough to need the full wall; beyond it the wall can thin.
              WallNearRange = 22.0<meter>
              // Beyond 25 m a shot is weak enough that the wall steps down again, up to the direct range.
              WallMidRange = 25.0<meter>
              // Five men block the centre of the goal when the shot is strongest; fewer as the distance grows.
              WallCentralNear = 5
              WallCentralMid = 4
              WallCentralFar = 3
              // Half-wide free kicks need three men near, two far, to cover the angle.
              WallHalfWideNear = 3
              WallHalfWideFar = 2
              // A wide free kick has one or two men: the angle to the far post is already covered by the keeper.
              WallWideNear = 2
              WallWideFar = 1
              // A keeper barely off centre toward the far post: the aim now sits inside the post, so he must cover both sides.
              DirectKeeperFarPost = 0.15
              // Two metres behind the ball and one metre beside it keeps the decoy outside the clearance and in view.
              DecoyBehindBall = 2.0<meter>
              DecoyLateral = 1.0<meter>
              // Two metres beside the last wall man: a short ball to him is a second route past the wall.
              WallEndOffset = 2.0<meter>
              // Rebound attackers stand 11 m out, spread across the box, and run 7 m out to meet the rebound.
              BoxRunnerDepth = 11.0<meter>
              BoxRunnerWidth = 6.0<meter>
              BoxRunnerRunDepth = 7.0<meter>
              // Three rebound attackers: enough to cover the goal's width, not so many that the wall is left bare.
              BoxRunnerCount = 3
              // The edge of the area is 16.5 m; a metre beyond it keeps the zonal defenders from crowding the box.
              DirectZonalDepth = 17.5<meter>
              // A short free kick goes to a team-mate far enough to be a pass, near enough to be safe.
              ShortPassMinDistance = 8.0<meter>
              ShortPassMaxDistance = 20.0<meter>
              // The three nearest outfielders are the realistic options; the least pressed of them receives the pass.
              ShortPassCandidates = 3 } }

    let defaultTeam: TeamConfig =
        { UtilityAttackingWeight = 1.0
          DirectiveHysteresis = 0.08
          TransitionWindow = 60<subtick>
          // Eight seconds: a break from deep needs about that to cross the pitch.
          BreakWindow = 320<subtick>
          EmergentCompactnessStep = 0.02
          EmergentPressingStep = 0.02
          EmergentWingplayStep = 0.02
          // Mean distance from the team's centre at which its shape counts as fully stretched.
          EmergentSpreadRange = 35.0<meter>
          // Five minutes of play: long enough to see a pattern, short enough to follow a change of mood.
          EmergentEventWindow = 6000<subtick>
          // Each foul or tackle in the window raises the team's pressing read; a dozen saturate it.
          EmergentPressPerDuel = 0.08
          // Each cross in the window raises the wing-play read; about seven saturate it.
          EmergentWingPerCross = 0.15
          // Share of the configured width that shows as wing play before any cross is played.
          EmergentWidthWeight = 0.4
          // Lateral distance that separates the central corridor from the wings.
          EmergentChannelEdge = 10.0<meter>
          // Smoothing of the corridor read per step, so one sample cannot redirect the team's play.
          EmergentChannelSmoothing = 0.05
          // Five looks a second while the other side builds: about a minute of such play to change the picture.
          EmergentLineSmoothing = 0.005
          // The middle third.
          EmergentLineBallRange = 17.5<meter>
          // Pressing read above which a defending team turns its reading into a pressing directive.
          EmergentPressThreshold = 0.6
          RoleBiasStrength = 0.3
          WinProbGoalDiffWeight = 0.4
          WinProbXgDiffWeight = 0.15
          WinProbMomentumWeight = 0.1
          WinProbMinuteWeight = 0.005
          RiskLateMinute = 75<matchMin>
          PatternCenterBias = 0.15
          PatternWingBias = 0.25
          TacticalFamiliarityGain = 0.15
          LooseBallCoverDistance = 7.0<meter>
          WeakSideSeparation = 10.0<meter> }

    let defaultPositioning: PositioningConfig =
        { EvalTeammateWeight = 0.3
          EvalOpponentWeight = 0.5
          EvalGoalWeight = 0.4
          EvalSearchRadius = 4.0<meter>
          EvalCandidateCount = 5
          // Outfielders re-read the local spacing one group per update, about every 0.2 s each: closer to how
          // often a person re-evaluates where to stand than the whole team ten times a second, at half the cost.
          RefineGroups = 2
          EvalMinTeammateDist = 5.0<meter>
          EvalOppOurWeight = 0.25
          LateralSwapThreshold = 1.5<meter>
          TargetInset = 2.0<meter>
          CarrySearchRadius = 7.0<meter>
          SupportForwardDistance = 4.0<meter>
          // Running outward along the byline took the carrier away from goal and he shot with his back to it. At
          // 4 m, the whole backward-step zone, every byline carry ended in the six yard box. Once goals stopped being
          // ruled out at the line, 3 m still walked carriers to point-blank range; 1.5 m turns them at the byline.
          CarryCutInsideDepth = 1.5<meter>
          SupportLateralDistance = 6.0<meter>
          GkMaxAdvance = 18.0<meter>
          // A ball at the box edge (~20 m) leaves the keeper ~4 m out; at the halfway line ~11 m.
          GkDepthRatio = 0.2
          // A carrier allowed into the six yard box shoots past a keeper still two metres off his line; inside about
          // 12 m keepers come off it to smother the ball or force the shot early.
          GkRushDistance = 8.0<meter>
          // Spots behind the ball or between it and the goal, read deep in a side's own half, fall on the goal line.
          // A player sent there receives with his back to his own net and any loose touch goes in; defenders hold
          // the edge of the goal area and leave the line to the keeper.
          OwnGoalStandoff = 5.5<meter>
          // A back four covers the 68 m width with zones about 17 m wide; 20 m lets the nearest zone reach a man on
          // the seam or drifting into the next channel, where a smaller zone left him free between two defenders.
          MarkZoneRadius = 20.0<meter>
          // Close enough to step in front of a pass to his feet, far enough not to be turned by the first touch.
          MarkDistance = 1.5<meter>
          // A man 40 m from the ball is left about 5 m: he can only be found by a long pass the marker has time to read.
          MarkSlackPerMeter = 0.08
          // Mostly goal-side, the rest toward the ball: a marker who only guards his goal leaves the pass to feet open.
          MarkBallSide = 0.35
          // A man level with the ball or just behind it is one short pass away; one 10 m further back is a recycle.
          MarkBehindBall = 10.0<meter>
          // A man-marker is meant to be touching distance from his man, so the pass to feet is contested on arrival.
          ManMarkDistance = 0.8<meter>
          // He stays with his man even far from the ball; the space that leaves elsewhere is the price of the system.
          ManMarkSlackPerMeter = 0.02
          // The 16.5 m box plus the edge where shots come from: inside it a mixed side stops handing men over.
          MixedManRange = 25.0<meter>
          // The two deepest men guard depth, as man-marking sides leave a pair behind the duels. With every man taken one
          // beaten duel was a free run at goal; with a single spare man the side still lost to every deep block.
          ManToManSpareMen = 2
          // Followed all the way to the other box, eight men lost their shape at every pass back and the side conceded half
          // as many again as it scored; from about the halfway line on it is level with a zonal one.
          ManToManRange = 60.0<meter>
          // Holding their shape left 1.6 attackers against 7.7 outfield defenders as a cross came in, and one cross in
          // nine found a team-mate. A near-post runner on top of the man the cross is aimed at met more of them; three
          // runners doubled header shots to near ten a match and gave headers 37 % of goals, against about one in five.
          BoxRunners = 1
          // A centre forward lives on the last defender's shoulder, where a ball in behind can find him; formation
          // places alone left the most advanced attacker over 10 m short of the line for four passes in five, and a
          // ball in behind was almost never on. A side that plays through the lines drops him off it to link play.
          // The most direct side stops at 0.85 of the way: with its strikers always on the shoulder it beat every other
          // idea, because nothing on the pitch charged it for the men it no longer had between the lines.
          StrikerLineShare = 0.55
          StrikerLineDirectness = 0.3
          // A third of the way: midfielders and forwards crowd the ball's zone without abandoning the far side entirely.
          FreeBallPull = 0.33
          // Ten metres is a short pass; any closer and the supporter brings his marker onto the carrier.
          FreeBallStandoff = 10.0<meter>
          // Twice the fixed search: a free player looks for a pocket, not just a step off his place.
          FreeSearchRadius = 8.0<meter>
          // Compact blocks are measured at 30 to 40 m from the last defender to the first forward.
          BlockLength = 32.0<meter>
          // A line closer to the ball than this is beaten by any pass over it before it can turn.
          LineBallGap = 12.0<meter>
          // About the edge of the final third: from there a shot is a real option and the block fills its lane.
          CompactionRange = 35.0<meter>
          // Halves the gap at the goal mouth: the block narrows to the width of the box without leaving the far post.
          LaneCompaction = 0.5
          // With the ball 30 m from goal the centre backs of a side on top wait near the halfway line, ready for the
          // clearance. The formation alone left them 77 m from goal and the carrier without a man ahead of him.
          AttackLineGap = 22.0<meter>
          // Level with the edge of his own box: deeper, the centre backs only offer the keeper his own six-yard line.
          AttackLineDeepest = 16.5<meter>
          // An ordinary line (42 m) ends a few metres inside the rival half.
          AttackLinePush = 14.0<meter>
          OrdinaryLine = 40.0<meter>
          // The line is an order for defending: sides that sit deep still walk up behind their own attack. Holding all of it
          // kept a deep side's centre backs within 34 m of their goal with the ball at the other end, and it scored half
          // as often as an ordinary one.
          AttackLineShare = 0.3
          // Sides with the ball stretch to 40 to 50 m, longer than the 30 to 40 m they defend in.
          AttackBlockLength = 45.0<meter> }

    let defaultIntercept: InterceptConfig =
        { ControlRadius = 2.5<meter>
          MaxSteps = 50
          // Two and a half seconds: the longest pass along the ground arrives within it. Cut at MaxSteps, receiver and
          // rivals all "arrived" together and a long pass with nobody near it looked like a coin toss.
          PassMaxSteps = 100
          // Linear interpolation in launch speed over the smooth roll curve errs ~6e-7 m at 0.01 m/s, far below
          // the 2.5 m control radius, and the table stays ~2 MB.
          RollTableResolution = 0.01<meterPerSecond>
          // Covers realistic ground launches; a faster ball is stepped exactly, so the cap costs speed, never correctness.
          RollTableMaxSpeed = 45.0<meterPerSecond> }

    let defaultSituation: SituationConfig = { LeadSteps = 2 }

    let defaultPassIntercept: PassInterceptConfig =
        { BaseRisk = 0; OffsideCrossRisk = 2 }

    let defaultReferee: RefereeConfig =
        // Top-flight referees book roughly one foul in six; nearly all of those are careless fouls stopping attacks.
        { FoulMinorChance = 0.0
          // With ~23 tactical fouls a match, 0.09 books ~2 of them and keeps total yellows near ~5 (~20% of fouls).
          FoulTacticalChance = 0.09
          FoulYellowWorthyChance = 0.85
          FoulRedWorthyChance = 0.7
          SecondYellowSuspension = true
          VarOffsideMargin = 0.1<meter>
          AdvantageWindow = 80<subtick>
          // Added to the booking chance when the foul stops the last defender's man near goal. The test is a
          // proximity heuristic that also catches harmless fouls, so at 0.45 it booked ~3 per match on its own.
          LastManFactor = 0.25
          // Without it second yellows ran at ~2.2 dismissals a match (real top flight ~0.15): fouls concentrate on
          // the same deepest defenders, and every careless one risked the second caution.
          BookedLeniency = 0.1
          // Measured on the corpus: 14 of 23 remaining dismissals followed a speed-judged reckless foul by a booked player;
          // 0.2 brings dismissals to ~0.38 a match, about 0.15 of them straight reds.
          BookedRecklessLeniency = 0.2
          // Measured: ~1.83 box fouls a match against ~0.3 penalties in top leagues, so about one box contact in six.
          BoxContactAwardChance = 0.16
          // Elite referees reach about 7 m/s in sprints and accelerate like an outfield player at a jog.
          OfficialRunSpeed = 6.5<meterPerSecond>
          OfficialAcceleration = 3.0<meterPerSecondSquared>
          OfficialFacePlaySpeed = 2.5<meterPerSecond>
          // A brisk walk: he is in place before the players, who walk or jog back over a longer way.
          OfficialWalkSpeed = 1.8<meterPerSecond>
          // The diagonal system: trailing play by a few metres keeps the ball and the players between him and an
          // assistant, without standing in a passing lane.
          RefereeTrailBehind = 7.0<meter>
          RefereeTrailSide = 5.0<meter>
          RefereeRestartBehind = 5.0<meter>
          RefereeRestartSide = 4.0<meter>
          // Held out in both hands at chest height: farther than this, his arms cannot reach the ball.
          RefereeDropReach = 0.4<meter>
          // Within a hand's width of the stand, so the ball he releases is the one in his hands.
          RefereeDropTolerance = 0.15<meter>
          // Off the field of play, as assistants run: on the touchline itself the offside line at a corner, which is
          // the goal line, put him on the ball at the flag.
          AssistantOutside = 1.5<meter>
          // Room for a corner taker's run-up from outside the pitch, as the referee's restart stand keeps.
          AssistantRestartClearance = 4.0<meter> }

    let defaultManager: ManagerConfig =
        { MaxSubs = 5
          FirstSubWindowMin = 45<matchMin>
          SecondSubWindowMin = 60<matchMin>
          ThirdSubWindowMin = 75<matchMin>
          RedCardCompact = true
          DrawAttackingMinute = 70<matchMin>
          WinningDefensiveMinute = 80<matchMin>
          ConditionThresholdWinning = 0.55
          ConditionThresholdDrawing = 0.65
          ConditionThresholdLosing = 0.75 }

    let defaultStoppageRoam: StoppageRoamConfig =
        { // Broadcast footage of top-flight goals: the celebration breaks up five to twelve seconds after the ball
          // goes in, and the rest of the pause is the walk back.
          CelebrationSeconds = 8.0<second>
          // The scorer breaks away at a hard run, short of the sprint that scored.
          CelebrationRunSpeed = 6.0<meterPerSecond>
          // He heads for the nearer corner flag, but a goal at the far post put the flag half a pitch away.
          CelebrationMaxRun = 22.0<meter>
          // Short of the flag, so the group that forms round him stays on the pitch.
          CelebrationSpotInset = 3.0<meter>
          // Team-mates this close reach him while the celebration lasts; the rest start back.
          CelebrationJoinRadius = 25.0<meter>
          CelebrationJoinSpeed = 4.5<meterPerSecond>
          // Arm's length round the scorer: the group hugs, it does not stand on one spot.
          CelebrationRingRadius = 1.1<meter>
          // The side that conceded stands a moment, hands on hips, before it trudges back.
          ConcededStandSeconds = 2.5<second>
          // Slower than a walk: a side that wants the clock to run takes its time.
          StrollSpeed = 1.0<meterPerSecond>
          // From here a side behind jogs back to restart sooner; earlier the minutes left do not press it.
          HurryMinute = 70<matchMin>
          // From here a side ahead ambles back; earlier it has no lead worth protecting with the clock.
          TimeWasteMinute = 75<matchMin>
          // Aim to be in place this long before the kick-off is due, so the restart does not wait for stragglers.
          ArrivalMargin = 3.0<second>
          // During a review players drift a quarter of the way home: nobody knows yet if the goal stands.
          WaitDriftShare = 0.25
          ArrivalTolerance = 0.25<meter>
          // Bodies closer than this ease apart, so the celebrating group and the walkers never overlap.
          SeparationRadius = 0.9<meter>
          SeparationSpeed = 1.2<meterPerSecond>
          // The same safety as the kick-off layout: a place on the halfway line can round into the other half.
          KickOffHalfMargin = 2.0<meter>
          // The kick-off taker waits a stride behind the ball, in his own half, until the restart calls him to it.
          KickerBehindBall = 0.8<meter>
          // The beaten keeper stands just inside his goal line to pick the ball out of the net.
          KeeperLineInset = 0.5<meter>
          // Below this pace a player keeps the way he faces instead of turning to every small step.
          TurnSpeed = 0.4<meterPerSecond> }

    let defaultMatch: MatchConfig =
        { StoppageBasePerHalf = 60.0<second>
          StoppagePerGoal = 30.0<second>
          StoppagePerCard = 15.0<second>
          StoppagePerSub = 10.0<second>
          StoppagePerFoul = 3.0<second>
          StoppageMax = 300.0<second>
          HalfTimeDuration = 900.0<second>
          GoalPauseDuration = 25.0<second>
          VarReviewDuration = 15.0<second>
          InjuryPauseDuration = 60.0<second>
          FullTimeReviewDuration = 5.0<second>
          ExtraTimePeriodDuration = 900.0<second>
          // The pause before extra time is the walk back to the centre circle; it stays at the 2 s the old kick-off delay gave.
          ExtraTimeBreakDuration = 2.0<second>
          ShootoutRounds = 5
          ShootoutKickInterval = 3.0<second>
          ShootoutDeadSpeed = 1.0<meterPerSecond>
          ShootoutAttemptTimeout = 3.0<second>
          // About 45 s of play at the usual event rate: long enough for a pattern, short enough to change.
          EventWindowCapacity = 1800 }

    let defaultExpectedValue: ExpectedValueConfig =
        { // These beliefs are not tuned by hand: they are the engine's own statistics, measured by
          // `FootballEngine.Lab fit-beliefs 96` from the matches players play and from forks of them in which a shot
          // is tried from everywhere, and checked on held-out seeds by the BeliefCalibration suite. Refit them after
          // any change that moves outcomes; a corpus of 24 matches holds too few goals and swings from round to round.
          ThreatPeak = 0.35663
          ThreatDecay = 9.1232<meter>
          ThreatWidthPower = 0.87321
          ThreatFloor = 0.0036609
          ThreatOpen = 0.87155
          ThreatGoalSide = 0.040257
          ThreatPressed = 1.0849
          ThreatHeld = 0.26678
          // About how long a back line takes to drop, turn and close the gaps around a ball that has stopped moving.
          ThreatSettleTime = 3.0<second>
          PassMarginScale = 5.8991
          PassCompletionCeiling = 0.99327
          PassCompletionFloor = 0.75919
          PassAirShare = 0.76305
          PassSkillSteps = 0.34025
          PassMarginStart = 0.15309
          PassMinimumMargin = -6
          CarryAdvance = 0.5<meter>
          CarryKeepBase = 0.99973
          // Zero: the duel itself already reads Dribbling against Tackling. Adding it to the belief made a skilled
          // side hold the ball on longer than the duel pays and turned +20 in either attribute into a losing side.
          CarrySkillWeight = 2.5175e-06
          CarryPressurePenalty = 0.015635
          // Fitted: men round one ball get in each other's way. Added up, four of them were believed to take it half as
          // often again as they do.
          CarryCrowdPower = 0.58485
          PressureRadius = 4.0<meter>
          // Fitted on shots tried by whoever had the ball wherever he had it, so that only trying the good ones does
          // not flatter the belief. From a tight angle the keeper covers the whole goal, which the angle power carries.
          ShotChanceScale = 1.1163
          ShotChanceAnglePower = 0.86426
          ShotReach = 8.6756<meter>
          ShotFinishingFloor = 0.52405
          ShotPressureShare = 0.32863
          ShotPressureRadius = 6.0<meter>
          ShotPressureCount = 4
          ShotBlockShare = 0.4684
          // A defender's half-width plus a ball radius: a body whose centre is this far outside the lane still gets
          // a foot or a hip to the ball.
          ShotBlockBodyWidth = 0.5<meter>
          ShotTurnShare = 0.763
          ShotFollowUp = 0.006101
          // Played on from the same moment, a shot this poor and keeping the ball bring the same goals (`what-if`), and in
          // a tie a side keeps the ball. At 0.015 those ties were nine shots a match, most from beyond 22 m.
          ShotMinimumChance = 0.025
          // Fitted: a settled block in front costs a carry almost nothing in the engine, where the ball is lost to a
          // challenge near it, not to bodies ahead. A prior of 0.025 believed 7 % loss where 1 % happened.
          CarryBlockPenalty = 0.002468
          CarryBlockRange = 15.0<meter>
          // About one cross in eight is met by a team-mate, and one met in thirty goes in.
          CrossBaseSuccess = 0.19863
          HeaderConversion = 0.053511
          // A cross nobody meets is often still the attack's ball, as a corner, a throw-in or a second ball. Counting
          // every miss as the ball lost made crossing worth less than holding the ball out wide.
          CrossRetention = 0.54225
          // Most cleared balls are won back by the side that cleared them or go out of play.
          ClearConcession = 0.14311
          // Fitted (FootballEngine.Lab fit-beliefs). Without it a ball taken in space was believed safe, and lost about one
          // time in twenty, half again as often as the belief allowed.
          LossFloor = 0.0018331
          LossNear = 0.46287
          LossRange = 3.0633<meter>
          // Without an end the risk of a man fifteen metres away was believed half again what it is.
          LossReach = 18.164<meter>
          SupportRelief = 0.17703
          SupportDistance = 10.0<meter>
          // Styles add up to about half a unit, so a strong preference is worth a fifth of the stake. In absolute goals
          // the bonuses for a carry were worth more than the box itself, and men kept the ball with a goal to shoot at.
          StyleValue = 0.4
          Temperature = 0.0005
          StylePhasePenalty = -0.03
          StyleTeamwork = 0.45
          StyleConcentration = 0.08
          StyleConsistency = 0.3
          StyleShotBravery = 0.12
          StyleFlair = 0.6
          StyleCrossWidth = 0.25
          // About what twenty points of Consistency in the receiver are worth: it tips close choices, not clear ones.
          StyleFlankFocus = 0.25
          StyleCarryBravery = 0.15
          StyleCarryTempo = 0.2
          // About a stride: assistant referees flag runners a stride off that the passer played as level.
          OffsideReadMargin = 1.0<meter>
          ChainFinishing = 60.0
          // The skill midpoint of passCompletion: a later pass is judged by its race alone, as a plain ball.
          ChainPassing = 60.0
          // The projection carries opponents on at their current velocity, so a defence that never reacted to the
          // ball left every shot at the end of a chain open, and the search passed up real shots for planned ones.
          ChainClosingSpeed = 4.0<meterPerSecond> }

    let defaultPlanner: PlannerConfig =
        { Enabled = true
          MaxChainLength = 4
          MaxEvaluateLimit = 500
          BeamWidth = 3
          DribbleDuration = 0.5<second>
          MinimumPassDistance = 0.5<meter>
          ShootingRange = 32.0<meter>
          // The planner reads candidate passes from solutions sampled this far apart instead of solving each one:
          // at 5 cm the interpolated flight stays within a millisecond of the exact roll.
          PassTableResolution = 0.05<meter>
          // Zero chooses on the tick the decision begins.
          DeliberationTime = 2<subtick> }

    let defaultScout: ScoutConfig =
        { MemoryHalfLifeDays = 30.0
          MinConfidenceToReport = 0.3
          AiReportNoise = 0.0
          NoiseByAbility = 0.25
          RivalPruneAfterDays = 200.0
          ConfidenceMatches = 3.0
          ShortPassMaxMeters = 15.0<meter>
          LongPassMinMeters = 30.0<meter>
          NearShotMaxMeters = 16.5<meter>
          AreaShotMaxMeters = 25.0<meter> }

    let defaultCounter: CounterConfig =
        { MaxSideBias = 1.0
          BiasScale = 1.5
          MaxPressBoost = 0.5
          MaxLineDrop = 10.0
          MaxWidthTighten = 0.5
          MaxTempoShift = 0.5
          MaxDirectnessShift = 0.5
          SignatureChangePenalty = 0.6 }

    let defaultRivalManager: RivalManagerConfig =
        { StudyWindow = 10
          // A coach with PA 180 reacts to a winning recipe after about two matches, one with PA 80 after five.
          StudyRate = 0.3
          // A recipe that earns one point a game or less is not worth answering.
          ThreatPpgFloor = 1.0
          // Squads differ by tens of CA points; a coach who reads poorly can be a fifth of a gap off.
          StrengthNoise = 12.0
          UnderdogGap = 25.0
          CounterThreatMin = 0.3
          CopyImitationMin = 12
          CopySuitabilityMin = 0.9
          RevengePrideMin = 13
          // A three-goal defeat is the line between a bad day and an insult.
          HumiliationMargin = 3
          FormationSuitabilityMin = 0.92
          CounterMaxSteps = 2.5
          CounterFormationIntensity = 0.5
          // A third per corridor is a balanced side; 0.42 in the middle is a clear lean.
          CentreHeavyShare = 0.42
          WideHeavyShare = 0.62
          DirectLongPassShare = 0.22
          PossessionShortPassShare = 0.55
          PressAnswerBoldness = 11
          RevengeShift =
            { FootballEngine.Domain.TacticalInstructions.noShift with
                Mentality = 1
                PressingIntensity = 1 }
          UnderdogCautiousShift =
            { FootballEngine.Domain.TacticalInstructions.noShift with
                Mentality = -1
                DefensiveLine = -1
                Tempo = 1
                Directness = 1
                PressTriggerZone = -1 }
          UnderdogBoldShift =
            { FootballEngine.Domain.TacticalInstructions.noShift with
                DefensiveLine = 1
                PressingIntensity = 2
                PressTriggerZone = 1 }
          UnderdogBoldnessPivot = 12
          // A starter at 55% condition loses about a third of his score to a coach who reads perfectly.
          RotationWeight = 0.8
          ReviewIntervalMin = 5
          MaxReactionDelayMin = 6.0
          TemperamentHaste = 0.6
          MinMinutesBetweenMoves = 8
          HotheadMinutesBetweenMoves = 3
          ReadNoise = 0.5
          // About a quarter-hour of chances at the league rate: one shot in a quiet spell stays under the storm line.
          MomentumEpsilon = 0.35
          // A spell of pressure, not the last chance: half the memory fades in twelve minutes.
          MomentumHalfLifeMin = 12.0
          ReadSettleMinute = 15
          // Measured on the corpus: at 0.3 over five-minute windows coaches flipped storm/back-to-plan six times a match.
          StormMomentum = 0.45
          InitiativeMomentum = 0.45
          ChaseMinuteBold = 55
          ChaseMinuteCautious = 78
          AllOutMinute = 82
          AllOutBoldness = 0.7
          ProtectMinuteCautious = 65
          ProtectMinuteBold = 80
          ParkBusBoldness = 0.25
          InitiativeBoldness = 0.6
          SmartChangeReadingMin = 0.6
          CardRiskMinute = 60
          // Temperament 15 of 20 is also where the archetype turns Hothead.
          HotheadTemperament = 0.75
          HotheadHalfTimeChanges = 2
          ChaseMentalityShift = 0.25
          AllOutMentalityShift = 0.5
          ProtectMentalityDrop = 0.25
          StormMentalityDrop = 0.2
          InitiativeMentalityShift = 0.2
          RedCardMentalityDrop = 0.25
          AttackLineShift = 6.0
          DefendLineShift = 6.0
          AnswerReadingMin = 0.45
          // A flexible coach may answer something new every ten minutes, a stubborn one twice a half.
          AnswerMinutesFlexible = 10
          AnswerMinutesStubborn = 25
          AnswerBoldness = 0.5
          // Inside this a defender covers the centre, and there is no flank to send play to.
          WideDefenderOffset = 9.0<meter>
          // More than half a step of the line dial: a change of plan, not a passing moment.
          LineChangeSeen = 6.0<meter>
          // Each answer turns a dial by about half a step: a correction inside the plan, not another plan.
          AnswerLineShift = 6.0
          AnswerDirectnessShift = 0.15
          AnswerTempoShift = 0.1
          AnswerWidthShift = 0.12
          AnswerPressShift = 0.1
          AnswerMentalityShift = 0.12
          // Before the hour a change of winger for one defender costs a substitution he may need later.
          RunnerMinute = 55
          // The best coach against the worst (0.75 of reading apart) gains 3 attribute points: a ~5% scoring edge.
          CoachStrengthPoints = 4.0
          CoachPeakEndAge = 58
          CoachGrowthRate = 0.25
          CoachDeclinePerYear = 2
          CoachSkillFloor = 50
          // A pair of styles meets some tens of times a year, and one meeting swings by more than a goal.
          StyleEvidencePrior = 20.0
          // About the size of a real edge between two styles, so poor readers of the game follow fashion badly.
          StyleJudgementNoise = 0.25
          // With a clear gain of a third of a goal about one ordinary coach in forty changes his idea in a summer. At
          // four times this the strongest style was played by most of a league within eight seasons.
          StyleSwitchRate = 0.25
          RivalMemoryYears = 5 }

    let defaultTransfer: TransferConfig =
        { BenchWarmerAgeMin = 25
          MinMatchesForSquadPlayer = 10
          MaxOver25BenchWarmers = 2
          OverpayTolerance = 0.25m }

    let defaultTacticalTradeoffs: TacticalTradeoffConfig =
        { DefensiveLineHighXgBehind = 0.18
          DefensiveLineHighSprintCost = 0.12
          DefensiveLineDeepXgCentral = 0.11
          DefensiveLineDeepCompactness = 0.15
          PressHighPpdaDelta = -1.8
          PressHighSprintDistance = 0.14
          PressHighConditionCost = 4.0
          PressHighInjuryRisk = 0.021
          PressLowPossessionLoss = 0.08
          WidthWideCentralOverloadLoss = 0.09
          WidthWideWingExposure = 0.11
          WidthNarrowWingOverload = 0.10
          WidthNarrowCentralCompactness = 0.12
          TempoFastPossessionLoss = 0.06
          TempoFastTransitionXg = 0.09
          TempoFastPassCompletionLoss = 0.06
          TempoSlowPossessionGain = 0.07
          TempoSlowPassCompletionGain = 0.05
          DirectnessDirectPassCompletionLoss = 0.08
          DirectnessDirectSecondBallXg = 0.07
          DirectnessShortPassCompletionGain = 0.06
          MentalityAttackingXgDelta = 0.09
          MentalityAttackingXgConcededDelta = 0.07
          MentalityDefensiveXgConcededDelta = 0.11
          GradeAThreshold = 0.75
          GradeBThreshold = 0.50
          GradeCThreshold = 0.25
          GradeDThreshold = 0.0
          TempoCounterUrgencyShift = 0.3
          // A crisp pass arrives a sixth faster than a patient one, about the spread between quick and slow sides. Harder
          // to cut out and harder to control: the reception physics charges for it.
          TempoPassSpeed = 0.16
          // The whole range moves the support run from a jog to a run; the legs pay for it.
          TempoSupportEffort = 0.2
          // Enough to choose the long ball when it is about as good as the short one. At 0.12 the most direct side hit it
          // whatever the pass was worth and beat every other idea.
          DirectnessLongBallUtility = 0.05
          MentalityRiskThresholdShift = 0.08 }

    let defaultTraining: TrainingConfig =
        { AgeMultU18 = 1.5
          AgeMultU21 = 1.2
          AgeMultU25 = 1.0
          AgeMultU28 = 0.5
          // Outfield legs begin fading past 31 so squads stay in prime age balance across 10+ seasons.
          DeclineStartAge = 31
          // ~3.6 pts/yr at 31, ~8.3 pts/yr by 34; goalkeepers decline at half pace in TrainingPhaseEngine.
          DeclineChance = 0.07
          DeclineChancePerYear = 0.030
          // Growth is a share of the distance left, so it is fast at 17 and slow at 24. With the age multipliers a
          // prospect of 16 who trains and plays normally has covered a third of the way at 19 and more than half at 22.
          // Faster, clubs filled with twenty year olds as good as the men they replaced.
          DevelopRate = 0.10
          // A senior on match duty learns from the matches, at two thirds of the pace of one built up in training.
          PerformRate = 0.08
          // A regular learns about twice as fast as one who never plays: what makes a loan or an early debut a decision.
          RhythmGrowth = 0.35
          // A full match every week holds a player at 100; one who stops playing has lost half of it in a month.
          RhythmDecay = 0.15
          // An emphasis on his group makes a week worth a quarter more.
          TiltBonus = 0.25
          TiredConditionThreshold = 55
          TiredGrowthPenalty = 0.5
          DevelopConditionCost = 8
          DevelopFitnessGain = 4
          DevelopInjuryAdd = 0.008
          PerformConditionGain = 4
          PerformFitnessGain = 6
          RestConditionGain = 18
          RestFitnessLoss = 3
          RehabConditionGain = 6
          BaseInjuryRisk = 0.004
          TiredInjuryScale = 0.03
          ReadinessConditionWeight = 0.5
          ReadinessFloor = 0.82
          // A dressing room at 90 plays about 4% above its attributes in the head and one at 30 about 5% below: enough to
          // turn a tight match over a season, never enough to make a poor side a good one.
          MoraleEffect = 0.15
          // The middle of the world's median over a season (65 in August to 79 in May, Lab `world`), so an ordinary mood
          // changes nothing.
          NeutralMorale = 72
          // Ninety minutes for a player of average stamina, about what a week gives back. At 12 a week with two matches
          // was recovered in full, so a manager never had a reason to rotate.
          PostMatchConditionCost = 22
          // The fittest player in the world pays about a fifth less than the average one, the least fit a quarter more.
          PostMatchStaminaRelief = 0.5
          PostMatchFitnessGain = 8
          IdleFitnessLoss = 2
          RecoveryConditionGain = 10
          // Every player gets this much condition back over a week, whatever his plan: the days between matches. With a
          // Perform week on top, one full match is recovered; two a week wear a regular down unless he is rotated or put
          // on Rest. Without it nothing but Rest recovered, and by May every side played on a tenth of its legs.
          WeeklyConditionRecovery = 18
          CoachGrowthInfluence = 0.6
          YouthCoachBonus = 0.5
          PhysioInjuryReduction = 0.0015 }

    /// Real-league priors until `Training quick-fit` can be trusted: on 2026-11-12 the engine showed no gain
    /// from stronger lineups and the away side outscoring the home side, so a fit would carry both into every
    /// background league. Refit once the engine rewards quality.
    let defaultQuickMatch: QuickMatchConfig =
        { // The engine's ~3 goals a match (`quick-fit 6`, 2026-11-13), split so the home advantage below moves
          // goals between the sides instead of adding them: 3 / (1 + e^0.25).
          GoalsPerTeam = 1.31
          // The real ~1.3x home scoring rate. The engine fits ~0 because it has no home advantage yet; keeping the
          // real value here is deliberate until the engine has one, so background tables keep the real pattern.
          HomeAdvantage = 0.25
          // Fitted: a starting eleven 16 attribute points better scores ~1.3 times as often.
          StrengthSensitivity = 0.016
          // Fitted by `quick-styles 36 --seed-base 830000`: 432 matches of a fresh side against one starting at 0.65,
          // and 72 per pair of styles, whose edges are held back to the size other seeds confirmed.
          ConditionSensitivity = 0.95
          StyleEdges =
            { Possession =
                { Possession = 0.000
                  Pressing = 0.033
                  Counter = -0.044
                  Direct = 0.060
                  Fortress = 0.033
                  Fluid = 0.056 }
              Pressing =
                { Possession = 0.047
                  Pressing = 0.000
                  Counter = -0.070
                  Direct = -0.060
                  Fortress = 0.033
                  Fluid = 0.083 }
              Counter =
                { Possession = -0.039
                  Pressing = -0.020
                  Counter = 0.000
                  Direct = -0.085
                  Fortress = -0.096
                  Fluid = -0.065 }
              Direct =
                { Possession = 0.042
                  Pressing = 0.060
                  Counter = -0.020
                  Direct = 0.000
                  Fortress = 0.047
                  Fluid = 0.069 }
              Fortress =
                { Possession = -0.128
                  Pressing = -0.044
                  Counter = -0.134
                  Direct = -0.162
                  Fortress = 0.000
                  Fluid = -0.117 }
              Fluid =
                { Possession = 0.074
                  Pressing = 0.092
                  Counter = 0.100
                  Direct = 0.074
                  Fortress = 0.092
                  Fluid = 0.000 } }
          AssistedShare = 0.7
          ScorerByRole =
            { Keeper = 0.0
              CentreBack = 0.08
              Fullback = 0.08
              Holding = 0.16
              Central = 0.33
              Playmaker = 0.49
              Wide = 0.2
              Forward = 1.0 }
          AssistByRole =
            { Keeper = 0.02
              CentreBack = 0.1
              Fullback = 0.3
              Holding = 0.3
              Central = 0.5
              Playmaker = 0.8
              Wide = 0.7
              Forward = 0.5 }
          // Fitted to the engine; reds keep the real prior, the fit's corpus over-counts them against `validate`.
          YellowsPerTeam = 3.35
          RedsPerTeam = 0.06
          FoulsPerTeam = 13.6
          InjuriesPerTeam = 0.15
          SubstitutionsPerTeam = 4.0
          FirstSubstitutionMinute = 55
          // A calm player commits about a sixth of the fouls of the most aggressive one.
          CalmFoulShare = 0.2
          RobustInjuryShare = 0.2 }

    let defaultAgency: AgencyConfig =
        { // ~130 ms is a visual reaction to a cue in plain sight; behind him and far away it nears a second.
          ReactionBase = 0.13<second>
          ReactionBehind = 0.32<second>
          ReactionDistance = 0.38<second>
          ReactionFarDistance = 50.0<meter>
          ReactionAnticipationSpread = 0.25
          ReactionFatigueSpread = 0.45
          ReactionJitter = 0.18
          ReactionMax = 1.1<second>
          AttentionPeriodElite = 3<subtick>
          AttentionPeriodPoor = 8<subtick>
          // ~110 degrees: a cut back across his run, not a bend of it.
          WrongFootAngle = 1.92
          WrongFootSpeed = 4.5<meterPerSecond>
          WrongFootSeconds = 0.3<second>
          WrongFootScale = 0.45
          KickCommitSeconds = 0.18<second>
          KickCommitScale = 0.5
          ReceiveCommitSeconds = 0.1<second>
          ReceiveCommitScale = 0.7
          EstimateErrorShare = 0.08
          EstimateSpeedReference = 15.0<meterPerSecond>
          EstimateMaxError = 2.5<meter> }

    let defaultIntelligence: IntelligenceConfig =
        { // ~0.45 s separates a decisive arrival advantage from a 50/50 race in physical pitch control.
          ArrivalScaleSeconds = 0.45<second>
          // Moderate bonus so high-control pockets attract passes without overriding clear shooting chances.
          SpatialControlPassBonus = 0.12
          // ~72 deg each side (144 deg) baseline human field of useful tactical awareness.
          VisionHalfAngleBase = 1.25
          // Elite Vision/Anticipation widens peripheral awareness up to ~195 deg.
          VisionSkillSpread = 0.45
          // Heavy pressure and fatigue narrow the cone by up to 42% (tunnel vision).
          TunnelVisionPenalty = 0.42
          // Off-ball players build a fresh 360-degree mental map in ~1 s of unpressed scanning.
          ScanBuildRate = 0.22
          // Under pressure or focused on the ball, spatial memory fades over ~2.5 s.
          // At 0.08 it was gone in 1.4 s.
          ScanDecayRate = 0.045
          // With one man on him a player of good vision keeps his map and a poor one loses it.
          PressedScanShare = 0.35
          // With the ball at his feet and room to look up he does. When he never did, six team-mates in ten were unseen
          // and he had a pass on in four moments of ten, so free men in midfield ran with the ball or shot from range.
          CarrierScanShare = 0.35
          // Being pressed from outside the vision cone costs composure and raises turnover risk.
          BlindSidePenalty = 0.12
          // In units of style: the pass a rehearsed 1-2, layoff or overlap is waiting for.
          CombinationPassBonus = 0.6
          // ~2.0 s window for a combination runner to receive the return or layoff.
          CombinationWindowTicks = 80<subtick>
          // Minimum pitch control behind the marker to arm a 1-2 wall pass.
          WallPassSpaceThreshold = 0.55
          // Minimum pitch control ahead of the pivot to arm a third-man run.
          ThirdManSpaceThreshold = 0.55
          // First defender curves 45% toward the carrier's best interior lane to cast a cover shadow.
          CoverShadowBlend = 0.45
          // Coordinated pressing trap temporarily lifts pressing intensity by 28%.
          PressTriggerBoost = 0.28
          // ~2.5 s pressing burst on back-passes, touchline traps, or heavy touches.
          PressTriggerDuration = 100<subtick>
          // A fullback drawn 6 m out of the back line triggers a coordinated chain shift across the line.
          BackLineShiftThreshold = 6.0<meter>
          // Remaining back-line defenders shift 48% across to cover the vacated flank and central lane.
          BackLineShiftFraction = 0.48
          // Two consecutive 1v1 losses to the same attacker trigger a defensive cushion/angle adjustment.
          DuelAdaptThreshold = 2
          // Containment adjustment once adapted to a winger's preferred side.
          DuelAdaptBonus = 0.10
          // In units of style: a born dribbler or poacher leans to his game about as much as a brave man does.
          ArchetypeBiasStrength = 0.25
          // Five minutes: a spell of the match, neither its last attack nor its whole story.
          DiagnosisHalfLife = 12000<subtick>
          DiagnosisMinute = 15
          // A side taking its thirteen shots at an even pace stands at about one, so this is a spell of pressure.
          ExposedShots = 2.5
          // Between the balanced step of the line dial (40 m) and the high one (47 m): only a side that defends far up
          // can be hurt behind it.
          ExposedLineHeight = 43.0<meter>
          ChokedInterceptions = 4.0
          // A little above what a balanced side reaches.
          ChokedPressing = 0.58
          // An even pace of seven crosses a side stands at about a half.
          OverrunCrosses = 1.5
          // Half of play down one side, where an even split gives a third.
          OverrunChannelShare = 0.5
          // An even pace stands at about one; without a shot it takes ten minutes to fall this low.
          StarvedShots = 0.25
          StarvedPasses = 60
          // A carrier rides about a hundred challenges a match, five for each opponent. Four or five defenders a match
          // reach eight, the ones who cannot cope.
          BeatenSignalTimes = 8
          // How far a man can misread an option, as a share of the stake: a player of 99 reads it as it is, one of 70
          // is out by up to a quarter of what is at stake.
          JudgmentNoiseScale = 0.8
          // A second and a half: about what a man needs to lift his head and look again.
          MisreadDuration = 60<subtick>
          // A man at the fatigue signal plays about as cautiously as one asked for half a step less mentality.
          FatigueCaution = 0.15
          // An uncomposed man with two opponents on him misreads as much again.
          LowComposureNoiseBoost = 0.7
          // Players above 55 Anticipation plan oriented first touches or one-touch layoffs while the pass is in flight.
          PreReceptionMinAnticipation = 55.0
          // In units of style: the first-time ball a pressed receiver had already decided on.
          OneTouchLayoffBonus = 0.5
          // In units of style: a man who took the ball on the turn is already running into the space.
          OrientedTurnCarryBonus = 0.3
          // In units of style: a forward ball while the other side is still running back.
          CounterPassBonus = 0.3
          // Balances physical pitch-control marginal value against tactical formation structure for off-ball attackers.
          OffBallValueWeight = 0.45
          // Dragging a marker within 8 m of the carrier's central lane opens passing/driving channels.
          DecoyDragRadius = 8.0<meter>
          // Escaping an opponent's cover shadow makes an off-ball attacker immediately playable.
          CoverShadowEscapeWeight = 0.35
          // Always keep at least 2 defenders (+1 in defensive mentality) goal-side of stay-up forwards while attacking.
          RestDefenseMinDefenders = 2
          // Overlapping fullback and covering midfielder within 18 m swap vertical anchors seamlessly.
          RotationSwapRadius = 18.0<meter>
          // Teammates and keepers within 22 m can shout "man on" / "turn" to cancel a blind-side press.
          CalloutRadius = 22.0<meter>
          // Vocal leaders and high-teamwork players reliably communicate threats to pressed teammates.
          LeadershipCalloutThreshold = 68.0
          // Keeper needs at least 0.30 s arrival advantage to safely rush out and sweep behind a high defensive line.
          SweeperSweepMargin = 0.30<second>
          // Sweeper keepers operate up to 28 m from their goal line on through balls in behind.
          SweeperMaxRange = 28.0<meter> }

    let private defaultPerception: PerceptionConfig =
        {
          // An average professional (about 65) reads half of what the best (90) does.
          SkillFloor = 40.0
          SkillSpan = 50.0
          // Closer than this he hears and touches the man.
          FeltRadius = 2.5<meter>
          // Elite midfielders look round about 0.6 times a second, poor ones about once in five seconds.
          ScanPeriodElite = 64<subtick>
          ScanPeriodPoor = 200<subtick>
          // With a man on him, or with his legs gone, a player looks at the ball and half as often around.
          ScanPressureDelay = 1.0
          ScanFatigueDelay = 1.5
          // Two metres off at 20 m for the worst reader, under one for an average one.
          ErrorShare = 0.10
          ErrorHold = 80<subtick>
          MemoryRun = 1.0<second>
          // A stride and a leg: enough to turn an open lane into a cut one.
          MisreadGap = 2.0<meter> }

    let private defaultGaze: GazeConfig =
        {
          // 1.2 s: with a glance in two of every three, a good midfielder's 0.6 a second.
          GlanceWindow = 48<subtick>
          // Scans last 0.3 to 0.55 s: shorter does not turn the head, longer loses the ball.
          GlanceShortest = 12<subtick>
          GlanceLongest = 22<subtick>
          GlanceShare = 0.35
          // Midfielders scan 0.5 to 0.6 times a second in the ten seconds before they receive.
          GlanceShareReceiver = 0.65
          GlanceShareCarrier = 0.5
          // The best scan about twice as often as an average professional.
          GlanceVisionSpread = 0.4
          ReceiverRange = 30.0<meter>
          BallNear = 2.5<meter>
          // The last look round comes about half a second before the first touch.
          BallArrives = 0.6<second>
          OpponentRange = 20.0<meter>
          OpponentAngle = 0.9
          ShoulderAngle = 2.0
          CarrierAhead = 18.0<meter> }

    let private defaultGuard: GuardConfig =
        {
          // From the middle of his half on, a shot can come within a couple of seconds.
          KeeperRange = 38.0<meter>
          // Two strides and an outstretched leg: any further off he is still closing down.
          DefenderRange = 5.0<meter>
          // Where a shuffle gives way to a run.
          TopSpeed = 3.2<meterPerSecond> }

    let private defaultBallReturn: BallReturnConfig =
        { RunOnSeconds = 0.8<second>
          // The advertising boards stand a little further out than this.
          RunOn = 3.0<meter>
          Speed = 11.0<meterPerSecond>
          ShortestSeconds = 0.35<second>
          // A throw-in is set in four seconds, the shortest of the preparations a loose ball waits for.
          LongestSeconds = 2.4<second>
          RollRange = 9.0<meter>
          // A ball thrown at about twenty degrees peaks at a tenth of its length.
          LobRatio = 0.1
          // Across half the pitch in the longest time; past it a ball would fly back like a shot.
          Range = 34.0<meter> }

    let defaultConfig: BalanceConfig =
        { Ball = defaultBall
          Movement = defaultMovement
          Gait = defaultGait
          StrikeTechnique = defaultStrikeTechnique
          Swing = defaultSwing
          Contact = defaultContact
          ContactAction = defaultContactAction
          Keeper = defaultKeeper
          Aerial = defaultAerial
          Actions = defaultActions
          SetPiece = defaultSetPiece
          Team = defaultTeam
          DefensiveTransition = defaultDefensiveTransition
          Positioning = defaultPositioning
          Intercept = defaultIntercept
          Situation = defaultSituation
          PassIntercept = defaultPassIntercept
          Referee = defaultReferee
          StoppageRoam = defaultStoppageRoam
          Manager = defaultManager
          Match = defaultMatch
          Planner = defaultPlanner
          ExpectedValue = defaultExpectedValue
          CollectiveAttack = defaultCollectiveAttack
          Intelligence = defaultIntelligence
          Perception = defaultPerception
          Agency = defaultAgency
          Gaze = defaultGaze
          Guard = defaultGuard
          BallReturn = defaultBallReturn
          Scout = defaultScout
          Counter = defaultCounter
          RivalManager = defaultRivalManager
          Transfer = defaultTransfer
          World = FootballEngine.Domain.WorldConfig.defaults
          TacticalTradeoffs = defaultTacticalTradeoffs
          Training = defaultTraining
          QuickMatch = defaultQuickMatch }
