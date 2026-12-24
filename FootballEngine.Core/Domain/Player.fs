namespace FootballEngine.Domain

open FootballEngine

open System

/// Clamps to the 0..100 scale every player and club gauge lives on.
module Scale =
    let clamp100 (value: int) : int = max 0 (min 100 value)

type PreferredFoot =
    | Left
    | Right
    | Both

type InjurySeverity =
    | Minor
    | Moderate
    | Major
    | Severe

type PlayerStatus =
    | Available
    | Suspended of matchesBanned: int
    | Injured of InjurySeverity * until: DateTime

/// A share of a player's next transfer fee owed to a club that sold him; paid by the club that sells him next.
[<Struct>]
type SellOnClause = { Beneficiary: ClubId; Share: float }

/// What a contract says beyond wage and length.
type ContractClauses =
    {
        /// The fee at which the club must let any buyer talk to him; None when the contract has no clause.
        ReleaseClause: Money option
        /// Shares of his next fee owed to clubs that sold him, settled when his current club sells him.
        SellOn: SellOnClause list
    }

module ContractClauses =

    let none = { ReleaseClause = None; SellOn = [] }

type ContractInfo =
    { Salary: Money
      ExpiryYear: int
      Clauses: ContractClauses }

/// A contract names the last season it covers by the year that season starts, and runs to the June after it.
module ContractEnd =

    let year (expiryYear: int) : int = expiryYear + 1

    let date (expiryYear: int) : DateTime = DateTime(year expiryYear, 6, 30)

type PlayerAffiliation =
    | Contracted of clubId: ClubId * contract: ContractInfo
    | FreeAgent
    | YouthProspect of clubId: ClubId
    | Retired

type PhysicalStats =
    { Acceleration: int
      Pace: int
      Agility: int
      Balance: int
      JumpingReach: int
      Stamina: int
      Strength: int }

type TechnicalStats =
    { Finishing: int
      LongShots: int
      Dribbling: int
      BallControl: int
      Passing: int
      Crossing: int
      Tackling: int
      Marking: int
      Heading: int
      FreeKick: int
      Penalty: int }

type MentalStats =
    { Aggression: int
      Composure: int
      Vision: int
      Positioning: int
      Bravery: int
      WorkRate: int
      Concentration: int
      Leadership: int }

type GoalkeeperStats =
    { Reflexes: int
      Handling: int
      Kicking: int
      OneOnOne: int
      AerialReach: int }

/// One stay at a club: when it began and, once he has left, when it ended. Stats are what he did while he was there.
type PlayerSpell =
    {
        Club: ClubId
        From: DateTime
        /// Empty while the spell is open, i.e. while he is still at the club.
        Until: DateTime option
        Appearances: int
        Goals: int
        /// Opened as a prospect in the academy; such a spell makes the club home to him whatever its length.
        Youth: bool
        /// His skill when the spell opened: the baseline a wage grievance measures growth from.
        SkillAtJoin: int
    }

/// How ready the body is: what training, matches and rest move from day to day.
type PlayerFitness =
    {
        Condition: int
        Fatigue: int
        MatchFitness: int
        RecentLoad: int
        /// 0..100: how much football he has played lately, from none to a full match every week. What a young player
        /// learns depends on it.
        Rhythm: int
    }

/// Why a player's morale moved, so every shift is traceable on his profile.
[<RequireQualifiedAccess>]
type MoraleCause =
    | MatchWin
    | MatchDraw
    | MatchLoss
    | DerbyWin
    | DerbyLoss
    | ScoredGoal
    | Unrest of UnrestReason
    | PromiseKept
    | PromiseBroken
    | WageRaised
    | WageRefused
    | LeaveGranted
    | LeaveRefused
    | ContractRenewed
    | PromotedToFirstTeam
    | PlayingTimePromised
    | SquadRoleExplained
    | SignedForClub
    | LoanMove
    | NewSeason
    | TransferBlocked
    | ContractPromised
    | MovePromised
    | OfferDeclined
    | TookHisSide
    | TookAnotherSide
    | SettledIn
    | StillHomesick
    | FarewellSeason
    | FarewellDenied
    | DressingRoomTalk
    | DerbyTalk

type MoraleEvent =
    { Date: DateTime
      Cause: MoraleCause
      Delta: int }

/// How the player feels about his situation at the club, and what that has led to.
type PlayerMood =
    {
        Morale: int
        Unrest: UnrestReason option
        /// Consecutive weeks out of the starting XI while a regular; drives LackOfMinutes unrest.
        BenchWeeks: int
        /// Consecutive weeks with unrest; drives the transfer request.
        UnrestWeeks: int
        /// The player asked to leave: AI clubs treat him as available to anyone.
        TransferListed: bool
        /// The manager put him on the market. The weekly review clears a request once its grievance ends, but only a
        /// move, a renewal or his departure ends this one.
        ClubListed: bool
        /// Most recent dated morale shifts (newest first, capped at 6) so every change is traceable.
        RecentEvents: MoraleEvent list
    }

module PlayerMood =
    [<Literal>]
    let MaxRecentEvents = 6

    let create morale : PlayerMood =
        { Morale = Scale.clamp100 morale
          Unrest = None
          BenchWeeks = 0
          UnrestWeeks = 0
          TransferListed = false
          ClubListed = false
          RecentEvents = [] }

    let shift (date: DateTime) (cause: MoraleCause) (delta: int) (mood: PlayerMood) : PlayerMood =
        let nextMorale = Scale.clamp100 (mood.Morale + delta)
        let applied = nextMorale - mood.Morale

        if applied = 0 then
            mood
        else
            let entry =
                { Date = date
                  Cause = cause
                  Delta = applied }

            { mood with
                Morale = nextMorale
                RecentEvents = entry :: mood.RecentEvents |> List.truncate MaxRecentEvents }

type Player =
    {
        Id: PlayerId
        Name: string
        Birthday: DateTime
        Nationality: CountryCode
        Position: Position
        PreferredFoot: PreferredFoot
        Height: int
        Weight: int
        /// What the viewer draws: hair, skin, boots, build and the shirt number he asks for.
        Look: PlayerLook
        Physical: PhysicalStats
        Technical: TechnicalStats
        Mental: MentalStats
        Goalkeeping: GoalkeeperStats
        Fitness: PlayerFitness
        Mood: PlayerMood
        Status: PlayerStatus
        CurrentSkill: int
        PotentialSkill: int
        Reputation: int
        Affiliation: PlayerAffiliation
        TrainingPlan: IndividualPlan
        ExperienceModifiers: ExperienceModifiers
        /// Skill when the season started; the baseline for breakout detection.
        SeasonStartSkill: int
        /// Every club he has been affiliated with, newest first. Bounded by PeopleConfig.MaxSpellsKept.
        History: PlayerSpell list
        Kin: Kinship option
    }

module PlayerHealth =

    /// What a coach counts on from him today. Below three quarters of his condition he counts for less, so a tired
    /// regular is rested while one a little short of fresh keeps his place; club and country judge him alike.
    let freshSkill (p: Player) : float =
        float p.CurrentSkill * min 1.0 (float (max 40 p.Fitness.Condition + 25) / 100.0)

    let recover (recovery: int) (p: Player) =
        { p with
            Fitness =
                { p.Fitness with
                    Fatigue = Scale.clamp100 (p.Fitness.Fatigue - recovery)
                    RecentLoad = Scale.clamp100 (p.Fitness.RecentLoad - recovery) } }

/// The player's memory of clubs. Every affiliation change goes through `moveTo`, so the open spell always names the club
/// he is at, and a closed spell always says when he left it.
module PlayerSpells =

    /// Days in a season, used to measure how long a spell lasted in seasons.
    let private daysPerSeason = 365.25

    /// Spells kept per player, newest first. A journeyman changes club about a dozen times in a career; 30 keeps loops
    /// and loans without letting a long career grow the save without bound.
    let private maxKept = 30

    let current (p: Player) : PlayerSpell option =
        p.History |> List.tryFind (fun s -> s.Until.IsNone)

    /// Fits the history to a new affiliation (`club` None when he leaves football, becomes free or retires). Staying at the
    /// club he is at changes nothing, so a promoted prospect keeps the youth spell he is remembered by.
    let moveTo (date: DateTime) (club: ClubId option) (youth: bool) (p: Player) : Player =
        match current p, club with
        | Some spell, Some c when spell.Club = c -> p
        | None, None -> p
        | _ ->
            let closed =
                p.History
                |> List.map (fun s -> if s.Until.IsNone then { s with Until = Some date } else s)

            let history =
                match club with
                | Some c ->
                    { Club = c
                      From = date
                      Until = None
                      Appearances = 0
                      Goals = 0
                      Youth = youth
                      SkillAtJoin = p.CurrentSkill }
                    :: closed
                | None -> closed

            { p with
                History = history |> List.truncate maxKept }

    /// A match the player played for `club`, counted on the spell he has there. A player without an open spell at the
    /// club (a history that was never recorded) keeps his history unchanged.
    let recordMatch (club: ClubId) (goals: int) (p: Player) : Player =
        let count (s: PlayerSpell) =
            if s.Until.IsNone && s.Club = club then
                { s with
                    Appearances = s.Appearances + 1
                    Goals = s.Goals + goals }
            else
                s

        { p with
            History = p.History |> List.map count }

    /// A closed spell that makes the club home to the player: any youth spell, or a senior one of HomeSpellSeasons.
    let isHomeSpell (config: PeopleConfig) (spell: PlayerSpell) : bool =
        match spell.Until with
        | None -> false
        | Some until ->
            spell.Youth
            || (until - spell.From).TotalDays / daysPerSeason >= float config.HomeSpellSeasons

    /// Whether the player once belonged to `club` in a way that makes it home to him (the homecoming and revenge test).
    let isFormerHome (config: PeopleConfig) (club: ClubId) (p: Player) : bool =
        p.History |> List.exists (fun s -> s.Club = club && isHomeSpell config s)

module Player =
    /// The top of the level and potential scale.
    let maxSkill = 200

    let age (currentDate: DateTime) (p: Player) =
        let years = currentDate.Year - p.Birthday.Year

        if currentDate < p.Birthday.AddYears(years) then
            years - 1
        else
            years

    /// The age a frame is done filling out.
    let grownAge = 21

    /// The points of body-mass index a frame gains each year until then.
    let massIndexPerYear = 0.35

    /// One more year of growing up: a boy who arrives light at 16 is a man's weight at 21.
    let fillOut (currentDate: DateTime) (p: Player) : Player =
        if age currentDate p > grownAge then
            p
        else
            let metres = float p.Height / 100.0

            { p with
                Weight = p.Weight + int (Math.Round(massIndexPerYear * metres * metres)) }

    let physique (currentDate: DateTime) (p: Player) : PlayerPhysique =
        { HeightCm = p.Height
          WeightKg = p.Weight
          Strength = p.Physical.Strength
          Age = age currentDate p }

    let playerValue (skill: int) : Money =
        Money.ofDecimal (decimal (max 0 (skill - 30) |> fun x -> x * x * 800))

    let playerSalary (skill: int) : Money =
        Money.ofDecimal (decimal (max 0 (skill - 20) |> fun x -> x * x * 5 + 500))

    let clubOf (p: Player) : ClubId option =
        match p.Affiliation with
        | Contracted(clubId, _)
        | YouthProspect clubId -> Some clubId
        | FreeAgent
        | Retired -> None

    let contractOf (p: Player) : ContractInfo option =
        match p.Affiliation with
        | Contracted(_, contract) -> Some contract
        | _ -> None
