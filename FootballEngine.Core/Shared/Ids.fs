namespace FootballEngine

/// Identifiers shared by the career and the match engine. Each one carries its own unit of measure, so a club can never
/// be passed where a player is expected and the compiler keeps them apart. At run time they are plain ints: maps and sets
/// keyed by an id compare integers directly instead of boxing a wrapper on every step, the world's hottest operation.
[<Measure>]
type playerId

[<Measure>]
type clubId

[<Measure>]
type matchId

[<Measure>]
type competitionId

[<Measure>]
type staffId

type PlayerId = int<playerId>
type ClubId = int<clubId>
type MatchId = int<matchId>
type CompetitionId = int<competitionId>
type StaffId = int<staffId>

/// `PlayerId 7` builds an id and `fun (PlayerId raw) -> ...` takes it apart, so ids read the same everywhere.
[<AutoOpen>]
module Ids =
    let inline PlayerId (value: int) : PlayerId =
        LanguagePrimitives.Int32WithMeasure value

    let inline ClubId (value: int) : ClubId =
        LanguagePrimitives.Int32WithMeasure value

    let inline MatchId (value: int) : MatchId =
        LanguagePrimitives.Int32WithMeasure value

    let inline CompetitionId (value: int) : CompetitionId =
        LanguagePrimitives.Int32WithMeasure value

    let inline StaffId (value: int) : StaffId =
        LanguagePrimitives.Int32WithMeasure value

    let inline (|PlayerId|) (id: PlayerId) : int = int id
    let inline (|ClubId|) (id: ClubId) : int = int id
    let inline (|MatchId|) (id: MatchId) : int = int id
    let inline (|CompetitionId|) (id: CompetitionId) : int = int id
    let inline (|StaffId|) (id: StaffId) : int = int id
