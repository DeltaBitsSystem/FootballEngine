namespace FootballEngine.Domain

open FootballEngine

open System

type ClubSide =
    | HomeClub
    | AwayClub

module ClubSide =
    let flip =
        function
        | HomeClub -> AwayClub
        | AwayClub -> HomeClub

[<Struct>]
type MatchPhase =
    | BuildUp
    | Midfield
    | Attack

/// The plan each side fielded at kickoff. What a league plays is read from these, never declared by its data.
type FieldedPlans =
    { Home: TacticalPlan
      Away: TacticalPlan }

type MatchFixture =
    {
        Id: MatchId
        CompetitionId: CompetitionId
        Round: Round option
        HomeClubId: ClubId
        AwayClubId: ClubId
        ScheduledDate: DateTime
        Played: bool
        HomeScore: int option
        AwayScore: int option
        Events: FootballEngine.Core.Match.MatchEvent list
        /// Read from every event at the final whistle; the stored record is too thin to rebuild it. None until
        /// played, and for a match the background model resolved without ticks.
        Review: FootballEngine.Core.Match.MatchReview option
        /// None until played.
        Plans: FieldedPlans option
    }

type AttackDir =
    | LeftToRight
    | RightToLeft


type FoulSeverity =
    | Trivial
    | TacticalFoul
    | ProfessionalFoul
    | DOGSO
    | SeriousFoulPlay
    | ViolentConduct

type PassType =
    | GroundPass
    | LoftedPass
    | ThroughBall
    | Chip
    | DrivenPass
    | CutBack
    | LayOff
    | OneTwo

type ShotType =
    | DrivenShot
    | PlacedShot
    | ChipShot
    | Volley
    | HalfVolley
    | Header
    | FirstTimeShot
    | Curler

type TackleType =
    | StandingTackle
    | SlideTackle
    | Block
    | Jockey

type DribbleType =
    | SpeedDribble
    | SkillDribble
    | ShieldDribble
    | KnockAndRun




module MatchFixture =

    let involves (clubId: ClubId) (f: MatchFixture) =
        f.HomeClubId = clubId || f.AwayClubId = clubId

    let isPlayed (f: MatchFixture) = f.Played

    let isPending (f: MatchFixture) = not f.Played

    let scoreFor (clubId: ClubId) (f: MatchFixture) =
        match f.HomeScore, f.AwayScore with
        | Some h, Some a ->
            if f.HomeClubId = clubId then Some(h, a)
            elif f.AwayClubId = clubId then Some(a, h)
            else None
        | _ -> None

    /// True for knockout rounds (a draw must be resolved by extra time/shootout).
    let isKnockout (f: MatchFixture) =
        match f.Round with
        | Some(KnockoutRound _)
        | Some Final
        | Some ThirdPlace -> true
        | _ -> false
