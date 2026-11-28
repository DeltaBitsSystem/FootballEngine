namespace FootballEngine.Domain

open FootballEngine

open System
open Inbox

/// A board's standing invitation to the unemployed user; accepting it replaces that club's head coach.
type JobOffer =
    { Id: int
      ClubId: ClubId
      Offered: DateTime
      Expires: DateTime
      Salary: Money
      ContractYears: int }

/// One of the user's own engine matches as a rival can study it: the plan he took in and how it ended. Only matches
/// the user plays (and that reach TV) are here; rivals read nothing else.
type UserMatchRecord =
    { Date: DateTime
      OpponentClubId: ClubId
      Formation: Formation
      Instructions: TacticalInstructions
      Pattern: PatternVector
      GoalsFor: int
      GoalsAgainst: int }

/// What the world keeps of a retired player once his row leaves the player map: enough for news, history and career
/// pages to name him and report his career totals.
type FormerPlayer =
    {
        Id: PlayerId
        Name: string
        Nationality: CountryCode
        Birthday: DateTime
        Position: Position
        RetiredOn: DateTime
        LastClub: ClubId option
        Appearances: int
        Goals: int
        /// True when the player left football outside the simulated leagues instead of retiring from it.
        LeftFootball: bool
    }

/// A player's international record: caps won and goals scored for a national team.
type InternationalRecord =
    { InternationalCaps: int
      InternationalGoals: int }

/// The grudge between two clubs. Heat builds from meetings, finals, sackings and transfers, and decays each season
/// without them; a pair at or above RivalryConfig.ClasicoHeat is a rivalry.
type Rivalry =
    {
        /// The lower club id first, so the pair has one spelling.
        Clubs: ClubId * ClubId
        Heat: float
        LastFlare: DateTime
    }

type GameState =
    {
        ExecutionSeed: uint64
        MatchSeeds: Map<MatchId, uint64>
        CurrentDate: DateTime
        Season: int
        TrainingWeeksApplied: int
        Clubs: Map<ClubId, Club>
        Players: Map<PlayerId, Player>
        Staff: Map<StaffId, Staff>
        Competitions: Map<CompetitionId, Competition>
        Countries: Map<CountryCode, CountryData>
        DataLock: DataLock
        UserClubId: ClubId
        UserStaffId: StaffId
        PrimaryCountry: CountryCode
        Inbox: InboxMessage list
        NextInboxId: int
        PendingNegotiations: Map<NegotiationId, Negotiation>
        NextNegotiationId: int
        Market: MarketState
        ProfileCache: Map<PlayerId, BehavioralProfile>
        PlayerExperiences: Map<PlayerId, PlayerExperience>
        TeamEmphasis: TeamEmphasis
        SeasonHistory: SeasonRecord list
        CareerHistory: ManagerCareerEvent list
        News: NewsItem list
        NextNewsId: int
        /// Played fixtures the pulse already absorbed; results can be committed after the day they are scheduled.
        PulseProcessed: Set<MatchId>
        PulseQueues: PulseQueues
        JobOffers: JobOffer list
        NextJobOfferId: int
        /// The user's last engine matches, newest first, capped at the configured study window.
        UserStudy: UserMatchRecord list
        /// Every retired player, from the season he retired. His player row stays until RetiredKeepSeasons have passed.
        FormerPlayers: Map<PlayerId, FormerPlayer>
        /// Rivalries by `GameState.rivalryKey` of the pair. Only pairs that have ever had heat are kept.
        Rivalries: Map<int64, Rivalry>
        /// Caps and goals by player. Only players who have represented a national team are kept.
        InternationalRecords: Map<PlayerId, InternationalRecord>
        /// Decisions put to the user, newest first. Resolved ones are kept for a season, then dropped.
        Situations: Situation list
        NextSituationId: int
        /// Milestones the user's manager earned this season, by the ability each one trains. Levelled at the season roll.
        ManagerMilestones: Map<ManagerAbility, int>
    }

module GameState =

    /// Packs an unordered club pair into one key: the lower id in the high half, so (a, b) and (b, a) are the same key.
    let rivalryKey (a: ClubId) (b: ClubId) : int64 =
        let low, high = min a b, max a b
        (int64 (ClubId.value low) <<< 32) ||| int64 (uint32 (ClubId.value high))

    /// The heat between two clubs; zero for a pair that has no entry.
    let rivalryHeat (a: ClubId) (b: ClubId) (gs: GameState) : float =
        gs.Rivalries.TryFind(rivalryKey a b)
        |> Option.map _.Heat
        |> Option.defaultValue 0.0

    /// Two clubs are rivals once their heat reaches the clasico threshold.
    let isRivalry (config: RivalryConfig) (a: ClubId) (b: ClubId) (gs: GameState) : bool =
        rivalryHeat a b gs >= config.ClasicoHeat

    /// Each season without meetings keeps RivalryDecay of the heat; a pair that falls below HeatFloor is forgotten.
    let decayRivalries (config: RivalryConfig) (gs: GameState) : GameState =
        let decayed =
            gs.Rivalries
            |> Map.toList
            |> List.choose (fun (key, rivalry) ->
                let heat = rivalry.Heat * config.RivalryDecay

                if heat < config.HeatFloor then
                    None
                else
                    Some(key, { rivalry with Heat = heat }))
            |> Map.ofList

        { gs with Rivalries = decayed }

    let getSquad (clubId: ClubId) (gs: GameState) : Player list =
        gs.Clubs
        |> Map.tryFind clubId
        |> Option.map (fun club -> club.PlayerIds |> List.choose gs.Players.TryFind)
        |> Option.defaultValue []

    let getUserSquad (gs: GameState) : Player list = getSquad gs.UserClubId gs

    let getStaff (clubId: ClubId) (gs: GameState) : Staff list =
        gs.Staff
        |> Map.values
        |> Seq.filter (fun s -> s.Contract |> Option.map _.ClubId = Some clubId)
        |> List.ofSeq

    let headCoach (clubId: ClubId) (gs: GameState) : Staff option =
        getStaff clubId gs |> List.tryFind (fun s -> s.Role = HeadCoach)

    let freeAgents (gs: GameState) : Player seq =
        gs.Players |> Map.values |> Seq.filter (fun p -> p.Affiliation = FreeAgent)

    let unemployedStaff (gs: GameState) : Staff seq =
        gs.Staff |> Map.values |> Seq.filter (fun s -> s.Status = Unemployed)

    let updatePlayer (p: Player) (gs: GameState) : GameState =
        { gs with
            Players = gs.Players |> Map.add p.Id p
            ProfileCache =
                gs.ProfileCache
                |> Map.add p.Id (Player.profile p ProfileWeightDefaults.defaults) }

    /// The name of a current or retired player; retired players are no longer in the player map once archived.
    let playerName (gs: GameState) (pid: PlayerId) : string option =
        gs.Players
        |> Map.tryFind pid
        |> Option.map _.Name
        |> Option.orElseWith (fun () -> gs.FormerPlayers |> Map.tryFind pid |> Option.map _.Name)

    let getProfile (pid: PlayerId) (gs: GameState) : BehavioralProfile =
        gs.ProfileCache
        |> Map.tryFind pid
        |> Option.defaultWith (fun () -> Player.profile gs.Players[pid] ProfileWeightDefaults.defaults)

    let updateStaff (s: Staff) (gs: GameState) : GameState =
        { gs with
            Staff = gs.Staff |> Map.add s.Id s }

    let userManager (gs: GameState) : Staff option = gs.Staff |> Map.tryFind gs.UserStaffId

    let userManagerName (gs: GameState) : string =
        userManager gs |> Option.map _.Name |> Option.defaultValue ""

    /// `UserClubId` keeps the last club after a dismissal (history, news, the season's finishing line); only this
    /// says whether the user actually runs it, and therefore whether its matches wait for the user.
    let managedClub (gs: GameState) : ClubId option =
        userManager gs
        |> Option.filter Staff.isEmployed
        |> Option.bind Staff.clubId
        |> Option.filter ((=) gs.UserClubId)

    let isUserFixture (gs: GameState) (fixture: MatchFixture) : bool =
        managedClub gs |> Option.exists (fun club -> MatchFixture.involves club fixture)

    let getUserNextFixture (gs: GameState) : (MatchId * MatchFixture) option =
        gs.Competitions
        |> Map.toSeq
        |> Seq.collect (fun (_, comp) -> comp.Fixtures |> Map.toSeq)
        |> Seq.filter (fun (_, f) -> MatchFixture.isPending f && isUserFixture gs f)
        |> Seq.sortBy (fun (_, f) -> f.ScheduledDate)
        |> Seq.tryHead

    let getLineup (clubId: ClubId) (gs: GameState) : Lineup option =
        headCoach clubId gs |> Option.bind _.Attributes.Coaching.Lineup

    let setLineup (clubId: ClubId) (lineup: Lineup option) (gs: GameState) : GameState =
        match headCoach clubId gs with
        | None -> gs
        | Some coach ->
            let updatedCoach = Staff.setLineup lineup coach

            { gs with
                Staff = gs.Staff |> Map.add coach.Id updatedCoach }

    let updateLineup (clubId: ClubId) (updater: Lineup option -> Lineup option) (gs: GameState) : GameState =
        let newLineupOpt = gs |> getLineup clubId |> updater
        setLineup clubId newLineupOpt gs

    let addInboxMessage (message: InboxMessage) (gs: GameState) : GameState =
        { gs with
            Inbox = { message with Id = gs.NextInboxId } :: gs.Inbox
            NextInboxId = gs.NextInboxId + 1 }

    let markMessageAsRead (messageId: int) (gs: GameState) : GameState =
        { gs with
            Inbox = markAsRead messageId gs.Inbox }

    let markMessageActionTaken (messageId: int) (gs: GameState) : GameState =
        { gs with
            Inbox = markAsActionTaken messageId gs.Inbox }

    let unreadInboxCount (gs: GameState) : int = unreadCount gs.Inbox

    let pendingActionCount (gs: GameState) : int = pendingActionCount gs.Inbox
