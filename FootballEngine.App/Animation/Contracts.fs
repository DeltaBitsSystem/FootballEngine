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

/// Hands of a two-handed task. Times are subticks; Ball is the release or glove target point in viewer space.
[<Struct>]
type HandOverlay =
    { TaskId: uint64
      Active: bool
      IsKeeper: bool
      Start: float32
      Commit: float32
      Finish: float32
      Ball: Vector3 }

/// The gestures an official or a player makes over his captured motion. Points are in the actor's local frame, as the solved
/// pose is.
[<Struct>]
type BodyGesture =
    | NoGesture
    /// Both hands on the ball he holds out for a dropped ball.
    | HoldBall of ball: Vector3 * radius: float32
    /// A goalkeeper's arms round a ball he has caught, against his chest; the weight takes them there and lets go.
    | KeepBall of weight: float32 * radius: float32
    /// One arm straight along the direction: the way a restart goes, or up for an indirect free kick.
    | PointArm of direction: Vector3
    /// How a player takes a goal.
    | Feel of mood: Mood
    /// Natural human body language, warm-up stretches, and role postures during set-piece stoppages.
    | SetPiece of posture: SetPiecePose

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
      Hands: HandOverlay
      Body: BodyOverlay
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

/// A foot meeting the ball, as Core confirmed it. The viewer runs about a second behind Core, so it knows of a touch well
/// before it shows it and the body can get ready for it, as a player does who sees the ball coming.
[<Struct>]
type BallTouch =
    {
        TaskId: uint64
        Actor: PlayerId
        LeftFoot: bool
        Family: MotionFamily
        Surface: TouchSurface
        Tick: int
        Point: Vector3
        Centre: Vector3
        /// Velocity (m/s) the ball arrives at the foot with.
        Incoming: Vector3
        /// Velocity (m/s) the ball leaves the foot with.
        Outgoing: Vector3
    }

    static member None: BallTouch =
        { TaskId = 0UL
          Actor = PlayerId 0
          LeftFoot = false
          Family = MotionFamily.FootStrike
          Surface = TouchSurface.Unspecified
          Tick = System.Int32.MinValue / 2
          Point = Vector3.Zero
          Centre = Vector3.Zero
          Incoming = Vector3.Zero
          Outgoing = Vector3.Zero }

type IMotionPlanSource =
    abstract TryCopyPlan: actor: PlayerId * time: MotionTime * plan: byref<ActorPlan> -> bool
    /// The first touch of this foot after one tick and no later than another, if Core has already confirmed it.
    abstract TryTouch: actor: PlayerId * leftFoot: bool * after: int * until: int * touch: byref<BallTouch> -> bool
