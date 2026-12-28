namespace FootballEngine.Core.Match

open FootballEngine
open FootballEngine.Domain

/// Slider tactics as the engine consumes them, in ENGINE scales (never slider
/// units): intensities 0..1, line height in meters, trigger zone 0..1.
/// tacticsOf is the only producer; CounterPlan deltas land here pre-match.
/// Marking and movement are choices, not scales, so they keep the manager's own types.
type TacticsConfig =
    { Formation: string
      DefensiveLine: float32
      PressIntensity: float32
      Width: float32
      Tempo: float32
      Directness: float32
      Mentality: float32
      PressTriggerZone: float32
      Marking: Marking
      Movement: Movement
      SetPieceAttack: AttackingRoutine
      SetPieceDefence: DefendingRoutine
      Opposition: OppositionInstruction list }

/// The one binary form of a plan, shared by the session log and both checkpoints so they can never disagree on it.
/// Decoders in this layer raise InvalidDataException on corrupt input; the session boundary turns it into a Result.
module TacticsConfig =
    open System.IO

    let private markingTag =
        function
        | Marking.Zonal -> 0uy
        | Marking.Mixed -> 1uy
        | Marking.ManToMan -> 2uy

    let private movementTag =
        function
        | Movement.Fixed -> 0uy
        | Movement.Free -> 1uy

    let private attackingTag =
        function
        | AttackingRoutine.Mixed -> 0uy
        | AttackingRoutine.NearPost -> 1uy
        | AttackingRoutine.FarPost -> 2uy
        | AttackingRoutine.Short -> 3uy

    let private defendingTag =
        function
        | DefendingRoutine.Mixed -> 0uy
        | DefendingRoutine.Zonal -> 1uy
        | DefendingRoutine.ManToMan -> 2uy
        | DefendingRoutine.StayForward -> 3uy

    let private orderTag =
        function
        | OppositionOrder.TightMark -> 0uy
        | OppositionOrder.PressHard -> 1uy

    /// More orders than any squad has players, so a longer list can only be a corrupt record.
    let maxOrders = 64

    let write (w: BinaryWriter) (t: TacticsConfig) =
        w.Write t.Formation

        for value in
            [ t.DefensiveLine
              t.PressIntensity
              t.Width
              t.Tempo
              t.Directness
              t.Mentality
              t.PressTriggerZone ] do
            w.Write value

        w.Write(markingTag t.Marking)
        w.Write(movementTag t.Movement)
        w.Write(attackingTag t.SetPieceAttack)
        w.Write(defendingTag t.SetPieceDefence)
        w.Write t.Opposition.Length

        for instruction in t.Opposition do
            let (PlayerId rival) = instruction.Rival
            w.Write rival
            w.Write(orderTag instruction.Order)

    let read (r: BinaryReader) : TacticsConfig =
        let formation = r.ReadString()
        let line = r.ReadSingle()
        let press = r.ReadSingle()
        let width = r.ReadSingle()
        let tempo = r.ReadSingle()
        let directness = r.ReadSingle()
        let mentality = r.ReadSingle()
        let trigger = r.ReadSingle()

        let marking =
            match r.ReadByte() with
            | 0uy -> Marking.Zonal
            | 1uy -> Marking.Mixed
            | 2uy -> Marking.ManToMan
            | _ -> raise (InvalidDataException "unknown marking tag")

        let movement =
            match r.ReadByte() with
            | 0uy -> Movement.Fixed
            | 1uy -> Movement.Free
            | _ -> raise (InvalidDataException "unknown movement tag")

        let attack =
            match r.ReadByte() with
            | 0uy -> AttackingRoutine.Mixed
            | 1uy -> AttackingRoutine.NearPost
            | 2uy -> AttackingRoutine.FarPost
            | 3uy -> AttackingRoutine.Short
            | _ -> raise (InvalidDataException "unknown attacking routine tag")

        let defence =
            match r.ReadByte() with
            | 0uy -> DefendingRoutine.Mixed
            | 1uy -> DefendingRoutine.Zonal
            | 2uy -> DefendingRoutine.ManToMan
            | 3uy -> DefendingRoutine.StayForward
            | _ -> raise (InvalidDataException "unknown defending routine tag")

        let orders = r.ReadInt32()

        if orders < 0 || orders > maxOrders then
            raise (InvalidDataException "opposition order count is outside the supported range")

        let opposition =
            List.init orders (fun _ ->
                let rival = PlayerId(r.ReadInt32())

                let order =
                    match r.ReadByte() with
                    | 0uy -> OppositionOrder.TightMark
                    | 1uy -> OppositionOrder.PressHard
                    | _ -> raise (InvalidDataException "unknown opposition order tag")

                { Rival = rival; Order = order })

        { Formation = formation
          DefensiveLine = line
          PressIntensity = press
          Width = width
          Tempo = tempo
          Directness = directness
          Mentality = mentality
          PressTriggerZone = trigger
          Marking = marking
          Movement = movement
          SetPieceAttack = attack
          SetPieceDefence = defence
          Opposition = opposition }

    // Last lines stand between about 26 m (a low block) and 54 m (a high one) from goal, so a dial step is 7 m; at 20 m the
    // deepest side defended on the edge of its own box. Every other dial is a quarter of its 0..1 range.
    let private deepestLine = 26.0f
    let private lineStep = 7.0f
    let private lineAt (level: int) = deepestLine + float32 level * lineStep
    let private levelOfLine (metres: float32) = (metres - deepestLine) / lineStep
    let private intensityAt (level: int) = float32 level / 4.0f

    let private clampLevel (value: float32) =
        max 0 (min TacticalInstructions.MaxLevel (int (System.MathF.Round value)))

    /// The plan the engine runs for these dial levels.
    let ofInstructions (formation: string) (i: TacticalInstructions) : TacticsConfig =
        { Formation = formation
          DefensiveLine = lineAt i.DefensiveLine
          PressIntensity = intensityAt i.PressingIntensity
          Width = intensityAt i.Width
          Tempo = intensityAt i.Tempo
          Directness = intensityAt i.Directness
          Mentality = intensityAt i.Mentality
          PressTriggerZone = intensityAt i.PressTriggerZone
          Marking = i.Marking
          Movement = i.Movement
          SetPieceAttack = i.SetPieceAttack
          SetPieceDefence = i.SetPieceDefence
          Opposition = i.Opposition }

    /// The dial level a plan stands at. Counter planning shifts a plan off the grid before kickoff, so it rounds.
    let level (instruction: Instruction) (t: TacticsConfig) =
        match instruction with
        | Instruction.Mentality -> clampLevel (t.Mentality * 4.0f)
        | Instruction.DefensiveLine -> clampLevel (levelOfLine t.DefensiveLine)
        | Instruction.PressingIntensity -> clampLevel (t.PressIntensity * 4.0f)
        | Instruction.Width -> clampLevel (t.Width * 4.0f)
        | Instruction.Tempo -> clampLevel (t.Tempo * 4.0f)
        | Instruction.Directness -> clampLevel (t.Directness * 4.0f)
        | Instruction.PressTriggerZone -> clampLevel (t.PressTriggerZone * 4.0f)

    /// Moves one dial to a level and leaves every other value exactly where it was.
    let withLevel (instruction: Instruction) (level: int) (t: TacticsConfig) =
        let level = max 0 (min TacticalInstructions.MaxLevel level)

        match instruction with
        | Instruction.Mentality -> { t with Mentality = intensityAt level }
        | Instruction.DefensiveLine -> { t with DefensiveLine = lineAt level }
        | Instruction.PressingIntensity ->
            { t with
                PressIntensity = intensityAt level }
        | Instruction.Width -> { t with Width = intensityAt level }
        | Instruction.Tempo -> { t with Tempo = intensityAt level }
        | Instruction.Directness ->
            { t with
                Directness = intensityAt level }
        | Instruction.PressTriggerZone ->
            { t with
                PressTriggerZone = intensityAt level }
