namespace FootballEngine.Core.Match

open FootballEngine.Domain

/// Slider tactics as the engine consumes them, in ENGINE scales (never slider
/// units): intensities 0..1, line height in meters, trigger zone 0..1.
/// tacticsOf is the only producer; CounterPlan deltas land here pre-match.
/// Marking and movement are choices, not scales, so they keep the manager's own types.
[<Struct>]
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
      Movement: Movement }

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

        { Formation = formation
          DefensiveLine = line
          PressIntensity = press
          Width = width
          Tempo = tempo
          Directness = directness
          Mentality = mentality
          PressTriggerZone = trigger
          Marking = marking
          Movement = movement }
