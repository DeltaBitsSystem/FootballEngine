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

/// A reference type: it is built once per strike and read many times a tick through `Ball.Impulse`, where a struct
/// of this size was copied out of its option on every read.
type BallImpulse =
    {
        ActionId: ActionId
        RestartId: RestartId option
        ActorId: PlayerId
        Origin: Vec3
        LinearVelocity: LinearVelocity
        AngularVelocity: AngularVelocity
        IntendedTarget: Vec2 option
        StrikeKind: StrikeKind
        ContactTick: SimTick
        ExecutionContext: ExecutionContext
        /// Direction error (radians, one sigma) of the strike, as a spread of the contact point on the ball. Zero for
        /// a strike whose spread is set at contact from the kicker's technique and the pressure on him.
        AimSigma: float
        /// Spread of the contact point above and below the ball's centre, as a share of the lateral spread.
        AimVertical: float
    }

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
    /// The origin is where the ball was struck: the shot is recorded there, not where its flight ends.
    | Struck of shooter: PlayerId * speed: float<meterPerSecond> * origin: Vec2 * xG: float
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

type BallState =
    {
        mutable Position: Spatial
        mutable Radius: float<meter>
        mutable Spin: Spin
        mutable Orientation: System.Numerics.Quaternion
        mutable FootMotion: FootMotion option
        mutable AnnouncedTouch: AnnouncedTouch voption
        mutable PendingStrike: PendingFootStrike option
        mutable Control: BallControl
        mutable Trajectory: TrajectoryIntent option
        mutable LastTouch: PlayerId option
        /// The man the ball has been with, and since when: until another player touches it. What a ball is worth falls as
        /// the defence settles around the man who keeps it.
        mutable HeldBy: PlayerId voption
        mutable HeldSince: int<subtick>
        /// The strike the last touch made, kept only while that same player still holds the ball: a goal straight
        /// from an indirect free kick needs to know whether any other player has touched it since the kick.
        mutable LastStrike: StrikeKind option
        /// The keeper a live shot came off when he could not hold it: a rebound someone then controls is his save, a
        /// rebound that goes in is not.
        mutable ShotStoppedBy: PlayerId option
        mutable StationarySince: int<subtick> option
        mutable GKHoldSince: int<subtick> option
        mutable ArrivalGate: int<subtick> option
        mutable PreviousPosition: Spatial voption
        mutable FrameContact: GoalFrameContact voption
        mutable Impulse: BallImpulse option
    }

module BallState =
    let copyInto (src: BallState) (dst: BallState) : unit =
        dst.Position <- src.Position
        dst.Radius <- src.Radius
        dst.Spin <- src.Spin
        dst.Orientation <- src.Orientation
        dst.FootMotion <- src.FootMotion
        dst.AnnouncedTouch <- src.AnnouncedTouch
        dst.PendingStrike <- src.PendingStrike
        dst.Control <- src.Control
        dst.Trajectory <- src.Trajectory
        dst.LastTouch <- src.LastTouch
        dst.HeldBy <- src.HeldBy
        dst.HeldSince <- src.HeldSince
        dst.LastStrike <- src.LastStrike
        dst.ShotStoppedBy <- src.ShotStoppedBy
        dst.StationarySince <- src.StationarySince
        dst.GKHoldSince <- src.GKHoldSince
        dst.ArrivalGate <- src.ArrivalGate
        dst.PreviousPosition <- src.PreviousPosition
        dst.FrameContact <- src.FrameContact
        dst.Impulse <- src.Impulse

    let clone (src: BallState) : BallState =
        { Position = src.Position
          Radius = src.Radius
          Spin = src.Spin
          Orientation = src.Orientation
          FootMotion = src.FootMotion
          AnnouncedTouch = src.AnnouncedTouch
          PendingStrike = src.PendingStrike
          Control = src.Control
          Trajectory = src.Trajectory
          LastTouch = src.LastTouch
          HeldBy = src.HeldBy
          HeldSince = src.HeldSince
          LastStrike = src.LastStrike
          ShotStoppedBy = src.ShotStoppedBy
          StationarySince = src.StationarySince
          GKHoldSince = src.GKHoldSince
          ArrivalGate = src.ArrivalGate
          PreviousPosition = src.PreviousPosition
          FrameContact = src.FrameContact
          Impulse = src.Impulse }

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
        /// When the restart entered Authorized, used for staggered runner bursts and marker reaction delays.
        AuthorizedTick: int<subtick> option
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
type MatchState =
    { mutable Tick: int<subtick>
      mutable Clock: MatchClock
      mutable Flow: MatchFlow
      mutable HomeScore: int
      mutable AwayScore: int
      mutable Ball: BallState
      mutable Momentum: float
      mutable LastAttackingClub: ClubSide option
      mutable Possession: PossessionBook
      mutable Stoppage: StoppageBook
      mutable Advantage: AdvantageState
      mutable VARReview: VARReviewState option
      mutable Shootout: ShootoutBook }

module MatchState =
    let copyInto (src: MatchState) (dst: MatchState) : unit =
        dst.Tick <- src.Tick
        dst.Clock <- src.Clock
        dst.Flow <- src.Flow
        dst.HomeScore <- src.HomeScore
        dst.AwayScore <- src.AwayScore
        BallState.copyInto src.Ball dst.Ball
        dst.Momentum <- src.Momentum
        dst.LastAttackingClub <- src.LastAttackingClub
        dst.Possession <- src.Possession
        dst.Stoppage <- src.Stoppage
        dst.Advantage <- src.Advantage
        dst.VARReview <- src.VARReview
        dst.Shootout <- src.Shootout

    let clone (src: MatchState) : MatchState =
        { Tick = src.Tick
          Clock = src.Clock
          Flow = src.Flow
          HomeScore = src.HomeScore
          AwayScore = src.AwayScore
          Ball = BallState.clone src.Ball
          Momentum = src.Momentum
          LastAttackingClub = src.LastAttackingClub
          Possession = src.Possession
          Stoppage = src.Stoppage
          Advantage = src.Advantage
          VARReview = src.VARReview
          Shootout = src.Shootout }
