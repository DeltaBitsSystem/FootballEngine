namespace FootballEngine.Client.Animation

open FootballEngine

open System.Numerics
open FootballEngine.Core.Match

[<Struct>]
type MotionTime = { Tick: int; Fraction: float32 }

module MotionTime =
    let value time = float32 time.Tick + time.Fraction

    let ofTicks (ticks: float) =
        { Tick = int (floor ticks)
          Fraction = float32 (ticks - floor ticks) }

[<Struct>]
type MotionResidual =
    | UnreachableContact of actor: PlayerId * effector: MotionEffector * distance: float32
    | SupportConflict of actor: PlayerId * effector: MotionEffector
    | JointLimit of actor: PlayerId * joint: int * radians: float32
    | InsufficientPreparation of actor: PlayerId * taskId: uint64

type SupportPhase =
    | Support = 0
    | ToeOff = 1
    | Swing = 2
    | Landing = 3

[<Struct>]
type MotionSegment =
    { Start: float32
      Finish: float32
      From: Vector3
      Target: Vector3
      FromVelocity: Vector3
      TargetVelocity: Vector3
      Clearance: float32 }

[<Struct>]
type FootPlan =
    { Phase: SupportPhase
      Anchor: Vector3
      Segment: MotionSegment
      ReleaseAt: float32 }

[<Struct>]
type FootOverlay =
    {
        TaskId: uint64
        Sequence: uint64
        Active: bool
        PreparationSocketStart: float32
        RecoverySocketStart: float32
        PreparationSocketVelocity: float32
        RecoverySocketVelocity: float32
        /// Speed (m/s) the ball leaves the foot at, 0 when the contact sends nothing (a trap, a carry touch).
        Power: float32
        Preparation: MotionSegment
        Recovery: MotionSegment
        /// What the contact is, so a strike can be played as a whole-body kick and a trap as a reach.
        Family: MotionFamily
    }

module FootOverlay =
    let empty =
        let segment =
            { Start = 0.0f
              Finish = 1.0f
              From = Vector3.Zero
              Target = Vector3.Zero
              FromVelocity = Vector3.Zero
              TargetVelocity = Vector3.Zero
              Clearance = 0.0f }

        { TaskId = 0UL
          Sequence = 0UL
          Active = false
          PreparationSocketStart = 0.0f
          RecoverySocketStart = 0.0f
          PreparationSocketVelocity = 0.0f
          RecoverySocketVelocity = 0.0f
          Power = 0.0f
          Preparation = segment
          Recovery = segment
          Family = MotionFamily.Dribble }

/// Hands of a two-handed task. Times are subticks, like the foot segments; Ball is the release or glove target point in viewer space.
[<Struct>]
type HandOverlay =
    { TaskId: uint64
      Active: bool
      IsKeeper: bool
      Start: float32
      Commit: float32
      Finish: float32
      Ball: Vector3 }

/// The arm gestures an official makes over his captured motion. Points are in the actor's local frame, as the solved
/// pose is.
[<Struct>]
type OfficialGesture =
    | NoGesture
    /// Both hands on the ball he holds out for a dropped ball.
    | HoldBall of ball: Vector3 * radius: float32
    /// One arm straight along the direction: the way a restart goes, or up for an indirect free kick.
    | PointArm of direction: Vector3

module HandOverlay =
    let empty =
        { TaskId = 0UL
          Active = false
          IsKeeper = false
          Start = 0.0f
          Commit = 0.0f
          Finish = 0.0f
          Ball = Vector3.Zero }

type BodyKind =
    | Fall = 0uy
    | Stagger = 1uy
    /// Leaning a shoulder or the back into another player: a challenge, a shield or a contain.
    | Brace = 2uy
    /// A standing tackle: hips down and chest over the lunging leg.
    | Lunge = 3uy
    /// A sliding tackle: down onto the hip with the leading leg along the pitch.
    | Slide = 4uy
    /// A goalkeeper diving horizontally toward a shot: body lays out with both hands reaching the ball.
    | Dive = 5uy
    /// A header: chest arches back on approach and snaps forward into the ball at contact.
    | Header = 6uy
    /// Landing from a jump: hips absorb the impact with a brief knee bend before recovering.
    | Landing = 7uy

/// Whole body of a fall, stagger or body contact. Times are subticks like the hand overlay: Start is the start of the
/// movement, Ground the contact or the moment the body reaches the ground, Finish the end of the recovery or get-up.
/// Direction is a unit horizontal vector in viewer space: the push for a fall or stagger, toward the other player
/// for a body contact and toward the ball for a tackle. Prone is the side a fall lands on and RightLeads the leg a
/// slide leads with; all are fixed when the task is sealed.
// Byte-sized flags last: every actor plan carries this, so padding costs the two MiB budget twice per actor.
[<Struct>]
type BodyOverlay =
    { TaskId: uint64
      Start: float32
      Ground: float32
      Finish: float32
      Direction: Vector2
      Active: bool
      Prone: bool
      RightLeads: bool
      Kind: BodyKind }

module BodyOverlay =
    let empty =
        { TaskId = 0UL
          Active = false
          Kind = BodyKind.Fall
          Start = 0.0f
          Ground = 0.0f
          Finish = 0.0f
          Direction = Vector2.UnitY
          Prone = true
          RightLeads = false }

[<Struct>]
type ActorPlan =
    { Root: MotionRootSample
      Tick: int
      Left: FootPlan
      Right: FootPlan
      LeftOverlay: FootOverlay
      RightOverlay: FootOverlay
      Hands: HandOverlay
      Body: BodyOverlay
      Acceleration: Vector3
      Lean: Vector3
      Gaze: System.Numerics.Vector2
      Seed: uint64 }

[<Struct>]
type TaskReservation =
    { Evidence: MotionEvidence
      PreparedAt: int
      CancelledAt: int
      Active: bool }

type MotionRuntimeError =
    | NonCanonicalBoundary of expected: int * received: int
    | ActorCapacityExceeded of capacity: int * received: int
    | WindowExpired of oldestTick: int
    | IncompatibleCheckpoint
    | StaleEpoch
    | RuntimeClosed
    | MotionIdentityNotConfigured
    | InvalidMotionBoundary
    | MotionSequenceGap of expectedSequence: uint64 * receivedSequence: uint64

type IMotionPlanSource =
    abstract TryCopyPlan: actor: PlayerId * time: MotionTime * plan: byref<ActorPlan> -> bool
