namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Agents
open FootballEngine.World.Phases
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.Core.Tests.Infrastructure.WorldFixtures

/// Money that moves: what makes a price rise or fall, what a board releases to its coach, how wages follow a club's
/// income, how many players a club keeps, and the terms on which a player without a club signs.
module MarketMoneyTests =

    let private engine = WorldEngineConfig.defaults
    let private market = engine.Market
    let private identity = engine.Identity
    let private economy = engine.Economy
    let private people = engine.People

    // A Monday inside the summer window.
    let private openMonday = DateTime(2026, 7, 6)

    let private withModel (model: ClubModel) (club: Club) =
        { club with
            Identity = { club.Identity with Model = model } }

    let private withFinance (change: ClubFinance -> ClubFinance) (club: Club) =
        { club with
            Finance = change club.Finance }

    /// A club whose board approved `transfers` for fees and `wages` for its squad this season.
    let private approved (id: int) (transfers: Money) (wages: Money) =
        mkClub (ClubId id) 6000 50_000_000m<eur> []
        |> withFinance (fun f ->
            { f with
                BoardPolicy =
                    { f.BoardPolicy with
                        TransferApprovalLimit = transfers
                        WageApprovalLimit = wages } })

    let private world (clubs: Club list) (players: Player list) = mkState openMonday clubs players [] []

    let private byId (clubs: Club list) =
        clubs |> List.map (fun c -> c.Id, c) |> Map.ofList

    /// Midfielders far below the players under test, with `keepers` goalkeepers first.
    let private depth (clubId: ClubId) (firstId: int) (keepers: int) (count: int) =
        [ for i in firstId .. firstId + count - 1 ->
              mkPlayer i clubId (if i < firstId + keepers then GK else MC) 60 1_000m<eur> ]

    let private coachTemplate =
        lazy
            ((WorldGenerationTests.generate 0xC02UL []).Staff.Values
             |> Seq.find (fun s -> s.Role = HeadCoach))

    /// Only a club with a coach shops, and only a manager in office is remembered.
    let private coachOf (clubId: ClubId) =
        { coachTemplate.Value with
            Status = Active
            Contract =
                Some
                    { ClubId = clubId
                      Salary = 100_000m<eur>
                      ExpiryYear = 2030 } }

    let private priceTests =
        testList
            "prices"
            [ testCase "more transfer money about makes players dearer, less makes them cheaper, within the bounds"
              <| fun _ ->
                  let wages = 100_000_000m<eur>
                  let normal = wages * decimal market.HeatNormalShare

                  let heatAt (transfers: Money) =
                      ClubPolicy.heat market (byId [ approved 1 transfers wages ])

                  Expect.floatClose Accuracy.medium (heatAt normal) 1.0 "at the normal share prices are the plain ones"
                  Expect.isGreaterThan (heatAt (normal * 1.3m)) 1.0 "a rich season"
                  Expect.isLessThan (heatAt (normal * 0.9m)) 1.0 "a lean one"
                  Expect.equal (heatAt (normal * 50m)) market.HeatMax "a flood of money stops at the top"
                  Expect.equal (heatAt Money.zero) market.HeatMin "and an empty market still pays the least"

              testCase
                  "a buyer to whom the fee is small change pays more, never past the premium, and a poor one the plain price"
              <| fun _ ->
                  let price = 10_000_000m<eur>

                  let asked (budget: Money) =
                      mkClub (ClubId 1) 6000 50_000_000m<eur> []
                      |> withFinance (fun f -> { f with TransferBudget = budget })
                      |> fun buyer -> ClubPolicy.priceFor market buyer price

                  let top = price * decimal (1.0 + market.RichBuyerPremium)
                  Expect.equal (asked 12_000_000m<eur>) price "a club spending all it has pays the price"
                  Expect.isGreaterThan (asked 100_000_000m<eur>) price "a rich one is asked more"

                  Expect.isGreaterThan
                      (asked 1_000_000_000m<eur>)
                      (asked 100_000_000m<eur>)
                      "and the richer it is the more"

                  Expect.isLessThanOrEqual (asked 100_000_000_000m<eur>) top "up to the premium"

              testCase "a seller over its wage budget takes less for the same player"
              <| fun _ ->
                  let star = mkPlayer 1 (ClubId 1) ST 120 1_000m<eur>
                  let sound = mkClub (ClubId 1) 6000 50_000_000m<eur> [ star.Id ]

                  let strained =
                      sound
                      |> withFinance (fun f ->
                          { f with
                              WageBudget = 1_000_000m<eur>
                              WageCommitment = 1_000_001m<eur> })

                  let gs = world [ sound ] [ star ]

                  let price seller =
                      ClubPolicy.marketPrice market identity 1.0 gs seller 5 star

                  Expect.floatClose
                      Accuracy.medium
                      (float (price strained / price sound))
                      market.StrainedPriceDiscount
                      "the discount of a club that needs the wage off its books"

              testCase
                  "the bargaining in a price is fixed for the season, differs between players and stays inside its spread"
              <| fun _ ->
                  let squad = [ for i in 1..200 -> mkPlayer i (ClubId 1) MC 100 1_000m<eur> ]
                  let seller = mkClub (ClubId 1) 6000 50_000_000m<eur> (squad |> List.map _.Id)
                  let gs = world [ seller ] squad

                  let ratio (gs: GameState) (p: Player) =
                      float (
                          ClubPolicy.marketPrice market identity 1.0 gs seller 5 p
                          / ClubPolicy.askingPrice market identity seller 5 p
                      )

                  let first = squad |> List.map (ratio gs)

                  let laterThatSeason =
                      { gs with
                          CurrentDate = gs.CurrentDate.AddDays 40.0 }

                  Expect.equal (squad |> List.map (ratio laterThatSeason)) first "asking again changes nothing"
                  Expect.isGreaterThan (first |> List.distinct |> List.length) 150 "each player has his own"
                  Expect.isGreaterThan (List.max first) 1.05 "some sellers bargain well"
                  Expect.isLessThan (List.min first) 0.95 "and some badly"

                  for r in first do
                      Expect.isLessThanOrEqual (abs (r - 1.0)) (market.HaggleSpread + 1e-9) "inside the spread" ]

    let private boardTests =
        let clubOf (model: ClubModel) (id: int) (cash: Money) =
            withModel model (mkClub (ClubId id) 6000 cash [])

        let reserveOf (gs: GameState) (id: int) =
            gs.Clubs[ClubId id].Finance.BoardPolicy.MinimumCashReserve

        testList
            "what the board releases"
            [ testCase "a club that saves for its ground keeps a bigger reserve than a title chaser on the same income"
              <| fun _ ->
                  let gs =
                      world [ clubOf LocalCore 1 80_000_000m<eur>; clubOf WinNow 2 80_000_000m<eur> ] []
                      |> Economy.setReserves economy identity

                  Expect.isGreaterThan (reserveOf gs 1) (reserveOf gs 2) "money in the bank wins nothing"

                  Expect.floatClose
                      Accuracy.medium
                      (float (reserveOf gs 1 / reserveOf gs 2))
                      (identity.LocalCore.CashReserveShare / identity.WinNow.CashReserveShare)
                      "in the proportion of their models"

              testCase "the user's budget follows the rule of every other club, at the roll and in winter"
              <| fun _ ->
                  let start =
                      { world [ clubOf Balanced 1 80_000_000m<eur>; clubOf Balanced 2 80_000_000m<eur> ] [] with
                          UserClubId = ClubId 1 }
                      |> Economy.setReserves economy identity
                      |> Economy.resetBudgets economy engine.Infrastructure identity

                  let budget (gs: GameState) id =
                      gs.Clubs[ClubId id].Finance.TransferBudget

                  Expect.isGreaterThan (budget start 1) Money.zero "cash above the reserve is released"
                  Expect.equal (budget start 1) (budget start 2) "the same for the user"

                  let spent =
                      { start with
                          Clubs =
                              start.Clubs
                              |> Map.map (fun _ c -> c |> withFinance (fun f -> { f with TransferBudget = Money.zero })) }

                  let january = Economy.reviewTransferBudgets economy identity spent
                  Expect.isGreaterThan (budget january 1) Money.zero "a coach who bought in summer has money in winter"
                  Expect.equal (budget january 1) (budget january 2) "by the same rule"

              testCase "the winter review never takes money back, and a club at its reserve gets none"
              <| fun _ ->
                  let start =
                      world [ clubOf Balanced 1 80_000_000m<eur> ] []
                      |> Economy.setReserves economy identity

                  let with' (cash: Money) (budget: Money) =
                      { start with
                          Clubs =
                              start.Clubs
                              |> Map.map (fun _ c ->
                                  c
                                  |> withFinance (fun f ->
                                      { f with
                                          Cash = cash
                                          TransferBudget = budget })) }
                      |> Economy.reviewTransferBudgets economy identity
                      |> fun gs -> gs.Clubs[ClubId 1].Finance.TransferBudget

                  Expect.equal (with' 80_000_000m<eur> 900_000_000m<eur>) 900_000_000m<eur> "what was saved is kept"
                  Expect.equal (with' (reserveOf start 1) Money.zero) Money.zero "nothing above the reserve to give"

              testCase "a sale gives the coach back his model's share of the fee, and nothing while the club owes money"
              <| fun _ ->
                  let after (model: ClubModel) (cash: Money) =
                      world
                          [ clubOf model 1 cash
                            |> withFinance (fun f -> { f with TransferBudget = Money.zero }) ]
                          []
                      |> ClubPolicy.reinvestSale identity (ClubId 1) 10_000_000m<eur>
                      |> fun gs -> gs.Clubs[ClubId 1].Finance.TransferBudget

                  for model in [ YouthDeveloper; WinNow; SmartValue ] do
                      Expect.equal
                          (after model 50_000_000m<eur>)
                          (Money.ofDecimal (
                              Decimal.Round(
                                  10_000_000m * decimal (ClubPolicy.profile identity model).SaleReinvestShare,
                                  2
                              )
                          ))
                          $"{model} reinvests its share"

                  Expect.equal (after WinNow -5_000_000m<eur>) Money.zero "the debt comes first" ]

    let private wageTests =
        testList
            "wages follow income"
            [ testCase "a squad too dear for its club brings the wage level down, one it can pay easily brings it up"
              <| fun _ ->
                  let scaleWith (skill: int) (count: int) =
                      let squad = [ for i in 1..count -> mkPlayer i (ClubId 1) MC skill 1_000m<eur> ]

                      world [ mkClub (ClubId 1) 6000 50_000_000m<eur> (squad |> List.map _.Id) ] squad
                      |> Economy.setReserves economy identity
                      |> Economy.resetBudgets economy engine.Infrastructure identity
                      |> fun gs -> gs.Clubs[ClubId 1].Finance.WageScale

                  let levels = [ for skill in [ 60; 90; 120; 150; 180 ] -> scaleWith skill 25 ]
                  Expect.equal levels (List.sortDescending levels) "the dearer the squad the lower the level"
                  Expect.equal levels.Head economy.WageScaleMax "a cheap squad stops at the top"
                  Expect.equal (List.last levels) economy.WageScaleMin "a dear one at the bottom"

              testCase "a player is paid by the level of the club that signs him"
              <| fun _ ->
                  let at scale =
                      mkClub (ClubId 1) 6000 50_000_000m<eur> []
                      |> withFinance (fun f -> { f with WageScale = scale })

                  Expect.equal (Wages.at (at 1.0) 100) (Player.playerSalary 100) "the going wage"
                  Expect.isGreaterThan (Wages.at (at 1.4) 100) (Wages.at (at 1.0) 100) "a rich club pays more"
                  Expect.isLessThan (Wages.at (at 0.6) 100) (Wages.at (at 1.0) 100) "a poor one less"

              testCase "renewals signed during the season fit beside the wages already paid today"
              <| fun _ ->
                  let season = openMonday.Year

                  // Every contract ends this season and every player has outgrown his wage, so all of them want a raise.
                  let squad =
                      [ for i in 1..24 ->
                            let p = mkPlayer i (ClubId 1) (if i < 4 then GK else MC) 120 10_000m<eur>

                            { p with
                                Birthday = DateTime(2001, 1, 1)
                                Affiliation =
                                    Contracted(
                                        ClubId 1,
                                        { Salary = 10_000m<eur>
                                          ExpiryYear = season
                                          Clauses = ContractClauses.none }
                                    ) } ]

                  let bill = Finance.annualWage 240_000m<eur>

                  let renewedWith (budget: Money) =
                      let club =
                          mkClub (ClubId 1) 6000 50_000_000m<eur> (squad |> List.map _.Id)
                          |> withFinance (fun f ->
                              { f with
                                  WageBudget = budget
                                  WageCommitment = bill })

                      let after =
                          Population.renewExpiring
                              market
                              identity
                              engine.Population
                              season
                              openMonday
                              (world [ club ] squad)

                      let renewed =
                          after.Players.Values
                          |> Seq.filter (fun p -> (Player.contractOf p).Value.ExpiryYear > season)
                          |> Seq.length

                      renewed, after.Clubs[ClubId 1].Finance.WageCommitment

                  let tightBudget = bill * 1.2m
                  let few, commitment = renewedWith tightBudget
                  let many, _ = renewedWith (bill * 50m)

                  Expect.isGreaterThan few 0 "the room there is gets used"
                  Expect.isGreaterThan many few "with money for all more sign"
                  Expect.isLessThanOrEqual commitment tightBudget "and the bill stays inside the budget"

              testCase "a benched player takes a cut to play, up to the most he gives up and no further"
              <| fun _ ->
                  let wage = 100_000m<eur>
                  let benched = mkPlayer 1 (ClubId 1) ST 120 wage
                  let ahead = [ for i in 2..4 -> mkPlayer i (ClubId 1) ST 150 wage ]

                  let move: TransferNegotiation.PlayerMove =
                      { Buyer = mkClub (ClubId 2) 6000 50_000_000m<eur> []
                        BuyerSquad = []
                        Current = Some(mkClub (ClubId 1) 6000 50_000_000m<eur> [])
                        CurrentSquad = benched :: ahead
                        Rapport = 0.0 }

                  let floor = TransferNegotiation.wageFloor market people move.Buyer benched
                  let asked = TransferNegotiation.wageAsked market people move.Buyer benched

                  let answer salary =
                      match TransferNegotiation.playerResponse market people move benched salary with
                      | ContractOffered _ -> true
                      | ContractRejectedByPlayer _ -> false

                  Expect.isLessThan floor asked "he would give something up"
                  Expect.isTrue (answer floor) "a starting place is worth the cut"
                  Expect.isFalse (answer (floor * 0.99m)) "but not a bigger one"

                  let starter = { move with CurrentSquad = [ benched ] }

                  match TransferNegotiation.playerResponse market people starter benched floor with
                  | ContractOffered _ -> failtest "a man who already plays does not take a cut to play"
                  | ContractRejectedByPlayer _ -> () ]

    let private squadTests =
        // Club 1 is short of nothing; its only weak place is up front, and three better strikers wait at club 2.
        let shoppers (bought: int) =
            let positions =
                [ GK; DC; DL; DR; WBL; WBR; DM; MC; ML; MR; AMC; AML; AMR ]
                |> List.collect (List.replicate 2)

            let own =
                (positions
                 |> List.mapi (fun i position -> mkPlayer (i + 1) (ClubId 1) position 100 1_000m<eur>))
                @ [ mkPlayer 60 (ClubId 1) ST 60 1_000m<eur>
                    mkPlayer 61 (ClubId 1) ST 60 1_000m<eur> ]

            let theirs =
                [ for i in 101..104 -> mkPlayer i (ClubId 2) ST (80 + i - 100) 1_000m<eur> ]
                // Better players around them, so none of the strikers is one his club protects.
                @ [ for i in 110..135 -> mkPlayer i (ClubId 2) (if i < 113 then GK else MC) 100 1_000m<eur> ]

            let buyer =
                mkClub (ClubId 1) 6000 900_000_000m<eur> (own |> List.map _.Id)
                |> withFinance (fun f ->
                    { f with
                        TransferBudget = 900_000_000m<eur> })

            let seller = mkClub (ClubId 2) 6000 50_000_000m<eur> (theirs |> List.map _.Id)
            let gs = world [ buyer; seller ] (own @ theirs)

            let deal: CompletedTransfer =
                { Date = openMonday
                  Player = PlayerId 1
                  From = Some(ClubId 2)
                  To = ClubId 1
                  Fee = 1_000_000m<eur>
                  Route = TransferPath.Negotiated }

            let coach = coachOf (ClubId 1)

            { gs with
                Staff = Map.ofList [ coach.Id, coach ]
                Market =
                    { gs.Market with
                        Completed = List.replicate bought deal } }

        testList
            "squads"
            [ testCase
                  "a club goes for one upgrade a window, and once it has bought looks only for players it is short of"
              <| fun _ ->
                  let wantedAfter bought =
                      let gs = shoppers bought

                      (ManagerAgent.approach market people (Core.Match.CareerBalance.forSave None) (ClubId 1) gs)
                          .Approached

                  Expect.isNonEmpty (wantedAfter 0) "a better striker is worth a bid"
                  Expect.isEmpty (wantedAfter market.UpgradesPerWindow) "after the signing the club stops shopping"

              testCase "a window shuts on an AI squad at its ceiling with a keeper in reserve, and it stays there"
              <| fun _ ->
                  let squad =
                      [ for i in 1..4 -> mkPlayer i (ClubId 1) GK (50 + i) 1_000m<eur> ]
                      @ [ for i in 5 .. market.TargetSquadMax + 3 -> mkPlayer i (ClubId 1) MC 80 1_000m<eur> ]

                  // Spare free agents of both kinds, so a club that released too many keepers would sign one back.
                  let free =
                      [ mkPlayer 90 (ClubId 0) GK 90 1_000m<eur>
                        mkPlayer 91 (ClubId 0) MC 70 1_000m<eur> ]

                  let closing = DateTime(2026, 8, 31)
                  Expect.isTrue (MarketConfig.windowClosesOn market closing) "the fixture day is the last of the window"

                  let start =
                      { world [ mkClub (ClubId 1) 6000 50_000_000m<eur> (squad |> List.map _.Id) ] (squad @ free) with
                          CurrentDate = closing }

                  let count (gs: GameState) (keep: Player -> bool) =
                      GameState.getSquad (ClubId 1) gs
                      |> List.filter (fun p -> (Player.contractOf p).IsSome && keep p)
                      |> List.length

                  let shut = SquadUpkeep.run (WorldTestContext.at start) start
                  Expect.equal (count shut (fun _ -> true)) market.TargetSquadMax "down to the ceiling"

                  Expect.isGreaterThanOrEqual
                      (count shut (fun p -> p.Position = GK))
                      (FreeAgency.keeperFloor market)
                      "with its keepers"

                  let weeksLater =
                      [ 1..8 ]
                      |> List.fold
                          (fun (gs: GameState) week ->
                              let monday =
                                  { gs with
                                      CurrentDate = DateTime(2026, 9, 7).AddDays(float (7 * (week - 1))) }

                              SquadUpkeep.run (WorldTestContext.at monday) monday)
                          shut

                  Expect.isLessThanOrEqual (count weeksLater (fun _ -> true)) market.TargetSquadMax "and it stays there"

              testCase "a club still over its ceiling the morning after the deadline is trimmed"
              <| fun _ ->
                  let squad =
                      [ for i in 1 .. market.TargetSquadMax + 1 ->
                            mkPlayer i (ClubId 1) (if i < 4 then GK else MC) 80 1_000m<eur> ]

                  let sizeOn (date: DateTime) =
                      let gs =
                          { world [ mkClub (ClubId 1) 6000 50_000_000m<eur> (squad |> List.map _.Id) ] squad with
                              CurrentDate = date }

                      (SquadUpkeep.run (WorldTestContext.at gs) gs |> GameState.getSquad (ClubId 1)).Length

                  Expect.equal (sizeOn (DateTime(2026, 9, 1))) market.TargetSquadMax "a late signing makes room"
                  Expect.equal (sizeOn (DateTime(2026, 9, 2))) squad.Length "only on that day"

              testCase "a wage bill follows a loan both ways and a raise in between stays with the owner"
              <| fun _ ->
                  let lent = mkPlayer 1 (ClubId 2) ST 100 1_000m<eur>
                  let year = Finance.annualWage 1_000m<eur>

                  let start =
                      world
                          [ mkClub (ClubId 1) 5000 50_000_000m<eur> []
                            mkClub (ClubId 2) 7000 50_000_000m<eur> [ lent.Id ] ]
                          [ lent ]
                      |> Economy.refreshWageCommitments

                  let bills (gs: GameState) =
                      gs.Clubs[ClubId 1].Finance.WageCommitment, gs.Clubs[ClubId 2].Finance.WageCommitment

                  let isTrue (gs: GameState) message =
                      Expect.equal (bills gs) (bills (Economy.refreshWageCommitments gs)) message

                  let half = year * decimal market.LoanDestinationWageShare

                  let away =
                      match Loans.send market (ClubId 2) (ClubId 1) lent.Id start with
                      | Ok gs -> gs
                      | Error reason -> failtestf "the loan failed: %A" reason

                  Expect.equal (bills away) (half, year - half) "the borrower pays its share from the first day"

                  let raised =
                      { away with
                          Players =
                              away.Players
                              |> Map.add
                                  lent.Id
                                  { lent with
                                      Affiliation =
                                          match lent.Affiliation with
                                          | Contracted(club, contract) ->
                                              Contracted(club, { contract with Salary = 2_000m<eur> })
                                          | other -> other } }
                      |> TransferMarket.ownerPaysRaise lent.Id 1_000m<eur> 2_000m<eur>
                      |> Economy.refreshWageCommitments

                  Expect.equal (bills raised) (half, 2m * year - half) "the owner pays all of the raise"

                  let ends = raised.Market.Loans[lent.Id].Ends

                  match TransferMarket.endLoanInGame ends lent.Id raised with
                  | Ok home ->
                      Expect.equal (bills home) (Money.zero, 2m * year) "and the whole wage once he is home"
                      isTrue home "with nothing left to correct on Monday"
                  | Error reason -> failtestf "the loan did not end: %A" reason

              testCase "a borrower over its ceiling lets its own players go, never the one it has on loan"
              <| fun _ ->
                  // The borrowed player is the weakest of all, the first to leave if the club could give him up.
                  let borrowed = mkPlayer 1 (ClubId 2) ST 40 1_000m<eur>

                  let own =
                      [ for i in 10 .. market.TargetSquadMax + 10 ->
                            mkPlayer i (ClubId 1) (if i < 14 then GK else MC) 80 1_000m<eur> ]

                  let loan: LoanAgreement =
                      { Player = borrowed.Id
                        Origin = ClubId 2
                        Destination = ClubId 1
                        Starts = openMonday
                        Ends = DateTime(2027, 6, 30)
                        WageShareOrigin = 0.5m
                        WageShareDestination = 0.5m
                        BuyOption = None
                        RecallDate = None }

                  let start =
                      { world
                            [ mkClub (ClubId 1) 5000 50_000_000m<eur> (borrowed.Id :: (own |> List.map _.Id))
                              mkClub (ClubId 2) 7000 50_000_000m<eur> [] ]
                            (borrowed :: own) with
                          CurrentDate = DateTime(2026, 8, 31) }

                  let start =
                      { start with
                          Market =
                              { start.Market with
                                  Loans = Map.ofList [ borrowed.Id, loan ] } }

                  let shut = SquadUpkeep.run (WorldTestContext.at start) start
                  Expect.equal (Player.clubOf shut.Players[borrowed.Id]) (Some(ClubId 2)) "he is still his owner's"

                  Expect.equal
                      (GameState.getSquad (ClubId 1) shut
                       |> List.filter (fun p -> (Player.contractOf p).IsSome)
                       |> List.length)
                      market.TargetSquadMax
                      "and the squad is down to the ceiling" ]

    let private freeAgentTests =
        let freeAgent (position: Position) =
            mkPlayer 500 (ClubId 0) position 80 Money.zero

        // Two keepers above the floor would hide the keeper rules, so the squad has exactly the keepers it needs.
        let clubWith (count: int) (keepers: int) (change: ClubFinance -> ClubFinance) (position: Position) =
            let squad = depth (ClubId 1) 1 keepers count

            let club =
                mkClub (ClubId 1) 6000 50_000_000m<eur> (squad |> List.map _.Id)
                |> withFinance change

            { world [ club ] (freeAgent position :: squad) with
                UserClubId = ClubId 1 }

        let keepers = FreeAgency.keeperFloor market

        let sign gs =
            Transfers.handle engine gs (SignFreeAgent(ClubId 1, PlayerId 500))

        let refused reason =
            Error(TransferError.FreeAgentRefused reason)

        let withoutRoom (f: ClubFinance) =
            { f with
                WageBudget = 1_000_000m<eur>
                WageCommitment = 1_000_000m<eur> }

        let withoutPurse (f: ClubFinance) = { f with TransferBudget = Money.zero }

        let embargo (f: ClubFinance) =
            { f with
                Control = FinancialControl.Embargo }

        testList
            "signing a player without a club"
            [ testCase
                  "he signs on the club's wage with the window shut, his own fee leaves the transfer budget, and no club is paid"
              <| fun _ ->
                  let gs =
                      { clubWith 25 keepers id ST with
                          CurrentDate = DateTime(2026, 10, 14) }

                  let before = gs.Clubs[ClubId 1].Finance
                  let fee = FreeAgency.feeAsked market gs.Players[PlayerId 500]

                  Expect.equal
                      fee
                      (Money.ofDecimal (
                          Math.Round(Money.toDecimal (Player.playerValue 80) * decimal market.FreeAgentFeeShare)
                      ))
                      "he asks a share of what he is worth"

                  match sign gs with
                  | Error e -> failtestf "he should sign, got %A" e
                  | Ok after ->
                      let contract = (Player.contractOf after.Players[PlayerId 500]).Value

                      Expect.equal
                          (Player.clubOf after.Players[PlayerId 500])
                          (Some(ClubId 1))
                          "he is a player of the club"

                      Expect.equal contract.Salary (Wages.at gs.Clubs[ClubId 1] 80) "on the club's wage for his level"
                      let paid = after.Clubs[ClubId 1].Finance
                      Expect.equal paid.Cash (before.Cash - fee) "his fee is paid in cash"
                      Expect.equal paid.TransferBudget (before.TransferBudget - fee) "out of the transfer budget"

                      Expect.equal
                          (paid.Ledger.Head.Cause, paid.Ledger.Head.Amount)
                          (LedgerCause.Paid LedgerItem.SigningFee, fee)
                          "and the books say what for"

                      Expect.equal after.Market.Completed.Head.Route TransferPath.FreeAgent "a free move"
                      Expect.equal after.Market.Completed.Head.Fee Money.zero "with nothing for a club"

              testCase "every reason to refuse is told apart, and a refusal changes nothing"
              <| fun _ ->
                  let reasonOf gs = sign gs |> Result.map ignore

                  Expect.equal
                      (reasonOf (clubWith market.TargetSquadMax keepers id ST))
                      (refused FreeAgentRefusal.SquadFull)
                      "no place"

                  Expect.equal
                      (reasonOf (clubWith 25 keepers withoutRoom ST))
                      (refused FreeAgentRefusal.NoWageRoom)
                      "no wage room"

                  Expect.equal
                      (reasonOf (clubWith 25 keepers embargo ST))
                      (refused FreeAgentRefusal.Embargoed)
                      "an embargo"

                  Expect.equal
                      (reasonOf (clubWith 25 keepers withoutPurse ST))
                      (refused FreeAgentRefusal.NoFeeRoom)
                      "no money for his fee"

                  let taken = clubWith 25 keepers id ST

                  let contracted =
                      { taken with
                          Players =
                              taken.Players
                              |> Map.add (PlayerId 500) (mkPlayer 500 (ClubId 3) ST 80 1_000m<eur>) }

                  Expect.equal (reasonOf contracted) (refused FreeAgentRefusal.NotFree) "he has a club"

              testCase "one a week: the second waits until seven days have passed"
              <| fun _ ->
                  let gs = clubWith 25 keepers id ST
                  let other = mkPlayer 501 (ClubId 0) DC 80 Money.zero

                  let gs =
                      { gs with
                          Players = gs.Players |> Map.add other.Id other }

                  let after =
                      sign gs
                      |> Result.defaultWith (fun e -> failtestf "the first should sign, got %A" e)

                  let second (days: float) =
                      Transfers.handle
                          engine
                          { after with
                              CurrentDate = after.CurrentDate.AddDays days }
                          (SignFreeAgent(ClubId 1, other.Id))
                      |> Result.map ignore

                  Expect.equal (second 6.0) (refused FreeAgentRefusal.WaitAWeek) "too soon"
                  Expect.equal (second 7.0) (Ok()) "a week later"

              testCase
                  "a club that cannot field a team signs past the embargo, the ceiling and the wage room, and only then"
              <| fun _ ->
                  let broke = withoutRoom >> withoutPurse >> embargo
                  let signs gs = sign gs |> Result.isOk

                  // There is nothing left for his fee, so he comes without one.
                  let desperate = clubWith (engine.MinSquad - 1) keepers broke ST

                  match sign desperate with
                  | Error e -> failtestf "a team too short takes anyone, got %A" e
                  | Ok after ->
                      Expect.equal
                          after.Clubs[ClubId 1].Finance.Cash
                          desperate.Clubs[ClubId 1].Finance.Cash
                          "the empty purse pays nothing"

                  Expect.isTrue (signs (clubWith 25 (keepers - 1) broke GK)) "a club short of keepers takes one"
                  Expect.isFalse (signs (clubWith 25 (keepers - 1) broke ST)) "but not a striker"
                  Expect.isFalse (signs (clubWith 25 keepers broke GK)) "nor a keeper it does not need"

                  Expect.isTrue
                      (signs (clubWith market.TargetSquadMax (keepers - 1) broke GK))
                      "even with the squad full"

              testCase "a man who has just left a bigger club holds out, less every week, unless he is needed at once"
              <| fun _ ->
                  let left = DateTime(2026, 7, 6)

                  let after (days: int) (gs: GameState) =
                      let big = mkClub (ClubId 9) 9000 50_000_000m<eur> []

                      let spell =
                          { Club = big.Id
                            From = DateTime(2025, 7, 1)
                            Until = Some left
                            Appearances = 0
                            Goals = 0
                            Youth = false
                            SkillAtJoin = 80 }

                      { gs with
                          CurrentDate = left.AddDays(float days)
                          Clubs = gs.Clubs |> Map.add big.Id big
                          Players =
                              gs.Players
                              |> Map.change (PlayerId 500) (Option.map (fun p -> { p with History = [ spell ] })) }

                  let answerAfter days =
                      clubWith 25 keepers id ST |> after days |> sign |> Result.map ignore

                  // Three thousand points below his last club, and he would start here: two steps down against one of minutes.
                  Expect.equal (answerAfter 0) (refused FreeAgentRefusal.HoldsOut) "he expects better at first"
                  Expect.equal (answerAfter market.FreeAgentPatienceDays) (Ok()) "and settles for it in time"

                  let short = clubWith (engine.MinSquad - 1) keepers id ST |> after 0
                  Expect.isOk (sign short) "a club that needs him today has him today"

              testCase "the biggest club that would play him has him the same day, on the terms anyone gets"
              <| fun _ ->
                  let man = freeAgent ST

                  let squadOf (id: int) (first: int) = depth (ClubId id) first keepers 25

                  let clubs =
                      [ for id, first, reputation in [ 1, 1, 5000; 2, 101, 7000; 3, 201, 6000 ] ->
                            let squad = squadOf id first
                            mkClub (ClubId id) reputation 50_000_000m<eur> (squad |> List.map _.Id), squad ]

                  let gs =
                      { world (clubs |> List.map fst) (man :: (clubs |> List.collect snd)) with
                          // A Wednesday in October: no weekly pass and no window.
                          CurrentDate = DateTime(2026, 10, 14) }

                  let next = SquadUpkeep.run (WorldTestContext.at gs) gs
                  Expect.equal (Player.clubOf next.Players[man.Id]) (Some(ClubId 2)) "he goes to the biggest"

                  let paid = gs.Clubs[ClubId 2].Finance.Cash - next.Clubs[ClubId 2].Finance.Cash
                  Expect.equal paid (FreeAgency.feeAsked market man) "for the fee he asks everybody"

                  // The same man, no better than what the clubs have, interests nobody.
                  let plain =
                      { gs with
                          Players = gs.Players |> Map.add man.Id { man with CurrentSkill = 60 } }

                  Expect.equal
                      (SquadUpkeep.run (WorldTestContext.at plain) plain).Players[man.Id].Affiliation
                      FreeAgent
                      "a club wants only a man who would play"

              testCase "he does not sign for a manager he cannot stand"
              <| fun _ ->
                  let coach = coachOf (ClubId 1)
                  let gs = clubWith 25 keepers id ST

                  // He would sit behind three better strikers, so there is little here for him but the wage.
                  let ahead = [ for i in 601..603 -> mkPlayer i (ClubId 1) ST 100 1_000m<eur> ]

                  let gs =
                      { gs with
                          Staff = Map.ofList [ coach.Id, coach ]
                          UserStaffId = coach.Id
                          Players = ahead |> List.fold (fun ps p -> Map.add p.Id p ps) gs.Players
                          Clubs =
                              gs.Clubs
                              |> Map.map (fun _ c ->
                                  { c with
                                      Squad = c.Squad @ (ahead |> List.map _.Id) }) }

                  Expect.isTrue (sign gs |> Result.isOk) "a stranger signs"

                  // Broken promises are the worst he can remember, and a handful are more than a wage can make up for.
                  let worst =
                      [ 1..6 ]
                      |> List.fold
                          (fun (s: GameState) _ ->
                              ManagerTrust.remember
                                  engine.Memory
                                  s.CurrentDate
                                  ManagerMemoryKind.PromiseBroken
                                  (PlayerId 500)
                                  s)
                          gs

                  Expect.equal (sign worst |> Result.map ignore) (refused FreeAgentRefusal.SaysNo) "he remembers" ]

    let private configTests =
        testList
            "config"
            [ testCase "a market or a board out of its bounds is refused by name"
              <| fun _ ->
                  Expect.isEmpty (MarketConfig.validate market) "the shipped market is valid"
                  Expect.isEmpty (EconomyConfig.validate economy) "and the shipped economy"

                  let marketCases =
                      [ "HeatNormalShare", { market with HeatNormalShare = 0.0 }
                        "HeatMin", { market with HeatMin = 1.2 }
                        "RichBuyerPremium", { market with RichBuyerPremium = -0.1 }
                        "HaggleSpread", { market with HaggleSpread = 1.0 }
                        "StrainedPriceDiscount",
                        { market with
                            StrainedPriceDiscount = 1.5 }
                        "AgencyWageCutMax", { market with AgencyWageCutMax = 1.0 }
                        "WageStretch", { market with WageStretch = -0.1 }
                        "UpgradesPerWindow", { market with UpgradesPerWindow = 0 }
                        "FreeAgentFeeShare", { market with FreeAgentFeeShare = 1.0 }
                        "FreeAgentPatienceDays",
                        { market with
                            FreeAgentPatienceDays = 0 } ]

                  for name, broken in marketCases do
                      Expect.exists (MarketConfig.validate broken) (fun e -> e.Contains name) $"{name} is checked"

                  let economyCases =
                      [ "WageScaleAim", { economy with WageScaleAim = 0.0 }
                        "WageScaleMin", { economy with WageScaleMin = 1.5 } ]

                  for name, broken in economyCases do
                      Expect.exists (EconomyConfig.validate broken) (fun e -> e.Contains name) $"{name} is checked"

                  let brokenModel =
                      { identity with
                          WinNow =
                              { identity.WinNow with
                                  SaleReinvestShare = 1.5 } }

                  Expect.exists
                      (IdentityConfig.validate brokenModel)
                      (fun e -> e.Contains "SaleReinvestShare")
                      "and so is a club model" ]

    let private gateTests =
        testList
            "gates"
            [ testCase "every other club is paid its gate on the day the user plays, once"
              <| fun _ ->
                  let balance = FootballEngine.Core.Match.BalanceConfig.defaultConfig

                  let rec toMatchDay (clock: WorldClock) (state: GameState) =
                      match WorldScheduler.executeDayWithBalance (balance, PauseBeforeUserMatch, clock, state) with
                      | Error failure -> failtest failure.Message
                      | Ok day when day.PausedMatch.IsSome -> day.Clock, day.State
                      | Ok day -> toMatchDay day.Clock day.State

                  let clock, paused =
                      toMatchDay (WorldClockOps.init ()) (WorldGenerationTests.generate 0xC02UL [])

                  // The order the app follows: the world stops for the user's match and the others are played after it.
                  let day = WorldRunner.runAiFixturesWithBalance balance clock paused

                  let professional id =
                      day.GameState.Clubs[id].Kind = ClubKind.Professional

                  let others =
                      day.PlayedMatches
                      |> List.map snd
                      |> List.filter (fun f -> professional f.HomeClubId && professional f.AwayClubId)

                  Expect.isNonEmpty others "other clubs play on the user's day"

                  for fixture in others do
                      let gates =
                          day.GameState.Clubs[fixture.HomeClubId].Finance.Ledger
                          |> List.filter (fun entry -> entry.OperationId = $"matchday:{int fixture.Id}")

                      Expect.hasLength gates 1 $"the home club of match {int fixture.Id} is paid once" ]

    let tests =
        testList
            "FootballEngine.Core.World.MarketMoney"
            [ priceTests
              boardTests
              wageTests
              squadTests
              freeAgentTests
              gateTests
              configTests ]
