namespace FootballEngine.Core.Match

open FootballEngine

[<Struct>]
type Vec3 =
    { X: float<meter>
      Y: float<meter>
      Z: float<meter> }

[<Struct>]
type LinearVelocity =
    { X: float<meterPerSecond>
      Y: float<meterPerSecond>
      Z: float<meterPerSecond> }

[<Struct>]
type AngularVelocity =
    { Top: float<radianPerSecond>
      Side: float<radianPerSecond>
      Roll: float<radianPerSecond> }

[<Struct>]
type GoalCrossing =
    { Side: ClubSide
      Position: Vec3
      Fraction: float }

[<Struct>]
type Spatial =
    { X: float<meter>
      Y: float<meter>
      Z: float<meter>
      Vx: float<meterPerSecond>
      Vy: float<meterPerSecond>
      Vz: float<meterPerSecond> }

[<Struct>]
type BallImpulse =
    { ActionId: ActionId
      RestartId: RestartId option
      ActorId: PlayerId
      Origin: Vec3
      LinearVelocity: LinearVelocity
      AngularVelocity: AngularVelocity
      IntendedTarget: Vec2 option
      StrikeKind: StrikeKind
      ContactTick: SimTick
      ExecutionContext: ExecutionContext }

[<Struct>]
type Spin =
    { X: float<radianPerSecond>
      Y: float<radianPerSecond>
      Z: float<radianPerSecond> }

type BallControl =
    | Free
    | Airborne
    | Receiving of side: ClubSide * player: PlayerId * since: int<subtick>
    | Controlled of side: ClubSide * player: PlayerId
    | Contesting of side: ClubSide

type TrajectoryIntent =
    | Aimed of passer: PlayerId * receiver: PlayerId * quality: float
    | Struck of shooter: PlayerId * speed: float<meterPerSecond> * angle: float * xG: float
    | Cleared
    | Uncontrolled

[<Struct>]
type FootMotion =
    // Replay poses describe the end-of-step boundary, while event ticks identify the producing step.
    { Actor: PlayerId
      Foot: ContactFoot
      Kind: FootTouchKind
      Surface: StrikeSurface
      StartedAt: int<subtick>
      ContactAt: int<subtick>
      EndsAt: int<subtick>
      Point: Vec3
      BallCenter: Vec3 }

/// The next carry touch, published ahead as a prepared task so the viewer can swing the boot to the ball. The
/// touch that happens confirms it; anything else that takes the ball withdraws it.
[<Struct>]
type AnnouncedTouch = { TaskId: uint64; Motion: FootMotion }

type PendingFootStrike =
    {
        MotionTaskId: uint64
        Impulse: BallImpulse
        Trajectory: TrajectoryIntent
        ArrivalGate: int<subtick> option
        Side: ClubSide
        Slot: int
        /// Struck with the hands (a punch): the head or hands reach the ball, not the boot, so the reach is aerial.
        Hands: bool
        /// Struck first time out of a flight nobody controls, as a defender clears a cross: the boot meets the ball at
        /// the predicted contact instead of a ball already at the striker's feet.
        Volley: bool
    }

/// The most recent contact with a goal frame; Goal is the side that defends that goal.
[<Struct>]
type GoalFrameContact =
    { Tick: int<subtick>
      Part: GoalFramePart
      Goal: ClubSide
      Position: Vec3 }

[<Struct>]
type BallState =
    {
        Position: Spatial
        Radius: float<meter>
        Spin: Spin
        Orientation: System.Numerics.Quaternion
        FootMotion: FootMotion option
        AnnouncedTouch: AnnouncedTouch voption
        PendingStrike: PendingFootStrike option
        Control: BallControl
        Trajectory: TrajectoryIntent option
        LastTouch: PlayerId option
        /// The strike the last touch made, kept only while that same player still holds the ball: a goal straight
        /// from an indirect free kick needs to know whether any other player has touched it since the kick.
        LastStrike: StrikeKind option
        /// The keeper a live shot came off when he could not hold it: a rebound someone then controls is his save, a
        /// rebound that goes in is not.
        ShotStoppedBy: PlayerId option
        StationarySince: int<subtick> option
        GKHoldSince: int<subtick> option
        ArrivalGate: int<subtick> option
        PreviousPosition: Spatial voption
        FrameContact: GoalFrameContact voption
        Impulse: BallImpulse option
    }

type RestartPhase =
    | Awarded
    | Positioning
    | Authorized
    | AwaitingContact
    | Completed

type RestartState =
    {
        Id: RestartId
        Cause: RestartCause
        Kind: SetPieceKind
        Side: ClubSide
        Spot: Vec2
        AwardTick: int<subtick>
        Plan: RestartPlan option
        Phase: RestartPhase
        CommandIssued: bool
        ContactObserved: bool
        Replanned: bool
        /// When the taker first ran at the ball without reaching it; a run-up that never arrives is replanned.
        ApproachSince: int<subtick> option
    }

/// O(1) counters only — the pressure window lives in TeamWorld.EventWindow, so
/// one fact is never stored in two places.
[<Struct>]
type PossessionBook =
    { HomeTouches: int
      AwayTouches: int
      LastGainer: ClubSide option }

[<Struct>]
type StoppageBook =
    {
        FirstHalfAdded: int<subtick>
        SecondHalfAdded: int<subtick>
        Decided: bool
        /// goals*10000 + fouls*100 + cards*10 + subs at the 44th minute — lets the 89th-minute decision subtract half-1 events.
        Half1Fingerprint: int
    }

type AdvantageState =
    | NoAdvantage
    | AdvantagePending of incident: AdvantageIncident * expiresAt: int<subtick>
    | AdvantageRealized of incident: AdvantageIncident * at: int<subtick>
    | AdvantageRecalled of incident: AdvantageIncident * at: int<subtick>
    | AdvantageExpired of incident: AdvantageIncident * at: int<subtick>

[<Struct>]
type VARReviewState =
    { Incident: VARIncident
      ScoringSide: ClubSide
      Scorer: PlayerId option }

/// A shootout kick struck and not yet decided: the ball is live but no goal or restart may come of it.
[<Struct>]
type ShootoutAttempt =
    { Side: ClubSide
      Taker: PlayerId
      Since: int<subtick> }

[<Struct>]
type ShootoutBook =
    {
        HomeGoals: int
        AwayGoals: int
        HomeKicks: int
        AwayKicks: int
        Scheduled: bool
        Complete: bool
        InFlight: ShootoutAttempt voption
        /// The next kick is not awarded before this tick, so the ball of the last one is seen into the net.
        NextKickAt: int<subtick>
    }

/// A restart awarded for something that happened as play stopped for an injury, such as the foul that hurt him: it is
/// taken when the pause ends, in place of the dropped ball.
[<Struct>]
type AwardedRestart =
    { Kind: SetPieceKind
      Side: ClubSide
      X: float<meter>
      Y: float<meter> }

/// Countdown states. Exactly ONE path can start a goal flow: the Goal event apply.
type MatchFlow =
    | PreMatch
    | Live
    | GoalPause of remaining: int<tickDelta> * side: ClubSide * scorer: PlayerId option
    | VARReview of remaining: int<tickDelta> * incident: VARIncident
    /// `down`: the player hurt in open play, lying where he fell until play restarts and he is carried off. `awarded`:
    /// the restart the pause ends with instead of a dropped ball.
    | InjuryPause of remaining: int<tickDelta> * down: PlayerId voption * awarded: AwardedRestart voption
    | Restart of RestartState
    | HalfTime of remaining: int<tickDelta>
    | ExtraTimeBreak of remaining: int<tickDelta>
    | FullTimeReview of remaining: int<tickDelta>
    | Shootout
    | MatchEnded

/// The canonical match truth: tick, clock, flow, score, ball and momentum in
/// one place, read and written by every system.
[<Struct>]
type MatchState =
    { Tick: int<subtick>
      Clock: MatchClock
      Flow: MatchFlow
      HomeScore: int
      AwayScore: int
      Ball: BallState
      Momentum: float
      LastAttackingClub: ClubSide option
      Possession: PossessionBook
      Stoppage: StoppageBook
      Advantage: AdvantageState
      VARReview: VARReviewState option
      Shootout: ShootoutBook }
