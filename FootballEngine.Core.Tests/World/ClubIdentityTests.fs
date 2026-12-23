namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Agents
open FootballEngine.World.Supervisors
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.Core.Tests.Infrastructure.WorldFixtures

/// A club's identity: how it is read from what the club is, and what it changes in the board's budget, the price the
/// club asks for its players, the coach it wants and the club new owners make of it.
module ClubIdentityTests =

    let private identity = IdentityConfig.defaults
    let private market = WorldEngineConfig.defaults.Market

    let private withModel (model: ClubModel) (club: Club) =
        { club with
            Identity =
                { club.Identity with
                    Model = model
                    Patience = (ClubPolicy.profile identity model).Patience } }

    let private club (id: int) (reputation: int) =
        mkClub (ClubId id) reputation 50_000_000m<eur> []

    let private modelTests =
        testList
            "model"
            [ testCase
                  "a famous club with the money for it chases trophies, and the same club poorer than its peers does not"
              <| fun _ ->
                  let big = club 1 8000
                  Expect.equal (ClubPolicy.modelFor identity 0 0.0 big) WinNow "level with its peers in cash"
                  Expect.equal (ClubPolicy.modelFor identity 0 -0.5 big) SmartValue "far poorer than its name"

              testCase "a strong academy makes a youth developer; an ordinary academy at the same club does not"
              <| fun _ ->
                  let mid = club 1 5000

                  Expect.equal
                      (ClubPolicy.modelFor identity 0 0.0 { mid with AcademyQuality = 1.2 })
                      YouthDeveloper
                      "strong academy"

                  Expect.equal (ClubPolicy.modelFor identity 0 0.0 mid) Balanced "ordinary academy"

              testCase "a small club lives on its own country; one just above the line plays the open market"
              <| fun _ ->
                  Expect.equal (ClubPolicy.modelFor identity 0 0.0 (club 1 3000)) LocalCore "small"

                  Expect.equal
                      (ClubPolicy.modelFor identity 0 0.0 (club 1 (identity.LocalCoreReputation + 100)))
                      Balanced
                      "just above"

              testCase "reading every club twice gives the same identities, keeps philosophies and skips national teams"
              <| fun _ ->
                  let national =
                      { club 9 9000 with
                          Kind = NationalTeam "ARG"
                          Identity = ClubPolicy.neutral identity (Some Philosophy.Pressing) }

                  let clubs =
                      [ { club 1 8000 with
                            Identity = ClubPolicy.neutral identity (Some Philosophy.Fortress) }
                        club 2 5000
                        club 3 3000
                        national ]
                      |> List.map (fun c -> c.Id, c)
                      |> Map.ofList

                  let first = ClubPolicy.assignAll identity Map.empty clubs
                  let second = ClubPolicy.assignAll identity Map.empty clubs

                  Expect.equal first second "deterministic"
                  Expect.equal first[ClubId 9] national "the national team is untouched"
                  Expect.equal first[ClubId 1].Identity.Philosophy (Some Philosophy.Fortress) "philosophy kept"
                  Expect.equal first[ClubId 3].Identity.Model LocalCore "the small club was read"

                  Expect.equal
                      first[ClubId 3].Identity.Patience
                      identity.LocalCore.Patience
                      "patience comes from the model" ]

    // Three clubs alike in everything but their model, outside every league, so each gets the same plan.
    let private budgetState (crisis: bool) =
        let cash = if crisis then -1_000_000_000m<eur> else 80_000_000m<eur>

        let clubs =
            [ withModel Balanced (mkClub (ClubId 1) 6000 cash [])
              withModel WinNow (mkClub (ClubId 2) 6000 cash [])
              withModel YouthDeveloper (mkClub (ClubId 3) 6000 cash []) ]
            |> List.map (fun c ->
                { c with
                    Finance =
                        { c.Finance with
                            BoardPolicy =
                                { c.Finance.BoardPolicy with
                                    MaximumDebt = 1_000_000m<eur>
                                    MinimumCashReserve = 1_000_000m<eur> } } })

        mkState (DateTime(2026, 7, 1)) clubs [] [] []
        |> Economy.resetBudgets WorldEngineConfig.defaults.Economy WorldEngineConfig.defaults.Infrastructure identity
        |> fun gs -> gs.Clubs |> Map.map (fun _ c -> c.Finance)

    let private budgetTests =
        testList
            "season budget"
            [ testCase
                  "a title chaser's board releases more for transfers and wages, a developer's more for its academy"
              <| fun _ ->
                  let finances = budgetState false

                  let balanced, winNow, youth =
                      finances[ClubId 1], finances[ClubId 2], finances[ClubId 3]

                  Expect.isGreaterThan balanced.TransferBudget 0m<eur> "the plan releases transfer money"

                  Expect.isGreaterThan winNow.TransferBudget balanced.TransferBudget "WinNow spends more on fees"
                  Expect.isGreaterThan winNow.WageBudget balanced.WageBudget "and on wages"
                  Expect.isLessThan youth.TransferBudget balanced.TransferBudget "a developer buys less"

                  Expect.isGreaterThan youth.InfrastructureBudget balanced.InfrastructureBudget "and builds more"

                  Expect.floatClose
                      Accuracy.medium
                      (float (winNow.TransferBudget / balanced.TransferBudget))
                      identity.WinNow.TransferShare
                      "the share is the profile's"

              testCase "a club in crisis spends no more than the plan whatever its model, and nothing on infrastructure"
              <| fun _ ->
                  let finances = budgetState true
                  let balanced, winNow = finances[ClubId 1], finances[ClubId 2]

                  Expect.isLessThanOrEqual winNow.WageBudget balanced.WageBudget "no wage push in crisis"
                  Expect.isLessThanOrEqual winNow.TransferBudget balanced.TransferBudget "no transfer push"
                  Expect.equal winNow.InfrastructureBudget 0m<eur> "no infrastructure spending" ]

    let private starter = mkPlayer 1 (ClubId 1) ST 100 1_000m<eur>
    let private value = Player.playerValue starter.CurrentSkill

    let private askAt (model: ClubModel) (rank: int) (player: Player) =
        ClubPolicy.askingPrice market identity (withModel model (club 1 6000)) rank player

    let private sellerTests =
        testList
            "seller"
            [ testCase
                  "a title chaser asks at least four times value for a starter; a balanced club asks the market price"
              <| fun _ ->
                  let marketAsk = TransferNegotiation.askingPrice market false 0 starter

                  Expect.equal (askAt Balanced 0 starter) marketAsk "Balanced is the market"

                  Expect.isGreaterThanOrEqual
                      (askAt WinNow 0 starter)
                      (value * decimal identity.WinNow.StarterReleaseMultiple)
                      "WinNow protects its starter"

              testCase "a youth developer sells a starter at a profit, far below what a title chaser asks"
              <| fun _ ->
                  let youthAsk = askAt YouthDeveloper 0 starter
                  Expect.isGreaterThan youthAsk value "at a profit"
                  Expect.isLessThan youthAsk (askAt WinNow 0 starter) "a willing seller"

              testCase "a club that lives on its own country asks a premium for its own players only"
              <| fun _ ->
                  let local = askAt LocalCore 10 starter
                  let foreign = askAt LocalCore 10 { starter with Nationality = "BRA" }

                  Expect.floatClose
                      Accuracy.medium
                      (float (local / foreign))
                      identity.LocalCore.HomegrownMultiple
                      "the premium is the profile's"

              testCase "a club in crisis protects no one: whatever its model, it asks the market's crisis price"
              <| fun _ ->
                  let broke =
                      { withModel WinNow (club 1 6000) with
                          Finance =
                              { (club 1 6000).Finance with
                                  Cash = -1_000_000_000m<eur> } }

                  Expect.equal
                      (ClubPolicy.askingPrice market identity broke 0 starter)
                      (TransferNegotiation.askingPrice market true 0 starter)
                      "the market's crisis price"

              testCase
                  "through the transfer desk, one bid buys a developer's starter and is turned down by a title chaser"
              <| fun _ ->
                  let date = DateTime(2026, 7, 6)
                  // The star at rank 0, enough depth above the squad floor and three keepers.
                  let squad =
                      mkPlayer 1 (ClubId 1) ST 120 1_000m<eur>
                      :: [ for i in 2..26 -> mkPlayer i (ClubId 1) (if i <= 4 then GK else MC) 60 1_000m<eur> ]

                  let fee = Player.playerValue 120 * 2m

                  // Plain prices, so the only thing between the two sellers is their model.
                  let plain =
                      { MarketConfig.defaults with
                          HeatElasticity = 0.0
                          HaggleSpread = 0.0
                          RichBuyerPremium = 0.0 }

                  let stageFor (model: ClubModel) =
                      let seller =
                          withModel model (mkClub (ClubId 1) 6000 50_000_000m<eur> (squad |> List.map _.Id))

                      let buyer = mkClub (ClubId 2) 6000 500_000_000m<eur> []

                      let state =
                          mkState
                              date
                              [ seller; buyer ]
                              squad
                              []
                              [ negotiation 1 (ClubId 2) (ClubId 1) (PlayerId 1) (OfferMade fee) (date.AddDays 10.0) ]

                      // The seller answers when the bidding window closes, BidWindowDays after the bid.
                      let next =
                          [ 0 .. MarketConfig.defaults.BidWindowDays - 1 ]
                          |> List.fold
                              (fun (s: GameState) day ->
                                  let s =
                                      { s with
                                          CurrentDate = date.AddDays(float day) }

                                  TransferSupervisor.advance (WorldTestContext.withMarket plain s) s)
                              state

                      next.PendingNegotiations[NegotiationId 1].Stage

                  match stageFor YouthDeveloper with
                  | AwaitingPlayerResponse(agreed, _) -> Expect.equal agreed fee "the developer takes the bid"
                  | other -> failtestf "the developer should accept, got %A" other

                  match stageFor WinNow with
                  | NegotiationStage.RejectedByClub _ -> ()
                  | other -> failtestf "the title chaser should refuse, got %A" other ]

    let private boardTests =
        testList
            "board revision"
            [ testCase
                  "a title chaser on course adds part of its spare cash to transfers; off course it changes nothing"
              <| fun _ ->
                  let winNow =
                      { withModel WinNow (club 1 8000) with
                          ObjectiveExpectedRank = 3 }

                  let spare = winNow.Finance.Cash - winNow.Finance.BoardPolicy.MinimumCashReserve

                  match ClubAgent.revise identity winNow (Some 2) with
                  | Some(ReviseBudget(_, budget, PushForObjective)) ->
                      Expect.equal
                          budget.Transfers
                          (winNow.Finance.TransferBudget + spare * decimal identity.WinNow.WinterPushShare)
                          "the push is the profile's share of spare cash"
                  | other -> failtestf "expected a push, got %A" other

                  Expect.isNone (ClubAgent.revise identity winNow (Some 5)) "behind its expected finish"

                  Expect.isNone
                      (ClubAgent.revise identity (withModel Balanced winNow) (Some 2))
                      "a balanced board holds"

              testCase "a developer moves unspent transfer money into its academy; a club in the red revises nothing"
              <| fun _ ->
                  let youth = withModel YouthDeveloper (club 1 5000)
                  let unspent = Finance.availableForTransfers youth.Finance

                  match ClubAgent.revise identity youth None with
                  | Some(ReviseBudget(_, budget, InvestInInfrastructure)) ->
                      let shift = unspent * decimal identity.YouthDeveloper.WinterInfrastructureShift
                      Expect.equal budget.Transfers (youth.Finance.TransferBudget - shift) "taken from transfers"

                      Expect.equal
                          budget.Infrastructure
                          (youth.Finance.InfrastructureBudget + shift)
                          "given to infrastructure"
                  | other -> failtestf "expected an investment, got %A" other

                  let broke =
                      { youth with
                          Finance = { youth.Finance with Cash = -1m<eur> } }

                  Expect.isNone (ClubAgent.revise identity broke None) "nothing spare"

              testCase "the supervisor applies one revision per club and leaves it in the club's finance events"
              <| fun _ ->
                  let youth = withModel YouthDeveloper (club 1 5000)
                  let state = mkState (DateTime(2027, 1, 1)) [ youth ] [] [] []

                  let intent (transfers: Money) =
                      { AgentId = ClubAgentId youth.Id
                        Priority = 1
                        Payload =
                          ReviseBudget(
                              youth.Id,
                              { Transfers = transfers
                                Wages = youth.Finance.WageBudget
                                Infrastructure = 5m<eur> },
                              InvestInInfrastructure
                          ) }

                  let after =
                      FinanceSupervisor.resolve (WorldTestContext.at state) state [ intent 7m<eur>; intent 9m<eur> ]

                  let finance = after.Clubs[youth.Id].Finance
                  Expect.equal finance.TransferBudget 7m<eur> "the first revision stands"
                  Expect.equal finance.InfrastructureBudget 5m<eur> "infrastructure set"

                  Expect.exists
                      finance.Events
                      (function
                      | BudgetApproved id -> id.StartsWith "budget-revision:1:"
                      | _ -> false)
                      "the revision is traceable" ]

    let private coachTemplate =
        lazy
            ((WorldGenerationTests.generate 0xC0AC4UL []).Staff
             |> Map.values
             |> Seq.find (fun s -> s.Role = HeadCoach))

    let private coachWith (philosophy: Philosophy) (pride: int) =
        { coachTemplate.Value with
            Mind =
                { coachTemplate.Value.Mind with
                    Philosophy = philosophy
                    Pride = pride } }

    let private people = WorldEngineConfig.defaults.People

    let private coachTests =
        testList
            "coach fit"
            [ testCase "a club prefers the coach who plays its football, and a patient club prefers him more"
              <| fun _ ->
                  let patient =
                      { club 1 6000 with
                          Identity =
                              { Model = YouthDeveloper
                                Philosophy = Some Philosophy.Pressing
                                Patience = 90 } }

                  let hurried =
                      { patient with
                          Identity = { patient.Identity with Patience = 10 } }

                  let fit c coach =
                      ClubPolicy.coachFit identity people c coach

                  let ours = coachWith Philosophy.Pressing 10
                  let theirs = coachWith Philosophy.Fortress 10

                  Expect.isGreaterThan (fit patient ours) (fit patient theirs) "fit counts"

                  Expect.isGreaterThan
                      (fit patient ours - fit patient theirs)
                      (fit hurried ours - fit hurried theirs)
                      "and counts more for a patient club"

              testCase "an ambitious coach fits an ambitious board better than a modest one"
              <| fun _ ->
                  let ambitious =
                      { club 1 6000 with
                          Board = { Patience = 50; Ambition = 95 } }

                  let modest =
                      { ambitious with
                          Board = { Patience = 50; Ambition = 5 } }

                  let proud = coachWith Philosophy.Possession 20

                  Expect.isGreaterThan
                      (ClubPolicy.coachFit identity people ambitious proud)
                      (ClubPolicy.coachFit identity people modest proud)
                      "ambition matched" ]

    let private takeoverTests =
        testList
            "takeover"
            [ testCase "new owners of a famous club that has run out of money run it for value, and keep its football"
              <| fun _ ->
                  let famous =
                      { withModel WinNow (mkClub (ClubId 1) 8500 1_000m<eur> []) with
                          Identity =
                              { Model = WinNow
                                Philosophy = Some Philosophy.Possession
                                Patience = identity.WinNow.Patience } }

                  let peers =
                      [ for i in 2..5 -> mkClub (ClubId i) (4000 + i * 100) (decimal i * 10_000_000m<eur>) [] ]

                  let clubs = famous :: peers |> List.map (fun c -> c.Id, c) |> Map.ofList
                  let reread = ClubPolicy.reread identity Map.empty clubs famous

                  Expect.equal reread.Model SmartValue "run for value"
                  Expect.equal reread.Philosophy (Some Philosophy.Possession) "its football stays" ]

    let tests =
        testList
            "FootballEngine.Core.World.ClubIdentity"
            [ modelTests; budgetTests; sellerTests; boardTests; coachTests; takeoverTests ]
