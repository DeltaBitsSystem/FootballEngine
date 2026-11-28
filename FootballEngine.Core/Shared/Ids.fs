namespace FootballEngine

/// Identifiers shared by the career and the match engine. Each one is its own type so a club can never be passed
/// where a player is expected; the compiler, not a code review, keeps them apart.
[<Struct>]
type PlayerId = PlayerId of int

[<Struct>]
type ClubId = ClubId of int

[<Struct>]
type MatchId = MatchId of int

[<Struct>]
type CompetitionId = CompetitionId of int

[<Struct>]
type StaffId = StaffId of int

module PlayerId =
    let value (PlayerId id) = id

module ClubId =
    let value (ClubId id) = id

module MatchId =
    let value (MatchId id) = id

module CompetitionId =
    let value (CompetitionId id) = id

module StaffId =
    let value (StaffId id) = id
