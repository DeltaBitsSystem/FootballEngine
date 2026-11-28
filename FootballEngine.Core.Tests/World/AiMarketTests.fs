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

    let private market = WorldEngineConfig.defaultWorldEngine.Market

    let private balance =
        FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave None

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
            Id = StaffId(900 + ClubId.value clubId)
            Contract =
                Some
                    { ClubId = clubId
                      Salary = 100_000m<eur>
                      ExpiryYear = 2030 }
            Status = Active }

    let private mkPlayer (id: int) (clubId: ClubId) (position: Position) (skill: int) (salary: Money) : Player =
        { Id = PlayerId id
          History = []
          Name = $"Player {id}"
          Birthday = DateTime(1996, 1, 1)
          Nationality = "ARG"
          Position = position
          PreferredFoot = Right
          Height = 180
          Weight = 75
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
          Condition = 100
          Fatigue = 0
          MatchFitness = 100
          RecentLoad = 0
          Morale = 70
          Status = Available
          CurrentSkill = skill
          PotentialSkill = skill
          Reputation = 1000
          Affiliation =
            (if clubId = (ClubId 0) then
                 FreeAgent
             else
                 Contracted(clubId, { Salary = salary; ExpiryYear = 2028 }))
          TrainingPlan = Perform
          ExperienceModifiers = ExperienceModifiers.defaultModifiers
          Unrest = None
          BenchWeeks = 0
          UnrestWeeks = 0
          TransferListed = false
          SeasonStartSkill = skill }

    let private mkClub (id: ClubId) (reputation: int) (cash: Money) (players: PlayerId list) : Club =
        { Id = id
          Name = $"Club {id}"
          Nationality = "ARG"
          Reputation = reputation
          PlayerIds = players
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
          AcademyRevealed = false }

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
          NextSituationId = 1
          ManagerMilestones = Map.empty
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
          NextInboxId = 1
          PendingNegotiations = negotiations |> List.map (fun n -> n.Id, n) |> Map.ofList
          NextNegotiationId = 100
          Market = MarketState.empty
          ProfileCache = Map.empty
          PlayerExperiences = Map.empty
          TeamEmphasis = EmPossession
          SeasonHistory = []
          CareerHistory = []
          ExecutionSeed = 1UL
          MatchSeeds = Map.empty
          News = []
          NextNewsId = 1
          PulseProcessed = Set.empty
          PulseQueues = PulseQueues.empty
          JobOffers = []
          NextJobOfferId = 1
          UserStudy = []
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
          Deadline = deadline }

    // Seller (club 1): three stars rank 0..2, the target striker ranks 3 (a regular: asks 1.1 of market value), a second
    // striker, and enough depth to stay above the squad floor. Two goalkeepers, so one sale never breaks the minimum.
    let private targetId = PlayerId 4
    let private secondStrikerId = PlayerId 5

    let private sellerPlayers =
        [ mkPlayer 1 (ClubId 1) MC 150 1_000m<eur>
          mkPlayer 2 (ClubId 1) DC 150 1_000m<eur>
          mkPlayer 3 (ClubId 1) AMC 150 1_000m<eur>
          mkPlayer (PlayerId.value targetId) (ClubId 1) ST 100 1_000m<eur>
          mkPlayer (PlayerId.value secondStrikerId) (ClubId 1) ST 90 1_000m<eur>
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

                TransferSupervisor.advance market PeopleConfig.defaults balance next)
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
                              [ ManagerAgent.make balance market PeopleConfig.defaults (ClubId 2) ]
                              (TransferSupervisor.resolve market)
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
                  // The striker asks 1.1 of market value, so the bid is countered: bid, counter, accept the counter,
                  // and then the player answers and the deal completes. Four advances in all.
                  let talk =
                      negotiation 1 (ClubId 2) (ClubId 1) targetId Approaching (openMonday.AddDays 21.0)

                  let start = baseState openMonday [ talk ]

                  let done' = runDays 4 start
                  Expect.isEmpty done'.PendingNegotiations "the talk closed within four days"
                  Expect.equal (Player.clubOf done'.Players[targetId]) (Some(ClubId 2)) "the player is now the buyer's"

                  let fee = Player.playerValue 100
                  let feeAsk = Money.ofDecimal (decimal (Money.toFloat fee * 1.1))

                  let buyerPaid = moneyOf (ClubId 2) start - moneyOf (ClubId 2) done'
                  let sellerReceived = moneyOf (ClubId 1) done' - moneyOf (ClubId 1) start

                  Expect.equal buyerPaid feeAsk "the buyer pays the ask"
                  Expect.equal sellerReceived feeAsk "the seller receives the same amount"

                  Expect.isFalse
                      (done'.Clubs[(ClubId 1)].PlayerIds |> List.contains targetId)
                      "the seller's list lost him"

                  Expect.isTrue (done'.Clubs[(ClubId 2)].PlayerIds |> List.contains targetId) "the buyer's list has him"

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
                          Date = done'.CurrentDate } ]
                      "the completed AI deal is recorded for the pulse"

              testCase "a counter is accepted when it is within the buyer's ceiling and refused when it is not"
              <| fun _ ->
                  let counterAt (counter: Money) =
                      let talk =
                          negotiation
                              1
                              (ClubId 2)
                              (ClubId 1)
                              targetId
                              (CounterReceived(Player.playerValue 100, counter))
                              (openMonday.AddDays 21.0)

                      let next =
                          TransferSupervisor.advance
                              market
                              PeopleConfig.defaults
                              balance
                              (baseState openMonday [ talk ])

                      next.PendingNegotiations[NegotiationId 1].Stage

                  // The striker is a positional gap, so the buyer's ceiling is 1.25 of market value.
                  let ceiling =
                      Money.ofDecimal (decimal (Money.toFloat (Player.playerValue 100) * 1.25))

                  match counterAt (Money.ofDecimal (decimal (Money.toFloat (Player.playerValue 100) * 1.1))) with
                  | AwaitingPlayerResponse(_, _) -> ()
                  | other -> failtestf "a counter under the ceiling should be accepted, got %A" other

                  match counterAt (ceiling + 1m<eur>) with
                  | Collapsed "too expensive" -> ()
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

                  let next = TransferSupervisor.advance market PeopleConfig.defaults balance state

                  match next.PendingNegotiations[NegotiationId 1].Stage with
                  | RejectedByClub(_, "outbid") -> ()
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
                      |> TransferSupervisor.advance market PeopleConfig.defaults balance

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
                      |> TransferSupervisor.advance market PeopleConfig.defaults balance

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

                  let answered = runDays 1 state

                  Expect.notEqual
                      answered.PendingNegotiations[NegotiationId 1].Stage
                      (OfferMade(Player.playerValue 100))
                      "answered within a day"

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
                  let salary = TransferNegotiation.offerSalary market sellerPlayers[3]
                  let reservation = $"transfer:{PlayerId.value targetId}:2:{fee}"

                  let blocked =
                      { Id = reservation
                        Counterparty = "Club 1"
                        Description = "Transfer fee"
                        DueDate = openMonday
                        Amount = fee
                        Currency = EUR
                        Condition = "Blocked"
                        State = ObligationCommitted
                        AccruedAmount = fee
                        PaidAmount = 0m<eur> }

                  let buyer = mkClub (ClubId 2) 1000 50_000_000m<eur> (buyerPlayers |> List.map _.Id)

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

                  match Transfer.complete buyerWithBlock seller player fee salary 3 gs with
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

                  let after = TransferSupervisor.advance market PeopleConfig.defaults balance gs

                  match after.PendingNegotiations[NegotiationId 1].Stage with
                  | Collapsed "funds" -> ()
                  | other -> failtestf "the failed deal collapses, got %A" other

                  Expect.equal (Player.clubOf after.Players[targetId]) (Some(ClubId 1)) "the player never moved"
                  Expect.equal after.Clubs[(ClubId 1)].PlayerIds seller.PlayerIds "the seller's list is unchanged"
                  Expect.equal after.Clubs[(ClubId 2)].PlayerIds buyer.PlayerIds "the buyer's list is unchanged"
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

                  let signed = SquadUpkeep.run market gs

                  Expect.equal
                      (Player.clubOf signed.Players[(PlayerId 70)])
                      (Some(ClubId 2))
                      "the keeper joins the short club"

                  Expect.isTrue (signed.Clubs[(ClubId 2)].PlayerIds |> List.contains (PlayerId 70)) "and is on its list"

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
                      SquadUpkeep.run
                          market
                          (mkState windowDay [ seller; buyer ] (big @ squadOfBuyer) [ coachFor (ClubId 2) ] [])

                  let listed =
                      opened.Players.Values
                      |> Seq.filter (fun p -> p.TransferListed && Player.clubOf p = Some(ClubId 1))
                      |> Seq.length

                  Expect.equal listed (big.Length - market.TargetSquadMax) "the surplus is listed"

                  let closeDay = DateTime(2026, 8, 31)
                  let closing = { opened with CurrentDate = closeDay }
                  let released = SquadUpkeep.run market closing

                  Expect.equal
                      released.Clubs[(ClubId 1)].PlayerIds.Length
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
                              [ ManagerAgent.make balance market PeopleConfig.defaults (ClubId 2) ]
                              (TransferSupervisor.resolve market)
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

                  let after = SquadUpkeep.run market state

                  let listed =
                      after.Players.Values
                      |> Seq.filter (fun p -> p.TransferListed && Player.clubOf p = Some(ClubId 2))
                      |> Seq.map _.Id
                      |> List.ofSeq

                  Expect.equal
                      listed
                      [ (PlayerId 71) ]
                      "the lowest-skill player beyond the best eighteen is listed (ties by id)"

              testCase "a window close settles the free agents who sat out the window, and not those freed inside it"
              <| fun _ ->
                  let closeDay = DateTime(2026, 9, 1)
                  let population = WorldEngineConfig.defaultWorldEngine.Population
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
                  "a club between the floor and its fill size takes a free agent above its median, and a full squad none"
              <| fun _ ->
                  let monday = DateTime(2026, 7, 6)

                  let squadOf (count: int) (clubId: ClubId) =
                      [ for i in 0 .. count - 1 ->
                            // Three keepers is the club's floor: with fewer, signing takes the keeper path and never reaches fill.
                            let position = if i < 3 then GK else DC
                            mkPlayer (1000 * ClubId.value clubId + i) clubId position 70 1_000m<eur> ]

                  let above =
                      { mkPlayer 9001 (ClubId 0) DC 80 1_000m<eur> with
                          Birthday = DateTime(2000, 1, 1)
                          Affiliation = FreeAgent }

                  let below =
                      { mkPlayer 9002 (ClubId 0) DC 60 1_000m<eur> with
                          Birthday = DateTime(2000, 1, 1)
                          Affiliation = FreeAgent }

                  let run (count: int) =
                      let squad = squadOf count (ClubId 2)
                      let buyer = mkClub (ClubId 2) 1000 50_000_000m<eur> (squad |> List.map _.Id)

                      let state =
                          mkState monday [ buyer ] (squad @ [ above; below ]) [ coachFor (ClubId 2) ] []

                      SquadUpkeep.run market state

                  let twentySix = run 26

                  Expect.equal
                      (Player.clubOf twentySix.Players[(PlayerId 9001)])
                      (Some(ClubId 2))
                      "the free agent above the median signs"

                  Expect.equal
                      twentySix.Players[(PlayerId 9002)].Affiliation
                      FreeAgent
                      "the free agent below the median stays free"

                  // FreeAgentFillSize is 30: a squad of 30 is full, so the fill stops there.
                  let atFillSize = run 30

                  Expect.equal
                      atFillSize.Players[(PlayerId 9001)].Affiliation
                      FreeAgent
                      "a club at the fill size signs no free agent for the gain"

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

                      Player.clubOf (SquadUpkeep.run market state).Players[(PlayerId 9010)] = Some(ClubId 2)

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
                          WorldPulseConfig.defaultWorldPulse
                          (due.AddDays -1.0)
                          state

                  Expect.equal
                      before.Players[(PlayerId 1)].Status
                      injured.Status
                      "the player is still out the day before"

                  let onDay, _ =
                      FootballEngine.World.Pulse.PlayerStories.injuryReturns
                          WorldPulseConfig.defaultWorldPulse
                          due
                          state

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
                  Expect.isFalse (MarketConfig.windowOpen market (DateTime(2026, 9, 1))) "closed in September" ]
