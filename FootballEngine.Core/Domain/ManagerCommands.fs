namespace FootballEngine.Domain

open FootballEngine

/// One-click bulk rules for the squad list.
type TrainingRule =
    | U21Develop
    | RestTired
    | RestStarters
    | AllPerform

/// Everything the user decides as manager. A screen sends one of these and shows the result; it never edits the career.
type ManagerCommand =
    | Transfer of TransferCommand
    | SetTrainingPlan of PlayerId * IndividualPlan
    | SetTeamEmphasis of TeamEmphasis
    | ApplyTrainingRule of TrainingRule
    | ToggleShortlist of PlayerId
    | AssignScouting of player: PlayerId * scout: StaffId * days: int
    | SetLineup of Lineup option
    | BuildStadium of StadiumWork
    | RenewContract of PlayerId
    | SetAcademySchool of AcademySchool
    | PromoteProspect of PlayerId
    | ReleaseProspect of PlayerId
    /// To the best club that would play him; the manager decides that he goes, the market where.
    | LendPlayer of PlayerId
    /// The national coach's word on a player: named, left at home, or None to go by form again.
    | SetCallUp of PlayerId * bool option
    /// New terms for a player whose release clause another club is paying.
    | KeepPlayer of NegotiationId
    | MarkMessageRead of MessageId
    | MarkMessageActionTaken of MessageId

type ManagerError =
    | TransferRefused of TransferError
    | UnknownPlayer
    | NotInYourSquad
    | UnknownScout
    | InvalidScoutingTerms
    | ScoutBusy
    | ScoutingRefused of TransferReason
    | NoHeadCoach
    | StadiumRefused of StadiumRefusal
    | RenewalRefused of RenewalRefusal
    | NotYourProspect
    | PromotionRefused of TransferReason
    | LoanRefused of LoanRefusal
    | NoNationalTeam
    | OtherNationality
    | SquadAlreadyGathered
    | CallUpListFull
    | KeepRefused of RenewalRefusal
    | UnknownMessage
    | ManagerNotFound

type ManagerEvent =
    | TransferHandled of TransferEvent list
    | TrainingPlansSet of (PlayerId * IndividualPlan) list
    | TeamEmphasisSet of TeamEmphasis
    | ShortlistAdded of PlayerId
    | ShortlistRemoved of PlayerId
    | ScoutingCommissioned of ScoutingAssignment
    | LineupSet of Lineup option
    | StadiumCommissioned of StadiumWork
    | ContractRenewed of PlayerId * RenewalTerms
    | AcademySchoolSet of AcademySchool
    | ProspectPromoted of PlayerId
    | ProspectReleased of PlayerId
    | PlayerLent of PlayerId * ClubId
    | CallUpDecided of PlayerId * bool option
    | PlayerKept of NegotiationId * RenewalTerms
    | MessageRead of MessageId
    | MessageActionTaken of MessageId

/// The one door the manager's decisions go through: `decide` holds every rule and refusal, `evolve` only applies facts.
module ManagerCommands =

    /// The staff who can be sent to watch a player, best judge first.
    let scoutingStaff (gs: GameState) : Staff list =
        GameState.getStaff gs.UserClubId gs
        |> List.filter (fun s ->
            match s.Role with
            | Scout
            | RecruitmentAnalyst -> true
            | _ -> false)
        |> List.sortByDescending _.Knowledge.JudgingPlayerAbility

    /// A scout watches one player at a time: his days, more than the fee, are what a commission spends.
    let isScoutFree (gs: GameState) (scout: StaffId) : bool =
        gs.Market.Assignments
        |> Map.forall (fun _ assignment ->
            assignment.Scout <> scout
            || assignment.Status = AssignmentReady
            || assignment.Status = AssignmentCancelled)

    let private nextScoutingId (market: MarketState) : ScoutingAssignmentId =
        market.Assignments
        |> Map.toList
        |> List.map (fun (ScoutingAssignmentId id, _) -> id)
        |> List.fold max 0
        |> fun id -> ScoutingAssignmentId(id + 1)

    let private shortlistOf (gs: GameState) : PlayerId list =
        gs.Market.Shortlists |> Map.tryFind gs.UserClubId |> Option.defaultValue []

    let private starters (gs: GameState) : Set<PlayerId> =
        GameState.getLineup gs.UserClubId gs
        |> Option.map (fun lu -> lu.Slots |> List.choose _.PlayerId |> Set.ofList)
        |> Option.defaultValue Set.empty

    let private planUnderRule (config: WorldEngineConfig) (gs: GameState) (rule: TrainingRule) (p: Player) =
        let age = Player.age gs.CurrentDate p

        match rule with
        | U21Develop when age <= 21 -> Some(TrainingPlans.defaultPlanFor p.Position age)
        | RestTired when p.Fitness.Condition < config.RestBelowCondition -> Some Rest
        | RestStarters when (starters gs).Contains p.Id -> Some Rest
        | AllPerform -> Some Perform
        | _ -> None

    let private inSquad (gs: GameState) (playerId: PlayerId) : Result<Player, ManagerError> =
        match gs.Players |> Map.tryFind playerId with
        | None -> Error UnknownPlayer
        | Some p when Roster.squadOf gs.UserClubId gs |> List.exists (fun s -> s.Id = p.Id) -> Ok p
        | Some _ -> Error NotInYourSquad

    let private prospect (gs: GameState) (playerId: PlayerId) : Result<Player, ManagerError> =
        match gs.Players |> Map.tryFind playerId with
        | None -> Error UnknownPlayer
        | Some p when Prospects.isOf gs.UserClubId p -> Ok p
        | Some _ -> Error NotYourProspect

    let private tryCommission
        (config: WorldEngineConfig)
        (gs: GameState)
        (player: PlayerId)
        (scout: StaffId)
        (days: int)
        : Result<ScoutingAssignment, ManagerError> =
        if days <= 0 then
            Error InvalidScoutingTerms
        elif not (gs.Players |> Map.containsKey player) then
            Error UnknownPlayer
        elif not (scoutingStaff gs |> List.exists (fun s -> s.Id = scout)) then
            Error UnknownScout
        elif not (isScoutFree gs scout) then
            Error ScoutBusy
        else
            let assignment =
                ScoutingAssignment.assign
                    (nextScoutingId gs.Market)
                    (PlayerTarget player)
                    scout
                    (config.Scouting.DailyCost * decimal days)
                    gs.CurrentDate
                    (gs.CurrentDate.AddDays(float days))

            // The fee is checked against the cash now, so a refused commission leaves nothing half done.
            TransferMarket.assignScouting assignment gs.UserClubId gs.Market
            |> Result.bind (fun market ->
                TransferMarket.chargeScouting gs.UserClubId assignment { gs with Market = market })
            |> Result.map (fun _ -> assignment)
            |> Result.mapError ScoutingRefused

    let decide
        (config: WorldEngineConfig)
        (gs: GameState)
        (command: ManagerCommand)
        : Result<ManagerEvent list, ManagerError> =
        match command with
        | Transfer transfer ->
            Transfers.decide config gs transfer
            |> Result.mapError TransferRefused
            |> Result.map (fun events -> [ TransferHandled events ])
        | SetTrainingPlan(playerId, plan) ->
            inSquad gs playerId
            |> Result.map (fun _ -> [ TrainingPlansSet [ playerId, plan ] ])
        | SetTeamEmphasis emphasis -> Ok [ TeamEmphasisSet emphasis ]
        | ApplyTrainingRule rule ->
            Roster.squadOf gs.UserClubId gs
            |> List.choose (fun p -> planUnderRule config gs rule p |> Option.map (fun plan -> p.Id, plan))
            |> fun plans -> Ok [ TrainingPlansSet plans ]
        | ToggleShortlist playerId ->
            if List.contains playerId (shortlistOf gs) then
                Ok [ ShortlistRemoved playerId ]
            elif gs.Players |> Map.containsKey playerId then
                Ok [ ShortlistAdded playerId ]
            else
                Error UnknownPlayer
        | AssignScouting(player, scout, days) ->
            tryCommission config gs player scout days
            |> Result.map (fun assignment -> [ ScoutingCommissioned assignment ])
        | SetLineup lineup ->
            match GameState.headCoach gs.UserClubId gs with
            | Some _ -> Ok [ LineupSet lineup ]
            | None -> Error NoHeadCoach
        | BuildStadium work ->
            match GameState.managedClub gs |> Option.bind (fun id -> gs.Clubs |> Map.tryFind id) with
            | None -> Error(StadiumRefused StadiumRefusal.NotOnOffer)
            | Some club ->
                StadiumWorks.commission config.Stadium gs.CurrentDate work club
                |> Result.map (fun _ -> [ StadiumCommissioned work ])
                |> Result.mapError StadiumRefused
        | RenewContract player ->
            Renewals.terms config gs player
            |> Result.map (fun terms -> [ ContractRenewed(player, terms) ])
            |> Result.mapError RenewalRefused
        | SetAcademySchool school ->
            match GameState.managedClub gs with
            | Some _ -> Ok [ AcademySchoolSet school ]
            | None -> Error NoHeadCoach
        | PromoteProspect player ->
            prospect gs player
            |> Result.bind (fun _ ->
                Prospects.promoteByManager config player gs
                |> Result.map (fun _ -> [ ProspectPromoted player ])
                |> Result.mapError PromotionRefused)
        | ReleaseProspect player -> prospect gs player |> Result.map (fun _ -> [ ProspectReleased player ])
        | LendPlayer player ->
            inSquad gs player
            |> Result.bind (Loans.destination config.Market gs >> Result.mapError LoanRefused)
            |> Result.map (fun club -> [ PlayerLent(player, club) ])
        | SetCallUp(player, word) ->
            match NationalSquad.managed gs, gs.Players |> Map.tryFind player with
            | None, _ -> Error NoNationalTeam
            | _, None -> Error UnknownPlayer
            | Some(_, code), Some p when p.Nationality <> code -> Error OtherNationality
            | Some(team, _), _ when not team.Squad.IsEmpty -> Error SquadAlreadyGathered
            | Some _, Some _ ->
                let named =
                    gs.CallUpWord
                    |> Map.filter (fun id isNamed -> isNamed && id <> player)
                    |> Map.count

                if word = Some true && named >= config.NationalTeams.SquadSize then
                    Error CallUpListFull
                else
                    Ok [ CallUpDecided(player, word) ]
        | KeepPlayer id ->
            match gs.PendingNegotiations |> Map.tryFind id with
            | None -> Error(KeepRefused RenewalRefusal.NotYourPlayer)
            | Some negotiation ->
                Renewals.keepTerms config gs negotiation
                |> Result.map (fun terms -> [ PlayerKept(id, terms) ])
                |> Result.mapError KeepRefused
        | MarkMessageRead id ->
            if gs.Inbox |> List.exists (fun m -> m.Id = id) then
                Ok [ MessageRead id ]
            else
                Error UnknownMessage
        | MarkMessageActionTaken id ->
            if gs.Inbox |> List.exists (fun m -> m.Id = id) then
                Ok [ MessageActionTaken id ]
            else
                Error UnknownMessage

    let private withShortlist (change: PlayerId list -> PlayerId list) (gs: GameState) : GameState =
        { gs with
            Market =
                { gs.Market with
                    Shortlists = gs.Market.Shortlists |> Map.add gs.UserClubId (change (shortlistOf gs)) } }

    let evolve (config: WorldEngineConfig) (gs: GameState) (event: ManagerEvent) : GameState =
        match event with
        | TransferHandled events -> events |> List.fold (Transfers.evolve config) gs
        | TrainingPlansSet plans ->
            { gs with
                Players =
                    plans
                    |> List.fold
                        (fun players (id, plan) ->
                            players |> Map.change id (Option.map (fun p -> { p with TrainingPlan = plan })))
                        gs.Players }
        | TeamEmphasisSet emphasis -> { gs with TeamEmphasis = emphasis }
        | ShortlistAdded id -> withShortlist (fun current -> current @ [ id ]) gs
        | ShortlistRemoved id -> withShortlist (List.filter ((<>) id)) gs
        | ScoutingCommissioned assignment ->
            match TransferMarket.assignScouting assignment gs.UserClubId gs.Market with
            | Error _ -> gs
            | Ok market ->
                let subject =
                    match assignment.Target with
                    | PlayerTarget id -> $"player:{int id}"
                    | PositionTarget _ -> "position"

                let withEvent =
                    { gs with
                        Market =
                            { market with
                                Events = ScoutAssigned(assignment.Id, subject) :: market.Events } }

                match TransferMarket.chargeScouting gs.UserClubId assignment withEvent with
                | Ok charged -> charged
                | Error _ -> gs
        | LineupSet lineup -> GameState.setLineup gs.UserClubId lineup gs
        | StadiumCommissioned work ->
            { gs with
                Clubs =
                    gs.Clubs
                    |> Map.change
                        gs.UserClubId
                        (Option.map (fun club ->
                            StadiumWorks.commission config.Stadium gs.CurrentDate work club
                            |> Result.defaultValue club)) }
        | ContractRenewed(player, terms) -> Renewals.sign config player terms gs
        | AcademySchoolSet school ->
            { gs with
                Clubs =
                    gs.Clubs
                    |> Map.change
                        gs.UserClubId
                        (Option.map (fun club ->
                            { club with
                                AcademyPlan =
                                    AcademyPlan.decide
                                        config.Population.AcademyTurnSeasons
                                        gs.Season
                                        school
                                        club.AcademyPlan })) }
        | ProspectPromoted player -> Prospects.promoteByManager config player gs |> Result.defaultValue gs
        | ProspectReleased player -> Prospects.letGo config player gs
        | PlayerLent(player, club) -> Loans.send config.Market gs.UserClubId club player gs |> Result.defaultValue gs
        | PlayerKept(id, terms) ->
            gs.PendingNegotiations
            |> Map.tryFind id
            |> Option.map (fun negotiation -> Renewals.keep config negotiation terms gs)
            |> Option.defaultValue gs
        | CallUpDecided(player, word) ->
            { gs with
                CallUpWord = gs.CallUpWord |> Map.change player (fun _ -> word) }
        | MessageRead id -> GameState.markMessageAsRead id gs
        | MessageActionTaken id -> GameState.markMessageActionTaken id gs

    let handle (config: WorldEngineConfig) (gs: GameState) (command: ManagerCommand) : Result<GameState, ManagerError> =
        decide config gs command |> Result.map (List.fold (evolve config) gs)

    /// The new career: the user takes the club and the manager's contract moves there. The coach the world was made with
    /// leaves, or the club would have two and the user's own record, eye and fame would belong to the other. A manager the generator did
    /// not produce is the only way this fails, and it is reported rather than papered over.
    let startCareer (club: ClubId) (emphasis: TeamEmphasis option) (gs: GameState) : Result<GameState, ManagerError> =
        match gs.Staff |> Map.tryFind gs.UserStaffId with
        | None -> Error ManagerNotFound
        | Some manager ->
            let contract =
                manager.Contract
                |> Option.map (fun current -> { current with ClubId = club })
                |> Option.defaultValue
                    { ClubId = club
                      Salary = 50_000m<eur>
                      ExpiryYear = gs.Season + 3 }

            let incumbents =
                GameState.getStaff club gs
                |> List.filter (fun s -> s.Role = HeadCoach && s.Id <> manager.Id)

            let left = incumbents |> List.map _.Id |> Set.ofList

            let cleared =
                incumbents
                |> List.fold
                    (fun state coach ->
                        GameState.updateStaff
                            { coach with
                                Contract = None
                                Status = StaffStatus.Unemployed }
                            state)
                    gs

            Ok
                { cleared with
                    UserClubId = club
                    TeamEmphasis = emphasis |> Option.defaultValue gs.TeamEmphasis
                    Staff =
                        cleared.Staff
                        |> GameState.addStaff
                            { manager with
                                Contract = Some contract }
                    Clubs =
                        cleared.Clubs
                        |> Map.change
                            club
                            (Option.map (fun c ->
                                { c with
                                    ManagerSince = Some gs.CurrentDate
                                    StaffIds =
                                        (c.StaffIds
                                         |> List.filter (fun id -> id <> manager.Id && not (left.Contains id)))
                                        @ [ manager.Id ] })) }

    /// Messages the world addresses to the manager (development reports, season openers) arrive through here, so no
    /// screen writes the inbox.
    let deliver (messages: InboxMessage list) (gs: GameState) : GameState =
        messages |> List.fold (fun state m -> GameState.addInboxMessage m state) gs
