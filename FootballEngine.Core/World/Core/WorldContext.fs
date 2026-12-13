namespace FootballEngine.World

open System
open System.Collections.Generic
open FootballEngine
open FootballEngine.Domain

/// The lookups every world system asks for many times a day, built once from one state. Each one is derived from the
/// immutable maps named here, so it stays exact for as long as the state still holds those maps.
type WorldIndex =
    {
        /// The players map the index was read from; a state holding another map needs its own index.
        IndexedPlayers: Map<PlayerId, Player>
        /// The clubs map the index was read from.
        IndexedClubs: Map<ClubId, Club>
        /// The competitions map the league index was read from.
        IndexedCompetitions: Map<CompetitionId, Competition>
        /// The players contracted to each club (its employer), by club, in player id order. Loaned-out players count for
        /// the owner, which pays and sells them; national teams have no contracts and no entry.
        SquadsByClub: IReadOnlyDictionary<ClubId, Player[]>
        /// League level and league size of the current season, by club. A club outside every league has no entry.
        LeagueIndex: Map<ClubId, int * int>
        /// Each club's place (1 the leader) in its league table this season, read only by the systems that need it.
        LeagueRanks: Lazy<Map<ClubId, int>>
        /// The weekly player wages each club pays, loan wage shares included.
        WageBills: Map<ClubId, Money>
        /// Every free agent, in player id order.
        FreeAgents: Player[]
    }

/// What every world system receives for one day: the rules it plays by, the day and its agenda, and the day's index.
/// The scheduler builds it once a day; no world system reads a global default.
type WorldContext =
    {
        /// The career's balance: the match rules and, in `Rules.World`, the world's.
        Rules: FootballEngine.Core.Match.BalanceConfig
        /// `Rules.World.Engine`, named because nearly every system reads it.
        Engine: WorldEngineConfig
        /// `Rules.World.Pulse`.
        Pulse: WorldPulseConfig
        Day: DateTime
        /// The agenda of `Day`: the calendar events that wake the world's systems.
        DayEvents: AgendaEvent list
        /// The club the user manages, if he holds a job; that club is never run by the AI.
        ManagedClub: ClubId option
        DayIndex: WorldIndex
    }

module WorldIndex =

    let private empty: Player[] = [||]

    let private squadsOf (players: Map<PlayerId, Player>) : IReadOnlyDictionary<ClubId, Player[]> =
        let grouped = Dictionary<ClubId, ResizeArray<Player>>()

        for player in players.Values do
            match player.Affiliation with
            | Contracted(clubId, _) ->
                match grouped.TryGetValue clubId with
                | true, members -> members.Add player
                | _ -> grouped[clubId] <- ResizeArray [ player ]
            | FreeAgent
            | YouthProspect _
            | Retired -> ()

        let squads = Dictionary<ClubId, Player[]>(grouped.Count)

        for KeyValue(clubId, members) in grouped do
            squads[clubId] <- members.ToArray()

        squads :> IReadOnlyDictionary<ClubId, Player[]>

    // One index per players and clubs pair: every phase of a day that leaves both maps untouched shares it, and a phase
    // that moves a player derives the next one once. The Lazy makes racing readers share one build.
    let private built =
        System.Runtime.CompilerServices.ConditionalWeakTable<
            Map<PlayerId, Player>,
            System.Runtime.CompilerServices.ConditionalWeakTable<Map<ClubId, Club>, Lazy<WorldIndex>>
         >()

    let private ranksOf (competitions: Map<CompetitionId, Competition>) (season: int) : Map<ClubId, int> =
        competitions.Values
        |> Seq.fold
            (fun ranks comp ->
                match comp.Type with
                | NationalLeague _ when comp.Season = season ->
                    Competition.rankedStandings comp
                    |> List.fold (fun (acc, place) (clubId, _) -> Map.add clubId place acc, place + 1) (ranks, 1)
                    |> fst
                | _ -> ranks)
            Map.empty

    let private build (gs: GameState) : WorldIndex =
        { IndexedPlayers = gs.Players
          IndexedClubs = gs.Clubs
          IndexedCompetitions = gs.Competitions
          SquadsByClub = squadsOf gs.Players
          LeagueIndex = FootballEngine.World.Economy.leagueIndex gs
          LeagueRanks = lazy (ranksOf gs.Competitions gs.Season)
          WageBills = FootballEngine.World.Economy.weeklyPlayerBills gs
          FreeAgents = GameState.freeAgents gs |> Seq.sortBy _.Id |> Array.ofSeq }

    /// The index of `gs`, built once per players and clubs instance.
    let ofState (gs: GameState) : WorldIndex =
        let byClubs =
            built.GetValue(
                gs.Players,
                fun _ -> System.Runtime.CompilerServices.ConditionalWeakTable<Map<ClubId, Club>, Lazy<WorldIndex>>()
            )

        let index = byClubs.GetValue(gs.Clubs, fun _ -> lazy (build gs)).Value

        // The league index also depends on the competitions, which the season roll replaces with both maps untouched.
        if obj.ReferenceEquals(index.IndexedCompetitions, gs.Competitions) then
            index
        else
            { index with
                IndexedCompetitions = gs.Competitions
                LeagueIndex = FootballEngine.World.Economy.leagueIndex gs
                LeagueRanks = lazy (ranksOf gs.Competitions gs.Season) }

    /// The context's index when `gs` still holds the maps it was built from, else the index of `gs`.
    let current (ctx: WorldContext) (gs: GameState) : WorldIndex =
        if
            obj.ReferenceEquals(ctx.DayIndex.IndexedPlayers, gs.Players)
            && obj.ReferenceEquals(ctx.DayIndex.IndexedClubs, gs.Clubs)
            && obj.ReferenceEquals(ctx.DayIndex.IndexedCompetitions, gs.Competitions)
        then
            ctx.DayIndex
        else
            ofState gs

    /// The contracted players of `clubId`.
    let squad (index: WorldIndex) (clubId: ClubId) : Player[] =
        match index.SquadsByClub.TryGetValue clubId with
        | true, players -> players
        | _ -> empty

    /// The league level of `clubId`; a club outside every league reads as the lowest possible level.
    let leagueLevel (index: WorldIndex) (clubId: ClubId) : int =
        match index.LeagueIndex.TryFind clubId with
        | Some(level, _) -> level
        | None -> Int32.MaxValue

    let weeklyWages (index: WorldIndex) (clubId: ClubId) : Money =
        index.WageBills |> Map.tryFind clubId |> Option.defaultValue Money.zero

module WorldContext =

    /// The day's context for `gs`, whose CurrentDate is the day being run.
    let create (balance: FootballEngine.Core.Match.BalanceConfig) (today: AgendaEvent list) (gs: GameState) =
        { Rules = balance
          Engine = balance.World.Engine
          Pulse = balance.World.Pulse
          Day = gs.CurrentDate
          DayEvents = today
          ManagedClub = GameState.managedClub gs
          DayIndex = WorldIndex.ofState gs }

    /// A context for work outside the daily loop (the season roll, a command): it has no agenda.
    let outsideDay (balance: FootballEngine.Core.Match.BalanceConfig) (gs: GameState) = create balance [] gs

    /// The same context moved onto a later state of the same day: the agenda stays, the index follows the state.
    let refresh (ctx: WorldContext) (gs: GameState) =
        { ctx with
            Day = gs.CurrentDate
            ManagedClub = GameState.managedClub gs
            DayIndex = WorldIndex.current ctx gs }
