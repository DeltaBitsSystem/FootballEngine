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
