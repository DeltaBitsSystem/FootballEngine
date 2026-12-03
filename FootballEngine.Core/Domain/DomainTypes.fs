namespace FootballEngine.Domain

type CountryCode = string
type ContractId = ContractId of int
type ScoutingAssignmentId = ScoutingAssignmentId of int

[<Struct>]
type NegotiationId = NegotiationId of int

module NegotiationId =
    let value (NegotiationId v) = v

type ContractRole =
    | Starter
    | Rotation
    | Backup
    | Prospect

type Round =
    | GroupStage of groupIndex: int
    | KnockoutRound of teamsRemaining: int
    | ThirdPlace
    | Final


type Position =
    | GK
    | DR
    | DC
    | DL
    | WBR
    | WBL
    | DM
    | MR
    | MC
    | ML
    | AMR
    | AMC
    | AML
    | ST



type Formation =
    | F442
    | F442Diamond
    | F433
    | F433Flat
    | F451
    | F4141
    | F4231
    | F4312
    | F4321
    | F352
    | F343
    | F3421
    | F532
    | F541
    | F523

    // The generated ToString formats through reflection, and the world builds tactic signatures from it every match.
    override this.ToString() =
        match this with
        | F442 -> "F442"
        | F442Diamond -> "F442Diamond"
        | F433 -> "F433"
        | F433Flat -> "F433Flat"
        | F451 -> "F451"
        | F4141 -> "F4141"
        | F4231 -> "F4231"
        | F4312 -> "F4312"
        | F4321 -> "F4321"
        | F352 -> "F352"
        | F343 -> "F343"
        | F3421 -> "F3421"
        | F532 -> "F532"
        | F541 -> "F541"
        | F523 -> "F523"
