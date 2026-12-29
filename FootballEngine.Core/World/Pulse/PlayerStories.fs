namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain

/// The private lives of players: grievances that build up week by week, milestones, breakouts and retirement.
module PlayerStories =

    /// `importance` is (user club, anyone else): the user cares more about his own squad.
    let private candidate
        (gs: GameState)
        (kind: NewsKind)
        (importance: NewsImportance * NewsImportance)
        (clubs: ClubId list)
        (players: PlayerId list)
        : NewsCandidate =
        let level =
            if List.contains gs.UserClubId clubs then
                fst importance
            else
                snd importance

        kind, level, NewsDesk.classifyScope gs clubs, clubs, players

    let private squadOf (clubId: ClubId) (gs: GameState) : Player list =
        gs.Clubs
        |> Map.tryFind clubId
        |> Option.map (fun club -> club.Squad |> List.choose gs.Players.TryFind)
        |> Option.defaultValue []

    /// Skill then id, so equal-skill players rank the same on every run.
    // Compared field by field: a tuple key goes through generic comparison, and this sort runs for every club every week.
    let bySkill (players: Player list) : Player list =
        players
        |> List.sortWith (fun a b ->
            match compare b.CurrentSkill a.CurrentSkill with
            | 0 -> compare (int a.Id) (int b.Id)
            | order -> order)

    /// Whole months until the contract lapses. Contracts end at the season roll that follows `ExpiryYear`
    /// (SeasonPhase frees players with ExpiryYear <= Season on 1 July of the next year).
    let monthsLeft (date: DateTime) (contract: ContractInfo) : int =
        let expiry = DateTime(contract.ExpiryYear + 1, 7, 1)
        (expiry.Year - date.Year) * 12 + (expiry.Month - date.Month)

    /// Rank is taken over the whole contracted squad so an injured star is still the club's star.
    /// The players the coach's best eleven holds in the formation the club plays, fatigue aside, and the club's
    /// RegularStarRank best players (one keeper among them), who expect to play wherever the system puts them. A fourth
    /// striker or a wing-back in a system without wing-backs is a squad player, not a regular frozen out: counting
    /// the club's eleven best by skill made the league's most common story a transfer request. Without a team sheet
    /// the eleven best by skill stand in.
    let private regularIds (config: WorldPulseConfig) (gs: GameState) (clubId: ClubId) (squad: Player list) =
        let contracted = squad |> List.filter (fun p -> (Player.contractOf p).IsSome)
        let ranked = contracted |> bySkill

        match GameState.getLineup clubId gs with
        | Some lineup ->
            let keepers, outfield = ranked |> List.partition (fun p -> p.Position = GK)

            let stars =
                (keepers |> List.truncate 1) @ outfield
                |> bySkill
                |> List.truncate config.RegularStarRank
                |> List.map _.Id

            LineupOps.matchSlots (fun p -> float p.CurrentSkill) lineup.Formation contracted
            |> List.choose _.PlayerId
            |> List.append stars
            |> Set.ofList
        | None -> ranked |> List.truncate config.RegularStarterRank |> List.map _.Id |> Set.ofList

    let isRegular (config: WorldPulseConfig) (gs: GameState) (player: Player) : bool =
        match Player.clubOf player with
        | Some clubId -> regularIds config gs clubId (squadOf clubId gs) |> Set.contains player.Id
        | None -> false

    // ---- weekly unrest -----------------------------------------------------------------------------------------

    /// A negotiation counts as interest only while it can still end in a move.
    let private liveInterest (date: DateTime) (gs: GameState) : Set<PlayerId> =
        gs.PendingNegotiations
        |> Map.values
        |> Seq.filter (fun n ->
            n.Deadline.Date >= date.Date
            && match n.Stage with
               | NegotiationStage.RejectedByClub _
               | NegotiationStage.RejectedByPlayer _
               | NegotiationStage.Collapsed _ -> false
               | _ -> true)
        |> Seq.map _.PlayerId
        |> Set.ofSeq

    let private notify date content category (gs: GameState) =
        GameState.addInboxMessage (Inbox.create date content category false) gs

    /// Contract stand-offs outrank interest because the player can walk for nothing; interest outranks minutes
    /// because it is the more urgent of the two for the user.
    let private causeOf
        (config: WorldPulseConfig)
        (date: DateTime)
        (interest: Set<PlayerId>)
        (regular: bool)
        (benchWeeks: int)
        (p: Player)
        : UnrestReason option =
        let contractStalled =
            regular
            && Player.contractOf p
               |> Option.exists (fun c -> monthsLeft date c <= config.ContractWarningMonths)

        let interested =
            regular
            && p.Mood.Unrest = Some UnrestReason.BiggerClubInterest
            && interest.Contains p.Id

        let benched =
            regular && p.Status = Available && benchWeeks >= config.UnrestBenchWeeks

        if contractStalled then Some UnrestReason.ContractStalled
        elif interested then Some UnrestReason.BiggerClubInterest
        elif benched then Some UnrestReason.LackOfMinutes
        else None

    type private Review =
        { Player: Player
          News: (NewsKind * (NewsImportance * NewsImportance)) list
          Mails: (InboxContent * InboxMessageCategory) list }

    let private reviewPlayer
        (config: WorldPulseConfig)
        (date: DateTime)
        (interest: Set<PlayerId>)
        (clubId: ClubId)
        (regulars: Set<PlayerId>)
        (eleven: Set<PlayerId> option)
        (p: Player)
        : Review =
        let regular = regulars.Contains p.Id

        let benchWeeks =
            match eleven with
            // Without a lineup there is no evidence either way, so the count is left alone.
            | None -> p.Mood.BenchWeeks
            | Some starters when starters.Contains p.Id -> 0
            | Some _ ->
                if regular && p.Status = Available then
                    p.Mood.BenchWeeks + 1
                else
                    0

        let cause = causeOf config date interest regular benchWeeks p
        let weeks = if cause.IsSome then p.Mood.UnrestWeeks + 1 else 0
        let request = cause.IsSome && weeks = config.TransferRequestWeeks

        let shiftedMood =
            match cause with
            | Some reason -> PlayerMood.shift date (MoraleCause.Unrest reason) -config.UnrestMoralePerWeek p.Mood
            | None -> p.Mood

        let updated =
            { p with
                Mood =
                    { shiftedMood with
                        BenchWeeks = benchWeeks
                        Unrest = cause
                        UnrestWeeks = weeks
                        TransferListed =
                            p.Mood.ClubListed
                            || match cause with
                               | None -> false
                               | Some _ -> p.Mood.TransferListed || request } }

        // Announced when the contract grievance begins, not every week it lasts.
        let contractMonths =
            match cause, Player.contractOf p with
            | Some UnrestReason.ContractStalled, Some contract when p.Mood.Unrest <> cause ->
                Some(max 0 (monthsLeft date contract))
            | _ -> None

        { Player = updated
          News =
            [ match contractMonths with
              | Some months ->
                  yield
                      NewsKind.ContractRunningOut(p.Id, clubId, months), (NewsImportance.Notable, NewsImportance.Minor)
              | None -> ()
              match cause with
              | Some reason when request ->
                  yield NewsKind.TransferRequest(p.Id, clubId, reason), (NewsImportance.Major, NewsImportance.Notable)
              | _ -> () ]
          Mails =
            [ if contractMonths.IsSome then
                  yield InboxContent.ContractRunningOut p.Id, InboxMessageCategory.Contract
              if request then
                  yield InboxContent.TransferRequest p.Id, InboxMessageCategory.Transfer ] }

    let private reviewClub
        (config: WorldPulseConfig)
        (date: DateTime)
        (interest: Set<PlayerId>)
        (clubId: ClubId)
        (state: GameState, news: NewsCandidate list)
        : GameState * NewsCandidate list =
        let squad =
            squadOf clubId state |> List.filter (fun p -> (Player.contractOf p).IsSome)

        let regulars = regularIds config state clubId squad

        let eleven =
            GameState.getLineup clubId state
            |> Option.map (fun lineup -> lineup.Slots |> List.choose _.PlayerId |> Set.ofList)

        ((state, news), squad)
        ||> List.fold (fun (st, acc) p ->
            let review = reviewPlayer config date interest clubId regulars eleven p

            let st =
                if review.Player <> p then
                    { st with
                        Players = Map.add p.Id review.Player st.Players }
                else
                    st

            let st =
                if clubId = st.UserClubId then
                    (st, review.Mails)
                    ||> List.fold (fun s (content, category) -> notify date content category s)
                else
                    st

            st,
            acc
            @ (review.News
               |> List.map (fun (kind, importance) -> candidate st kind importance [ clubId ] [ p.Id ])))

    /// Whoever has left their club (free agent, retired, promoted to a prospect) carries no grievance with them.
    let private clearStale (gs: GameState) : GameState =
        let stale =
            gs.Players
            |> Map.filter (fun _ p ->
                (Player.contractOf p).IsNone
                && (p.Mood.Unrest.IsSome
                    || p.Mood.UnrestWeeks > 0
                    || p.Mood.BenchWeeks > 0
                    || p.Mood.TransferListed
                    || p.Mood.ClubListed))

        { gs with
            Players =
                (gs.Players, stale)
                ||> Map.fold (fun players id p ->
                    Map.add
                        id
                        { p with
                            Mood =
                                { p.Mood with
                                    Unrest = None
                                    UnrestWeeks = 0
                                    BenchWeeks = 0
                                    TransferListed = false
                                    ClubListed = false } }
                        players) }

    // ---- breakout ----------------------------------------------------------------------------------------------

    /// After a breakout the baseline moves up, so the same youngster needs another full `BreakoutGain` to be
    /// announced again: once per jump instead of every week the gain stays above the line.
    let breakouts (config: WorldPulseConfig) (date: DateTime) (gs: GameState) : GameState * NewsCandidate list =
        ((gs, []), gs.Players |> Map.toList)
        ||> List.fold (fun (state, news) (_, p) ->
            match Player.clubOf p with
            | Some clubId when
                Player.age date p < config.BreakoutMaxAge
                && p.CurrentSkill - p.SeasonStartSkill >= config.BreakoutGain
                ->
                { state with
                    Players =
                        Map.add
                            p.Id
                            { p with
                                SeasonStartSkill = p.CurrentSkill }
                            state.Players },
                news
                @ [ candidate
                        state
                        (NewsKind.Breakout(p.Id, clubId))
                        (NewsImportance.Major, NewsImportance.Notable)
                        [ clubId ]
                        [ p.Id ] ]
            | _ -> state, news)

    /// Weekly pass: unrest accrues, requests are made, breakouts are noticed.
    let weekly (config: WorldPulseConfig) (date: DateTime) (gs: GameState) : GameState * NewsCandidate list =
        let interest = liveInterest date gs

        let reviewed, unrestNews =
            ((gs, []),
             gs.Clubs
             |> Map.filter (fun _ club -> club.Kind = ClubKind.Professional)
             |> Map.toList
             |> List.map fst)
            ||> List.fold (fun acc clubId -> reviewClub config date interest clubId acc)

        let reviewed, breakoutNews = reviewed |> clearStale |> breakouts config date
        reviewed, unrestNews @ breakoutNews

    // ---- milestones --------------------------------------------------------------------------------------------

    /// Drains the appearance queue written where the experience counters change, so every appearance is seen
    /// exactly once and milestones never depend on when the pulse happens to run.
    let milestones (config: WorldPulseConfig) (date: DateTime) (gs: GameState) : GameState * NewsCandidate list =
        match gs.PulseQueues.Appearances with
        | [] -> gs, []
        | queue ->
            let news =
                queue
                |> List.rev
                |> List.collect (fun a ->
                    match gs.Players |> Map.tryFind a.Player with
                    | None -> []
                    | Some p ->
                        let clubs = Player.clubOf p |> Option.toList

                        let make kind =
                            candidate gs kind (NewsImportance.Notable, NewsImportance.Minor) clubs [ p.Id ]

                        [ if a.Matches = 1 && Player.age date p <= config.DebutMaxAge then
                              yield make (NewsKind.Milestone(p.Id, MilestoneKind.Debut, 1))
                          if List.contains a.Matches config.AppearanceMilestones then
                              yield make (NewsKind.Milestone(p.Id, MilestoneKind.Appearances, a.Matches))
                          // Crossing, not equality: a brace taking a player from 49 to 51 still reaches 50.
                          for goals in config.GoalMilestones do
                              if a.GoalsAfter - a.GoalsInMatch < goals && goals <= a.GoalsAfter then
                                  yield make (NewsKind.Milestone(p.Id, MilestoneKind.Goals, goals)) ])

            { gs with
                PulseQueues = { gs.PulseQueues with Appearances = [] } },
            news

    /// An injury ends on the day it was set to: the player is available from then on. His return is news when he is
    /// among the InjuryReturnTopRank best of the user's club, or the InjuryReturnRivalTopRank best of another club the
    /// user follows. Injuries used to last until the roll.
    let injuryReturns (config: WorldPulseConfig) (date: DateTime) (gs: GameState) : GameState * NewsCandidate list =
        let healed =
            gs.Players
            |> Map.values
            |> Seq.filter (fun p ->
                match p.Status with
                | Injured(_, until) -> until.Date <= date.Date
                | _ -> false)
            |> Seq.map _.Id
            |> Set.ofSeq

        if healed.IsEmpty then
            gs, []
        else
            let news =
                healed
                |> Seq.choose (fun id ->
                    match gs.Players |> Map.tryFind id |> Option.bind Player.clubOf with
                    | Some clubId when NewsDesk.classifyScope gs [ clubId ] <> NewsScope.World ->
                        let top =
                            squadOf clubId gs
                            |> List.filter (fun q -> (Player.contractOf q).IsSome)
                            |> bySkill
                            |> List.truncate (
                                if GameState.managedClub gs = Some clubId then
                                    config.InjuryReturnTopRank
                                else
                                    config.InjuryReturnRivalTopRank
                            )

                        if top |> List.exists (fun q -> q.Id = id) then
                            Some(
                                NewsKind.InjuryReturn(id, clubId),
                                NewsImportance.Notable,
                                NewsDesk.classifyScope gs [ clubId ],
                                [ clubId ],
                                [ id ]
                            )
                        else
                            None
                    | _ -> None)
                |> List.ofSeq

            let healedGs =
                { gs with
                    Players =
                        // Only the healed are rewritten; mapping the whole world daily rebuilt every player.
                        healed
                        |> Set.fold
                            (fun players id ->
                                match Map.tryFind id players with
                                | Some p -> Map.add id { p with Status = Available } players
                                | None -> players)
                            gs.Players }

            healedGs, news

    // ---- season roll -------------------------------------------------------------------------------------------

    let private median (skills: int list) : int =
        match List.sort skills with
        | [] -> 0
        | sorted -> sorted[sorted.Length / 2]

    /// Runs on the freshly rolled state: breakouts first (they need last season's baseline, and the season's
    /// bulk training has just landed), then retirements, then the baseline moves to the new season.
    /// `previous` is the state before the roll, which still knows each player's club before contracts lapsed.
    let seasonRoll (config: WorldPulseConfig) (previous: GameState) (next: GameState) : GameState =
        let date = next.CurrentDate
        let gs, breakoutNews = breakouts config date next

        let clubMedians =
            previous.Clubs
            |> Map.map (fun _ club ->
                club.Squad
                |> List.choose gs.Players.TryFind
                |> List.map _.CurrentSkill
                |> median)

        // Free agents have no club to be measured against, so the whole employed world is their yardstick.
        let worldMedian =
            previous.Clubs
            |> Map.values
            |> Seq.collect _.Squad
            |> Seq.choose gs.Players.TryFind
            |> Seq.map _.CurrentSkill
            |> List.ofSeq
            |> median

        let topOfClub clubId =
            previous.Clubs
            |> Map.tryFind clubId
            |> Option.map (fun club ->
                club.Squad
                |> List.choose gs.Players.TryFind
                |> bySkill
                |> List.truncate config.StarSaleTopRank
                |> List.map _.Id
                |> Set.ofList)
            |> Option.defaultValue Set.empty

        let retirees =
            gs.Players
            |> Map.values
            |> Seq.filter (fun p -> p.Affiliation <> Retired)
            |> Seq.choose (fun p ->
                let age = Player.age date p

                let formerClub =
                    previous.Players
                    |> Map.tryFind p.Id
                    |> Option.bind Player.clubOf
                    |> Option.orElse (Player.clubOf p)

                let reference =
                    formerClub |> Option.bind clubMedians.TryFind |> Option.defaultValue worldMedian

                let voluntaryRetire =
                    p.Position <> GK
                    && age >= config.RetireMinAge + 2
                    && PulseRandom.roll (PulseRandom.seedFor gs.ExecutionSeed date "retire-veteran" (int p.Id)) < float (
                                                                                                                      age
                                                                                                                      - config.RetireMinAge
                                                                                                                      - 1
                                                                                                                  )
                                                                                                                  * 0.12

                if
                    age >= config.RetireHardAge
                    || (age >= config.RetireMinAge && p.CurrentSkill < reference)
                    || voluntaryRetire
                then
                    Some(p, age, formerClub)
                else
                    None)
            |> List.ofSeq

        let retiredIds = retirees |> List.map (fun (p, _, _) -> p.Id) |> Set.ofList

        let retiredState =
            (gs, retirees)
            ||> List.fold (fun state (p, _, _) ->
                let retired = Roster.retire p.Id state

                { retired with
                    Players =
                        retired.Players
                        |> Map.change
                            p.Id
                            (Option.map (fun row ->
                                { row with
                                    Mood =
                                        { row.Mood with
                                            Unrest = None
                                            UnrestWeeks = 0
                                            BenchWeeks = 0
                                            TransferListed = false
                                            ClubListed = false } })) })

        let affectedClubs =
            retirees
            |> List.choose (fun (_, _, club) -> club)
            |> List.append (
                gs.Clubs
                |> Map.toList
                |> List.filter (fun (_, club) -> club.Squad |> List.exists retiredIds.Contains)
                |> List.map fst
            )
            |> List.distinct

        let withoutRetirees =
            { retiredState with
                // A retired player must not be signed through a negotiation that was already open.
                PendingNegotiations =
                    gs.PendingNegotiations
                    |> Map.filter (fun _ n -> not (retiredIds.Contains n.PlayerId)) }

        // A lineup with a hole is unplayable (and the user's tactics must survive), so the vacated slots take the
        // best remaining squad players not already in it, each near his own position; only a squad with no one left
        // leaves a slot empty.
        let relined =
            (withoutRetirees, affectedClubs)
            ||> List.fold (fun state clubId ->
                let squad =
                    squadOf clubId state
                    |> List.filter (fun p -> p.Affiliation <> Retired && p.Status = Available)

                GameState.updateLineup
                    clubId
                    (Option.map (fun lineup ->
                        let slots =
                            lineup.Slots
                            |> List.map (fun slot ->
                                if slot.PlayerId |> Option.exists retiredIds.Contains then
                                    { slot with PlayerId = None }
                                else
                                    slot)

                        let filled = LineupOps.fillOpen squad slots

                        { lineup with Slots = filled }))
                    state)

        let announced =
            (relined, retirees)
            ||> List.fold (fun state (p, age, club) ->
                if club = Some state.UserClubId then
                    GameState.addInboxMessage
                        (Inbox.create date (InboxContent.Retirement(p.Id, age)) InboxMessageCategory.Contract false)
                        state
                else
                    state)

        let retirementNews =
            retirees
            |> List.map (fun (p, age, club) ->
                let importance =
                    match club with
                    | Some c when (topOfClub c).Contains p.Id -> NewsImportance.Notable
                    | _ -> NewsImportance.Minor

                candidate
                    announced
                    (NewsKind.Retirement(p.Id, age))
                    (NewsImportance.Major, importance)
                    (club |> Option.toList)
                    [ p.Id ])

        // The first eleven of a club that refused its new terms (unrest, or a request to leave) is news when he leaves
        // free: the top three of a club, since their going is what the club's own fans will notice.
        let leftOnFreeNews =
            previous.Clubs
            |> Map.toList
            |> List.collect (fun (clubId, club) ->
                club.Squad
                |> List.choose previous.Players.TryFind
                |> bySkill
                |> List.truncate 3
                |> List.filter (fun p ->
                    (p.Mood.Unrest.IsSome || p.Mood.TransferListed)
                    && (gs.Players
                        |> Map.tryFind p.Id
                        |> Option.exists (fun n -> n.Affiliation = FreeAgent)))
                |> List.map (fun p ->
                    candidate
                        announced
                        (NewsKind.LeftOnFree(p.Id, clubId))
                        (NewsImportance.Notable, NewsImportance.Minor)
                        [ clubId ]
                        [ p.Id ]))

        // New season, new baseline: gains are measured within a season.
        let rebased =
            { announced with
                Players =
                    announced.Players
                    |> Map.map (fun _ p ->
                        if p.SeasonStartSkill = p.CurrentSkill then
                            p
                        else
                            { p with
                                SeasonStartSkill = p.CurrentSkill }) }

        NewsDesk.publishSeason config date (breakoutNews @ retirementNews @ leftOnFreeNews) rebased
