namespace FootballEngine.Domain

open FootballEngine

open System
open Inbox

/// A board's standing invitation to the unemployed user; accepting it replaces that club's head coach.
[<Struct>]
type JobOfferId = JobOfferId of int

module JobOfferId =
    let value (JobOfferId v) = v

type JobOffer =
    {
        Id: JobOfferId
        ClubId: ClubId
        Offered: DateTime
        Expires: DateTime
        Salary: Money
        ContractYears: int
        /// A bigger club sounding out the user while he still has a job: taking it means leaving his club.
        Approach: bool
        /// What he is known for that made this club ask, when it was that rather than his name alone.
        Because: ManagerTrait option
    }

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

/// The next id each kind of entity will receive. Every counter starts at 1 and only GameState's `next*Id`
/// functions advance one, so an id is never handed out twice.
type IdCounters =
    { Message: int
      Negotiation: int
      News: int
      JobOffer: int
      Situation: int }

module IdCounters =
    let initial: IdCounters =
        { Message = 1
          Negotiation = 1
          News = 1
          JobOffer = 1
          Situation = 1 }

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
        PendingNegotiations: Map<NegotiationId, Negotiation>
        Ids: IdCounters
        Market: MarketState
        PlayerExperiences: Map<PlayerId, PlayerExperience>
        TeamEmphasis: TeamEmphasis
        SeasonHistory: SeasonRecord list
        CareerHistory: ManagerCareerEvent list
        News: NewsItem list
        /// Played fixtures the pulse already absorbed; results can be committed after the day they are scheduled.
        PulseProcessed: Set<MatchId>
        PulseQueues: PulseQueues
        JobOffers: JobOffer list
        /// The user's last engine matches, newest first, capped at the configured study window.
        UserStudy: UserMatchRecord list
        /// Every retired player, from the season he retired. His player row stays until RetiredKeepSeasons have passed.
        FormerPlayers: Map<PlayerId, FormerPlayer>
        /// Rivalries by `GameState.rivalryKey` of the pair. Only pairs that have ever had heat are kept.
        Rivalries: Map<int64, Rivalry>
        /// Caps and goals by player. Only players who have represented a national team are kept.
        InternationalRecords: Map<PlayerId, InternationalRecord>
        /// What the user has said of each player as a national coach: true is named, false is left at home.
        CallUpWord: Map<PlayerId, bool>
        /// Decisions put to the user, newest first. Resolved ones are kept for a season, then dropped.
        Situations: Situation list
        /// The user's manager as a person: abilities, traits, standing by country and goals.
        Manager: ManagerCharacter
        /// The user's project at his club and the ones before it.
        Chronicle: Chronicle
        /// What people remember of the user's manager, newest first. Faded memories leave at the season roll.
        ManagerMemories: Map<PlayerId, ManagerMemory list>
    }

module GameState =

    /// Packs an unordered club pair into one key: the lower id in the high half, so (a, b) and (b, a) are the same key.
    let rivalryKey (a: ClubId) (b: ClubId) : int64 =
        let low, high = min a b, max a b
        (int64 (int low) <<< 32) ||| int64 (uint32 (int high))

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
        |> Option.map (fun club -> club.Squad |> List.choose gs.Players.TryFind)
        |> Option.defaultValue []

    let getUserSquad (gs: GameState) : Player list = getSquad gs.UserClubId gs

    // Players and staff are looked up by club far more often than their maps change, and a scan per lookup made every
    // per-club pass grow with clubs times people. An index derived from one immutable map instance stays valid for
    // it, so it is built once per instance. Each list keeps the map's key order, the order a scan produced. The
    // dictionaries are only read after they are built, so the fixtures of a day can share them across threads; the
    // tables hold a Lazy so that threads racing on a new map force one build instead of each running their own.
    let private groupByClub (owner: 'T -> ClubId option) (values: seq<'T>) =
        let index = System.Collections.Generic.Dictionary<ClubId, ResizeArray<'T>>()

        for value in values do
            match owner value with
            | Some clubId ->
                match index.TryGetValue clubId with
                | true, members -> members.Add value
                | _ -> index[clubId] <- ResizeArray [ value ]
            | None -> ()

        let lists = System.Collections.Generic.Dictionary<ClubId, 'T list>(index.Count)

        for KeyValue(clubId, members) in index do
            lists[clubId] <- List.ofSeq members

        lists

    // Staff ids per club, in id order. Kept as an immutable map so a single hire or dismissal derives the next index
    // from the previous one instead of regrouping the world's staff after every change of coach.
    let private staffIndex =
        System.Runtime.CompilerServices.ConditionalWeakTable<Map<StaffId, Staff>, Lazy<Map<ClubId, StaffId list>>>()

    let private employerOf (staff: Staff) = staff.Contract |> Option.map _.ClubId

    let private staffIndexOf (staff: Map<StaffId, Staff>) =
        staffIndex
            .GetValue(
                staff,
                fun staff ->
                    lazy
                        (staff.Values
                         |> groupByClub employerOf
                         |> Seq.map (fun (KeyValue(clubId, members)) -> clubId, members |> List.map _.Id)
                         |> Map.ofSeq)
            )
            .Value

    /// Map.add for one staff member that also carries the club index over to the new map, moving him between clubs.
    let addStaff (member': Staff) (staff: Map<StaffId, Staff>) : Map<StaffId, Staff> =
        let after = Map.add member'.Id member' staff

        match staffIndex.TryGetValue staff with
        | true, index when index.IsValueCreated ->
            let previous = staff |> Map.tryFind member'.Id |> Option.bind employerOf
            let next = employerOf member'

            let index =
                if previous = next then
                    index.Value
                else
                    let without =
                        match previous with
                        | Some club -> index.Value |> Map.change club (Option.map (List.filter ((<>) member'.Id)))
                        | None -> index.Value

                    match next with
                    | Some club ->
                        without
                        |> Map.change club (fun ids ->
                            ids |> Option.defaultValue [] |> List.append [ member'.Id ] |> List.sort |> Some)
                    | None -> without

            staffIndex.AddOrUpdate(after, Lazy<_>.CreateFromValue index)
        | _ -> ()

        after

    // Holds ids, not players: an update that changes no affiliation (fitness, morale, experience) can hand the index on
    // to the map it produces, and the players are read from whichever map asks.
    let private playerIndex =
        System.Runtime.CompilerServices.ConditionalWeakTable<
            Map<PlayerId, Player>,
            Lazy<System.Collections.Generic.Dictionary<ClubId, PlayerId list>>
         >()

    let private affiliationsOf (players: Map<PlayerId, Player>) =
        playerIndex
            .GetValue(
                players,
                fun players ->
                    lazy
                        (players.Values
                         |> groupByClub Player.clubOf
                         |> Seq.map (fun (KeyValue(clubId, members)) -> clubId, members |> List.map _.Id)
                         |> dict
                         |> System.Collections.Generic.Dictionary)
            )
            .Value

    /// Declares that `after` holds the same players with the same affiliations as `before`, so the club index built for
    /// one serves the other. Only for updates that touch nothing but a player's condition, mood or record.
    let keepAffiliations (before: Map<PlayerId, Player>) (after: Map<PlayerId, Player>) : Map<PlayerId, Player> =
        if not (obj.ReferenceEquals(before, after)) then
            match playerIndex.TryGetValue before with
            | true, index -> playerIndex.AddOrUpdate(after, index)
            | false, _ -> ()

        after

    let getStaff (clubId: ClubId) (gs: GameState) : Staff list =
        match staffIndexOf gs.Staff |> Map.tryFind clubId with
        | Some ids -> ids |> List.choose gs.Staff.TryFind
        | None -> []

    /// The players whose affiliation names the club: its contracted players and its academy prospects, whether or not
    /// they are in its squad list (a loaned-out player is; a loaned-in one is not).
    let affiliatedPlayers (clubId: ClubId) (gs: GameState) : Player list =
        match (affiliationsOf gs.Players).TryGetValue clubId with
        | true, ids -> ids |> List.choose gs.Players.TryFind
        | _ -> []

    let headCoach (clubId: ClubId) (gs: GameState) : Staff option =
        getStaff clubId gs |> List.tryFind (fun s -> s.Role = HeadCoach)

    // Every club's upkeep asks for the free agents, several times a day, so they are kept per players map like the
    // indexes above instead of scanning the whole world on each request.
    let private freeAgentIndex =
        System.Runtime.CompilerServices.ConditionalWeakTable<Map<PlayerId, Player>, Lazy<Player list>>()

    let freeAgents (gs: GameState) : Player seq =
        freeAgentIndex
            .GetValue(
                gs.Players,
                fun players -> lazy (players.Values |> Seq.filter (fun p -> p.Affiliation = FreeAgent) |> List.ofSeq)
            )
            .Value
        :> Player seq

    let updatePlayer (p: Player) (gs: GameState) : GameState =
        { gs with
            Players = gs.Players |> Map.add p.Id p }

    /// The name of a current or retired player; retired players are no longer in the player map once archived.
    let playerName (gs: GameState) (pid: PlayerId) : string option =
        gs.Players
        |> Map.tryFind pid
        |> Option.map _.Name
        |> Option.orElseWith (fun () -> gs.FormerPlayers |> Map.tryFind pid |> Option.map _.Name)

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

    let private userPending (gs: GameState) =
        gs.Competitions
        |> Map.toSeq
        |> Seq.collect (fun (_, comp) -> comp.Fixtures |> Map.toSeq)
        |> Seq.filter (fun (_, f) -> MatchFixture.isPending f && isUserFixture gs f)
        |> Seq.sortBy (fun (_, f) -> f.ScheduledDate)

    let getUserNextFixture (gs: GameState) : (MatchId * MatchFixture) option = userPending gs |> Seq.tryHead

    /// The user's next match once `played` is behind him. Its result counts as pending until he records it.
    let getUserFixtureAfter (played: MatchId) (gs: GameState) : (MatchId * MatchFixture) option =
        userPending gs |> Seq.tryFind (fun (id, _) -> id <> played)

    let getLineup (clubId: ClubId) (gs: GameState) : Lineup option =
        match gs.Clubs |> Map.tryFind clubId, headCoach clubId gs with
        | Some club, Some _ -> club.TeamSheet
        | _ -> None

    /// A club with no head coach has nobody to pick a lineup, so the call changes nothing.
    let setLineup (clubId: ClubId) (lineup: Lineup option) (gs: GameState) : GameState =
        match gs.Clubs |> Map.tryFind clubId, headCoach clubId gs with
        | Some club, Some _ ->
            { gs with
                Clubs = gs.Clubs |> Map.add clubId { club with TeamSheet = lineup } }
        | _ -> gs

    let updateLineup (clubId: ClubId) (updater: Lineup option -> Lineup option) (gs: GameState) : GameState =
        let newLineupOpt = gs |> getLineup clubId |> updater
        setLineup clubId newLineupOpt gs

    /// The next id of each kind, with the state that has moved its counter past it.
    let nextMessageId (gs: GameState) : MessageId * GameState =
        MessageId gs.Ids.Message,
        { gs with
            Ids =
                { gs.Ids with
                    Message = gs.Ids.Message + 1 } }

    let nextNegotiationId (gs: GameState) : NegotiationId * GameState =
        NegotiationId gs.Ids.Negotiation,
        { gs with
            Ids =
                { gs.Ids with
                    Negotiation = gs.Ids.Negotiation + 1 } }

    let nextNewsId (gs: GameState) : NewsId * GameState =
        NewsId gs.Ids.News,
        { gs with
            Ids = { gs.Ids with News = gs.Ids.News + 1 } }

    let nextJobOfferId (gs: GameState) : JobOfferId * GameState =
        JobOfferId gs.Ids.JobOffer,
        { gs with
            Ids =
                { gs.Ids with
                    JobOffer = gs.Ids.JobOffer + 1 } }

    let nextSituationId (gs: GameState) : SituationId * GameState =
        SituationId gs.Ids.Situation,
        { gs with
            Ids =
                { gs.Ids with
                    Situation = gs.Ids.Situation + 1 } }

    /// Files the message under a fresh id and returns that id, for callers that must link to the message.
    let postInboxMessage (message: InboxMessage) (gs: GameState) : MessageId * GameState =
        let id, next = nextMessageId gs

        id,
        { next with
            Inbox = { message with Id = id } :: next.Inbox }

    let addInboxMessage (message: InboxMessage) (gs: GameState) : GameState = postInboxMessage message gs |> snd

    let markMessageAsRead (messageId: MessageId) (gs: GameState) : GameState =
        { gs with
            Inbox = markAsRead messageId gs.Inbox }

    let markMessageActionTaken (messageId: MessageId) (gs: GameState) : GameState =
        { gs with
            Inbox = markAsActionTaken messageId gs.Inbox }

    let unreadInboxCount (gs: GameState) : int = unreadCount gs.Inbox

    let pendingActionCount (gs: GameState) : int = pendingActionCount gs.Inbox
