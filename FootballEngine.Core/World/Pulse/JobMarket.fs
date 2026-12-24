namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.Domain.LineupOps

/// How much a board wants the user's manager, and what about him it wants.
type ManagerDraw =
    {
        /// Boards are asked in this order, the highest first.
        Weight: float
        /// What his fame does to the plain interest of the club: 1 for a manager known for nothing.
        Fame: float
        /// The trait that draws the club most, when one does.
        Because: ManagerTrait option
    }

/// Offers for the unemployed user. They come from boards that are already losing patience with their own coach,
/// so every offer has a cause in the world: a club in crisis whose standing the user can reach.
module JobMarket =

    // However badly his fame sits with a club, a board that needs a coach still looks at him.
    let private leastFame = 0.1

    /// A board in crisis wants a coach more than one that is only unhappy, and what the manager is known for makes each
    /// kind of club want him more or less: one in trouble, one above his standing, one in another country.
    let draw (character: ManagerCharacterConfig) (config: WorldPulseConfig) (gs: GameState) (club: Club) : ManagerDraw =
        let crisis = club.BoardConfidence < config.BoardWarningThreshold

        let channels =
            [ if crisis then
                  TraitChannel.CrisisOffers
              if club.Reputation > ManagerStanding.at character gs club then
                  TraitChannel.GiantOffers
              if ManagerStanding.home gs <> Some club.Nationality then
                  TraitChannel.OffersAbroad ]

        let fame =
            1.0
            + (channels |> List.sumBy (fun channel -> ManagerTraits.pull character channel gs))
            |> max leastFame

        let because =
            character.TraitEffects
            |> List.filter (fun e ->
                e.Value > 0.0
                && List.contains e.Channel channels
                && ManagerTraits.has gs e.Trait)
            |> function
                | [] -> None
                | drawn -> drawn |> List.maxBy _.Value |> (fun e -> Some e.Trait)

        let need =
            1.0
            + (if crisis then 1.0 else 0.0)
            + (100.0 - float club.BoardConfidence) / 100.0

        { Weight = need * fame
          Fame = fame
          Because = because }

    let private isActive (date: DateTime) (offer: JobOffer) = offer.Expires.Date >= date.Date

    let activeOffers (date: DateTime) (gs: GameState) : JobOffer list =
        gs.JobOffers |> List.filter (isActive date)

    let private leagueClubs (gs: GameState) : Set<ClubId> =
        gs.Competitions.Values
        |> Seq.collect (fun c ->
            match c.Type with
            | NationalLeague _ -> c.ClubIds
            | _ -> [])
        |> Set.ofSeq

    /// A board that sacked the user this past year will not take him back; afterwards the slate is clean.
    let private recentlyDismissedBy (date: DateTime) (gs: GameState) : Set<ClubId> =
        gs.CareerHistory
        |> List.choose (function
            | ManagerCareerEvent.ManagerDismissed(on, club, _) when on > date.AddYears -1 -> Some club
            | _ -> None)
        |> Set.ofList

    let private salaryAt (clubId: ClubId) (gs: GameState) : Money =
        GameState.headCoach clubId gs
        |> Option.bind _.Contract
        |> Option.map _.Salary
        |> Option.defaultValue 50_000m<eur>

    let private inReach (character: ManagerCharacterConfig) (config: WorldPulseConfig) (gs: GameState) (club: Club) =
        club.Reputation
        <= ManagerStanding.at character gs club + config.JobReputationReach

    /// The boards in crisis he can reach, the ones that want him most first; with none, the other clubs in reach; with
    /// none at all, the most modest ones, so an unemployed career is never a dead end. Reach is his standing in the
    /// club's own country.
    let private candidates
        (character: ManagerCharacterConfig)
        (config: WorldPulseConfig)
        (date: DateTime)
        (gs: GameState)
        : Club list =
        let excluded =
            recentlyDismissedBy date gs
            |> Set.union (gs.JobOffers |> List.map _.ClubId |> Set.ofList)

        // National squads take offers on the same reputation rule as clubs; their reputation is the mean of their best players.
        let nationalSquads =
            gs.Clubs.Values
            |> Seq.filter (fun club -> Club.isNationalTeam club && NationalSquad.plays gs club)

        let open' =
            Seq.append (leagueClubs gs |> Seq.choose gs.Clubs.TryFind) nationalSquads
            |> Seq.filter (fun club -> not (excluded.Contains club.Id) && (GameState.headCoach club.Id gs).IsSome)
            |> List.ofSeq

        let reachable =
            open'
            |> List.filter (inReach character config gs)
            |> List.sortBy (fun club ->
                -(draw character config gs club).Weight, club.BoardConfidence, -club.Reputation, club.Id)

        let crisis =
            reachable
            |> List.filter (fun club -> club.BoardConfidence < config.BoardWarningThreshold)

        if not crisis.IsEmpty then
            crisis
        elif not reachable.IsEmpty then
            reachable
        else
            open' |> List.sortBy (fun club -> club.Reputation, club.Id)

    /// The league clubs of each country and how many of them his standing there reaches.
    let reachByCountry
        (character: ManagerCharacterConfig)
        (config: WorldPulseConfig)
        (gs: GameState)
        : (CountryCode * struct (int * int)) list =
        leagueClubs gs
        |> Seq.choose gs.Clubs.TryFind
        |> Seq.groupBy _.Nationality
        |> Seq.map (fun (country, clubs) ->
            let clubs = List.ofSeq clubs
            country, struct ((clubs |> List.filter (inReach character config gs)).Length, clubs.Length))
        |> List.ofSeq

    let private offerMessage (date: DateTime) (club: Club) (gs: GameState) =
        GameState.addInboxMessage
            (Inbox.create date (InboxContent.JobOffer club.Id) InboxMessageCategory.BoardUpdate false)
            gs

    /// The user stayed: an approach he turned down or let run out is a moment of his project.
    let private stayed (date: DateTime) (offer: JobOffer) (gs: GameState) : GameState =
        match gs.Chronicle.Project, gs.Clubs |> Map.tryFind offer.ClubId with
        | Some project, Some suitor when offer.Approach ->
            let m =
                { Date = date
                  Season = gs.Season
                  Club = project.Club
                  Kind = MomentKind.Stayed(suitor.Id, suitor.Name) }

            { gs with
                Chronicle =
                    { gs.Chronicle with
                        Project =
                            Some
                                { project with
                                    Moments = m :: project.Moments } } }
        | _ -> gs

    /// Daily. Expired offers drop; new ones arrive weekly, or at once whenever the user has none to consider. A user with
    /// a club keeps only the approaches of bigger clubs, and one that runs out unanswered is a moment he stayed.
    let refresh
        (character: ManagerCharacterConfig)
        (config: WorldPulseConfig)
        (weekly: bool)
        (date: DateTime)
        (gs: GameState)
        : GameState =
        match GameState.managedClub gs with
        | Some _ when gs.JobOffers.IsEmpty -> gs
        | Some _ ->
            let alive, gone =
                gs.JobOffers
                |> List.partition (fun offer -> offer.Approach && isActive date offer)

            if gone.IsEmpty then
                gs
            else
                gone
                |> List.fold (fun state offer -> stayed date offer state) { gs with JobOffers = alive }
        | None ->
            let alive =
                activeOffers date gs
                |> List.filter (fun offer -> (GameState.headCoach offer.ClubId gs).IsSome)

            let gs = { gs with JobOffers = alive }

            if not (weekly || alive.IsEmpty) then
                gs
            else
                let room = min config.JobOffersPerWeek (config.MaxJobOffers - alive.Length)

                candidates character config date gs
                |> List.truncate (max 0 room)
                |> List.fold
                    (fun (state: GameState) club ->
                        let offerId, state = GameState.nextJobOfferId state

                        let offer =
                            { Id = offerId
                              ClubId = club.Id
                              Offered = date
                              Expires = date.AddDays(float config.JobOfferDays)
                              Salary = salaryAt club.Id state
                              ContractYears = config.JobContractYears
                              Approach = false
                              Because = (draw character config state club).Because }

                        { state with
                            JobOffers = state.JobOffers @ [ offer ] }
                        |> offerMessage date club)
                    gs

    let decline (offerId: JobOfferId) (gs: GameState) : GameState =
        let declined = gs.JobOffers |> List.filter (fun offer -> offer.Id = offerId)

        let gs =
            { gs with
                JobOffers = gs.JobOffers |> List.filter (fun offer -> offer.Id <> offerId) }

        declined |> List.fold (fun state offer -> stayed gs.CurrentDate offer state) gs

    /// The club's head coaches leave so the user is the only one; his lineup is rebuilt for the new squad.
    let accept
        (config: WorldPulseConfig)
        (date: DateTime)
        (offerId: JobOfferId)
        (gs: GameState)
        : Result<GameState, string> =
        let offer = gs.JobOffers |> List.tryFind (fun o -> o.Id = offerId)

        // Taking a bigger club's approach means leaving the current one first.
        let gs =
            match GameState.managedClub gs, offer with
            | Some _, Some approach when approach.Approach && isActive date approach ->
                Career.resign date gs.UserStaffId gs
            | _ -> gs

        match GameState.managedClub gs, offer, GameState.userManager gs with
        | Some _, _, _ -> Error "The manager already has a club"
        | None, None, _ -> Error "The job offer does not exist"
        | None, Some offer, _ when not (isActive date offer) -> Error "The job offer has expired"
        | None, _, None -> Error "The user manager does not exist"
        | None, Some offer, Some manager ->
            match Map.tryFind offer.ClubId gs.Clubs with
            | None -> Error "The club does not exist"
            | Some club ->
                let incumbents =
                    GameState.getStaff club.Id gs |> List.filter (fun s -> s.Role = HeadCoach)

                let matches = Pressure.matchesInCharge date club gs

                let cleared =
                    incumbents
                    |> List.fold
                        (fun (state: GameState) coach ->
                            GameState.updateStaff
                                { coach with
                                    Contract = None
                                    Status = StaffStatus.Unemployed }
                                state)
                        gs

                let unemployedManager =
                    { manager with
                        Contract = None
                        Status = StaffStatus.Unemployed }

                let cleared = GameState.updateStaff unemployedManager cleared

                Career.hire date manager.Id club.Id offer.Salary (date.Year + offer.ContractYears) cleared
                |> Result.map (fun hired ->
                    let squad = club.Squad |> List.choose hired.Players.TryFind

                    let formation =
                        manager.Attributes.Coaching.PreferredFormation
                        |> Option.defaultValue (bestFormation squad)

                    let coach =
                        let current = hired.Staff |> Map.tryFind manager.Id |> Option.defaultValue manager
                        { current with Role = HeadCoach }

                    let incumbentIds = incumbents |> List.map _.Id |> Set.ofList

                    let club =
                        { club with
                            TeamSheet = Some(autoLineup coach.Mind.Philosophy None squad formation)
                            ManagerSince = Some date
                            BoardConfidence = config.HoneymoonConfidence
                            StaffIds = (club.StaffIds |> List.filter (incumbentIds.Contains >> not)) @ [ manager.Id ] }

                    let state =
                        { hired with
                            Staff = GameState.addStaff coach hired.Staff
                            Clubs = hired.Clubs |> Map.add club.Id club
                            UserClubId = club.Id
                            CallUpWord = Map.empty
                            JobOffers = [] }

                    // A squad plays only inside the windows, so the new coach is told when his matches fall.
                    let state =
                        if club.Kind = ClubKind.Professional then
                            state
                        else
                            GameState.addInboxMessage
                                (Inbox.create
                                    date
                                    (InboxContent.NationalSquad club.Id)
                                    InboxMessageCategory.BoardUpdate
                                    false)
                                state

                    let scope = NewsDesk.classifyScope state [ club.Id ]

                    let news: NewsCandidate list =
                        [ for incumbent in incumbents |> List.truncate 1 do
                              yield
                                  NewsKind.ManagerSacked(club.Id, incumbent.Id, matches),
                                  NewsImportance.Notable,
                                  scope,
                                  [ club.Id ],
                                  []
                          yield
                              NewsKind.ManagerAppointed(club.Id, manager.Id),
                              NewsImportance.Headline,
                              scope,
                              [ club.Id ],
                              [] ]

                    NewsDesk.publish config date news state)
