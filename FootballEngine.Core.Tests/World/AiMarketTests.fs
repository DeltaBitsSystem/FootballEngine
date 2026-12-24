namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Agents
open FootballEngine.World.Phases
open FootballEngine.World.Supervisors
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.Core.Tests.World.WorldGenerationTests

/// The AI transfer market on small hand-built states: who opens talks, how a talk moves a day at a time, and what a
/// completed or failed deal leaves behind.
module AiMarketTests =

    let private market = WorldEngineConfig.defaults.Market

    // How a talk moves is tested at plain prices: the season's heat, the bargaining and the rich buyer have their own
    // tests in MarketMoneyTests.
    let private balance =
        let shipped = FootballEngine.Core.Match.CareerBalance.forSave None

        { shipped with
            World =
                { shipped.World with
                    Engine =
                        { shipped.World.Engine with
                            Market =
                                { market with
                                    HeatElasticity = 0.0
                                    HaggleSpread = 0.0
                                    RichBuyerPremium = 0.0 } } } }

    let private advance (state: GameState) =
        TransferSupervisor.advance (WorldTestContext.ofBalance balance state) state

    let private upkeep (state: GameState) =
        SquadUpkeep.run (WorldTestContext.ofBalance balance state) state

    // A Monday inside the summer window, and a Monday in March when no window is open.
    let private openMonday = DateTime(2026, 7, 6)
    let private closedMonday = DateTime(2026, 3, 2)

    // A head coach is a generated record; the market only needs one to exist, so one is borrowed and re-contracted.
    let private coachTemplate =
        lazy
            ((WorldGenerationTests.generate 0xC02UL []).Staff
             |> Map.values
             |> Seq.find (fun s -> s.Role = HeadCoach))

    let private coachFor (clubId: ClubId) : Staff =
        { coachTemplate.Value with
            Id = StaffId(900 + int clubId)
            Contract =
                Some
                    { ClubId = clubId
                      Salary = 100_000m<eur>
                      ExpiryYear = 2030 }
            Status = Active }

    let private mkPlayer (id: int) (clubId: ClubId) (position: Position) (skill: int) (salary: Money) : Player =
        { Id = PlayerId id
          History = []
          Kin = None
          Name = $"Player {id}"
          Birthday = DateTime(1996, 1, 1)
          Nationality = "ARG"
          Position = position
          PreferredFoot = Right
          Height = 180
          Weight = 75
          Look = FootballEngine.Domain.PlayerLook.derive LookProfile.neutral (PlayerId id)
          Physical =
            { Acceleration = 70
              Pace = 70
              Agility = 70
              Balance = 70
              JumpingReach = 70
              Stamina = 70
              Strength = 70 }
          Technical =
            { Finishing = 70
              LongShots = 60
              Dribbling = 60
              BallControl = 60
              Passing = 60
              Crossing = 50
              Tackling = 30
              Marking = 30
              Heading = 60
              FreeKick = 40
              Penalty = 50 }
          Mental =
            { Aggression = 40
              Composure = 70
              Vision = 60
              Positioning = 60
              Bravery = 50
              WorkRate = 60
              Concentration = 60
              Leadership = 30 }
          Goalkeeping =
            { Reflexes = 1
              Handling = 1
              Kicking = 1
              OneOnOne = 1
              AerialReach = 1 }
          Fitness =
            { Condition = 100
              Fatigue = 0
              MatchFitness = 100
              RecentLoad = 0
              Rhythm = 50 }
          Mood =
            { Morale = 70
              Unrest = None
              BenchWeeks = 0
              UnrestWeeks = 0
              TransferListed = false
              ClubListed = false
              RecentEvents = [] }
          Status = Available
          CurrentSkill = skill
          PotentialSkill = skill
          Reputation = 1000
          Affiliation =
            (if clubId = (ClubId 0) then
                 FreeAgent
             else
                 Contracted(
                     clubId,
                     { Salary = salary
                       ExpiryYear = 2028
                       Clauses = ContractClauses.none }
                 ))
          TrainingPlan = Perform
          ExperienceModifiers = ExperienceModifiers.defaultModifiers
          SeasonStartSkill = skill }

    let private mkClub (id: ClubId) (reputation: int) (cash: Money) (players: PlayerId list) : Club =
        { Id = id
          Name = $"Club {id}"
          Nationality = "ARG"
          Reputation = reputation
          Squad = players
          StaffIds = []
          Finance =
            { Finance.initial cash with
                TransferBudget = 30_000_000m<eur>
                WageBudget = 1_000_000_000m<eur> }
          Morale = 70
          BoardObjective = LeagueObjective MidTable
          CoordinationMemory = CoordinationMemory.defaultMemory
          ScoutingMemory = Map.empty
          Kit = None
          BoardConfidence = 60
          FansMood = 60
          RecentResults = []
          ManagerSince = None
          Board = { Patience = 50; Ambition = 50 }
          ObjectiveExpectedRank = 0
          Kind = Professional
          PendingPointsDeduction = 0
          LastAdministration = None
          AcademyQuality = 1.0
          AcademyRevealed = false
          AcademyPlan = AcademyPlan.general
          Stadium = Stadium.forCapacity 1 12000
          StadiumProject = None
          TeamSheet = None
          Identity = FootballEngine.World.ClubPolicy.neutral IdentityConfig.defaults None
          Infrastructure = FootballEngine.World.ClubInfrastructure.neutral InfrastructureConfig.defaults }

    let private mkState
        (date: DateTime)
        (clubs: Club list)
        (players: Player list)
        (staff: Staff list)
        (negotiations: Negotiation list)
        : GameState =
        { CurrentDate = date
          Rivalries = Map.empty
          InternationalRecords = Map.empty
          Situations = []
          Manager = ManagerCharacter.newcomer
          Chronicle = Chronicle.empty
          ManagerMemories = Map.empty
          Season = date.Year
          TrainingWeeksApplied = 0
          Clubs = clubs |> List.map (fun c -> c.Id, c) |> Map.ofList
          Players = players |> List.map (fun p -> p.Id, p) |> Map.ofList
          Staff = staff |> List.map (fun s -> s.Id, s) |> Map.ofList
          Competitions = Map.empty
          Countries = Map.empty
          DataLock = TestDataLock.valid
          UserClubId = (ClubId -1)
          UserStaffId = (StaffId 0)
          PrimaryCountry = "ARG"
          Inbox = []
          Ids =
            { IdCounters.initial with
                Negotiation = 100 }
          PendingNegotiations = negotiations |> List.map (fun n -> n.Id, n) |> Map.ofList
          Market = MarketState.empty
          PlayerExperiences = Map.empty
          TeamEmphasis = EmPossession
          SeasonHistory = []
          CareerHistory = []
          ExecutionSeed = 1UL
          MatchSeeds = Map.empty
          News = []
          PulseProcessed = Set.empty
          PulseQueues = PulseQueues.empty
          JobOffers = []
          UserStudy = []
          CallUpWord = Map.empty
          FormerPlayers = Map.empty }

    let private negotiation
        (id: int)
        (buyer: ClubId)
        (seller: ClubId)
        (pid: PlayerId)
        (stage: NegotiationStage)
        (deadline: DateTime)
        =
        { Id = NegotiationId id
          BuyerClubId = buyer
          SellerClubId = seller
          PlayerId = pid
          Stage = stage
          Deadline = deadline
          MaxFee = None
          BidsClose = None
          Refusals = 0 }

    // Seller (club 1): three stars rank 0..2, the target striker ranks 3 (a regular: asks 1.1 of market value), a second
    // striker, and enough depth to stay above the squad floor. Two goalkeepers, so one sale never breaks the minimum.
    let private targetId = PlayerId 4
    let private secondStrikerId = PlayerId 5

    let private sellerPlayers =
        [ mkPlayer 1 (ClubId 1) MC 150 1_000m<eur>
          mkPlayer 2 (ClubId 1) DC 150 1_000m<eur>
          mkPlayer 3 (ClubId 1) AMC 150 1_000m<eur>
          mkPlayer (int targetId) (ClubId 1) ST 100 1_000m<eur>
          mkPlayer (int secondStrikerId) (ClubId 1) ST 90 1_000m<eur>
          mkPlayer 6 (ClubId 1) GK 80 1_000m<eur>
          mkPlayer 7 (ClubId 1) GK 78 1_000m<eur> ]
        @ [ for i in 8..30 ->
                let position =
                    match i % 7 with
                    | 0 -> DC
                    | 1 -> DL
                    | 2 -> DR
                    | 3 -> MC
                    | 4 -> ML
                    | 5 -> MR
                    | _ -> DM

                mkPlayer i (ClubId 1) position (60 + (i % 9)) 1_000m<eur> ]

    // The buyer (club 2) has no striker: a positional gap the AI pass must answer on a Monday.
    let private buyerPlayers =
        [ mkPlayer 40 (ClubId 2) GK 70 1_000m<eur>
          mkPlayer 41 (ClubId 2) GK 70 1_000m<eur>
          mkPlayer 42 (ClubId 2) DC 70 1_000m<eur>
          mkPlayer 43 (ClubId 2) DC 70 1_000m<eur>
          mkPlayer 44 (ClubId 2) DC 70 1_000m<eur>
          mkPlayer 45 (ClubId 2) DL 70 1_000m<eur>
          mkPlayer 46 (ClubId 2) DR 70 1_000m<eur>
          mkPlayer 47 (ClubId 2) MC 70 1_000m<eur>
          mkPlayer 48 (ClubId 2) MC 70 1_000m<eur>
          mkPlayer 49 (ClubId 2) MC 70 1_000m<eur>
          mkPlayer 50 (ClubId 2) ML 70 1_000m<eur>
          mkPlayer 51 (ClubId 2) MR 70 1_000m<eur>
          mkPlayer 52 (ClubId 2) AML 70 1_000m<eur>
          mkPlayer 53 (ClubId 2) AMR 70 1_000m<eur>
          mkPlayer 54 (ClubId 2) DM 70 1_000m<eur>
          mkPlayer 55 (ClubId 2) DM 70 1_000m<eur> ]

    let private clubsOf (seller: Club) (buyer: Club) = [ seller; buyer ]

    let private baseState (date: DateTime) (negotiations: Negotiation list) =
        let seller =
            mkClub (ClubId 1) 1000 50_000_000m<eur> (sellerPlayers |> List.map _.Id)

        let buyer = mkClub (ClubId 2) 1000 50_000_000m<eur> (buyerPlayers |> List.map _.Id)

        mkState
            date
            (clubsOf seller buyer)
            (sellerPlayers @ buyerPlayers)
            [ coachFor (ClubId 1); coachFor (ClubId 2) ]
            negotiations

    let private runDays (days: int) (state: GameState) : GameState =
        [ 1..days ]
        |> List.fold
            (fun (current: GameState) _ ->
                let next =
                    { current with
                        CurrentDate = current.CurrentDate.AddDays 1.0 }

                advance next)
            state

    let private moneyOf (clubId: ClubId) (state: GameState) = state.Clubs[clubId].Finance.Cash

    let tests =
        testList
            "AI transfer market"
            [ testCase "a positional gap opens a talk on a Monday in a window, and none in a closed window"
              <| fun _ ->
                  let pass (date: DateTime) =
                      let state = baseState date []

                      let phase =
                          AgentTypes.mkPhase
                              [ ManagerAgent.make (WorldTestContext.ofBalance balance state) (ClubId 2) ]
                              (TransferSupervisor.resolve (WorldTestContext.ofBalance balance state))
                              PhaseTag.Transfer

                      phase.Run (WorldClockOps.init ()) state

                  Expect.equal openMonday.DayOfWeek DayOfWeek.Monday "the fixture day is a Monday"
                  Expect.equal closedMonday.DayOfWeek DayOfWeek.Monday "the closed fixture day is a Monday"

                  let opened = pass openMonday
                  let talks = opened.PendingNegotiations |> Map.values |> List.ofSeq

                  Expect.isNonEmpty talks "a striker is wanted in the window"

                  for talk in talks do
                      Expect.equal talk.BuyerClubId (ClubId 2) "the club with the gap is the buyer"
                      Expect.equal talk.Stage Approaching "a new talk starts by approaching"
                      Expect.equal (Player.clubOf opened.Players[talk.PlayerId]) (Some(ClubId 1)) "from the seller"

                  Expect.isEmpty (pass closedMonday).PendingNegotiations "no talks are opened outside a window"

              testCase "a regular is bought within four daily advances, and the player and the money move together"
              <| fun _ ->
                  // The striker asks 1.1 of market value, so the bid is countered: bid, a day held open for rival bids,
                  // counter when the window closes, accept the counter, and then the player answers and the deal
                  // completes. Five advances in all; the buyer's ceiling is the 1.25 of a positional gap.
                  let talk =
                      { negotiation 1 (ClubId 2) (ClubId 1) targetId Approaching (openMonday.AddDays 21.0) with
                          MaxFee = Some(Money.ofDecimal (decimal (Money.toFloat (Player.playerValue 100) * 1.25))) }

                  let start = baseState openMonday [ talk ]

                  let done' = runDays (3 + market.BidWindowDays) start
                  Expect.isEmpty done'.PendingNegotiations "the talk closed within five days"
                  Expect.equal (Player.clubOf done'.Players[targetId]) (Some(ClubId 2)) "the player is now the buyer's"

                  let fee = Player.playerValue 100
                  let feeAsk = Money.ofDecimal (decimal (Money.toFloat fee * 1.1))

                  let buyerPaid = moneyOf (ClubId 2) start - moneyOf (ClubId 2) done'
                  let sellerReceived = moneyOf (ClubId 1) done' - moneyOf (ClubId 1) start

                  Expect.equal buyerPaid feeAsk "the buyer pays the ask"
                  Expect.equal sellerReceived feeAsk "the seller receives the same amount"

                  Expect.isFalse (done'.Clubs[(ClubId 1)].Squad |> List.contains targetId) "the seller's list lost him"

                  Expect.isTrue (done'.Clubs[(ClubId 2)].Squad |> List.contains targetId) "the buyer's list has him"

                  let wage =
                      Finance.annualWage (done'.Players[targetId] |> Player.contractOf |> Option.get).Salary

                  Expect.isGreaterThan
                      (done'.Clubs[(ClubId 2)].Finance.WageCommitment)
                      (start.Clubs[(ClubId 2)].Finance.WageCommitment)
                      "the buyer's wage commitment rises with the contract"

                  Expect.isTrue (wage > 0m<eur>) "the new contract carries a salary"

                  // The pulse reads this queue to write transfer news, so an AI-to-AI deal must land in it too.
                  Expect.equal
                      done'.PulseQueues.Transfers
                      [ { Player = targetId
                          From = Some(ClubId 1)
                          To = (ClubId 2)
                          Fee = feeAsk
                          Date = done'.CurrentDate
                          Route = TransferPath.Negotiated } ]
                      "the completed AI deal is recorded for the pulse"

              testCase "a counter is accepted when it is within the buyer's ceiling and refused when it is not"
              <| fun _ ->
                  // The striker is a positional gap, so the buyer's ceiling is 1.25 of market value. The buyer set it
                  // when it opened the talks, and it travels with them.
                  let ceiling =
                      Money.ofDecimal (decimal (Money.toFloat (Player.playerValue 100) * 1.25))

                  let counterAt (counter: Money) =
                      let talk =
                          { negotiation
                                1
                                (ClubId 2)
                                (ClubId 1)
                                targetId
                                (CounterReceived(Player.playerValue 100, counter))
                                (openMonday.AddDays 21.0) with
                              MaxFee = Some ceiling }

                      let next = advance (baseState openMonday [ talk ])

                      next.PendingNegotiations[NegotiationId 1].Stage

                  match counterAt (Money.ofDecimal (decimal (Money.toFloat (Player.playerValue 100) * 1.1))) with
                  | AwaitingPlayerResponse(_, _) -> ()
                  | other -> failtestf "a counter under the ceiling should be accepted, got %A" other

                  match counterAt (ceiling + 1m<eur>) with
                  | Collapsed CollapseReason.TooExpensive -> ()
                  | other -> failtestf "a counter over the ceiling should be refused, got %A" other

              testCase "two bids for one player: the higher bid is weighed, the other is outbid"
              <| fun _ ->
                  let low =
                      negotiation
                          1
                          (ClubId 2)
                          (ClubId 1)
                          targetId
                          (OfferMade(Player.playerValue 100))
                          (openMonday.AddDays 21.0)

                  let high =
                      negotiation
                          2
                          (ClubId 3)
                          (ClubId 1)
                          targetId
                          (OfferMade(Money.ofDecimal (decimal (Money.toFloat (Player.playerValue 100) * 1.05))))
                          (openMonday.AddDays 21.0)

                  let rival = mkClub (ClubId 3) 1000 50_000_000m<eur> []

                  let state =
                      { baseState openMonday [ low; high ] with
                          Clubs = (baseState openMonday []).Clubs.Add((ClubId 3), rival) }

                  // Both bids are held while the window is open; the seller weighs only the leader when it closes.
                  let held = advance state

                  Expect.isTrue
                      (Negotiation.isOfferMade held.PendingNegotiations[NegotiationId 1]
                       && Negotiation.isOfferMade held.PendingNegotiations[NegotiationId 2])
                      "inside the window both bids wait"

                  let next = runDays market.BidWindowDays state

                  match next.PendingNegotiations[NegotiationId 1].Stage with
                  | RejectedByClub(_, ClubRefusal.Outbid _) -> ()
                  | other -> failtestf "the lower bid should be outbid, got %A" other

                  match next.PendingNegotiations[NegotiationId 2].Stage with
                  | CounterReceived(_, _) -> ()
                  | other -> failtestf "the higher bid should be weighed, got %A" other

              testCase "a seller never drops below the squad floor or two goalkeepers"
              <| fun _ ->
                  let bid =
                      negotiation
                          1
                          (ClubId 2)
                          (ClubId 1)
                          targetId
                          (OfferMade(Player.playerValue 100 * 2m))
                          (openMonday.AddDays 21.0)

                  // Only the striker's sale is tested here, so the seller is shrunk to exactly the floor.
                  let trimmed =
                      sellerPlayers
                      |> List.filter (fun p -> p.Id = targetId || p.Position <> ST)
                      |> List.truncate market.TargetSquadMin

                  let seller = mkClub (ClubId 1) 1000 50_000_000m<eur> (trimmed |> List.map _.Id)
                  let buyer = mkClub (ClubId 2) 1000 50_000_000m<eur> (buyerPlayers |> List.map _.Id)

                  let atFloor =
                      mkState openMonday [ seller; buyer ] (trimmed @ buyerPlayers) [ coachFor (ClubId 2) ] [ bid ]
                      |> advance

                  match atFloor.PendingNegotiations[NegotiationId 1].Stage with
                  | NegotiationStage.RejectedByClub(_, _) -> ()
                  | other -> failtestf "a sale at the squad floor should be refused, got %A" other

                  // The seller has exactly two keepers, so selling either would leave it one short of the minimum.
                  let keeperBid =
                      negotiation
                          2
                          (ClubId 2)
                          (ClubId 1)
                          (PlayerId 6)
                          (OfferMade(Player.playerValue 80 * 2m))
                          (openMonday.AddDays 21.0)

                  let atKeepers =
                      mkState
                          openMonday
                          [ seller; buyer ]
                          (sellerPlayers @ buyerPlayers)
                          [ coachFor (ClubId 2) ]
                          [ keeperBid ]
                      |> advance

                  match atKeepers.PendingNegotiations[NegotiationId 2].Stage with
                  | NegotiationStage.RejectedByClub(_, _) -> ()
                  | other -> failtestf "a sale that leaves one keeper should be refused, got %A" other

              testCase
                  "a bid for the user's own player gets an answer within four days, and nothing answers it without the daily advance"
              <| fun _ ->
                  // The user is the buyer: the bid waits as OfferMade until the daily advance evaluates it.
                  let bid =
                      negotiation
                          1
                          (ClubId 2)
                          (ClubId 1)
                          targetId
                          (OfferMade(Player.playerValue 100))
                          (openMonday.AddDays 21.0)

                  let state =
                      { baseState openMonday [ bid ] with
                          UserClubId = (ClubId 2)
                          UserStaffId = (StaffId 902) }

                  match state.PendingNegotiations[NegotiationId 1].Stage with
                  | OfferMade _ -> ()
                  | other -> failtestf "the control starts at the offer, got %A" other

                  // The seller answers when the bidding window closes, BidWindowDays after the bid.
                  let answered = runDays market.BidWindowDays state

                  Expect.notEqual
                      answered.PendingNegotiations[NegotiationId 1].Stage
                      (OfferMade(Player.playerValue 100))
                      "answered when the window closes"

                  // Control: nothing but the advance moves an offer, so without it the bid would sit forever.
                  Expect.equal
                      state.PendingNegotiations[NegotiationId 1].Stage
                      (OfferMade(Player.playerValue 100))
                      "an untouched offer keeps waiting"

              testCase "an AI bid for the user's player waits until the user accepts it, and the inbox says so"
              <| fun _ ->
                  let talk =
                      negotiation 1 (ClubId 2) (ClubId 1) targetId Approaching (openMonday.AddDays 21.0)

                  let state =
                      { baseState openMonday [ talk ] with
                          UserClubId = (ClubId 1)
                          UserStaffId = (StaffId 901) }

                  let offered = runDays 1 state

                  Expect.equal
                      offered.PendingNegotiations[NegotiationId 1].Stage
                      (OfferMade(Player.playerValue 100))
                      "the bid is made"

                  let waiting = runDays 3 offered

                  Expect.equal
                      waiting.PendingNegotiations[NegotiationId 1].Stage
                      (OfferMade(Player.playerValue 100))
                      "it waits for the user"

                  let pending =
                      waiting.Inbox
                      |> List.filter (fun m -> m.Category = InboxMessageCategory.Transfer && m.RequiresAction)

                  Expect.equal pending.Length 1 "one message asks the user for an answer"

                  let accepted =
                      TransferSupervisor.answerOffer market PeopleConfig.defaults true (NegotiationId 1) waiting

                  let moved = runDays 3 accepted

                  Expect.isTrue
                      (moved.Inbox
                       |> List.exists (fun m -> m.Category = InboxMessageCategory.Transfer && m.ActionTaken = Some true))
                      "answering settles the message"

                  Expect.equal
                      (Player.clubOf moved.Players[targetId])
                      (Some(ClubId 2))
                      "the accepted bid moves the player"

              testCase "a failed finance step leaves the state exactly as it was"
              <| fun _ ->
                  let fee = Player.playerValue 100
                  let buyer = mkClub (ClubId 2) 1000 50_000_000m<eur> (buyerPlayers |> List.map _.Id)
                  let salary = TransferNegotiation.offerSalary market buyer sellerPlayers[3]
                  let reservation = $"transfer:{int targetId}:2:{fee}"

                  let blocked =
                      { Id = reservation
                        Counterparty = LedgerParty.Club(ClubId 1)
                        Item = LedgerItem.TransferFee
                        DueDate = openMonday
                        Amount = fee
                        Currency = EUR
                        Condition = "Blocked"
                        State = ObligationCommitted
                        AccruedAmount = fee
                        PaidAmount = 0m<eur> }

                  let buyerWithBlock =
                      { buyer with
                          Finance =
                              { buyer.Finance with
                                  Obligations = [ blocked ] } }

                  let seller =
                      mkClub (ClubId 1) 1000 50_000_000m<eur> (sellerPlayers |> List.map _.Id)

                  let player = sellerPlayers[3]

                  let gs =
                      mkState
                          openMonday
                          [ seller; buyerWithBlock ]
                          (sellerPlayers @ buyerPlayers)
                          [ coachFor (ClubId 2) ]
                          []

                  match Transfer.complete buyerWithBlock seller player fee salary 3 ContractClauses.none gs with
                  | Error _ -> ()
                  | Ok _ -> failtest "a blocked commitment must fail the transfer"

                  let talk =
                      negotiation
                          1
                          (ClubId 2)
                          (ClubId 1)
                          targetId
                          (AwaitingPlayerResponse(fee, salary))
                          (openMonday.AddDays 21.0)

                  let gs =
                      { gs with
                          PendingNegotiations = Map.ofList [ talk.Id, talk ] }

                  let after = advance gs

                  match after.PendingNegotiations[NegotiationId 1].Stage with
                  | Collapsed CollapseReason.NoFunds -> ()
                  | other -> failtestf "the failed deal collapses, got %A" other

                  Expect.equal (Player.clubOf after.Players[targetId]) (Some(ClubId 1)) "the player never moved"
                  Expect.equal after.Clubs[(ClubId 1)].Squad seller.Squad "the seller's list is unchanged"
                  Expect.equal after.Clubs[(ClubId 2)].Squad buyer.Squad "the buyer's list is unchanged"
                  Expect.equal after.Clubs[(ClubId 2)].Finance.Cash buyer.Finance.Cash "no money moved"

              testCase "a short club signs a free agent for its most urgent position on a Monday"
              <| fun _ ->
                  let keeper = mkPlayer 70 (ClubId 0) GK 66 0m<eur>

                  // The seller keeps its own keeper floor, so the only free keeper goes to the short club.
                  let sellerKeepers = [ for i in 80..82 -> mkPlayer i (ClubId 1) GK 60 1_000m<eur> ]

                  let squad =
                      buyerPlayers |> List.filter (fun p -> p.Position <> GK) |> List.truncate 20

                  let short = mkClub (ClubId 2) 1000 50_000_000m<eur> (squad |> List.map _.Id)

                  let seller =
                      mkClub (ClubId 1) 1000 50_000_000m<eur> ((sellerPlayers @ sellerKeepers) |> List.map _.Id)

                  let gs =
                      mkState
                          openMonday
                          [ seller; short ]
                          (sellerPlayers @ sellerKeepers @ squad @ [ keeper ])
                          [ coachFor (ClubId 2) ]
                          []

                  let signed = upkeep gs

                  Expect.equal
                      (Player.clubOf signed.Players[(PlayerId 70)])
                      (Some(ClubId 2))
                      "the keeper joins the short club"

                  Expect.isTrue (signed.Clubs[(ClubId 2)].Squad |> List.contains (PlayerId 70)) "and is on its list"

              testCase "surplus is listed when a window opens and released when it closes"
              <| fun _ ->
                  let extra =
                      [ for i in 100..105 -> mkPlayer i (ClubId 1) DC (60 + (i % 5)) 1_000m<eur> ]

                  let big = sellerPlayers @ extra

                  // The buyer has enough players that no short-club signing takes a released player on the closing day.
                  let depth = [ for i in 200..209 -> mkPlayer i (ClubId 2) DM 70 1_000m<eur> ]
                  let squadOfBuyer = buyerPlayers @ depth

                  let seller = mkClub (ClubId 1) 1000 50_000_000m<eur> (big |> List.map _.Id)
                  let buyer = mkClub (ClubId 2) 1000 50_000_000m<eur> (squadOfBuyer |> List.map _.Id)

                  let windowDay = DateTime(2026, 7, 1)

                  let opened =
                      upkeep (mkState windowDay [ seller; buyer ] (big @ squadOfBuyer) [ coachFor (ClubId 2) ] [])

                  let listed =
                      opened.Players.Values
                      |> Seq.filter (fun p -> p.Mood.TransferListed && Player.clubOf p = Some(ClubId 1))
                      |> Seq.length

                  Expect.equal listed (big.Length - market.TargetSquadMax) "the surplus is listed"

                  let closeDay = DateTime(2026, 8, 31)
                  let closing = { opened with CurrentDate = closeDay }
                  let released = upkeep closing

                  Expect.equal
                      released.Clubs[(ClubId 1)].Squad.Length
                      market.TargetSquadMax
                      "the club is back at its ceiling"

                  let freed =
                      released.Players.Values
                      |> Seq.filter (fun p -> p.Affiliation = FreeAgent)
                      |> Seq.length

                  Expect.equal
                      freed
                      (big.Length - market.TargetSquadMax)
                      "the surplus is released to the free-agent pool"

              testCase "a club at its ceiling chases a quality upgrade only when it has a clear XI gap"
              <| fun _ ->
                  // Thirty outfield players at 75 and a striker of 60: the striker trails the XI by more than the gap.
                  let outfield =
                      [ for i in 42..70 ->
                            let position =
                                match i % 6 with
                                | 0 -> DC
                                | 1 -> MC
                                | 2 -> DL
                                | 3 -> DR
                                | 4 -> ML
                                | _ -> DM

                            mkPlayer i (ClubId 2) position 75 1_000m<eur> ]
                      |> List.map (fun p ->
                          if p.Id = (PlayerId 60) then
                              { p with
                                  Position = ST
                                  CurrentSkill = 60 }
                          else
                              p)

                  // Three keepers meet the club's floor, so the approach is about the striker and not a keeper gap.
                  let keepers =
                      [ mkPlayer 40 (ClubId 2) GK 70 1_000m<eur>
                        mkPlayer 41 (ClubId 2) GK 70 1_000m<eur>
                        mkPlayer 72 (ClubId 2) GK 70 1_000m<eur> ]

                  let squad = keepers @ outfield

                  Expect.equal squad.Length market.TargetSquadMax "the buyer sits at its ceiling"

                  let pass (buyerSquad: Player list) =
                      let sellers = sellerPlayers
                      let seller = mkClub (ClubId 1) 1000 50_000_000m<eur> (sellers |> List.map _.Id)
                      let buyer = mkClub (ClubId 2) 1000 50_000_000m<eur> (buyerSquad |> List.map _.Id)

                      let state =
                          mkState openMonday [ seller; buyer ] (sellers @ buyerSquad) [ coachFor (ClubId 2) ] []

                      let phase =
                          AgentTypes.mkPhase
                              [ ManagerAgent.make (WorldTestContext.ofBalance balance state) (ClubId 2) ]
                              (TransferSupervisor.resolve (WorldTestContext.ofBalance balance state))
                              PhaseTag.Transfer

                      (phase.Run (WorldClockOps.init ()) state).PendingNegotiations
                      |> Map.values
                      |> List.ofSeq

                  let withGap = pass squad
                  Expect.isNonEmpty withGap "the ceiling club pursues the striker it needs to upgrade"

                  // Both of the seller's strikers beat the buyer's by the upgrade gap, so either is a valid approach; what
                  // matters is that every talk is for the position the XI gap names.
                  for talk in withGap do
                      Expect.contains
                          [ targetId; secondStrikerId ]
                          talk.PlayerId
                          "the talk is for one of the seller's strikers"

                  // The same ceiling with a striker as good as the rest of the XI: no quality gap, so nobody is chased.
                  let noGap =
                      squad
                      |> List.map (fun p ->
                          if p.Id = (PlayerId 60) then
                              { p with CurrentSkill = 75 }
                          else
                              p)

                  Expect.isEmpty (pass noGap) "a ceiling club without an XI gap signs nobody"

              testCase "a club over its ceiling in a window lists its weakest player outside the best eighteen"
              <| fun _ ->
                  // The quality signing has landed, so the club holds 33 players: the squad's makeweight is the lowest-skill
                  // player beyond the best eighteen, and only him is listed.
                  let outfield =
                      [ for i in 42..72 ->
                            mkPlayer
                                i
                                (ClubId 2)
                                (if i % 2 = 0 then DC else MC)
                                (if i >= 71 then 66 else 75)
                                1_000m<eur> ]

                  let squad =
                      [ mkPlayer 40 (ClubId 2) GK 70 1_000m<eur>
                        mkPlayer 41 (ClubId 2) GK 70 1_000m<eur> ]
                      @ outfield

                  let seller = mkClub (ClubId 1) 1000 50_000_000m<eur> []
                  let buyer = mkClub (ClubId 2) 1000 50_000_000m<eur> (squad |> List.map _.Id)
                  let state = mkState openMonday [ seller; buyer ] squad [ coachFor (ClubId 2) ] []

                  Expect.equal
                      squad.Length
                      (market.TargetSquadMax + 1)
                      "the signing takes the club one over the ceiling"

                  let after = upkeep state

                  let listed =
                      after.Players.Values
                      |> Seq.filter (fun p -> p.Mood.TransferListed && Player.clubOf p = Some(ClubId 2))
                      |> Seq.map _.Id
                      |> List.ofSeq

                  Expect.equal
                      listed
                      [ (PlayerId 71) ]
                      "the lowest-skill player beyond the best eighteen is listed (ties by id)"

              testCase "a window close settles the free agents who sat out the window, and not those freed inside it"
              <| fun _ ->
                  let closeDay = DateTime(2026, 9, 1)
                  let population = WorldEngineConfig.defaults.Population
                  let old = DateTime(1990, 1, 1)

                  let spell (until: DateTime) : PlayerSpell =
                      { Club = (ClubId 1)
                        From = until.AddYears -2
                        Until = Some until
                        Appearances = 0
                        Goals = 0
                        Youth = false
                        SkillAtJoin = 70 }

                  let free (id: int) (history: PlayerSpell list) =
                      { mkPlayer id (ClubId 1) DC 70 1_000m<eur> with
                          Birthday = old
                          Affiliation = FreeAgent
                          History = history }

                  let sat = free 901 [ spell (DateTime(2026, 3, 1)) ]
                  let freedInside = free 902 [ spell (DateTime(2026, 8, 15)) ]
                  let generated = free 903 []

                  let seller = mkClub (ClubId 1) 1000 50_000_000m<eur> []

                  let state =
                      mkState closeDay [ seller ] [ sat; freedInside; generated ] [ coachFor (ClubId 1) ] []

                  let settled = Population.settleWindowFreeAgents population market state

                  Expect.equal
                      settled.Players[(PlayerId 901)].Affiliation
                      Retired
                      "a free agent unsigned since before the window retires at 36"

                  Expect.equal
                      settled.Players[(PlayerId 903)].Affiliation
                      Retired
                      "a free agent with no spell at all is stale and retires too"

                  Expect.equal
                      settled.Players[(PlayerId 902)].Affiliation
                      FreeAgent
                      "a free agent freed inside the window keeps his full window on the market"

              testCase
                  "a club takes free depth up to its fill size, a free agent who would play up to its ceiling, and neither past it"
              <| fun _ ->
                  let monday = DateTime(2026, 7, 6)

                  let squadOf (count: int) (clubId: ClubId) =
                      [ for i in 0 .. count - 1 ->
                            // Three keepers is the club's floor: with fewer, signing takes the keeper path and never reaches fill.
                            let position = if i < 3 then GK else DC
                            mkPlayer (1000 * int clubId + i) clubId position 70 1_000m<eur> ]

                  let above =
                      { mkPlayer 9001 (ClubId 0) DC 80 1_000m<eur> with
                          Birthday = DateTime(2000, 1, 1)
                          Affiliation = FreeAgent }

                  let below =
                      { mkPlayer 9002 (ClubId 0) DC 60 1_000m<eur> with
                          Birthday = DateTime(2000, 1, 1)
                          Affiliation = FreeAgent }

                  // As good as everyone there: depth, not one of the first eighteen.
                  let level =
                      { mkPlayer 9003 (ClubId 0) DC 70 1_000m<eur> with
                          Birthday = DateTime(2000, 1, 1)
                          Affiliation = FreeAgent }

                  let runWith (free: Player list) (count: int) =
                      let squad = squadOf count (ClubId 2)
                      let buyer = mkClub (ClubId 2) 1000 50_000_000m<eur> (squad |> List.map _.Id)

                      let state = mkState monday [ buyer ] (squad @ free) [ coachFor (ClubId 2) ] []

                      upkeep state

                  let run = runWith [ above; below ]

                  let depthSigns count =
                      Player.clubOf (runWith [ level ] count).Players[level.Id] = Some(ClubId 2)

                  let twentySix = run 26

                  Expect.equal
                      (Player.clubOf twentySix.Players[(PlayerId 9001)])
                      (Some(ClubId 2))
                      "the free agent above the median signs"

                  Expect.equal
                      twentySix.Players[(PlayerId 9002)].Affiliation
                      FreeAgent
                      "the free agent below the median stays free"

                  Expect.isTrue (depthSigns (market.FreeAgentFillSize - 1)) "below the fill size depth is worth a place"
                  Expect.isFalse (depthSigns market.FreeAgentFillSize) "at the fill size it is not"

                  let regularSigns count =
                      Player.clubOf (run count).Players[above.Id] = Some(ClubId 2)

                  Expect.isTrue
                      (regularSigns (market.TargetSquadMax - 1))
                      "a man who would play takes the last place, or he waits for whoever asks"

                  Expect.isFalse (regularSigns market.TargetSquadMax) "a full squad signs nobody"

              testCase "a short club signs a free agent at 0.92 of its median and not one at 0.85"
              <| fun _ ->
                  let monday = DateTime(2026, 7, 6)

                  let squad =
                      [ for i in 0..25 -> mkPlayer (2000 + i) (ClubId 2) (if i < 3 then GK else DC) 70 1_000m<eur> ]

                  let freeAt (skill: int) =
                      { mkPlayer 9010 (ClubId 0) DC skill 1_000m<eur> with
                          Birthday = DateTime(2000, 1, 1)
                          Affiliation = FreeAgent }

                  let signs (skill: int) =
                      let buyer = mkClub (ClubId 2) 1000 50_000_000m<eur> (squad |> List.map _.Id)

                      let state =
                          mkState monday [ buyer ] (squad @ [ freeAt skill ]) [ coachFor (ClubId 2) ] []

                      Player.clubOf (upkeep state).Players[(PlayerId 9010)] = Some(ClubId 2)

                  Expect.isTrue (signs 65) "a free agent at 0.92 of the median (65 of 70) signs"
                  Expect.isFalse (signs 59) "a free agent at 0.85 of the median (59 of 70) stays free"

              testCase "an injury ends on its due date: the player is out the day before and available on the day"
              <| fun _ ->
                  let due = DateTime(2026, 7, 20)
                  let squad = [ mkPlayer 1 (ClubId 2) DC 70 1_000m<eur> ]

                  let injured =
                      { squad.Head with
                          Status = Injured(InjurySeverity.Minor, due) }

                  let buyer = mkClub (ClubId 2) 1000 50_000_000m<eur> [ (PlayerId 1) ]

                  let state =
                      mkState (due.AddDays -1.0) [ buyer ] [ injured ] [ coachFor (ClubId 2) ] []

                  let before, _ =
                      FootballEngine.World.Pulse.PlayerStories.injuryReturns
                          WorldPulseConfig.defaults
                          (due.AddDays -1.0)
                          state

                  Expect.equal
                      before.Players[(PlayerId 1)].Status
                      injured.Status
                      "the player is still out the day before"

                  let onDay, _ =
                      FootballEngine.World.Pulse.PlayerStories.injuryReturns WorldPulseConfig.defaults due state

                  Expect.equal onDay.Players[(PlayerId 1)].Status Available "the player is available on the due date"

              testCase "the window dates decide when the market is open"
              <| fun _ ->
                  Expect.isTrue
                      (MarketConfig.windowOpen market (DateTime(2026, 7, 1)))
                      "summer opens on the first of July"

                  Expect.isTrue
                      (MarketConfig.windowOpen market (DateTime(2026, 1, 31)))
                      "winter closes on the last of January"

                  Expect.isFalse (MarketConfig.windowOpen market (DateTime(2026, 3, 2))) "closed in March"
                  Expect.isFalse (MarketConfig.windowOpen market (DateTime(2026, 9, 1))) "closed in September"

              testCase "PlayerMood.shift records dated causes, clamps to 0..100, and caps at MaxRecentEvents"
              <| fun _ ->
                  let d0 = DateTime(2026, 8, 1)

                  let mood =
                      PlayerMood.create 95
                      |> PlayerMood.shift d0 MoraleCause.MatchWin 10
                      |> PlayerMood.shift (d0.AddDays 1.0) MoraleCause.MatchWin 10

                  Expect.equal mood.Morale 100 "clamped at 100"
                  Expect.equal mood.RecentEvents.Length 1 "second shift applied 0 delta and is not logged"
                  Expect.equal mood.RecentEvents.Head.Delta 5 "logged delta is actual clamped change"
                  Expect.equal mood.RecentEvents.Head.Cause MoraleCause.MatchWin "cause preserved"

                  let capped =
                      [ 1..10 ]
                      |> List.fold (fun m i -> PlayerMood.shift (d0.AddDays(float i)) MoraleCause.MatchLoss -2 m) mood

                  Expect.equal capped.RecentEvents.Length PlayerMood.MaxRecentEvents "capped at MaxRecentEvents"
                  Expect.equal capped.RecentEvents.Head.Date (d0.AddDays 10.0) "newest event first"

              testCase
                  "PlayingTimeDemand promise kept lifts morale and clears unrest; broken promise transfer-lists player"
              <| fun _ ->
                  let d0 = DateTime(2026, 8, 3)
                  let userClub = mkClub (ClubId 1) 5000 10_000_000m<eur> [ PlayerId 1 ]

                  let unhappy =
                      { mkPlayer 1 (ClubId 1) ST 120 100_000m<eur> with
                          Mood =
                              { PlayerMood.create 70 with
                                  Unrest = Some UnrestReason.LackOfMinutes
                                  BenchWeeks = 3 }
                          History =
                              [ { Club = ClubId 1
                                  From = DateTime(2025, 7, 1)
                                  Until = None
                                  Appearances = 4
                                  Goals = 1
                                  Youth = false
                                  SkillAtJoin = 120 } ] }

                  let baseState =
                      { mkState d0 [ userClub ] [ unhappy ] [ coachFor (ClubId 1) ] [] with
                          UserClubId = ClubId 1
                          UserStaffId = (coachFor (ClubId 1)).Id }

                  let pulseConfig = WorldPulseConfig.defaults

                  let raised, _ =
                      FootballEngine.World.Pulse.Situations.apply
                          WorldEngineConfig.defaults
                          pulseConfig
                          [ WeekStarts ]
                          d0
                          baseState

                  let openSit =
                      raised.Situations
                      |> List.tryFind (fun s ->
                          s.Kind = SituationKind.PlayingTimeDemand(PlayerId 1) && SituationRules.isOpen s)

                  Expect.isSome openSit "PlayingTimeDemand situation is raised for benched player"
                  let sitId = openSit.Value.Id

                  let promised =
                      FootballEngine.World.Pulse.Situations.answer
                          WorldEngineConfig.defaults
                          pulseConfig
                          sitId
                          SituationChoice.PromisePlayingTime
                          raised
                      |> Result.defaultValue raised

                  let active = FootballEngine.World.Pulse.Situations.activePromises promised
                  Expect.equal active.Length 1 "promise is tracked in activePromises"
                  let due = active.Head.Due

                  Expect.isTrue
                      (promised.Players[PlayerId 1].Mood.RecentEvents
                       |> List.exists (fun e -> e.Cause = MoraleCause.PlayingTimePromised))
                      "initial promise morale shift is logged"

                  // Case 1: Promise kept (player adds 2 appearances before due date)
                  let withApps =
                      GameState.updatePlayer
                          { promised.Players[PlayerId 1] with
                              History =
                                  [ { Club = ClubId 1
                                      From = DateTime(2025, 7, 1)
                                      Until = None
                                      Appearances = 6
                                      Goals = 2
                                      Youth = false
                                      SkillAtJoin = 120 } ] }
                          promised

                  let keptState, _ =
                      FootballEngine.World.Pulse.Situations.apply WorldEngineConfig.defaults pulseConfig [] due withApps

                  let keptPlayer = keptState.Players[PlayerId 1]
                  Expect.isNone keptPlayer.Mood.Unrest "LackOfMinutes unrest cleared when promise kept"
                  Expect.equal keptPlayer.Mood.BenchWeeks 0 "BenchWeeks reset when promise kept"
                  Expect.equal keptPlayer.Mood.RecentEvents.Head.Cause MoraleCause.PromiseKept "PromiseKept logged"

                  // Case 2: Promise broken (no new appearances by due date)
                  let brokenState, _ =
                      FootballEngine.World.Pulse.Situations.apply WorldEngineConfig.defaults pulseConfig [] due promised

                  let brokenPlayer = brokenState.Players[PlayerId 1]
                  Expect.isTrue brokenPlayer.Mood.TransferListed "broken promise transfer-lists player"

                  Expect.equal
                      brokenPlayer.Mood.RecentEvents.Head.Cause
                      MoraleCause.PromiseBroken
                      "PromiseBroken logged"

              testCase
                  "arrangeAiLoans loans a surplus young AI player to a lower-reputation same-country club on window Mondays"
              <| fun _ ->
                  let mondayInWindow = DateTime(2026, 7, 6) // Monday in July summer window
                  let tuesdayInWindow = DateTime(2026, 7, 7)

                  // Deep AI lender (Club 2, 28 players so >= TargetSquadMin + 3) + needy AI borrower (Club 3, 14 players)
                  let lenderIds = [ for i in 1..28 -> PlayerId i ]
                  let borrowerIds = [ for i in 101..114 -> PlayerId i ]
                  let userIds = [ PlayerId 201 ]

                  let userClub = mkClub (ClubId 1) 6000 10_000_000m<eur> userIds
                  let lenderClub = mkClub (ClubId 2) 7000 20_000_000m<eur> lenderIds
                  let borrowerClub = mkClub (ClubId 3) 4000 5_000_000m<eur> borrowerIds

                  let lenderPlayers =
                      [ for i in 1..28 ->
                            let pos =
                                if i <= 2 then GK
                                else if i <= 15 then DC
                                else ST

                            let skill = if i <= 14 then 130 else 105

                            // A development loan is for a player with growth left, so the surplus youngsters have it.
                            { mkPlayer i (ClubId 2) pos skill 50_000m<eur> with
                                Birthday = DateTime(2006, 5, 1)
                                PotentialSkill = skill + 15 } ]

                  let borrowerPlayers =
                      [ for i in 101..114 ->
                            let pos = if i <= 102 then GK else DC
                            mkPlayer i (ClubId 3) pos 100 30_000m<eur> ]

                  let userPlayer = mkPlayer 201 (ClubId 1) ST 110 40_000m<eur>

                  let userCoach = coachFor (ClubId 1)

                  let stateMonday =
                      { mkState
                            mondayInWindow
                            [ userClub; lenderClub; borrowerClub ]
                            (userPlayer :: lenderPlayers @ borrowerPlayers)
                            [ userCoach; coachFor (ClubId 2); coachFor (ClubId 3) ]
                            [] with
                          UserClubId = ClubId 1
                          UserStaffId = userCoach.Id }

                  let stateTuesday =
                      { stateMonday with
                          CurrentDate = tuesdayInWindow }

                  let afterTuesday =
                      FootballEngine.World.Phases.TransferPhase.arrangeAiLoans market stateTuesday

                  Expect.isEmpty afterTuesday.Market.Loans "non-Monday runs do not arrange AI loans"

                  let afterMonday =
                      FootballEngine.World.Phases.TransferPhase.arrangeAiLoans market stateMonday

                  Expect.isNonEmpty afterMonday.Market.Loans "AI club loans a surplus young player on a window Monday"

                  let loan = afterMonday.Market.Loans.Values |> Seq.head
                  Expect.equal loan.Origin (ClubId 2) "origin is the deep AI club"
                  Expect.equal loan.Destination (ClubId 3) "destination is the lower-reputation AI club"
                  Expect.notEqual loan.Origin (ClubId 1) "user club is never touched by AI loan logic"

                  let loanedPlayer = afterMonday.Players[loan.Player]

                  Expect.equal
                      loanedPlayer.Mood.RecentEvents.Head.Cause
                      MoraleCause.LoanMove
                      "LoanMove morale event logged" ]
