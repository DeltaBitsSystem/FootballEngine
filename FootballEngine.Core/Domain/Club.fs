namespace FootballEngine.Domain

open FootballEngine

open System

type CupObjective =
    | WinDomesticCup
    | WinContinentalCup
    | WinChampionsLeague

type LeagueObjective =
    | Survival
    | MidTable
    | TopHalf
    | TopFour
    | WinLeague

type BoardObjective =
    | LeagueObjective of LeagueObjective
    | CupObjective of CupObjective
    | Promotion
    | Relegation

/// How a club's shirt looks. Data mods supply it; clubs without one get a generated kit in the UI.
type KitPattern =
    | Plain
    | Sash
    | Stripes
    | Hoops
    | Band
    | Halves

type ClubKit =
    { Primary: string
      Secondary: string
      Pattern: KitPattern }

/// How the board treats its manager, both on a 0..100 scale. Patience moves the sacking line and the games it waits;
/// ambition moves the season objective the board sets from the club's expected finish.
type BoardProfile = { Patience: int; Ambition: int }

/// A professional club plays in a league. A national team has no contracts: its squad is the call-up list of the
/// window in progress, and it plays only inside the international windows.
type ClubKind =
    | Professional
    | NationalTeam of CountryCode

type Club =
    {
        Id: ClubId
        Name: string
        Kind: ClubKind
        Nationality: CountryCode
        Reputation: int
        /// The players who train and play for the club now. A loaned-in player is listed here while his contract stays
        /// with his owner, and a national team lists its call-up. Written only by the Roster module.
        Squad: PlayerId list
        StaffIds: StaffId list
        Finance: ClubFinance
        Morale: int
        BoardObjective: BoardObjective
        CoordinationMemory: CoordinationMemory
        ScoutingMemory: Map<ClubId, OpponentMemory>
        Kit: ClubKit option
        BoardConfidence: int
        FansMood: int
        RecentResults: MatchOutcomeTag list
        ManagerSince: DateTime option
        Board: BoardProfile
        /// Finish the board expects from the club's reputation in its league, set with the objective; 0 until the first
        /// season roll judges the club, since generation does not yet know the league table.
        ObjectiveExpectedRank: int
        /// Points lost to administration in a league that had already ended; applied to the next season's table.
        PendingPointsDeduction: int
        /// The day the club last entered administration, which the cooldown is counted from.
        LastAdministration: DateTime option
        /// Hidden multiplier on the academy's prospect potential; 1.0 for an ordinary academy. Never shown to the user
        /// until a scouting report reveals it (see Academy.view).
        AcademyQuality: float
        /// Set once a scouting report has revealed a hidden academy.
        AcademyRevealed: bool
        /// The lineup the club's head coach has picked, or None until one is built. It names this club's players, so
        /// it is cleared whenever the head coach changes and the next one builds his own.
        TeamSheet: Lineup option
        /// The football the club is known for, from its mod entry; coaches it produces lean to it. None for a club
        /// with no identity of its own.
        Identity: Philosophy option
    }

module Club =

    let averageSkill (players: Map<PlayerId, Player>) (club: Club) =
        let skills =
            club.Squad
            |> List.choose (fun pid -> players |> Map.tryFind pid |> Option.map _.CurrentSkill)

        match skills with
        | [] -> 0
        | s -> List.sum s / s.Length

    /// The middle skill of a squad: the yardstick a club's own players are judged against, so one star cannot move it.
    let medianSkill (squad: Player list) : int =
        match squad |> List.map _.CurrentSkill |> List.sort with
        | [] -> 0
        | sorted -> sorted[sorted.Length / 2]

    let setObjective (objective: BoardObjective) (club: Club) =
        { club with BoardObjective = objective }

    let isNationalTeam (club: Club) =
        match club.Kind with
        | NationalTeam _ -> true
        | Professional -> false
