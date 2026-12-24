namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World

/// The user's own contract, which covers the season it names and ends with it.
module ManagerContract =

    let current (gs: GameState) : StaffContract option =
        GameState.userManager gs
        |> Option.bind _.Contract
        |> Option.filter (fun contract -> contract.ClubId = gs.UserClubId)

    /// The last season has reached the month in which staying is discussed.
    let inTalks (config: WorldSituationConfig) (date: DateTime) (gs: GameState) : bool =
        current gs |> Option.exists (fun contract -> contract.ExpiryYear <= gs.Season)
        && date.Date >= DateTime(gs.Season + 1, config.ContractTalksMonth, 1)

    let extend (years: int) (gs: GameState) : GameState =
        match GameState.userManager gs, current gs with
        | Some manager, Some contract ->
            GameState.updateStaff
                { manager with
                    Contract =
                        Some
                            { contract with
                                ExpiryYear = max contract.ExpiryYear gs.Season + years } }
                gs
        | _ -> gs

/// What detectors, answers, follow-ups and the screen that shows the options all read about a situation: who is in the
/// squad, who would take a player, what an option costs. One source, so the cost shown is the cost charged.
module SituationTerms =

    let userSquad (gs: GameState) : Player list =
        GameState.getSquad gs.UserClubId gs
        |> List.filter (fun p ->
            match p.Affiliation with
            | Contracted(club, _) -> club = gs.UserClubId
            | _ -> false)
        |> List.sortBy _.Id

    let atClub (gs: GameState) (player: PlayerId) : bool =
        gs.Players
        |> Map.tryFind player
        |> Option.exists (fun p -> Player.clubOf p = Some gs.UserClubId)

    let appearances (gs: GameState) (player: PlayerId) : int =
        gs.Players
        |> Map.tryFind player
        |> Option.bind PlayerSpells.current
        |> Option.map _.Appearances
        |> Option.defaultValue 0

    /// Matches over every spell he had at the club.
    let appearancesFor (club: ClubId) (p: Player) : int =
        p.History
        |> List.sumBy (fun spell -> if spell.Club = club then spell.Appearances else 0)

    /// The user's unplayed fixtures from `date` on, within `days`, with the competition each belongs to.
    let userFixtures (date: DateTime) (days: int) (gs: GameState) : (Competition * MatchFixture) list =
        gs.Competitions.Values
        |> Seq.collect (fun comp -> comp.Fixtures.Values |> Seq.map (fun f -> comp, f))
        |> Seq.filter (fun (_, f) ->
            MatchFixture.isPending f
            && GameState.isUserFixture gs f
            && f.ScheduledDate.Date >= date.Date
            && f.ScheduledDate.Date < date.Date.AddDays(float days))
        |> Seq.sortBy (fun (_, f) -> f.ScheduledDate, f.Id)
        |> List.ofSeq

    let private rankIn (squad: Player list) (p: Player) : int =
        TransferNegotiation.skillRanks squad
        |> Map.tryFind p.Id
        |> Option.defaultValue Int32.MaxValue

    /// The fee the user's club would ask, the same one an AI seller with its model would.
    let saleFee (engine: WorldEngineConfig) (gs: GameState) (player: PlayerId) : Money option =
        match gs.Clubs |> Map.tryFind gs.UserClubId, gs.Players |> Map.tryFind player with
        | Some club, Some p ->
            let heat = ClubPolicy.heat engine.Market gs.Clubs

            Some(
                ClubPolicy.marketPrice engine.Market engine.Identity heat gs club (rankIn (userSquad gs) p) p
                |> Money.toDecimal
                |> fun price -> Money.ofDecimal (Decimal.Round(price, 2))
            )
        | _ -> None

    // Twelve clubs just above are enough to find one that can pay; reading every squad of a large world every week is not.
    let private suitorsConsidered = 12

    /// A club clearly above the user's that can pay for him and that he would join. The nearest in standing comes first:
    /// the giants look elsewhere. A full squad does not stop it: for a star the club lets somebody else go when the
    /// window closes, as it does with any surplus.
    let suitorFor (engine: WorldEngineConfig) (pulse: WorldPulseConfig) (gs: GameState) (p: Player) : Club option =
        match gs.Clubs |> Map.tryFind gs.UserClubId, saleFee engine gs p.Id with
        | Some own, Some fee ->
            let ownSquad = userSquad gs

            // He weighs the move as someone who wants it, which is what the situation is about.
            let willing =
                { p with
                    Mood =
                        { p.Mood with
                            Unrest = Some UnrestReason.BiggerClubInterest } }

            gs.Clubs.Values
            |> Seq.filter (fun club ->
                club.Kind = ClubKind.Professional
                && club.Id <> own.Id
                && club.Reputation >= own.Reputation + pulse.ApproachReputationGap
                && club.Finance.Control <> FinancialControl.Embargo
                && TransferNegotiation.canAfford
                    club
                    fee
                    (TransferNegotiation.offerSalaryFor engine.Market engine.People club p))
            |> Seq.sortBy (fun club -> club.Reputation, club.Id)
            |> Seq.truncate suitorsConsidered
            |> Seq.tryFind (fun club ->
                let move: TransferNegotiation.PlayerMove =
                    { Buyer = club
                      BuyerSquad = GameState.getSquad club.Id gs
                      Current = Some own
                      CurrentSquad = ownSquad
                      Rapport = 0.0 }

                match
                    TransferNegotiation.playerResponse
                        engine.Market
                        engine.People
                        move
                        willing
                        (TransferNegotiation.offerSalaryFor engine.Market engine.People club p)
                with
                | ContractOffered _ -> true
                | ContractRejectedByPlayer _ -> false)
        | _ -> None

    let private weeklyWage (gs: GameState) (player: PlayerId) : Money =
        gs.Players
        |> Map.tryFind player
        |> Option.bind Player.contractOf
        |> Option.map _.Salary
        |> Option.defaultValue Money.zero

    /// The wage a former player on trial takes until the season ends.
    let trialSalary (config: WorldSituationConfig) (club: Club) (p: Player) : Money =
        Money.ofDecimal (
            Decimal.Round(Money.toDecimal (Wages.at club p.CurrentSkill) * decimal config.TrialSalaryShare, 2)
        )

    /// The coach a retired player becomes: his name and age, a youth coach whose way with youngsters is the leadership
    /// he had as a player.
    let staffHire (pulse: WorldPulseConfig) (gs: GameState) (player: PlayerId) : Staff option =
        match gs.Players |> Map.tryFind player, gs.Clubs |> Map.tryFind gs.UserClubId with
        | Some p, Some club ->
            gs.Countries
            |> Map.tryFind club.Nationality
            |> Option.map (fun country ->
                let id =
                    gs.Staff
                    |> Map.fold (fun highest (sid: StaffId) _ -> max highest (int sid)) 0
                    |> (+) 1

                // Seeded by the person alone, so the salary shown with the option is the one he signs for.
                let seed =
                    PulseRandom.seedFor gs.ExecutionSeed p.Birthday "staff-request" (int player)

                let coach =
                    FootballEngine.RNG.withSeed seed (fun () ->
                        FootballEngine.Generation.StaffGen.create
                            (StaffId id)
                            HeadOfYouthDevelopment
                            club.Id
                            country
                            club.Identity.Philosophy
                            0
                            gs.CurrentDate.Year)

                { coach with
                    Name = p.Name
                    Nationality = p.Nationality
                    Birthday = p.Birthday
                    Contract =
                        coach.Contract
                        |> Option.map (fun c ->
                            { c with
                                ExpiryYear = gs.CurrentDate.Year + pulse.ReplacementContractYears })
                    Attributes =
                        { coach.Attributes with
                            Coaching =
                                { coach.Attributes.Coaching with
                                    WorkingWithYoungsters =
                                        max coach.Attributes.Coaching.WorkingWithYoungsters p.Mental.Leadership } } })
        | _ -> None

    /// What an option costs the club in money, if anything. The inbox shows it before the user chooses and the answer
    /// charges it.
    let cost
        (engine: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (gs: GameState)
        (kind: SituationKind)
        (choice: SituationChoice)
        : Money option =
        let config = engine.Situations
        let weeks (count: int) (wage: Money) = wage * decimal count

        match kind, choice with
        | SituationKind.WageDemand p, SituationChoice.RaiseSalary ->
            gs.Players
            |> Map.tryFind p
            |> Option.map2
                (fun club player ->
                    Finance.annualWage (max Money.zero (Wages.at club player.CurrentSkill - weeklyWage gs p)))
                (gs.Clubs |> Map.tryFind gs.UserClubId)
        | SituationKind.IdolFarewell p, SituationChoice.GiveLastYear -> Some(Finance.annualWage (weeklyWage gs p))
        | SituationKind.HomesickForeigner p, SituationChoice.PayForSettling ->
            Some(weeks config.SettleCostWeeks (weeklyWage gs p))
        | SituationKind.VeteranMentor(veteran, _), SituationChoice.PairWithVeteran ->
            Some(Finance.annualWage (weeklyWage gs veteran))
        | SituationKind.VeteranMentor(veteran, _), SituationChoice.PayACoach ->
            Some(weeks config.CoachCostWeeks (weeklyWage gs veteran))
        | SituationKind.TrialRequest p, SituationChoice.GiveTrial ->
            gs.Players
            |> Map.tryFind p
            |> Option.map2
                (fun club player -> trialSalary config club player |> Finance.annualWage)
                (gs.Clubs |> Map.tryFind gs.UserClubId)
        | SituationKind.StaffRequest p, SituationChoice.OfferStaffJob ->
            staffHire pulse gs p
            |> Option.bind _.Contract
            |> Option.map (fun c -> Finance.annualWage c.Salary)
        | _ -> None

    /// What a sale the option opens would bring in.
    let income
        (engine: WorldEngineConfig)
        (gs: GameState)
        (kind: SituationKind)
        (choice: SituationChoice)
        : Money option =
        match kind, choice with
        | SituationKind.StarWantsMove(p, _), SituationChoice.AcceptMove
        | SituationKind.MovePromiseCalled(p, _), SituationChoice.HonourMovePromise
        | SituationKind.BoardNeedsSale(_, p), SituationChoice.AgreeToSell -> saleFee engine gs p
        | SituationKind.BoardOffer club, SituationChoice.AcceptBoardTerms ->
            Some(
                Money.ofDecimal (
                    decimal (
                        engine.Situations.BoardBudgetShare
                        * Money.toFloat (Economy.expectedAnnualRevenue engine.Economy gs club)
                    )
                )
            )
        | _ -> None

    /// Whether the club's cash covers the months the board wants covered, with no financial control on it.
    let booksBalance (config: WorldSituationConfig) (club: Club) : bool =
        let monthly = Money.toFloat club.Finance.WageCommitment / 12.0

        club.Finance.Control = FinancialControl.Clear
        && Money.toFloat club.Finance.Cash >= config.BoardSaleMonths * monthly

    let updatePlayerIn (pid: PlayerId) (update: Player -> Player) (gs: GameState) : GameState =
        match gs.Players |> Map.tryFind pid with
        | Some p -> GameState.updatePlayer (update p) gs
        | None -> gs

    /// Every morale move the manager's decisions cause goes through here: his memory of the manager scales it, and
    /// man management softens a loss.
    let moveMorale
        (engine: WorldEngineConfig)
        (date: DateTime)
        (cause: MoraleCause)
        (delta: int)
        (pid: PlayerId)
        (gs: GameState)
        : GameState =
        let felt =
            ManagerTrust.moraleMove engine.Memory (ManagerTrust.trustOf engine.Memory gs pid) delta

        let amount =
            if felt < 0 then
                int (
                    Math.Round(float felt * ManagerAbilities.shield engine.Character gs, MidpointRounding.AwayFromZero)
                )
            else
                felt

        updatePlayerIn
            pid
            (fun p ->
                { p with
                    Mood = PlayerMood.shift date cause amount p.Mood })
            gs

    /// A promise lifts him by what the manager's word is worth to him.
    let promise
        (engine: WorldEngineConfig)
        (date: DateTime)
        (cause: MoraleCause)
        (delta: int)
        (pid: PlayerId)
        (gs: GameState)
        : GameState =
        let worth = ManagerTrust.promiseWorth engine gs pid

        updatePlayerIn
            pid
            (fun p ->
                { p with
                    Mood =
                        PlayerMood.shift
                            date
                            cause
                            (int (Math.Round(float delta * worth, MidpointRounding.AwayFromZero)))
                            p.Mood })
            gs

    let moveMoraleOf engine date cause delta (players: PlayerId list) (gs: GameState) : GameState =
        players
        |> List.fold (fun state pid -> moveMorale engine date cause delta pid state) gs

    let changeMood (pid: PlayerId) (change: PlayerMood -> PlayerMood) (gs: GameState) : GameState =
        updatePlayerIn pid (fun p -> { p with Mood = change p.Mood }) gs

    /// The manager puts a player on the market, until he moves or signs new terms.
    let list (pid: PlayerId) (gs: GameState) : GameState =
        changeMood
            pid
            (fun mood ->
                { mood with
                    TransferListed = true
                    ClubListed = true })
            gs

    let private updateUserClub (update: Club -> Club) (gs: GameState) : GameState =
        { gs with
            Clubs = gs.Clubs |> Map.change gs.UserClubId (Option.map update) }

    let moveFans (delta: int) (gs: GameState) : GameState =
        updateUserClub
            (fun club ->
                { club with
                    FansMood = Scale.clamp100 (club.FansMood + delta) })
            gs

    let moveConfidence (delta: int) (gs: GameState) : GameState =
        updateUserClub
            (fun club ->
                { club with
                    BoardConfidence = Scale.clamp100 (club.BoardConfidence + delta) })
            gs

    /// Takes a cost out of the club's cash, or refuses when the cash is not there.
    let charge (operation: string) (amount: Money) (gs: GameState) : Result<GameState, SituationRefusal> =
        match gs.Clubs |> Map.tryFind gs.UserClubId with
        | None -> Error SituationRefusal.NoLongerPossible
        | Some club when Finance.availableCash club.Finance < amount -> Error SituationRefusal.NotEnoughMoney
        | Some club ->
            Finance.recordExpense
                gs.CurrentDate
                operation
                (LedgerCause.Paid LedgerItem.PlayerWages)
                LedgerItem.PlayerWages
                amount
                (Some LedgerParty.Squad)
                club.Finance
            |> Result.mapError (fun _ -> SituationRefusal.NotEnoughMoney)
            |> Result.map (fun finance -> updateUserClub (fun c -> { c with Finance = finance }) gs)

    /// One more year for a player at the wage he has.
    let extendOneYear
        (engine: WorldEngineConfig)
        (pid: PlayerId)
        (gs: GameState)
        : Result<GameState, SituationRefusal> =
        match gs.Players |> Map.tryFind pid |> Option.bind Player.contractOf with
        | None -> Error SituationRefusal.NoLongerPossible
        | Some contract ->
            match
                Renewals.applyContract
                    engine.Market
                    gs.UserClubId
                    pid
                    contract.Salary
                    (max contract.ExpiryYear gs.Season + 1)
                    gs
            with
            | None -> Error SituationRefusal.NoLongerPossible
            | Some extended ->
                Ok(
                    changeMood
                        pid
                        (fun mood ->
                            { mood with
                                Unrest = None
                                UnrestWeeks = 0
                                TransferListed = false
                                ClubListed = false })
                        extended
                )

    /// Opens the talks of a move the manager agreed to: the fee is settled between the clubs and the player answers.
    let openMove
        (engine: WorldEngineConfig)
        (pid: PlayerId)
        (suitor: ClubId)
        (gs: GameState)
        : Result<GameState, SituationRefusal> =
        match gs.Players |> Map.tryFind pid, saleFee engine gs pid, gs.Clubs |> Map.tryFind suitor with
        | Some p, Some fee, Some buyer ->
            let salary = TransferNegotiation.offerSalaryFor engine.Market engine.People buyer p

            let negotiation =
                Transfers.newNegotiation
                    gs
                    suitor
                    gs.UserClubId
                    pid
                    (NegotiationStage.AwaitingPlayerResponse(fee, salary))
                    (gs.CurrentDate.AddDays(float engine.Market.NegotiationDays))

            gs
            |> Transfers.register negotiation
            |> changeMood pid (fun mood ->
                { mood with
                    Unrest = Some UnrestReason.BiggerClubInterest
                    TransferListed = true })
            |> Ok
        | _ -> Error SituationRefusal.NoLongerPossible

    /// The best leader the group has besides those in the quarrel; peace needs somebody the others listen to.
    let bestLeader (exceptFor: PlayerId list) (gs: GameState) : int =
        userSquad gs
        |> List.filter (fun p -> not (List.contains p.Id exceptFor))
        |> List.map _.Mental.Leadership
        |> List.fold max 0

    /// Chance that a talk with the group holds: how well the manager handles people and the best leader he has.
    let peaceChance (engine: WorldEngineConfig) (involved: PlayerId list) (gs: GameState) : float =
        let config = engine.Situations

        let level = ManagerAbilities.level engine.Character gs ManagerAbility.ManManagement

        config.PeaceChance
        + engine.Character.PeacePerLevel * float (level - 1)
        + config.PeacePerPoint * float (max 0 (bestLeader involved gs - 10))
        |> min 1.0

    // ---- the national list -------------------------------------------------------------------------------

    let caps (gs: GameState) (player: PlayerId) : int =
        gs.InternationalRecords
        |> Map.tryFind player
        |> Option.map _.InternationalCaps
        |> Option.defaultValue 0

    /// The coach's word on a player for the next list.
    let withWord (player: PlayerId) (named: bool) (gs: GameState) : GameState =
        { gs with
            CallUpWord = gs.CallUpWord |> Map.add player named }

    let withoutWord (player: PlayerId) (gs: GameState) : GameState =
        { gs with
            CallUpWord = gs.CallUpWord |> Map.remove player }

    /// The day after the caps of the next window are counted.
    let afterWindow (engine: WorldEngineConfig) (date: DateTime) (gs: GameState) : DateTime =
        SeasonCalendar.nextInternationalWindow engine gs.Season date
        |> Option.map snd
        |> Option.defaultValue date
        |> _.AddDays(2.0)
