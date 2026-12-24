namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Phases
open FootballEngine.World.Supervisors
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.Core.Tests.Infrastructure.WorldFixtures

/// The live market: release clauses, sell-on settlement, the bidding window, the player's own weighing of a move,
/// contracts answered by AI clubs during the season, free moves agreed in the spring and development loans.
module LiveMarketTests =

    let private market = MarketConfig.defaults
    let private people = PeopleConfig.defaults
    let private identity = IdentityConfig.defaults
    let private situations = WorldSituationConfig.defaults

    // A Monday inside the summer window.
    let private openMonday = DateTime(2026, 7, 6)

    let private withModel (model: ClubModel) (club: Club) =
        { club with
            Identity =
                { club.Identity with
                    Model = model
                    Patience = (ClubPolicy.profile identity model).Patience } }

    let private withClauses (clauses: ContractClauses) (p: Player) =
        match p.Affiliation with
        | Contracted(club, contract) ->
            { p with
                Affiliation = Contracted(club, { contract with Clauses = clauses }) }
        | _ -> p

    let private withExpiry (year: int) (p: Player) =
        match p.Affiliation with
        | Contracted(club, contract) ->
            { p with
                Affiliation = Contracted(club, { contract with ExpiryYear = year }) }
        | _ -> p

    let private bornIn (year: int) (p: Player) =
        { p with
            Birthday = DateTime(year, 1, 1) }

    /// Depth enough to stay above every squad floor: three keepers and midfielders far below the players under test.
    let private depth (clubId: ClubId) (firstId: int) (count: int) =
        [ for i in firstId .. firstId + count - 1 ->
              mkPlayer i clubId (if i < firstId + 3 then GK else MC) 60 1_000m<eur> ]

    /// Advances the market `days` times from `state`'s date, the first advance on that date.
    let private advanceDays (days: int) (state: GameState) =
        [ 0 .. days - 1 ]
        |> List.fold
            (fun (s: GameState) day ->
                let s =
                    { s with
                        CurrentDate = state.CurrentDate.AddDays(float day) }

                TransferSupervisor.advance (WorldTestContext.at s) s)
            state

    let private stageOf (id: int) (state: GameState) =
        state.PendingNegotiations[NegotiationId id].Stage

    let private cashOf (clubId: ClubId) (state: GameState) = state.Clubs[clubId].Finance.Cash

    let private clauseTests =
        testList
            "release clause"
            [ testCase "a bid at the clause reaches the player at once; a bid one euro short waits and is not accepted"
              <| fun _ ->
                  let star =
                      mkPlayer 1 (ClubId 1) ST 120 1_000m<eur>
                      |> fun p -> withClauses (ContractRules.clausesFor market p None) p

                  let clause = (ContractRules.releaseClauseOf star).Value
                  let squad = star :: depth (ClubId 1) 2 25

                  // A title chaser asks four times the value of its best player, more than the clause.
                  let seller =
                      withModel WinNow (mkClub (ClubId 1) 6000 50_000_000m<eur> (squad |> List.map _.Id))

                  let buyer = mkClub (ClubId 2) 6000 900_000_000m<eur> []

                  let bidAt (fee: Money) =
                      mkState
                          openMonday
                          [ seller; buyer ]
                          squad
                          []
                          [ negotiation 1 (ClubId 2) (ClubId 1) star.Id (OfferMade fee) (openMonday.AddDays 20.0) ]

                  match stageOf 1 (advanceDays 1 (bidAt clause)) with
                  | AwaitingPlayerResponse(fee, _) -> Expect.equal fee clause "the clause is the fee"
                  | other -> failtestf "a paid clause should go to the player on the first day, got %A" other

                  let short = advanceDays market.BidWindowDays (bidAt (clause - 1m<eur>))

                  match stageOf 1 short with
                  | AwaitingPlayerResponse _ -> failtest "a bid short of the clause is the seller's to refuse"
                  | _ -> ()

              testCase "a clause paid is recorded as such, and the news says so"
              <| fun _ ->
                  let star =
                      mkPlayer 1 (ClubId 1) ST 120 1_000m<eur>
                      |> fun p -> withClauses (ContractRules.clausesFor market p None) p

                  let clause = (ContractRules.releaseClauseOf star).Value
                  let seller = mkClub (ClubId 1) 6000 50_000_000m<eur> [ star.Id ]
                  let buyer = mkClub (ClubId 2) 6000 900_000_000m<eur> []
                  let gs = mkState openMonday [ seller; buyer ] [ star ] [] []

                  let paid =
                      match Transfer.complete buyer seller star clause 5_000m<eur> 3 ContractClauses.none gs with
                      | Ok s -> s
                      | Error e -> failtestf "the transfer should complete: %s" e

                  let below =
                      match
                          Transfer.complete buyer seller star (clause - 1m<eur>) 5_000m<eur> 3 ContractClauses.none gs
                      with
                      | Ok s -> s
                      | Error e -> failtestf "the transfer should complete: %s" e

                  Expect.equal paid.Market.Completed.Head.Route TransferPath.ReleaseClause "clause route"
                  Expect.equal below.Market.Completed.Head.Route TransferPath.Negotiated "a fee below it is negotiated" ]

    let private sellOnTests =
        testList
            "sell-on"
            [ testCase "a resale pays the former club its share from the seller's side; the buyer pays the fee only"
              <| fun _ ->
                  let former = ClubId 3

                  let player =
                      mkPlayer 1 (ClubId 1) ST 100 1_000m<eur>
                      |> withClauses
                          { ReleaseClause = None
                            SellOn = [ { Beneficiary = former; Share = 0.2 } ] }

                  let seller = mkClub (ClubId 1) 5000 10_000_000m<eur> [ player.Id ]
                  let buyer = mkClub (ClubId 2) 5000 10_000_000m<eur> []
                  let formerClub = mkClub former 5000 10_000_000m<eur> []
                  let gs = mkState openMonday [ seller; buyer; formerClub ] [ player ] [] []
                  let fee = 1_000_000m<eur>

                  let after =
                      match Transfer.complete buyer seller player fee 5_000m<eur> 3 ContractClauses.none gs with
                      | Ok s -> s
                      | Error e -> failtestf "the transfer should complete: %s" e

                  Expect.equal (cashOf former after - cashOf former gs) 200_000m<eur> "the former club gets 20%"
                  Expect.equal (cashOf (ClubId 1) after - cashOf (ClubId 1) gs) 800_000m<eur> "the seller keeps 80%"
                  Expect.equal (cashOf (ClubId 2) gs - cashOf (ClubId 2) after) fee "the buyer pays the fee"

              testCase "a sell-on owed to the buyer itself pays nothing: the seller keeps the whole fee"
              <| fun _ ->
                  let player =
                      mkPlayer 1 (ClubId 1) ST 100 1_000m<eur>
                      |> withClauses
                          { ReleaseClause = None
                            SellOn = [ { Beneficiary = ClubId 2; Share = 0.2 } ] }

                  let seller = mkClub (ClubId 1) 5000 10_000_000m<eur> [ player.Id ]
                  let buyer = mkClub (ClubId 2) 5000 10_000_000m<eur> []
                  let gs = mkState openMonday [ seller; buyer ] [ player ] [] []
                  let fee = 1_000_000m<eur>

                  let after =
                      match Transfer.complete buyer seller player fee 5_000m<eur> 3 ContractClauses.none gs with
                      | Ok s -> s
                      | Error e -> failtestf "the transfer should complete: %s" e

                  Expect.equal (cashOf (ClubId 1) after - cashOf (ClubId 1) gs) fee "the seller keeps the fee"
                  Expect.equal (cashOf (ClubId 2) gs - cashOf (ClubId 2) after) fee "the buyer pays the fee once"

              testCase
                  "a young player sold by a developer carries its sell-on and the buyer's clause; a veteran no sell-on"
              <| fun _ ->
                  let contractAfter (birthYear: int) =
                      let player = mkPlayer 1 (ClubId 1) ST 100 1_000m<eur> |> bornIn birthYear
                      let squad = player :: depth (ClubId 1) 2 25

                      let seller =
                          withModel YouthDeveloper (mkClub (ClubId 1) 5000 50_000_000m<eur> (squad |> List.map _.Id))

                      let buyer = mkClub (ClubId 2) 5000 900_000_000m<eur> []
                      let fee = Player.playerValue 100

                      let talk =
                          negotiation
                              1
                              (ClubId 2)
                              (ClubId 1)
                              player.Id
                              (Agreed(fee, 5_000m<eur>, 3))
                              (openMonday.AddDays 20.0)

                      let after = advanceDays 1 (mkState openMonday [ seller; buyer ] squad [] [ talk ])
                      Expect.equal (Player.clubOf after.Players[player.Id]) (Some(ClubId 2)) "the deal completed"
                      (Player.contractOf after.Players[player.Id]).Value.Clauses

                  let young = contractAfter 2006

                  Expect.equal
                      young.SellOn
                      [ { Beneficiary = ClubId 1
                          Share = identity.YouthDeveloper.SellOnShare } ]
                      "the developer keeps a share of the next sale"

                  Expect.equal
                      young.ReleaseClause
                      (Some(Player.playerValue 100 * decimal market.ReleaseClauseValueMultiple))
                      "the buyer writes its clause"

                  Expect.isEmpty (contractAfter 1994).SellOn "no sell-on on a veteran" ]

    let private biddingTests =
        let value = Player.playerValue 100

        let times (k: float) =
            Money.ofDecimal (decimal (Money.toFloat value * k))

        // Two AI clubs bid for a rotation player of a balanced seller: club 2 bids less but can go higher.
        let auction (ceiling2: Money) =
            let player = mkPlayer 1 (ClubId 1) ST 100 1_000m<eur>
            let squad = player :: depth (ClubId 1) 2 25
            let seller = mkClub (ClubId 1) 5000 50_000_000m<eur> (squad |> List.map _.Id)
            let b2 = mkClub (ClubId 2) 5000 900_000_000m<eur> []
            let b3 = mkClub (ClubId 3) 5000 900_000_000m<eur> []

            let bids =
                [ { negotiation 1 (ClubId 2) (ClubId 1) player.Id (OfferMade value) (openMonday.AddDays 20.0) with
                      MaxFee = Some ceiling2 }
                  { negotiation 2 (ClubId 3) (ClubId 1) player.Id (OfferMade(times 1.05)) (openMonday.AddDays 20.0) with
                      MaxFee = Some(times 1.1) } ]

            mkState openMonday [ seller; b2; b3 ] squad [] bids

        testList
            "bidding window"
            [ testCase "a rival behind the lead raises within its ceiling during the window and wins when it closes"
              <| fun _ ->
                  let start = auction (times 1.3)
                  let held = advanceDays 1 start

                  match stageOf 1 held with
                  | OfferMade fee -> Expect.equal fee (times 1.05 * 1.05m) "the raise is BidRaiseStep over the lead"
                  | other -> failtestf "the raise should wait in the window, got %A" other

                  let closed = advanceDays market.BidWindowDays start

                  match stageOf 2 closed with
                  | NegotiationStage.RejectedByClub(_, ClubRefusal.Outbid _) -> ()
                  | other -> failtestf "the club that stopped raising is outbid, got %A" other

                  match stageOf 1 closed with
                  | NegotiationStage.RejectedByClub(_, ClubRefusal.Outbid _) -> failtest "the raised bid leads"
                  | _ -> ()

              testCase "a raise never passes the bidder's ceiling, and a bidder with no room left loses"
              <| fun _ ->
                  match stageOf 1 (advanceDays 1 (auction (times 1.08))) with
                  | OfferMade fee -> Expect.equal fee (times 1.08) "capped at the ceiling"
                  | other -> failtestf "the raise should wait in the window, got %A" other

                  let closed = advanceDays market.BidWindowDays (auction value)

                  match stageOf 1 closed with
                  | NegotiationStage.RejectedByClub(_, ClubRefusal.Outbid _) -> ()
                  | other -> failtestf "a bidder already at its ceiling is outbid, got %A" other ]

    let private agencyTests =
        let starAt (clubId: ClubId) = mkPlayer 1 clubId ST 100 10_000m<eur>
        let better (clubId: ClubId) (id: int) = mkPlayer id clubId ST 120 10_000m<eur>

        testList
            "player agency"
            [ testCase "a third-choice striker steps down to start; the same move to a third-choice place is refused"
              <| fun _ ->
                  let current = mkClub (ClubId 1) 6000 0m<eur> []
                  let smaller = mkClub (ClubId 2) 5000 0m<eur> []
                  let player = starAt (ClubId 1)
                  let salary = TransferNegotiation.demandOf market smaller player

                  let move buyerSquad : TransferNegotiation.PlayerMove =
                      { Buyer = smaller
                        BuyerSquad = buyerSquad
                        Rapport = 0.0
                        Current = Some current
                        CurrentSquad = [ better (ClubId 1) 2; better (ClubId 1) 3 ] }

                  Expect.equal
                      (TransferNegotiation.playerResponse market people (move []) player salary)
                      (ContractOffered(salary, market.TransferContractYears))
                      "a starting place is worth the step down"

                  Expect.equal
                      (TransferNegotiation.playerResponse
                          market
                          people
                          (move [ better (ClubId 2) 4; better (ClubId 2) 5 ])
                          player
                          salary)
                      (ContractRejectedByPlayer(
                          PlayerRefusal.PrefersToStay(
                              TransferNegotiation.weighMove
                                  market
                                  people
                                  (move [ better (ClubId 2) 4; better (ClubId 2) 5 ])
                                  player
                                  salary
                          )
                      ))
                      "the bench at a smaller club is not"

              testCase "a settled starter refuses a smaller club at his demand and accepts it for a large enough raise"
              <| fun _ ->
                  let current = mkClub (ClubId 1) 6000 0m<eur> []
                  let smaller = mkClub (ClubId 2) 5000 0m<eur> []
                  let player = starAt (ClubId 1)
                  let demand = TransferNegotiation.demandOf market smaller player

                  let respond salary =
                      TransferNegotiation.playerResponse market people (move smaller current) player salary

                  match respond demand with
                  | ContractRejectedByPlayer(PlayerRefusal.PrefersToStay weights) ->
                      Expect.isLessThan weights.Standing 0.0 "the smaller club is what puts him off"
                      Expect.floatClose Accuracy.high (weights.Wage + weights.Minutes) 0.0 "and nothing else counts"
                  | other -> failtestf "reputation lost and nothing gained, got %A" other

                  // 1000 reputation points weigh 0.67; a 50% raise weighs 2 ln 1.5 = 0.81.
                  match respond (demand * 1.5m) with
                  | ContractOffered _ -> ()
                  | other -> failtestf "the raise should win him over, got %A" other

                  Expect.isTrue (respond (demand * 0.99m)).IsContractRejectedByPlayer "nor for less than he asks"

              testCase "between equals the lower id is the starter, so a row of equals is not all starters"
              <| fun _ ->
                  let squad = [ for i in 1..3 -> mkPlayer i (ClubId 1) ST 100 1_000m<eur> ]

                  Expect.equal
                      (squad |> List.map (TransferNegotiation.minutesShare market squad))
                      [ market.StarterMinutesShare
                        market.RotationMinutesShare
                        market.BenchMinutesShare ]
                      "starter, rotation, bench" ]

    let private contractTests =
        testList
            "contract desk"
            [ testCase "an AI club with room pays a player who outgrew his wage; without room his contract stalls"
              <| fun _ ->
                  let grown =
                      let joined =
                          mkPlayer 1 (ClubId 1) ST 100 1_000m<eur>
                          |> PlayerSpells.moveTo (DateTime(2025, 7, 1)) (Some(ClubId 1)) false

                      { joined with
                          CurrentSkill = 100 + situations.WageSkillRise
                          PotentialSkill = 130 }

                  Expect.isTrue
                      (ContractRules.outgrown situations (mkClub (ClubId 1) 5000 10_000_000m<eur> []) grown)
                      "the fixture has outgrown his wage"

                  let answer (wageBudget: Money) =
                      let club =
                          let c = mkClub (ClubId 1) 5000 10_000_000m<eur> [ grown.Id ]

                          { c with
                              Finance =
                                  { c.Finance with
                                      WageBudget = wageBudget } }

                      let gs = mkState openMonday [ club ] [ grown ] [] []
                      (ContractDesk.answerRaises PopulationConfig.defaults situations None gs).Players[grown.Id]

                  let paid = answer 1_000_000_000m<eur>
                  Expect.equal (Player.contractOf paid).Value.Salary (Player.playerSalary grown.CurrentSkill) "raised"
                  Expect.isNone paid.Mood.Unrest "a paid player is settled"

                  let stalled = answer 0m<eur>
                  Expect.equal (Player.contractOf stalled).Value.Salary 1_000m<eur> "no room, no raise"
                  Expect.equal stalled.Mood.Unrest (Some UnrestReason.ContractStalled) "and he is unsettled"

              testCase "growth in training no longer raises a wage by itself"
              <| fun _ ->
                  let p = mkPlayer 1 (ClubId 1) ST 100 1_000m<eur>
                  let club = mkClub (ClubId 1) 5000 10_000_000m<eur> [ p.Id ]

                  let young =
                      { p with
                          PotentialSkill = 150
                          Birthday = DateTime(2008, 1, 1) }

                  let gs = mkState openMonday [ club ] [ young ] [] []

                  let trained =
                      [ 0..39 ]
                      |> List.fold
                          (fun (s: GameState) week ->
                              TrainingPhaseEngine.applyWeekly
                                  WorldTestContext.balance.Training
                                  WorldEngineConfig.defaults
                                  (openMonday.AddDays(7.0 * float week))
                                  s)
                          gs

                  let after = trained.Players[p.Id]
                  Expect.isGreaterThan after.CurrentSkill young.CurrentSkill "the control: he grew in training"

                  Expect.equal
                      (Player.contractOf after).Value.Salary
                      1_000m<eur>
                      "the wage is the contract's until the club agrees another" ]

    let private preContractTests =
        // 1 February 2027 is a Monday of the last months of the 2026 season.
        let february = DateTime(2027, 2, 1)
        let october = DateTime(2026, 10, 5)

        let scenario (date: DateTime) =
            let expiring = mkPlayer 1 (ClubId 1) ST 110 10_000m<eur> |> withExpiry 2026
            let sellerSquad = expiring :: depth (ClubId 1) 2 25
            let seller = mkClub (ClubId 1) 5000 10_000_000m<eur> (sellerSquad |> List.map _.Id)
            // The buyer has no striker, so a striker is a need.
            let buyerSquad = depth (ClubId 2) 100 20
            let buyer = mkClub (ClubId 2) 6000 10_000_000m<eur> (buyerSquad |> List.map _.Id)

            { mkState date [ seller; buyer ] (sellerSquad @ buyerSquad) [] [] with
                Season = 2026 },
            expiring.Id

        testList
            "pre-contracts"
            [ testCase "in the last months a club with a need agrees a free move; in October nobody may"
              <| fun _ ->
                  let gs, pid = scenario february
                  let agreed = ContractDesk.signPreContracts market people None gs

                  Expect.equal
                      (agreed.Market.PreContracts |> Map.tryFind pid |> Option.map _.Club)
                      (Some(ClubId 2))
                      "agreed with the club that needs a striker"

                  Expect.equal (Player.clubOf agreed.Players[pid]) (Some(ClubId 1)) "he stays until the roll"

                  let autumn, _ = scenario october

                  Expect.isEmpty
                      (ContractDesk.signPreContracts market people None autumn).Market.PreContracts
                      "too early"

              testCase "at the roll the free move takes effect for no fee, as news, and the book is cleared"
              <| fun _ ->
                  let gs, pid = scenario february
                  let agreed = ContractDesk.signPreContracts market people None gs
                  let rolled = ContractDesk.applyPreContracts market agreed

                  Expect.equal (Player.clubOf rolled.Players[pid]) (Some(ClubId 2)) "he joined his new club"

                  Expect.isTrue
                      ((Player.contractOf rolled.Players[pid]).Value.ExpiryYear > 2026)
                      "on a new contract that outlives the roll"

                  Expect.equal (cashOf (ClubId 1) rolled) (cashOf (ClubId 1) gs) "no fee"

                  match rolled.PulseQueues.Transfers with
                  | [ t ] -> Expect.equal t.Route TransferPath.PreContract "queued as a pre-contract move"
                  | other -> failtestf "one move should be queued for the news, got %A" other

                  Expect.isEmpty rolled.Market.PreContracts "the book is cleared"

              testCase "agreed players count in the squad: a need is answered once, not every Monday"
              <| fun _ ->
                  let gs, _ = scenario february
                  // Two more expiring strikers the buyer would also take.
                  let more =
                      [ for i in 50..51 -> mkPlayer i (ClubId 1) ST 105 10_000m<eur> |> withExpiry 2026 ]

                  let gs =
                      { gs with
                          Players = more |> List.fold (fun m p -> Map.add p.Id p m) gs.Players
                          Clubs =
                              gs.Clubs
                              |> Map.change
                                  (ClubId 1)
                                  (Option.map (fun c ->
                                      { c with
                                          Squad = c.Squad @ (more |> List.map _.Id) })) }

                  let toBuyer (state: GameState) =
                      state.Market.PreContracts
                      |> Map.filter (fun _ p -> p.Club = ClubId 2)
                      |> Map.count

                  let weeks =
                      [ 0..2 ]
                      |> List.scan
                          (fun (state: GameState) week ->
                              ContractDesk.signPreContracts
                                  market
                                  people
                                  None
                                  { state with
                                      CurrentDate = february.AddDays(7.0 * float week) })
                          gs
                      |> List.tail
                      |> List.map toBuyer

                  // No striker is a missing position, one is thin depth, two cover the position.
                  Expect.equal weeks [ 1; 2; 2 ] "a third striker answers no need"

              testCase "wages promised in the spring leave less room for the next free move"
              <| fun _ ->
                  let gs, first = scenario february
                  let second = mkPlayer 50 (ClubId 1) ST 105 10_000m<eur> |> withExpiry 2026

                  let withRoom (room: Money) =
                      { gs with
                          Players = gs.Players |> Map.add second.Id second
                          Clubs =
                              gs.Clubs
                              |> Map.change (ClubId 1) (Option.map (fun c -> { c with Squad = second.Id :: c.Squad }))
                              |> Map.change
                                  (ClubId 2)
                                  (Option.map (fun c ->
                                      { c with
                                          Finance =
                                              { c.Finance with
                                                  WageBudget = c.Finance.WageCommitment + room } })) }

                  let twoWeeks (state: GameState) =
                      [ february; february.AddDays 7.0 ]
                      |> List.fold
                          (fun (state: GameState) date ->
                              ContractDesk.signPreContracts market people None { state with CurrentDate = date })
                          state

                  let plenty = (twoWeeks (withRoom 1_000_000_000m<eur>)).Market.PreContracts
                  Expect.equal plenty.Count 2 "with money both strikers sign"

                  let wage id = Finance.annualWage plenty[id].Salary

                  let oneAndAHalf = wage first + wage second.Id / 2m
                  let tight = (twoWeeks (withRoom oneAndAHalf)).Market.PreContracts

                  Expect.equal
                      (tight |> Map.toList |> List.map fst)
                      [ first ]
                      "the second fits the room alone, not beside the first"

              testCase "a club whose staying players fill its target size agrees no free move"
              <| fun _ ->
                  let gs, pid = scenario february
                  let full = depth (ClubId 2) 300 market.TargetSquadMax

                  let gs =
                      { gs with
                          Players = full |> List.fold (fun m p -> Map.add p.Id p m) gs.Players
                          Clubs =
                              gs.Clubs
                              |> Map.change (ClubId 2) (Option.map (fun c -> { c with Squad = full |> List.map _.Id })) }

                  Expect.isFalse
                      ((ContractDesk.signPreContracts market people None gs).Market.PreContracts.ContainsKey pid)
                      "no place for him" ]

    let private squadPlaceTests =
        testList
            "squad places"
            [ testCase
                  "an expiring regular is renewed while there is a place, and let go when staying players fill them"
              <| fun _ ->
                  let population = WorldEngineConfig.defaults.Population

                  let star =
                      mkPlayer 1 (ClubId 1) ST 150 1_000m<eur> |> withExpiry 2026 |> bornIn 2001

                  let renewedWith (staying: int) =
                      let squad = star :: depth (ClubId 1) 10 staying
                      let club = mkClub (ClubId 1) 5000 50_000_000m<eur> (squad |> List.map _.Id)

                      let club =
                          { club with
                              Finance =
                                  { club.Finance with
                                      WageBudget = 50_000_000m<eur> } }

                      let gs =
                          { mkState (DateTime(2027, 6, 30)) [ club ] squad [] [] with
                              Season = 2026 }

                      let after =
                          Population.renewExpiring market identity population 2026 gs.CurrentDate gs

                      (Player.contractOf after.Players[star.Id]).Value.ExpiryYear > 2026

                  Expect.isTrue (renewedWith (market.TargetSquadMax - 1)) "renewed into the last place"
                  Expect.isFalse (renewedWith market.TargetSquadMax) "no place left: he goes"

              testCase
                  "a club below the floor with no free agent to sign promotes its best prospects, wage room or not, and no more"
              <| fun _ ->
                  let minSquad = WorldEngineConfig.defaults.MinSquad
                  let seniors = depth (ClubId 1) 1 (minSquad - 2)

                  let prospects =
                      [ for i, potential in [ 100, 120; 101, 160; 102, 140 ] ->
                            { mkPlayer i (ClubId 1) MC 50 1_000m<eur> with
                                PotentialSkill = potential
                                Affiliation = YouthProspect(ClubId 1)
                                Birthday = DateTime(2009, 1, 1) } ]

                  let club =
                      mkClub (ClubId 1) 5000 50_000_000m<eur> ((seniors @ prospects) |> List.map _.Id)

                  // No wage room at all: the floor still comes first.
                  let club =
                      { club with
                          Finance =
                              { club.Finance with
                                  WageBudget = Money.zero } }

                  let gs = mkState openMonday [ club ] (seniors @ prospects) [] []
                  let after = SquadUpkeep.run (WorldTestContext.at gs) gs

                  let promoted =
                      prospects
                      |> List.filter (fun p -> (Player.contractOf after.Players[p.Id]).IsSome)
                      |> List.map _.Id

                  Expect.equal promoted [ PlayerId 101; PlayerId 102 ] "the two most promising make up the floor" ]

    let private loanTests =
        // Club 2 is a big club with a 20-year-old striker behind three better ones; club 3 has no striker.
        let scenario (potentialGap: int) (borrowerReputation: int) =
            let prospect =
                { (mkPlayer 1 (ClubId 2) ST 100 20_000m<eur> |> bornIn 2006) with
                    PotentialSkill = 100 + potentialGap }

            let lenderSquad =
                prospect :: [ for i in 2..4 -> mkPlayer i (ClubId 2) ST 120 50_000m<eur> ]
                @ depth (ClubId 2) 5 22

            let borrowerSquad = depth (ClubId 3) 100 20
            let lender = mkClub (ClubId 2) 7000 50_000_000m<eur> (lenderSquad |> List.map _.Id)

            let borrower =
                mkClub (ClubId 3) borrowerReputation 5_000_000m<eur> (borrowerSquad |> List.map _.Id)

            mkState openMonday [ lender; borrower ] (lenderSquad @ borrowerSquad) [] [], prospect.Id

        testList
            "loan market"
            [ testCase "a big club lends a benched prospect to a smaller club where he starts, sharing his wage"
              <| fun _ ->
                  let gs, pid = scenario 20 5000
                  let loaned = TransferPhase.arrangeAiLoans market gs

                  match loaned.Market.Loans |> Map.tryFind pid with
                  | Some loan ->
                      Expect.equal loan.Origin (ClubId 2) "lent by the big club"
                      Expect.equal loan.Destination (ClubId 3) "to the club where he plays"

                      Expect.equal
                          loan.WageShareDestination
                          (decimal market.LoanDestinationWageShare)
                          "the borrower pays its share"
                  | None -> failtest "the prospect should be loaned"

                  Expect.isEmpty
                      (TransferPhase.arrangeAiLoans
                          market
                          { gs with
                              CurrentDate = openMonday.AddDays 1.0 })
                          .Market.Loans
                      "only on Mondays"

              testCase "no loan for a player with no growth left, or to a club too close in standing"
              <| fun _ ->
                  let finished, _ = scenario 0 5000
                  Expect.isEmpty (TransferPhase.arrangeAiLoans market finished).Market.Loans "no growth, no loan"

                  let peer, _ = scenario 20 (7000 - market.LoanReputationGap + 1)
                  Expect.isEmpty (TransferPhase.arrangeAiLoans market peer).Market.Loans "no loan between near peers"

              testCase
                  "a prospect who rotates is lent when he is outside the best of the squad, and kept when he is inside"
              <| fun _ ->
                  // One better striker ahead of him: he rotates at home and would start at club 3.
                  let lentBehind (others: int) =
                      let prospect =
                          { (mkPlayer 1 (ClubId 2) ST 100 20_000m<eur> |> bornIn 2006) with
                              PotentialSkill = 120 }

                      let lenderSquad =
                          prospect
                          :: mkPlayer 2 (ClubId 2) ST 120 50_000m<eur>
                          :: [ for i in 5..30 -> mkPlayer i (ClubId 2) (if i < 8 then GK else MC) others 50_000m<eur> ]

                      let borrowerSquad = depth (ClubId 3) 100 20

                      let gs =
                          mkState
                              openMonday
                              [ mkClub (ClubId 2) 7000 50_000_000m<eur> (lenderSquad |> List.map _.Id)
                                mkClub (ClubId 3) 5000 5_000_000m<eur> (borrowerSquad |> List.map _.Id) ]
                              (lenderSquad @ borrowerSquad)
                              []
                              []

                      (TransferPhase.arrangeAiLoans market gs).Market.Loans.ContainsKey prospect.Id

                  Expect.isTrue (lentBehind 110) "a squad player gets his season elsewhere"
                  Expect.isFalse (lentBehind 60) "a man the side needs stays"

              testCase "a lender arranges no more loans in a window than its cap"
              <| fun _ ->
                  let gs, _ = scenario 20 5000

                  // A second benched prospect and a second club that would play him.
                  let second =
                      { (mkPlayer 50 (ClubId 2) DC 100 20_000m<eur> |> bornIn 2006) with
                          PotentialSkill = 120 }

                  let blockers = [ for i in 51..52 -> mkPlayer i (ClubId 2) DC 120 50_000m<eur> ]
                  let otherSquad = depth (ClubId 4) 200 20
                  let other = mkClub (ClubId 4) 5000 5_000_000m<eur> (otherSquad |> List.map _.Id)
                  let lender = gs.Clubs[ClubId 2]

                  let wide =
                      { gs with
                          Clubs =
                              gs.Clubs
                              |> Map.add (ClubId 4) other
                              |> Map.add
                                  (ClubId 2)
                                  { lender with
                                      Squad = lender.Squad @ (second :: blockers |> List.map _.Id) }
                          Players =
                              (second :: blockers @ otherSquad)
                              |> List.fold (fun ps p -> Map.add p.Id p ps) gs.Players }

                  let count (cap: int) =
                      (TransferPhase.arrangeAiLoans
                          { market with
                              LoansPerLenderPerWindow = cap }
                          wide)
                          .Market.Loans.Count

                  Expect.equal (count 2) 2 "both prospects go out under a cap of two"
                  Expect.equal (count 1) 1 "one under a cap of one" ]

    let tests =
        testList
            "FootballEngine.Core.World.LiveMarket"
            [ clauseTests
              sellOnTests
              biddingTests
              agencyTests
              contractTests
              preContractTests
              squadPlaceTests
              loanTests ]
