namespace FootballEngine.Domain

open FootballEngine

/// What the side aims for when it takes a corner or crosses a free kick.
[<RequireQualifiedAccess>]
type AttackingRoutine =
    /// The best header attacks the penalty spot, with a short corner now and then.
    | Mixed
    /// The delivery and the best header go to the near post.
    | NearPost
    /// The delivery and the best header go to the far post.
    | FarPost
    /// The ball is played short and the attack starts again from the wing.
    | Short

/// How the side defends a corner or a crossed free kick.
[<RequireQualifiedAccess>]
type DefendingRoutine =
    /// Three men hold the six-yard line and the rest mark the runners.
    | Mixed
    /// Most of the side holds the six-yard line and lets the runners come.
    | Zonal
    /// Everyone but one takes a man.
    | ManToMan
    /// Two forwards wait up the pitch for the counter, one defender fewer in the box.
    | StayForward

/// What the side does about one particular opponent.
[<RequireQualifiedAccess>]
type OppositionOrder =
    /// A man of his own follows him, whatever the marking scheme says.
    | TightMark
    /// The team closes him down as soon as he gets the ball, wherever that is.
    | PressHard

[<Struct>]
type OppositionInstruction =
    { Rival: PlayerId
      Order: OppositionOrder }

module AttackingRoutine =
    let all =
        [ AttackingRoutine.Mixed
          AttackingRoutine.NearPost
          AttackingRoutine.FarPost
          AttackingRoutine.Short ]

module DefendingRoutine =
    let all =
        [ DefendingRoutine.Mixed
          DefendingRoutine.Zonal
          DefendingRoutine.ManToMan
          DefendingRoutine.StayForward ]

module OppositionOrder =
    let all = [ OppositionOrder.TightMark; OppositionOrder.PressHard ]
