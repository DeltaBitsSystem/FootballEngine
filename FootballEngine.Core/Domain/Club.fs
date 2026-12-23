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

/// Colours are "#RRGGBB". Trim is the collar, cuffs, sock tops and shirt numbers.
type ClubKit =
    { Primary: string
      Secondary: string
      Trim: string
      Pattern: KitPattern }

module ClubKit =
    let private channel (hex: string) (index: int) =
        System.Convert.ToInt32(hex.Substring(1 + 2 * index, 2), 16)

    /// Relative luminance on 0..255, enough to tell a light colour from a dark one.
    let private luminance (hex: string) =
        if hex.Length = 7 && hex[0] = '#' && hex[1..] |> Seq.forall System.Uri.IsHexDigit then
            0.2126 * float (channel hex 0)
            + 0.7152 * float (channel hex 1)
            + 0.0722 * float (channel hex 2)
        else
            0.0

    /// The trim a kit without one wears: white on a dark shirt; on a light shirt the second colour when it is dark
    /// enough to read, else near black. 150 of 255 is the luminance above which white trim stops standing out.
    let defaultTrim (primary: string) (secondary: string) : string =
        if luminance primary < 150.0 then "#F2F2EE"
        elif luminance secondary < 150.0 then secondary
        else "#16181C"

/// How the board treats its manager, both on a 0..100 scale. Patience moves the sacking line and the games it waits;
/// ambition moves the season objective the board sets from the club's expected finish.
type BoardProfile = { Patience: int; Ambition: int }

/// How a club builds its squad and spends its money. The model decides how the board splits the season's money, which
/// offers the club takes for its players and what it looks for in a coach.
type ClubModel =
    /// Brings players through and sells them at a profit, keeping a share of their next sale.
    | YouthDeveloper
    /// Spends to win now and keeps its starters whatever the fee.
    | WinNow
    /// Buys below value and sells at the peak; lives on the margin between the two.
    | SmartValue
    /// Lives on players from its own country and asks a premium for them.
    | LocalCore
    /// No strong lean; plays the market at its default prices.
    | Balanced

/// The levels (0 to InfrastructureConfig.MaxLevel) of a club's facilities.
[<Struct>]
type Infrastructure =
    { Academy: int
      Training: int
      Scouting: int }

/// What a club is, beyond its results: it outlives every coach and board, and only a takeover or a long change of
/// fortunes moves it.
[<Struct>]
type ClubIdentity =
    {
        Model: ClubModel
        /// The football the club is known for, from its mod entry; coaches it produces and hires lean to it. None for a
        /// club with no playing identity of its own.
        Philosophy: Philosophy option
        /// 0..100: how long the club waits for a return, whether from a young player or from a coach's project. It is
        /// the club's horizon, apart from the board's patience with results (BoardProfile.Patience).
        Patience: int
    }

/// Which part of the pitch an academy recruits for above the others.
[<RequireQualifiedAccess>]
type AcademyLine =
    | Everywhere
    | Defence
    | Midfield
    | Attack

/// What an academy looks for in a boy and how it brings him up.
type AcademySchool =
    {
        /// The football it teaches, or none in particular.
        Idea: Philosophy option
        Line: AcademyLine
    }

/// An academy turns slowly: the boys already being watched and the coaches who watch them belong to the school before.
type AcademyPlan =
    {
        School: AcademySchool
        Before: AcademySchool
        /// The season the present school was decided.
        Since: int
    }

module AcademyPlan =

    let general =
        let school =
            { Idea = None
              Line = AcademyLine.Everywhere }

        { School = school
          Before = school
          Since = 0 }

    /// The share (0 to 1) of an intake taken in `season` that belongs to the present school.
    let turned (turnSeasons: int) (season: int) (plan: AcademyPlan) : float =
        float (season - plan.Since) / float (max 1 turnSeasons) |> max 0.0 |> min 1.0

    /// A new school. What it replaces is whatever the academy was closer to when it was decided.
    let decide (turnSeasons: int) (season: int) (school: AcademySchool) (plan: AcademyPlan) : AcademyPlan =
        if school = plan.School then
            plan
        else
            { School = school
              Before =
                if turned turnSeasons season plan >= 0.5 then
                    plan.School
                else
                    plan.Before
              Since = season }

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
        AcademyPlan: AcademyPlan
        /// The lineup the club's head coach has picked, or None until one is built. It names this club's players, so
        /// it is cleared whenever the head coach changes and the next one builds his own.
        TeamSheet: Lineup option
        /// How the club builds, spends and sells, and the football it is known for.
        Identity: ClubIdentity
        /// The levels of the club's academy, training centre and scouting network.
        Infrastructure: Infrastructure
        /// The home ground: its design for life and how much of it has been built.
        Stadium: StadiumPlan
        /// Works in progress; matches go on in the ground as it stands until they open.
        StadiumProject: StadiumProject option
    }

module Club =

    /// The middle skill of a squad: the yardstick a club's own players are judged against, so one star cannot move it.
    let medianSkill (squad: Player list) : int =
        match squad |> List.map _.CurrentSkill |> List.sort with
        | [] -> 0
        | sorted -> sorted[sorted.Length / 2]

    let isNationalTeam (club: Club) =
        match club.Kind with
        | NationalTeam _ -> true
        | Professional -> false
