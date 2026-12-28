namespace FootballEngine.Domain

open FootballEngine

/// The football a team believes in. A philosophy has no behaviour of its own: it names a combination of formation and
/// instructions (BalanceConfig.Philosophies), so every behaviour lives in an instruction a user can also set by hand.
[<RequireQualifiedAccess>]
type Philosophy =
    | Possession
    | Pressing
    | Counter
    | Direct
    | Fortress
    | Fluid

/// How the side marks without the ball: each man holds a zone, marks whoever enters his zone, or follows one opponent
/// wherever he goes.
[<RequireQualifiedAccess>]
type Marking =
    | Zonal
    | Mixed
    | ManToMan

/// How the side moves with the ball: each man holds his place in the formation, or leaves it to support the ball.
[<RequireQualifiedAccess>]
type Movement =
    | Fixed
    | Free

type TacticalInstructions =
    {
        Mentality: int
        DefensiveLine: int
        PressingIntensity: int
        Width: int
        Tempo: int
        Directness: int
        PressTriggerZone: int
        Marking: Marking
        Movement: Movement
        SetPieceAttack: AttackingRoutine
        SetPieceDefence: DefendingRoutine
        /// Orders about opponents, at most one each, in player order so equal orders make equal plans.
        Opposition: OppositionInstruction list
    }



type LineupSlot =
    { Index: int
      Role: Position
      X: float
      Y: float
      PlayerId: PlayerId option }

type Lineup =
    { Formation: Formation
      Philosophy: Philosophy
      Instructions: TacticalInstructions
      Slots: LineupSlot list }

/// The graded instructions, each a dial from 0 to 4. Marking and Movement are choices, not dials, and have types of
/// their own.
[<RequireQualifiedAccess>]
type Instruction =
    | Mentality
    | DefensiveLine
    | PressingIntensity
    | Width
    | Tempo
    | Directness
    | PressTriggerZone

/// Steps to move each graded dial, negative to lower it. Marking and Movement are choices with no steps.
type InstructionShift =
    { Mentality: int
      DefensiveLine: int
      PressingIntensity: int
      Width: int
      Tempo: int
      Directness: int
      PressTriggerZone: int }

module TacticalInstructions =

    let defaultInstructions =
        { Mentality = 2
          DefensiveLine = 2
          PressingIntensity = 2
          Width = 2
          Tempo = 2
          Directness = 2
          PressTriggerZone = 1
          Marking = Marking.Mixed
          Movement = Movement.Fixed
          SetPieceAttack = AttackingRoutine.Mixed
          SetPieceDefence = DefendingRoutine.Mixed
          Opposition = [] }

    /// The order about one opponent, if there is one.
    let orderAbout (rival: PlayerId) (orders: OppositionInstruction list) : OppositionOrder option =
        orders
        |> List.tryFind (fun instruction -> instruction.Rival = rival)
        |> Option.map _.Order

    /// Gives an order about one opponent in place of any earlier one, or withdraws it.
    let withOrder (rival: PlayerId) (order: OppositionOrder option) (orders: OppositionInstruction list) =
        let others = orders |> List.filter (fun instruction -> instruction.Rival <> rival)

        match order with
        | Some order -> { Rival = rival; Order = order } :: others |> List.sortBy _.Rival
        | None -> others

    /// The highest step of every dial.
    [<Literal>]
    let MaxLevel = 4

    let all =
        [ Instruction.Mentality
          Instruction.DefensiveLine
          Instruction.PressingIntensity
          Instruction.Width
          Instruction.Tempo
          Instruction.Directness
          Instruction.PressTriggerZone ]

    let get (instruction: Instruction) (i: TacticalInstructions) =
        match instruction with
        | Instruction.Mentality -> i.Mentality
        | Instruction.DefensiveLine -> i.DefensiveLine
        | Instruction.PressingIntensity -> i.PressingIntensity
        | Instruction.Width -> i.Width
        | Instruction.Tempo -> i.Tempo
        | Instruction.Directness -> i.Directness
        | Instruction.PressTriggerZone -> i.PressTriggerZone

    /// Sets a dial, held to its range: a level outside it has no meaning in the engine.
    let set (instruction: Instruction) (value: int) (i: TacticalInstructions) =
        let value = max 0 (min MaxLevel value)

        match instruction with
        | Instruction.Mentality -> { i with Mentality = value }
        | Instruction.DefensiveLine -> { i with DefensiveLine = value }
        | Instruction.PressingIntensity -> { i with PressingIntensity = value }
        | Instruction.Width -> { i with Width = value }
        | Instruction.Tempo -> { i with Tempo = value }
        | Instruction.Directness -> { i with Directness = value }
        | Instruction.PressTriggerZone -> { i with PressTriggerZone = value }

    let noShift: InstructionShift =
        { Mentality = 0
          DefensiveLine = 0
          PressingIntensity = 0
          Width = 0
          Tempo = 0
          Directness = 0
          PressTriggerZone = 0 }

    /// Moves every dial by its steps, held to the dial's range.
    let shift (s: InstructionShift) (i: TacticalInstructions) : TacticalInstructions =
        let add v d = max 0 (min MaxLevel (v + d))

        { i with
            Mentality = add i.Mentality s.Mentality
            DefensiveLine = add i.DefensiveLine s.DefensiveLine
            PressingIntensity = add i.PressingIntensity s.PressingIntensity
            Width = add i.Width s.Width
            Tempo = add i.Tempo s.Tempo
            Directness = add i.Directness s.Directness
            PressTriggerZone = add i.PressTriggerZone s.PressTriggerZone }

module Philosophy =

    let all =
        [ Philosophy.Possession
          Philosophy.Pressing
          Philosophy.Counter
          Philosophy.Direct
          Philosophy.Fortress
          Philosophy.Fluid ]

    /// The identifier mods and tools write; display text lives in the client's localization.
    let code (philosophy: Philosophy) =
        match philosophy with
        | Philosophy.Possession -> "Possession"
        | Philosophy.Pressing -> "Pressing"
        | Philosophy.Counter -> "Counter"
        | Philosophy.Direct -> "Direct"
        | Philosophy.Fortress -> "Fortress"
        | Philosophy.Fluid -> "Fluid"

    let tryParse (text: string) =
        all |> List.tryFind (fun philosophy -> code philosophy = text)

    /// The shape a coach of this philosophy prefers when his squad can play it.
    let formation (philosophy: Philosophy) : Formation =
        match philosophy with
        | Philosophy.Possession -> F433
        | Philosophy.Pressing -> F4231
        | Philosophy.Counter -> F4141
        | Philosophy.Direct -> F442
        | Philosophy.Fortress -> F541
        | Philosophy.Fluid -> F4312

    /// What the philosophy is on the pitch: a definition of the game, like a formation's shape, not a tuning value.
    /// What each dial does to the match is tuned in BalanceConfig; this only says which dials the idea turns.
    let instructions (philosophy: Philosophy) : TacticalInstructions =
        match philosophy with
        // Keep the ball with short passes and a high line, holding places so the pitch stays wide for circulation.
        | Philosophy.Possession ->
            { Mentality = 3
              DefensiveLine = 3
              PressingIntensity = 2
              Width = 2
              Tempo = 1
              Directness = 0
              PressTriggerZone = 1
              Marking = Marking.Mixed
              Movement = Movement.Fixed
              SetPieceAttack = AttackingRoutine.Mixed
              SetPieceDefence = DefendingRoutine.Mixed
              Opposition = [] }
        // Win the ball high, man to man where the press is, and go forward fast once it is won.
        | Philosophy.Pressing ->
            { Mentality = 3
              DefensiveLine = 3
              PressingIntensity = 4
              Width = 2
              Tempo = 3
              Directness = 2
              PressTriggerZone = 3
              Marking = Marking.ManToMan
              Movement = Movement.Fixed
              SetPieceAttack = AttackingRoutine.Mixed
              SetPieceDefence = DefendingRoutine.Mixed
              Opposition = [] }
        // Give the ball away, hold a zone that goes out to meet the ball in midfield, and run into the space a committed opponent leaves behind.
        | Philosophy.Counter ->
            { Mentality = 1
              DefensiveLine = 1
              PressingIntensity = 2
              Width = 2
              Tempo = 3
              Directness = 3
              PressTriggerZone = 0
              Marking = Marking.Zonal
              Movement = Movement.Fixed
              SetPieceAttack = AttackingRoutine.Mixed
              SetPieceDefence = DefendingRoutine.Mixed
              Opposition = [] }
        // Skip the middle: long and wide to the forwards, then fight for the second ball.
        | Philosophy.Direct ->
            { Mentality = 2
              DefensiveLine = 2
              PressingIntensity = 2
              Width = 3
              Tempo = 3
              Directness = 4
              PressTriggerZone = 1
              Marking = Marking.Mixed
              Movement = Movement.Fixed
              SetPieceAttack = AttackingRoutine.Mixed
              SetPieceDefence = DefendingRoutine.Mixed
              Opposition = [] }
        // A deep, narrow block that concedes the ball, takes every man near its box and keeps spare men behind them.
        | Philosophy.Fortress ->
            { Mentality = 0
              DefensiveLine = 0
              PressingIntensity = 1
              Width = 1
              Tempo = 1
              Directness = 3
              PressTriggerZone = 0
              // Handing men over at the edge of the box, a side that spends the match there conceded more than one that
              // did not defend deep at all.
              Marking = Marking.ManToMan
              Movement = Movement.Fixed
              SetPieceAttack = AttackingRoutine.Mixed
              SetPieceDefence = DefendingRoutine.Mixed
              Opposition = [] }
        // Leave places to gather round the ball and combine short, narrow and patient, winning it back close to where it
        // was lost because everyone is already near it.
        | Philosophy.Fluid ->
            { Mentality = 3
              DefensiveLine = 3
              PressingIntensity = 3
              Width = 1
              Tempo = 2
              Directness = 1
              PressTriggerZone = 2
              Marking = Marking.Mixed
              Movement = Movement.Free
              SetPieceAttack = AttackingRoutine.Mixed
              SetPieceDefence = DefendingRoutine.Mixed
              Opposition = [] }

    /// The instructions of a philosophy for a side that already has a plan. A philosophy is an idea of open play, so the
    /// set pieces and the orders about opponents stay the manager's.
    let adopt (philosophy: Philosophy) (current: TacticalInstructions) : TacticalInstructions =
        { instructions philosophy with
            SetPieceAttack = current.SetPieceAttack
            SetPieceDefence = current.SetPieceDefence
            Opposition = current.Opposition }

/// The shared tactical contract used by both the compact and detailed views.
/// Keeping the resolved instructions here prevents either view from inventing
/// a parallel representation that the match adapter cannot see.
type TacticalPlan =
    { Formation: Formation
      Philosophy: Philosophy
      Instructions: TacticalInstructions }

module TacticalPlan =

    let fromLineup (lineup: Lineup) : TacticalPlan =
        { Formation = lineup.Formation
          Philosophy = lineup.Philosophy
          Instructions = lineup.Instructions }

    let withInstructions (instructions: TacticalInstructions) (plan: TacticalPlan) =
        { plan with
            Instructions = instructions }

    let signature (plan: TacticalPlan) =
        // What a rival learns is how the side plays in open play; orders about single players and set pieces say
        // nothing about that, so changing them does not make the side a stranger again.
        string plan.Formation,
        { plan.Instructions with
            SetPieceAttack = AttackingRoutine.Mixed
            SetPieceDefence = DefendingRoutine.Mixed
            Opposition = [] }

/// Evidence that is already known at the decision boundary. A playbook can
/// recommend a change only from these signals; it cannot infer hidden engine
/// state while the view is rendering.
type TacticalEvidence =
    { IsLeading: bool
      IsTrailing: bool
      OpponentHasFastAttack: bool option
      OpponentUsesLowBlock: bool option
      TeamAverageStamina: float option }

/// A situational change to the plan. Its name and explanation are the client's to translate; the core owns only which
/// dials it moves and the evidence that recommends it.
[<RequireQualifiedAccess>]
type TacticalPlaybook =
    | ProtectLead
    | ChaseGoal
    | ContainFastAttack
    | OpenLowBlock

module TacticalPlaybook =

    let all =
        [ TacticalPlaybook.ProtectLead
          TacticalPlaybook.ChaseGoal
          TacticalPlaybook.ContainFastAttack
          TacticalPlaybook.OpenLowBlock ]

    /// The dials a playbook sets; everything else in the plan is kept.
    let values (playbook: TacticalPlaybook) : (Instruction * int) list =
        match playbook with
        | TacticalPlaybook.ProtectLead ->
            [ Instruction.Mentality, 0
              Instruction.DefensiveLine, 0
              Instruction.PressingIntensity, 1
              Instruction.Tempo, 0
              Instruction.Directness, 1 ]
        | TacticalPlaybook.ChaseGoal ->
            [ Instruction.Mentality, 4
              Instruction.Tempo, 4
              Instruction.Directness, 3
              Instruction.PressingIntensity, 3 ]
        | TacticalPlaybook.ContainFastAttack ->
            [ Instruction.DefensiveLine, 0
              Instruction.PressTriggerZone, 0
              Instruction.Directness, 3 ]
        | TacticalPlaybook.OpenLowBlock ->
            [ Instruction.Width, 4; Instruction.Tempo, 3; Instruction.PressingIntensity, 2 ]

    /// Recommended only from evidence the user already has: the score or confirmed scouting, never hidden engine state.
    let recommended (playbook: TacticalPlaybook) (evidence: TacticalEvidence) : bool =
        match playbook with
        | TacticalPlaybook.ProtectLead -> evidence.IsLeading
        | TacticalPlaybook.ChaseGoal -> evidence.IsTrailing
        | TacticalPlaybook.ContainFastAttack -> evidence.OpponentHasFastAttack = Some true
        | TacticalPlaybook.OpenLowBlock -> evidence.OpponentUsesLowBlock = Some true

    let apply (playbook: TacticalPlaybook) (instructions: TacticalInstructions) : TacticalInstructions =
        values playbook
        |> List.fold
            (fun current (instruction, value) -> TacticalInstructions.set instruction value current)
            instructions
