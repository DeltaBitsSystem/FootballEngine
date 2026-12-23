namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Agents
open FootballEngine.World.Phases
open FootballEngine.World.Pulse
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.Core.Tests.Infrastructure.WorldFixtures

/// A club's facilities, its shirt deal and the financial control it is under: what each costs, what each changes,
/// and when each changes.
module ClubFacilitiesTests =

    let private infra = InfrastructureConfig.defaults
    let private economy = EconomyConfig.defaults
    let private control = FinanceControlConfig.defaults
    let private openMonday = DateTime(2026, 7, 6)

    let private at (level: int) (club: Club) =
        { club with
            Infrastructure =
                { Academy = level
                  Training = level
                  Scouting = level } }

    let private withModel (model: ClubModel) (club: Club) =
        { club with
            Identity = { club.Identity with Model = model } }

    let private facilityTests =
        testList
            "facilities"
            [ testCase "the same young player grows more at a top training centre than at a poor one, on the same rolls"
              <| fun _ ->
                  let skillAfter (level: int) =
                      let p =
                          { mkPlayer 1 (ClubId 1) ST 90 1_000m<eur> with
                              PotentialSkill = 160
                              Birthday = DateTime(2008, 1, 1) }

                      let club = at level (mkClub (ClubId 1) 5000 10_000_000m<eur> [ p.Id ])
                      let gs = mkState openMonday [ club ] [ p ] [] []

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

                      trained.Players[p.Id].CurrentSkill

                  Expect.isGreaterThan (skillAfter infra.MaxLevel) (skillAfter 0) "better facilities, more growth"

              testCase "a higher academy level projects more potential into the same intake"
              <| fun _ ->
                  let gs = WorldGenerationTests.generate 0xFAC1UL []
                  let clubId = gs.UserClubId
                  let population = WorldEngineConfig.defaults.Population

                  let newest (g: GameState) =
                      g.Players.Values
                      |> Seq.filter (fun p -> p.Affiliation = YouthProspect clubId)
                      |> Seq.maxBy _.Id

                  let intakeAt (level: int) =
                      let state =
                          { gs with
                              Clubs = gs.Clubs |> Map.change clubId (Option.map (at level)) }

                      newest (YouthGen.generateOne population infra clubId state)

                  Expect.isGreaterThan
                      (intakeAt infra.MaxLevel).PotentialSkill
                      (intakeAt 0).PotentialSkill
                      "the academy's level adds potential"

              testCase "a club builds the facility its model prefers from its budget, and nothing it cannot pay for"
              <| fun _ ->
                  let funded (budget: Money) (club: Club) =
                      { club with
                          Finance =
                              { club.Finance with
                                  InfrastructureBudget = budget } }

                  let developer =
                      mkClub (ClubId 1) 5000 50_000_000m<eur> []
                      |> at 1
                      |> withModel YouthDeveloper
                      |> funded 10_000_000m<eur>

                  let built = ClubInfrastructure.build infra openMonday developer
                  let cost = infra.LevelCost * 2m

                  Expect.equal built.Infrastructure.Academy 2 "the developer builds its academy"
                  Expect.equal built.Infrastructure.Training 1 "and only that"
                  Expect.equal built.Finance.InfrastructureBudget (10_000_000m<eur> - cost) "the budget pays it"
                  Expect.equal built.Finance.Cash (developer.Finance.Cash - cost) "from the club's cash"

                  let chaser = developer |> withModel WinNow

                  Expect.equal
                      (ClubInfrastructure.build infra openMonday chaser).Infrastructure.Training
                      2
                      "a title chaser trains"

                  let unfunded = developer |> funded (cost - 1m<eur>)
                  Expect.equal (ClubInfrastructure.build infra openMonday unfunded) unfunded "no budget, no building"

                  let poor =
                      { developer with
                          Finance =
                              { developer.Finance with
                                  Cash = developer.Finance.BoardPolicy.MinimumCashReserve } }

                  Expect.equal (ClubInfrastructure.build infra openMonday poor) poor "never below the cash reserve"

              testCase "each level is paid for every week in the facilities bill"
              <| fun _ ->
                  let bill (level: int) =
                      let club = mkClub (ClubId 1) 5000 10_000_000m<eur> [] |> at level
                      let gs = mkState openMonday [ club ] [] [] []
                      (Economy.weeklyFacilitiesBills economy infra gs)[ClubId 1]

                  Expect.equal (bill 3 - bill 1) (infra.UpkeepPerLevelPerWeek * 6m) "two levels on three facilities" ]

    let private country (code: string) (confederation: Confederation) : CountryData =
        { Country =
            { Code = code
              Name = code
              Confederation = confederation
              Flag = None }
          Names = { FirstNames = []; LastNames = [] }
          LeagueNames = []
          LeagueRules = []
          Clubs = []
          Cups = []
          CupNames = []
          Culture = PlayingCulture.neutral
          Appearance = LookProfile.neutral }

    // Two countries of one confederation and one of another; the fixture clubs are Argentine.
    let private countries =
        [ country "ARG" CONMEBOL; country "URU" CONMEBOL; country "ESP" UEFA ]
        |> List.map (fun c -> c.Country.Code, c)
        |> Map.ofList

    // A head coach is a generated record; the market only needs one to exist, so one is borrowed and re-contracted.
    let private coachTemplate =
        lazy
            ((WorldGenerationTests.generate 0xFAC3UL []).Staff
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

    /// A deep squad for `clubId` with one striker of `strikerSkill` (id `firstId`) behind three stars, so he is a
    /// regular the club will sell at the market's ask, and depth that keeps every floor.
    let private sellerSquad (clubId: ClubId) (firstId: int) (strikerSkill: int) =
        mkPlayer firstId clubId ST strikerSkill 1_000m<eur>
        :: [ for i in firstId + 1 .. firstId + 3 -> mkPlayer i clubId MC 150 1_000m<eur> ]
        @ [ for i in firstId + 4 .. firstId + 29 ->
                let position =
                    match i % 8 with
                    | 0
                    | 1 -> GK
                    | 2 -> DC
                    | 3 -> DL
                    | 4 -> DR
                    | 5 -> MC
                    | 6 -> DM
                    | _ -> ML

                mkPlayer i clubId position 60 1_000m<eur> ]

    let private scoutingTests =
        testList
            "scouting reach"
            [ testCase
                  "a club sees its own country always, its confederation from the regional level, the world from the top"
              <| fun _ ->
                  let home = mkClub (ClubId 1) 5000 0m<eur> []

                  let watches level code =
                      ClubInfrastructure.watches infra countries (at level home) code

                  Expect.isTrue (watches 0 "ARG") "home"
                  Expect.isFalse (watches (infra.ScoutingRegionalLevel - 1) "URU") "below regional: not the neighbour"
                  Expect.isTrue (watches infra.ScoutingRegionalLevel "URU") "regional: the neighbour"
                  Expect.isFalse (watches (infra.ScoutingGlobalLevel - 1) "ESP") "below global: not another continent"
                  Expect.isTrue (watches infra.ScoutingGlobalLevel "ESP") "global: everywhere"

              testCase
                  "a weak network misreads a player within its error, the same way all season; a top one reads him true"
              <| fun _ ->
                  let p = mkPlayer 7 (ClubId 2) ST 100 1_000m<eur>
                  let club = mkClub (ClubId 1) 5000 0m<eur> []
                  let blind = at 0 club

                  let readings =
                      [ for id in 1..40 -> ClubInfrastructure.perceivedSkill infra { blind with Id = ClubId id } 2026 p ]

                  Expect.all
                      readings
                      (fun s -> abs (s - p.CurrentSkill) <= infra.ScoutingBaseError)
                      "within the base error"

                  Expect.isGreaterThan (readings |> List.distinct |> List.length) 1 "clubs misread him differently"

                  Expect.equal
                      (ClubInfrastructure.perceivedSkill infra blind 2026 p)
                      (ClubInfrastructure.perceivedSkill infra blind 2026 p)
                      "the same reading all season"

                  let perfect =
                      { infra with
                          ScoutingErrorPerLevel = infra.ScoutingBaseError }

                  Expect.equal (ClubInfrastructure.perceivedSkill perfect (at 1 club) 2026 p) p.CurrentSkill "no error"

              testCase
                  "an AI club with no network targets only its own league; a global network finds the striker abroad"
              <| fun _ ->
                  let local = sellerSquad (ClubId 1) 1 100
                  let abroad = sellerSquad (ClubId 3) 101 110

                  // The buyer has no striker: a positional gap.
                  let buyerSquad =
                      [ for i in 201..216 ->
                            mkPlayer
                                i
                                (ClubId 2)
                                (if i <= 202 then GK
                                 elif i <= 206 then DC
                                 else MC)
                                70
                                1_000m<eur> ]

                  let targetsAt (level: int) =
                      let clubs =
                          [ mkClub (ClubId 1) 3000 50_000_000m<eur> (local |> List.map _.Id)
                            at level (mkClub (ClubId 2) 3000 50_000_000m<eur> (buyerSquad |> List.map _.Id))
                            { mkClub (ClubId 3) 3000 50_000_000m<eur> (abroad |> List.map _.Id) with
                                Nationality = "ESP" } ]

                      let gs =
                          { mkState
                                openMonday
                                clubs
                                (local @ abroad @ buyerSquad)
                                [ coachFor (ClubId 1); coachFor (ClubId 2); coachFor (ClubId 3) ]
                                [] with
                              Countries = countries }

                      let balance = WorldTestContext.balance

                      ManagerAgent.targetsFor
                          balance.World.Engine.Market
                          balance.World.Engine.People
                          balance
                          (ClubId 2)
                          gs
                      |> List.map _.PlayerId

                  let blind = targetsAt 0
                  Expect.contains blind (PlayerId 1) "the local striker is seen"
                  Expect.isFalse (List.contains (PlayerId 101) blind) "the striker abroad is not"
                  Expect.contains (targetsAt infra.ScoutingGlobalLevel) (PlayerId 101) "a global network finds him" ]

    let private sponsorTests =
        let sponsor = SponsorConfig.defaults

        testList
            "sponsorship"
            [ testCase
                  "a deal is signed at the club's standing, pays weekly whatever the standing does, and renews when it ends"
              <| fun _ ->
                  let club = mkClub (ClubId 1) 5000 0m<eur> []
                  let gs = mkState openMonday [ club ] [] [] []
                  let signed = Economy.signSponsors economy sponsor false 2026 gs
                  let deal = signed.Clubs[ClubId 1].Finance.Sponsor.Value

                  Expect.equal deal.AnnualValue (Economy.sponsorValue economy club) "signed at the standing's rate"
                  Expect.equal deal.LastSeason (2026 + sponsor.DealSeasons - 1) "for DealSeasons seasons"

                  let risen =
                      { signed with
                          Clubs =
                              signed.Clubs
                              |> Map.change (ClubId 1) (Option.map (fun c -> { c with Reputation = 9000 })) }

                  Expect.equal
                      (Economy.sponsorshipPerWeek economy risen.Clubs[ClubId 1])
                      (Economy.sponsorshipPerWeek economy signed.Clubs[ClubId 1])
                      "a rise in standing does not reach a running deal"

                  let sameSeason = Economy.signSponsors economy sponsor false 2027 risen
                  Expect.equal sameSeason.Clubs[ClubId 1].Finance.Sponsor (Some deal) "still running"

                  let renewed = Economy.signSponsors economy sponsor false (deal.LastSeason + 1) risen

                  Expect.equal
                      renewed.Clubs[ClubId 1].Finance.Sponsor.Value.AnnualValue
                      (Economy.sponsorValue economy risen.Clubs[ClubId 1])
                      "renewed at the new standing"

              testCase "at world creation deals end in different seasons"
              <| fun _ ->
                  let clubs = [ for i in 1..6 -> mkClub (ClubId i) 5000 0m<eur> [] ]

                  let gs =
                      Economy.signSponsors economy sponsor true 2026 (mkState openMonday clubs [] [] [])

                  let ends =
                      gs.Clubs.Values
                      |> Seq.map (fun c -> c.Finance.Sponsor.Value.LastSeason)
                      |> Seq.distinct

                  Expect.equal (Seq.length ends) sponsor.DealSeasons "one end per season of the cycle" ]

    let private controlTests =
        let indebted (share: float) (club: Club) =
            let limit = Money.toFloat club.Finance.BoardPolicy.MaximumDebt

            { club with
                Finance =
                    { club.Finance with
                        Cash = Money.ofDecimal (decimal (-(share * limit))) } }

        testList
            "financial control"
            [ testCase "the debt climbs the stages and a stage lifts only past its recovery margin"
              <| fun _ ->
                  let stage current share =
                      FinanceControl.stageFor control current share

                  Expect.equal (stage FinancialControl.Clear 0.4) FinancialControl.Clear "under the alert line"
                  Expect.equal (stage FinancialControl.Clear 0.6) FinancialControl.Alert "alert"
                  Expect.equal (stage FinancialControl.Clear 0.8) FinancialControl.WageCap "wage cap"
                  Expect.equal (stage FinancialControl.Clear 1.1) FinancialControl.Embargo "embargo"

                  Expect.equal
                      (stage FinancialControl.Embargo 0.9)
                      FinancialControl.Embargo
                      "just under the line the embargo stays"

                  Expect.equal
                      (stage FinancialControl.Embargo (control.EmbargoDebtShare * control.RecoveryShare - 0.01))
                      FinancialControl.WageCap
                      "past the margin it falls to the stage the debt is in"

              testCase "under a wage cap the wage budget is cut to the bill already paid, and the change is news"
              <| fun _ ->
                  let club =
                      let c = mkClub (ClubId 1) 5000 10_000_000m<eur> [] |> indebted 0.8

                      { c with
                          Finance =
                              { c.Finance with
                                  WageBudget = 5_000_000m<eur>
                                  WageCommitment = 3_000_000m<eur> } }

                  let reviewed = FinanceControl.review control openMonday club
                  Expect.equal reviewed.Finance.Control FinancialControl.WageCap "capped"
                  Expect.equal reviewed.Finance.WageBudget 3_000_000m<eur> "no room above the bill"
                  Expect.equal (FinanceControl.changedOn openMonday reviewed) (Some FinancialControl.WageCap) "recorded"

                  let again = FinanceControl.review control (openMonday.AddMonths 1) reviewed
                  Expect.isNone (FinanceControl.changedOn (openMonday.AddMonths 1) again) "no change, no event"

                  let gs = mkState openMonday [ reviewed ] [] [] []
                  let _, news = Pressure.financialCrisis economy openMonday gs

                  Expect.isTrue
                      (news
                       |> List.exists (fun (kind, _, _, _, _) -> kind = NewsKind.WageCapImposed(ClubId 1)))
                      "the wage cap is news on the day"

              testCase "an embargoed club cannot make an offer, and an AI club under embargo opens no talks"
              <| fun _ ->
                  let embargoed =
                      FinanceControl.review
                          control
                          openMonday
                          (mkClub (ClubId 1) 5000 10_000_000m<eur> [] |> indebted 1.2)

                  Expect.isTrue (FinanceControl.embargoed embargoed.Finance) "the fixture is embargoed"

                  let player = mkPlayer 5 (ClubId 2) ST 100 1_000m<eur>
                  let seller = mkClub (ClubId 2) 5000 10_000_000m<eur> [ player.Id ]
                  let gs = mkState openMonday [ embargoed; seller ] [ player ] [] []

                  let result =
                      Transfers.decide
                          MarketConfig.defaults
                          PeopleConfig.defaults
                          gs
                          (TransferCommand.MakeOffer(ClubId 1, player.Id, 1_000m<eur>))

                  Expect.equal result (Error RegistrationEmbargo) "the offer is refused" ]

    let tests =
        testList "FootballEngine.Core.World.ClubFacilities" [ facilityTests; scoutingTests; sponsorTests; controlTests ]
