namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.World
open FootballEngine.World.Agents
open FootballEngine.World.Phases
open FootballEngine.World.Supervisors
open FootballEngine.Core.Tests.World.WorldGenerationTests

/// The population over many seasons: renewals, youth intake and life cycle, the retired archive, the staff pool, and
/// the quality needs that drive the market. Each test sets one cause on a generated world and checks its one effect.
module PopulationTests =

    let private population = WorldEngineConfig.defaults.Population
    let private market = WorldEngineConfig.defaults.Market
    let private world = lazy (generate 0xB05UL [])

    let private aiClub (gs: GameState) : ClubId =
        gs.Clubs.Values
        |> Seq.filter (fun c -> c.Id <> gs.UserClubId)
        |> Seq.sortBy _.Id
        |> Seq.find (fun c ->
            (GameState.getSquad c.Id gs).Length >= 16
            && (GameState.headCoach c.Id gs).IsSome)
        |> _.Id

    let private setPlayer (id: PlayerId) (f: Player -> Player) (gs: GameState) : GameState =
        { gs with
            Players = Map.add id (f gs.Players[id]) gs.Players }

    // A generated world opens with a pool of free agents. Scenarios that place their own free players retire that pool
    // first, so the only candidates in the market are the ones the scenario names.
    let private withoutFreeAgents (gs: GameState) : GameState =
        { gs with
            Players =
                gs.Players
                |> Map.map (fun _ p ->
                    match p.Affiliation with
                    | FreeAgent -> { p with Affiliation = Retired }
                    | _ -> p) }

    let private nextPlayerId (gs: GameState) : PlayerId =
        if gs.Players.IsEmpty then
            PlayerId 1
        else
            PlayerId((Seq.max gs.Players.Keys |> int) + 1)

    /// Wages never block the case under test; every other field of the club is left as the world made it.
    let private richClub (club: ClubId) (gs: GameState) : GameState =
        { gs with
            Clubs =
                gs.Clubs
                |> Map.change
                    club
                    (Option.map (fun c ->
                        { c with
                            Finance =
                                { c.Finance with
                                    WageBudget = 1_000_000_000m<eur>
                                    WageCommitment = 0m<eur> } })) }

    /// The club's best player made to expire this season, at a given age and skill; everything else about him is kept.
    let private expiringStar (club: ClubId) (age: int) (skill: int) (gs: GameState) : PlayerId * GameState =
        let star = GameState.getSquad club gs |> List.maxBy _.CurrentSkill

        let gs =
            setPlayer
                star.Id
                (fun p ->
                    { p with
                        Birthday = DateTime(gs.Season - age, 1, 1)
                        CurrentSkill = skill
                        Status = Available
                        Mood =
                            { p.Mood with
                                Unrest = None
                                TransferListed = false
                                ClubListed = false }
                        Affiliation =
                            Contracted(
                                club,
                                { Salary = 1000m<eur>
                                  ExpiryYear = gs.Season
                                  Clauses = ContractClauses.none }
                            ) })
                gs

        star.Id, gs

    let private contractOf (pid: PlayerId) (gs: GameState) = Player.contractOf gs.Players[pid]

    let private withDate (date: DateTime) (gs: GameState) = { gs with CurrentDate = date }

    /// A season played out to the last fixture, with a table in place: the roll moves clubs on from standings only.
    let private finishFixtures (gs: GameState) =
        { gs with
            Competitions =
                gs.Competitions
                |> Map.map (fun _ comp ->
                    { comp with
                        Fixtures =
                            comp.Fixtures
                            |> Map.map (fun _ f ->
                                { f with
                                    Played = true
                                    HomeScore = Some 1
                                    AwayScore = Some 0 })
                        Standings =
                            comp.ClubIds
                            |> List.mapi (fun index clubId ->
                                clubId,
                                { ClubId = clubId
                                  Played = max 1 (comp.ClubIds.Length - 1)
                                  Won = max 1 (comp.ClubIds.Length - 1)
                                  Drawn = 0
                                  Lost = 0
                                  GoalsFor = comp.ClubIds.Length * 3 - index
                                  GoalsAgainst = index
                                  Points = comp.ClubIds.Length * 3 - index })
                            |> Map.ofList }) }

    /// Every contracted player of the club is set to one skill, so the club's median is exactly that skill.
    let private setSquadSkill (club: ClubId) (skill: int) (gs: GameState) : GameState =
        GameState.getSquad club gs
        |> List.fold (fun (acc: GameState) p -> setPlayer p.Id (fun q -> { q with CurrentSkill = skill }) acc) gs

    let tests =
        testList
            "population"
            [ testCase "a regular of an AI club is renewed with a raise and a term set by his age"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0
                  let gs = richClub club gs0
                  let pid, gs = expiringStar club 28 200 gs

                  let after =
                      Population.renewExpiring
                          MarketConfig.defaults
                          IdentityConfig.defaults
                          population
                          gs.Season
                          gs.CurrentDate
                          gs

                  match contractOf pid after with
                  | Some c ->
                      Expect.equal c.ExpiryYear (gs.Season + 3) "28-year-olds sign for three seasons"

                      Expect.equal
                          c.Salary
                          (Wages.at gs.Clubs[club] 200)
                          "an underpaid player renews at the wage his club pays his skill"
                  | None -> failtest "the renewed player still has a contract"

              testCase "an unhappy expiring player leaves free at the roll; a happy one stays"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0
                  let gs = richClub club gs0
                  let unhappy, gs = expiringStar club 28 200 gs

                  let gs =
                      setPlayer
                          unhappy
                          (fun p ->
                              { p with
                                  Mood =
                                      { p.Mood with
                                          Unrest = Some UnrestReason.LackOfMinutes } })
                          gs

                  let rolled =
                      WorldRunner.advanceToNextSeasonWithBalance
                          (FootballEngine.Core.Match.CareerBalance.forSave None)
                          (WorldClockOps.init ())
                          gs

                  Expect.equal
                      rolled.NextSeasonGs.Players[unhappy].Affiliation
                      FreeAgent
                      "a player with unrest refuses the terms"

              testCase "the club the user runs is never renewed automatically"
              <| fun _ ->
                  let gs0 = world.Value

                  let staff = gs0.Staff[gs0.UserStaffId]

                  let gs =
                      richClub gs0.UserClubId gs0
                      |> GameState.updateStaff
                          { staff with
                              Contract =
                                  Some
                                      { ClubId = gs0.UserClubId
                                        Salary = 1000m<eur>
                                        ExpiryYear = gs0.Season + 3 }
                              Status = Active }

                  let pid, gs = expiringStar gs.UserClubId 28 200 gs

                  let after =
                      Population.renewExpiring
                          MarketConfig.defaults
                          IdentityConfig.defaults
                          population
                          gs.Season
                          gs.CurrentDate
                          gs

                  Expect.equal
                      (contractOf pid after |> Option.map _.ExpiryYear)
                      (Some gs.Season)
                      "the user decides this contract"

              testCase "youth intake follows the club's reputation"
              <| fun _ ->
                  let gs0 = world.Value
                  let clubs = gs0.Clubs |> Map.keys |> List.ofSeq
                  let low, high = clubs[0], clubs[1]

                  let gs =
                      { gs0 with
                          Clubs =
                              gs0.Clubs
                              |> Map.add low { gs0.Clubs[low] with Reputation = 0 }
                              |> Map.add
                                  high
                                  { gs0.Clubs[high] with
                                      Reputation = 10000 } }

                  let count (state: GameState) (club: ClubId) =
                      state.Players.Values
                      |> Seq.filter (fun p -> p.Affiliation = YouthProspect club)
                      |> Seq.length

                  let before = count gs low, count gs high
                  let after = YouthSupervisor.intake population InfrastructureConfig.defaults gs

                  Expect.equal
                      (count after low - fst before)
                      (population.YouthIntakeBase)
                      "a club with no reputation takes the base intake"

                  Expect.equal
                      (count after high - snd before)
                      (population.YouthIntakeBase + population.YouthIntakeReputationBonus)
                      "a club with full reputation takes the bonus too"

              testCase "youth skill stays in range and below the potential it is given"
              <| fun _ ->
                  let gs0 = world.Value
                  let fresh = YouthSupervisor.intake population InfrastructureConfig.defaults gs0

                  let prospects =
                      fresh.Players.Values
                      |> Seq.filter (fun p ->
                          match p.Affiliation with
                          | YouthProspect _ -> not (gs0.Players.ContainsKey p.Id)
                          | _ -> false)
                      |> List.ofSeq

                  Expect.isNonEmpty prospects "the intake makes prospects"

                  for p in prospects do
                      Expect.isTrue
                          (p.CurrentSkill >= population.YouthSkillMin
                           && p.CurrentSkill <= population.YouthSkillMax)
                          $"skill {p.CurrentSkill} is out of the youth range"

                      Expect.isLessThanOrEqual p.CurrentSkill p.PotentialSkill "potential never sits below skill"

              testCase "a prospect promoted at 18 with potential above the median, released at 19 without it"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0
                  let gs = richClub club gs0 |> withDate (DateTime(gs0.Season + 1, 7, 1))
                  let template = GameState.getSquad club gs |> List.head
                  let promising = nextPlayerId gs

                  let gs =
                      { gs with
                          Players =
                              gs.Players
                              |> Map.add
                                  promising
                                  { template with
                                      Id = promising
                                      Birthday = DateTime(gs.CurrentDate.Year - 18, 1, 1)
                                      Affiliation = YouthProspect club
                                      CurrentSkill = 60
                                      PotentialSkill = 200 } }

                  let idle = PlayerId(int promising + 1)

                  let gs =
                      { gs with
                          Players =
                              gs.Players
                              |> Map.add
                                  idle
                                  { template with
                                      Id = idle
                                      Birthday = DateTime(gs.CurrentDate.Year - 19, 1, 1)
                                      Affiliation = YouthProspect club
                                      CurrentSkill = 55
                                      PotentialSkill = 58 } }

                  let after =
                      YouthSupervisor.lifecycle
                          population
                          IdentityConfig.defaults
                          { market with TargetSquadMax = 40 }
                          None
                          gs

                  match after.Players[promising].Affiliation with
                  | Contracted(c, _) -> Expect.equal c club "promoted to the club he came from"
                  | other -> failtestf "expected a contract, got %A" other

                  Expect.equal after.Players[idle].Affiliation FreeAgent "released at 19 without the potential to play"

              testCase "the user's prospects are not promoted or released by the world"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = gs0.UserClubId
                  let gs = richClub club gs0 |> withDate (DateTime(gs0.Season + 1, 7, 1))
                  let template = GameState.getSquad club gs |> List.head
                  let pid = nextPlayerId gs

                  let gs =
                      { gs with
                          Players =
                              gs.Players
                              |> Map.add
                                  pid
                                  { template with
                                      Id = pid
                                      Birthday = DateTime(gs.CurrentDate.Year - 19, 1, 1)
                                      Affiliation = YouthProspect club
                                      CurrentSkill = 55
                                      PotentialSkill = 58 } }

                  let after =
                      YouthSupervisor.lifecycle
                          population
                          IdentityConfig.defaults
                          { market with TargetSquadMax = 40 }
                          (Some club)
                          gs

                  Expect.equal after.Players[pid].Affiliation (YouthProspect club) "the user decides his own prospects"

              testCase
                  "a player retired four seasons ago is archived; his name still resolves; one retired last season is not"
              <| fun _ ->
                  let gs0 = world.Value
                  let season = gs0.Season
                  let template = gs0.Players.Values |> Seq.head
                  let old = nextPlayerId gs0
                  let recent = PlayerId(int old + 1)

                  let retired id name =
                      { template with
                          Id = id
                          Name = name
                          Affiliation = Retired }

                  let gs =
                      { gs0 with
                          Players =
                              gs0.Players
                              |> Map.add old (retired old "Long Gone")
                              |> Map.add recent (retired recent "Recent Veteran")
                          FormerPlayers =
                              gs0.FormerPlayers
                              |> Map.add
                                  old
                                  { Id = old
                                    Name = "Long Gone"
                                    Nationality = template.Nationality
                                    Birthday = template.Birthday
                                    Position = template.Position
                                    RetiredOn = DateTime(season - 4, 7, 1)
                                    LastClub = None
                                    Appearances = 0
                                    Goals = 0
                                    LeftFootball = false }
                              |> Map.add
                                  recent
                                  { Id = recent
                                    Name = "Recent Veteran"
                                    Nationality = template.Nationality
                                    Birthday = template.Birthday
                                    Position = template.Position
                                    RetiredOn = DateTime(season - 1, 7, 1)
                                    LastClub = None
                                    Appearances = 0
                                    Goals = 0
                                    LeftFootball = false } }

                  let after = Population.archiveRetired population gs gs

                  Expect.isFalse (after.Players.ContainsKey old) "four seasons out, the row has left the player map"
                  Expect.equal (GameState.playerName after old) (Some "Long Gone") "the archive still names him"
                  Expect.isTrue (after.Players.ContainsKey recent) "a season out, the row is still in place"

                  Expect.equal
                      (GameState.playerName after recent)
                      (Some "Recent Veteran")
                      "and his name resolves from either place"

              testCase "a player who retires at this roll gets his archive record from that roll"
              <| fun _ ->
                  let gs0 = world.Value
                  let template = gs0.Players.Values |> Seq.head
                  let pid = nextPlayerId gs0

                  let gs =
                      { gs0 with
                          Players =
                              gs0.Players
                              |> Map.add
                                  pid
                                  { template with
                                      Id = pid
                                      Affiliation = Retired } }

                  let after = Population.archiveRetired population gs0 gs
                  Expect.equal after.FormerPlayers[pid].RetiredOn gs.CurrentDate "dated by the roll that retired him"

              testCase "a coach past the retirement age with no club retires"
              <| fun _ ->
                  let gs0 = world.Value

                  let coach =
                      gs0.Staff.Values
                      |> Seq.find (fun s -> s.Role = HeadCoach && s.Id <> gs0.UserStaffId)

                  let gs =
                      GameState.updateStaff
                          { coach with
                              Birthday = DateTime(gs0.Season - population.StaffRetireAge - 3, 1, 1)
                              Contract = None
                              Status = StaffStatus.Unemployed }
                          gs0

                  let after = Population.retireStaff population gs
                  Expect.equal after.Staff[coach.Id].Status StaffRetired "an unemployed coach of retirement age retires"

              testCase
                  "an employed head coach past the age retires when his contract has run out, and the club hires another"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0
                  let coach = (GameState.headCoach club gs0).Value

                  let gs =
                      GameState.updateStaff
                          { coach with
                              Birthday = DateTime(gs0.Season - population.StaffRetireAge - 3, 1, 1)
                              Contract =
                                  Some
                                      { ClubId = club
                                        Salary = 1000m<eur>
                                        ExpiryYear = gs0.Season - 1 } }
                          gs0

                  let after = Population.retireStaff population gs
                  Expect.equal after.Staff[coach.Id].Status StaffRetired "the old coach retires"

                  match GameState.headCoach club after with
                  | Some successor -> Expect.notEqual successor.Id coach.Id "a new coach is in charge"
                  | None -> failtest "the club is left without a head coach"

              testCase "the coach pool is refilled to one candidate per club"
              <| fun _ ->
                  let gs0 = world.Value

                  let emptied =
                      { gs0 with
                          Staff =
                              gs0.Staff
                              |> Map.map (fun _ s ->
                                  if s.Status = StaffStatus.Unemployed then
                                      { s with Status = Active }
                                  else
                                      s) }

                  let hireable (gs: GameState) =
                      gs.Staff.Values
                      |> Seq.filter (fun s ->
                          s.Status = StaffStatus.Unemployed
                          && s.Id <> gs.UserStaffId
                          && (s.Role = HeadCoach || Staff.canBecomeHeadCoach s))
                      |> Seq.length

                  let after = Population.refillCoachPool population emptied
                  Expect.isGreaterThanOrEqual (hireable after) gs0.Clubs.Count "every club has a candidate to hire"

              testCase
                  "a club's squad needs a quality upgrade at a position that trails its XI by more than the tolerance"
              <| fun _ ->
                  let gs0 = world.Value
                  let template = gs0.Players.Values |> Seq.head

                  let squad =
                      [ for i in 0..9 ->
                            { template with
                                Id = PlayerId(800000 + i)
                                Position = DC
                                CurrentSkill = 170
                                Status = Available } ]
                      @ [ { template with
                              Id = (PlayerId 800010)
                              Position = ST
                              CurrentSkill = 130
                              Status = Available } ]

                  let needs = SquadAnalysis.assessNeeds market squad
                  Expect.contains needs (NeedsQualityUpgrade ST) "the striker trails the XI by more than the gap"
                  Expect.isFalse (List.contains (NeedsQualityUpgrade DC) needs) "the defenders are the XI"

              testCase "quality needs are capped per window"
              <| fun _ ->
                  let gs0 = world.Value
                  let template = gs0.Players.Values |> Seq.head

                  let at (i: int) (pos: Position) (skill: int) =
                      { template with
                          Id = PlayerId(810000 + i)
                          Position = pos
                          CurrentSkill = skill
                          Status = Available }

                  let squad =
                      [ for i in 0..6 -> at i DC 180 ]
                      @ [ at 20 ST 130; at 21 MC 130; at 22 AML 130; at 23 AMR 130 ]

                  let quality =
                      SquadAnalysis.assessNeeds market squad
                      |> List.filter (function
                          | NeedsQualityUpgrade _ -> true
                          | _ -> false)

                  Expect.equal quality.Length market.MaxQualityNeedsPerWindow "two needs at most"

              testCase "a quality need targets only players who beat the club's best at the position by the gap"
              <| fun _ ->
                  let gs0 = world.Value
                  let template = gs0.Players.Values |> Seq.head

                  let at (i: int) (pos: Position) (skill: int) =
                      { template with
                          Id = PlayerId(820000 + i)
                          Position = pos
                          CurrentSkill = skill
                          Status = Available }

                  let squad = [ for i in 0..9 -> at i DC 170 ] @ [ at 10 ST 130 ]

                  let candidates = [ at 30 ST 140; at 31 ST 135; at 32 DC 175 ]

                  let targets =
                      TargetSelection.selectTargets
                          market
                          squad
                          [ NeedsQualityUpgrade ST ]
                          (TargetSelection.bestFirst candidates)

                  Expect.equal
                      (targets |> List.map _.PlayerId)
                      [ (PlayerId 820030) ]
                      "only the striker who beats 130 by the gap"

              testCase "a renewal that fails on last season's wage budget succeeds once the new season's budget is set"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0
                  let pid, gs = expiringStar club 28 200 gs0

                  // Last season's budget: the contracts that run on past this season already fill it, so the renewal has
                  // no room. Contracts ending now are left out because the renewal never counts them against the budget.
                  let carried =
                      GameState.getSquad club gs
                      |> List.choose Player.contractOf
                      |> List.filter (fun c -> c.ExpiryYear > gs.Season)
                      |> List.sumBy (fun c -> Finance.annualWage c.Salary)

                  let gs =
                      { gs with
                          Clubs =
                              gs.Clubs
                              |> Map.change
                                  club
                                  (Option.map (fun c ->
                                      { c with
                                          Finance =
                                              { c.Finance with
                                                  WageBudget = carried
                                                  WageCommitment = carried } })) }

                  // The old order renewed against last season's budget, and the offer failed.
                  let oldOrder =
                      Population.renewExpiring
                          MarketConfig.defaults
                          IdentityConfig.defaults
                          population
                          gs.Season
                          gs.CurrentDate
                          gs

                  Expect.equal
                      (contractOf pid oldOrder |> Option.map _.ExpiryYear)
                      (Some gs.Season)
                      "against last season's budget the renewal fails"

                  // The new order sets the season's budget before the renewals, which then find room.
                  let budgeted =
                      Economy.resetBudgets
                          WorldEngineConfig.defaults.Economy
                          WorldEngineConfig.defaults.Infrastructure
                          WorldEngineConfig.defaults.Identity
                          gs

                  let newOrder =
                      Population.renewExpiring
                          MarketConfig.defaults
                          IdentityConfig.defaults
                          population
                          gs.Season
                          gs.CurrentDate
                          budgeted

                  Expect.equal
                      (contractOf pid newOrder |> Option.map _.ExpiryYear)
                      (Some(gs.Season + 3))
                      "after the budget reset the same player is renewed"

              testCase
                  "a club's prospects project to its own level: 200 seeded prospects centre on the median with spread"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0
                  let gs = setSquadSkill club 120 gs0

                  let cohort =
                      [ 1..200 ]
                      |> List.fold
                          (fun (acc: GameState) _ ->
                              YouthGen.generateOne population InfrastructureConfig.defaults club acc)
                          gs

                  let potentials =
                      cohort.Players.Values
                      |> Seq.filter (fun p -> p.Affiliation = YouthProspect club && not (gs0.Players.ContainsKey p.Id))
                      |> Seq.map (fun p -> float p.PotentialSkill)
                      |> List.ofSeq

                  Expect.equal potentials.Length 200 "every generated prospect is in the cohort"
                  // The floor under a boy's potential cuts the lower tail, so the middle of the cohort is its median.
                  let middle = potentials |> List.sort |> List.item 100
                  let centre = 120.0 * population.YouthPotentialShareOfMedian

                  Expect.isTrue
                      (abs (middle - centre) <= 6.0)
                      $"median potential {middle:F1} is within 6 of the {centre:F1} centre (median times the share)"

                  Expect.isTrue (List.exists (fun v -> v < 105.0) potentials) "some prospects project below the median"
                  Expect.isTrue (List.exists (fun v -> v > 135.0) potentials) "some prospects project well above it"

              testCase
                  "a club promotes no more than its yearly number of prospects, best potential first, and none below the share of the median"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0

                  let gs =
                      setSquadSkill club 120 (richClub club gs0)
                      |> withDate (DateTime(gs0.Season + 1, 7, 1))

                  // The boys the world was born with leave, so only the ones below compete for the places.
                  let gs =
                      { gs with
                          Players = gs.Players |> Map.filter (fun _ p -> p.Affiliation <> YouthProspect club) }

                  let template =
                      GameState.getSquad club gs |> List.find (fun p -> (Player.contractOf p).IsSome)

                  let potentials = [ 150; 140; 130; 125; 110; 102 ]

                  let ids =
                      [ for i in 0 .. potentials.Length - 1 -> PlayerId(int (nextPlayerId gs) + i) ]

                  let gs =
                      List.fold2
                          (fun (acc: GameState) id potential ->
                              { acc with
                                  Players =
                                      acc.Players
                                      |> Map.add
                                          id
                                          { template with
                                              Id = id
                                              Birthday = DateTime(gs.CurrentDate.Year - 18, 1, 1)
                                              Affiliation = YouthProspect club
                                              CurrentSkill = 60
                                              PotentialSkill = potential } })
                          gs
                          ids
                          potentials

                  let after =
                      YouthSupervisor.lifecycle
                          population
                          IdentityConfig.defaults
                          { market with TargetSquadMax = 40 }
                          None
                          gs

                  let isContracted (id: PlayerId) =
                      match after.Players[id].Affiliation with
                      | Contracted _ -> true
                      | _ -> false

                  Expect.equal
                      (ids |> List.filter isContracted)
                      (List.take population.YouthPromotionsPerSeason ids)
                      "the best potentials are promoted, in order"

                  Expect.isFalse (isContracted ids[5]) "a prospect at 0.85 of the median (102 of 120) is not promoted"

              testCase
                  "a free agent unsigned for a whole season retires at 32 or leaves football, and one freed at the roll stays"
              <| fun _ ->
                  let gs0 = world.Value
                  let template = gs0.Players.Values |> Seq.head
                  let date = gs0.CurrentDate

                  let a, b, c, d =
                      nextPlayerId gs0,
                      PlayerId(int (nextPlayerId gs0) + 1),
                      PlayerId(int (nextPlayerId gs0) + 2),
                      PlayerId(int (nextPlayerId gs0) + 3)

                  let free (id: int) name age skill =
                      { template with
                          Id = PlayerId id
                          Name = name
                          Birthday = DateTime(date.Year - age, 1, 1)
                          CurrentSkill = skill
                          PotentialSkill = skill
                          Affiliation = FreeAgent }

                  let gs =
                      { gs0 with
                          Players =
                              gs0.Players
                              |> Map.add a (free (int a) "Old Stale" 32 150)
                              |> Map.add b (free (int b) "Weak Stale" 24 1)
                              |> Map.add c (free (int c) "Old Fresh" 32 150)
                              |> Map.add d (free (int d) "Strong Stale" 20 200) }

                  let after = Population.settleStaleFreeAgents population (Set.ofList [ a; b; d ]) gs

                  Expect.equal after.Players[a].Affiliation Retired "a stale free agent of 32 retires"

                  Expect.isFalse (after.Players.ContainsKey b) "a stale free agent leaves the world"

                  Expect.isTrue after.FormerPlayers[b].LeftFootball "his record says he left football"
                  Expect.equal (GameState.playerName after b) (Some "Weak Stale") "his name still resolves"
                  Expect.equal after.Players[c].Affiliation FreeAgent "a free agent freed this roll is not judged yet"

                  Expect.isFalse (after.Players.ContainsKey d) "however good he is: nobody asked for him in a season"

              testCase "a regular whose only unrest is a stalled contract accepts the renewal and is calm afterwards"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0
                  let gs = richClub club gs0
                  let pid, gs = expiringStar club 28 200 gs

                  let gs =
                      setPlayer
                          pid
                          (fun p ->
                              { p with
                                  Mood =
                                      { p.Mood with
                                          Unrest = Some UnrestReason.ContractStalled
                                          UnrestWeeks = 4 } })
                          gs

                  let after =
                      Population.renewExpiring
                          MarketConfig.defaults
                          IdentityConfig.defaults
                          population
                          gs.Season
                          gs.CurrentDate
                          gs

                  Expect.equal
                      (contractOf pid after |> Option.map _.ExpiryYear)
                      (Some(gs.Season + 3))
                      "the stall is what the renewal resolves, so he signs"

                  Expect.isNone after.Players[pid].Mood.Unrest "the renewal clears the stall"
                  Expect.equal after.Players[pid].Mood.UnrestWeeks 0 "and the weeks of unrest with it"

              testCase "a regular unsettled by interest elsewhere still refuses the renewal and keeps his unrest"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0
                  let gs = richClub club gs0
                  let pid, gs = expiringStar club 28 200 gs

                  let gs =
                      setPlayer
                          pid
                          (fun p ->
                              { p with
                                  Mood =
                                      { p.Mood with
                                          Unrest = Some UnrestReason.BiggerClubInterest } })
                          gs

                  let after =
                      Population.renewExpiring
                          MarketConfig.defaults
                          IdentityConfig.defaults
                          population
                          gs.Season
                          gs.CurrentDate
                          gs

                  Expect.equal
                      (contractOf pid after |> Option.map _.ExpiryYear)
                      (Some gs.Season)
                      "interest elsewhere refuses the terms"

                  Expect.equal
                      after.Players[pid].Mood.Unrest
                      (Some UnrestReason.BiggerClubInterest)
                      "the unrest stays, since nothing resolved it"

              testCase
                  "a two-tier world keeps every national league's club count through six rolls, and clubs still change league"
              <| fun _ ->
                  let gs0 = world.Value

                  let balance = FootballEngine.Core.Match.CareerBalance.forSave None

                  // The fixture world has one league, where nothing can move. A second tier of four clubs makes the
                  // swap real: the top sends its bottom two down and the second tier sends its top two up.
                  let top, topComp =
                      gs0.Competitions
                      |> Map.toList
                      |> List.find (fun (_, c) ->
                          match c.Type with
                          | NationalLeague(LeagueLevel 0, _) -> true
                          | _ -> false)

                  let lowerId = CompetitionId(int (Map.keys gs0.Competitions |> Seq.max) + 1)

                  let rulesOf (c: Competition) =
                      match c.Type with
                      | NationalLeague(_, rules) -> rules
                      | _ -> failtest "a league has rules"

                  let topRules =
                      { rulesOf topComp with
                          Relegation = [ AutomaticRelegation 2 ] }

                  let lowerRules =
                      { rulesOf topComp with
                          Promotion = [ AutomaticPromotion 2 ] }

                  let gs =
                      { gs0 with
                          Competitions =
                              gs0.Competitions
                              |> Map.add
                                  top
                                  { topComp with
                                      Type = NationalLeague(LeagueLevel 0, topRules) }
                              |> Map.add
                                  lowerId
                                  { topComp with
                                      Id = lowerId
                                      Type = NationalLeague(LeagueLevel 1, lowerRules)
                                      ClubIds = [ (ClubId 9001); ClubId 9002; ClubId 9003; ClubId 9004 ]
                                      Fixtures = Map.empty
                                      Standings = Map.empty } }

                  let started = WorldInvariants.leagueSizes gs
                  Expect.equal started.Count 2 "both tiers are national leagues"

                  let rolled =
                      [ 1..6 ]
                      |> List.fold
                          (fun (state: GameState) _ -> SeasonPhase.runEndOfSeason balance (finishFixtures state))
                          gs

                  Expect.isEmpty
                      (WorldInvariants.leagueSize started rolled)
                      "every league keeps the size it started with"

                  let clubsOf (state: GameState) =
                      state.Competitions[top].ClubIds |> List.sort

                  // One roll moves clubs; a second roll may move them back, so the movement is judged on the first.
                  let oneRoll = SeasonPhase.runEndOfSeason balance (finishFixtures gs)

                  Expect.notEqual
                      (clubsOf oneRoll)
                      (clubsOf gs)
                      "promotion and relegation moved clubs on the first roll"
              testCase "a stalled regular whose stall became a transfer request renews, and ends unlisted and calm"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0
                  let gs = richClub club gs0
                  let pid, gs = expiringStar club 28 200 gs

                  let gs =
                      setPlayer
                          pid
                          (fun p ->
                              { p with
                                  Mood =
                                      { p.Mood with
                                          Unrest = Some UnrestReason.ContractStalled
                                          UnrestWeeks = 3
                                          TransferListed = true } })
                          gs

                  let after =
                      Population.renewExpiring
                          MarketConfig.defaults
                          IdentityConfig.defaults
                          population
                          gs.Season
                          gs.CurrentDate
                          gs

                  Expect.equal
                      (contractOf pid after |> Option.map _.ExpiryYear)
                      (Some(gs.Season + 3))
                      "the stall and the request it caused are resolved by the renewal"

                  Expect.isNone after.Players[pid].Mood.Unrest "the renewal clears the stall"
                  Expect.isFalse after.Players[pid].Mood.TransferListed "and the listing it caused"

              testCase "a listed regular with interest elsewhere still refuses the renewal"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0
                  let gs = richClub club gs0
                  let pid, gs = expiringStar club 28 200 gs

                  let gs =
                      setPlayer
                          pid
                          (fun p ->
                              { p with
                                  Mood =
                                      { p.Mood with
                                          Unrest = Some UnrestReason.BiggerClubInterest
                                          TransferListed = true } })
                          gs

                  let after =
                      Population.renewExpiring
                          MarketConfig.defaults
                          IdentityConfig.defaults
                          population
                          gs.Season
                          gs.CurrentDate
                          gs

                  Expect.equal
                      (contractOf pid after |> Option.map _.ExpiryYear)
                      (Some gs.Season)
                      "a listing with other unrest refuses the terms"

                  Expect.isTrue after.Players[pid].Mood.TransferListed "the listing stays with the player who wants out"

              testCase
                  "renewals fit the room left by the wages that run on: the best two of three wanted renew, and the old rule renews fewer"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0
                  let season = gs0.Season

                  let contracted =
                      GameState.getSquad club gs0
                      |> List.filter (fun p -> (Player.contractOf p).IsSome)
                      |> List.sortByDescending _.CurrentSkill

                  let wanted = List.take 3 contracted
                  let unwanted = contracted |> List.rev |> List.take 2
                  let wantedIds = wanted |> List.map _.Id
                  let unwantedIds = unwanted |> List.map _.Id

                  let runningOn =
                      contracted
                      |> List.filter (fun p -> not (List.contains p.Id (wantedIds @ unwantedIds)))

                  let expiring (skill: int) (age: int) (id: PlayerId) (f: Player -> Player) (state: GameState) =
                      setPlayer
                          id
                          (fun q ->
                              f
                                  { q with
                                      CurrentSkill = skill
                                      Birthday = DateTime(season - age, 1, 1)
                                      Mood =
                                          { q.Mood with
                                              Unrest = None
                                              TransferListed = false
                                              ClubListed = false }
                                      Affiliation =
                                          Contracted(
                                              club,
                                              { Salary = 1000m<eur>
                                                ExpiryYear = season
                                                Clauses = ContractClauses.none }
                                          ) })
                          state

                  let gs =
                      wanted
                      |> List.mapi (fun i p -> p.Id, 200 - i, 28)
                      |> List.fold
                          (fun (state: GameState) (id, skill, age) -> expiring skill age id (fun q -> q) state)
                          gs0

                  let gs =
                      unwanted
                      |> List.fold (fun (state: GameState) p -> expiring 100 35 p.Id id state) gs

                  let gs =
                      runningOn
                      |> List.fold
                          (fun (state: GameState) p ->
                              setPlayer
                                  p.Id
                                  (fun q ->
                                      { q with
                                          CurrentSkill = min q.CurrentSkill 150
                                          Affiliation =
                                              match q.Affiliation with
                                              | Contracted(c, ct) ->
                                                  Contracted(c, { ct with ExpiryYear = season + 3 })
                                              | other -> other })
                                  state)
                          gs

                  let keptWage =
                      runningOn
                      |> List.sumBy (fun p ->
                          Player.contractOf gs.Players[p.Id]
                          |> Option.map (fun c -> Finance.annualWage c.Salary)
                          |> Option.defaultValue 0m<eur>)

                  let wageOf (skill: int) =
                      Finance.annualWage (Player.playerSalary skill)

                  let budget = keptWage + wageOf 200 + wageOf 199 + 1m<eur>
                  let allCommitted = keptWage + 5m * Finance.annualWage 1000m<eur>

                  let gs =
                      { gs with
                          Clubs =
                              gs.Clubs
                              |> Map.change
                                  club
                                  (Option.map (fun c ->
                                      { c with
                                          Finance =
                                              { c.Finance with
                                                  WageBudget = budget
                                                  WageCommitment = allCommitted } })) }

                  // The old rule: each renewal was checked against the whole commitment, which still held the wages of
                  // the players leaving this season. It fits fewer renewals into the same budget.
                  let oldCount =
                      wanted
                      |> List.mapi (fun i _ -> 200 - i)
                      |> List.fold
                          (fun (count: int, commit: Money) skill ->
                              let freed = commit - Finance.annualWage 1000m<eur>
                              let wage = wageOf skill

                              if budget - freed < wage then
                                  count, commit
                              else
                                  count + 1, freed + wage)
                          (0, allCommitted)
                      |> fst

                  Expect.isLessThan oldCount 2 "the old rule renews fewer than the two best"

                  let after =
                      Population.renewExpiring
                          MarketConfig.defaults
                          IdentityConfig.defaults
                          population
                          season
                          gs.CurrentDate
                          gs

                  let expiryOf (id: PlayerId) =
                      contractOf id after |> Option.map _.ExpiryYear

                  Expect.equal (expiryOf wantedIds[0]) (Some(season + 3)) "the best renews"
                  Expect.equal (expiryOf wantedIds[1]) (Some(season + 3)) "the second best renews"
                  Expect.equal (expiryOf wantedIds[2]) (Some season) "the third fits no more room and leaves free"
                  Expect.equal (expiryOf unwantedIds[0]) (Some season) "an unwanted expiring player is not renewed"

              testCase "a club below its keeper floor signs a free agent keeper between its squad floor and ceiling"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0

                  let contracted =
                      GameState.getSquad club gs0
                      |> List.filter (fun p -> (Player.contractOf p).IsSome)

                  let keepers = contracted |> List.filter (fun p -> p.Position = GK) |> List.map _.Id

                  let gs =
                      keepers
                      |> List.fold
                          (fun (acc: GameState) id -> setPlayer id (fun q -> { q with Affiliation = FreeAgent }) acc)
                          (richClub club gs0)

                  let monday =
                      Seq.initInfinite (fun i -> DateTime(gs0.Season, 7, 1).AddDays(float i))
                      |> Seq.find (fun d -> d.DayOfWeek = DayOfWeek.Monday)

                  let keeper = nextPlayerId gs
                  let template = contracted |> List.head

                  let gs =
                      { gs with
                          CurrentDate = monday
                          Players =
                              gs.Players
                              |> Map.add
                                  keeper
                                  { template with
                                      Id = keeper
                                      Position = GK
                                      CurrentSkill = 120
                                      Status = Available
                                      Affiliation = FreeAgent } }

                  let squadSize =
                      GameState.getSquad club gs
                      |> List.filter (fun p -> (Player.contractOf p).IsSome)
                      |> List.length

                  Expect.isTrue
                      (squadSize >= market.TargetSquadMin && squadSize < market.TargetSquadMax)
                      $"the club sits between its floor and ceiling (has {squadSize})"

                  let after = SquadUpkeep.run (WorldTestContext.withMarket market gs) gs

                  let keepersAfter =
                      GameState.getSquad club after
                      |> List.filter (fun p -> p.Position = GK && (Player.contractOf p).IsSome)
                      |> List.length

                  Expect.isGreaterThan keepersAfter 0 "the club now has a keeper under contract"


              testCase "a club with no keeper it can afford signs the cheapest keeper anyway"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0

                  let contracted =
                      GameState.getSquad club gs0
                      |> List.filter (fun p -> (Player.contractOf p).IsSome)

                  let keepers = contracted |> List.filter (fun p -> p.Position = GK) |> List.map _.Id

                  let gs =
                      keepers
                      |> List.fold
                          (fun (acc: GameState) id -> setPlayer id (fun q -> { q with Affiliation = FreeAgent }) acc)
                          gs0

                  let gs =
                      { gs with
                          Clubs =
                              gs.Clubs
                              |> Map.change
                                  club
                                  (Option.map (fun c ->
                                      { c with
                                          Finance =
                                              { c.Finance with
                                                  WageBudget = 0m<eur>
                                                  WageCommitment = 0m<eur> } })) }

                  let monday =
                      Seq.initInfinite (fun i -> DateTime(gs0.Season, 7, 1).AddDays(float i))
                      |> Seq.find (fun d -> d.DayOfWeek = DayOfWeek.Monday)

                  let template = contracted |> List.head
                  let cheap = nextPlayerId gs
                  let dear = PlayerId(int cheap + 1)

                  let asKeeper (id: PlayerId) (skill: int) =
                      { template with
                          Id = id
                          Position = GK
                          CurrentSkill = skill
                          Status = Available
                          Affiliation = FreeAgent }

                  let gs =
                      { gs with
                          CurrentDate = monday
                          Players =
                              gs.Players
                              |> Map.add cheap (asKeeper cheap 70)
                              |> Map.add dear (asKeeper dear 140) }

                  let after = SquadUpkeep.run (WorldTestContext.withMarket market gs) gs

                  Expect.equal
                      (Player.clubOf after.Players[cheap])
                      (Some club)
                      "with no room, the cheapest keeper signs"

                  Expect.equal (Player.clubOf after.Players[dear]) None "the dearer keeper is left on the market"

              testCase "a club in crisis does not offer terms to a player ranked 20 that a healthy club grants"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0
                  let season = gs0.Season

                  let contracted =
                      GameState.getSquad club gs0
                      |> List.filter (fun p -> (Player.contractOf p).IsSome)
                      |> List.sortByDescending _.CurrentSkill

                  let target = contracted[20].Id

                  let prepared (cash: Money) =
                      let base' =
                          contracted
                          |> List.fold
                              (fun (acc: GameState) p ->
                                  setPlayer
                                      p.Id
                                      (fun q ->
                                          match q.Affiliation with
                                          | Contracted(c, ct) when q.Id = target ->
                                              { q with
                                                  Birthday = DateTime(season - 28, 1, 1)
                                                  Mood = { q.Mood with Unrest = None }
                                                  Affiliation = Contracted(c, { ct with ExpiryYear = season }) }
                                          | Contracted(c, ct) ->
                                              { q with
                                                  Affiliation = Contracted(c, { ct with ExpiryYear = season + 3 }) }
                                          | _ -> q)
                                      acc)
                              gs0

                      { (richClub club base') with
                          Clubs =
                              (richClub club base').Clubs
                              |> Map.change
                                  club
                                  (Option.map (fun c ->
                                      { c with
                                          Finance = { c.Finance with Cash = cash } })) }

                  let healthy =
                      Population.renewExpiring
                          MarketConfig.defaults
                          IdentityConfig.defaults
                          population
                          season
                          (prepared 40_000_000m<eur>).CurrentDate
                          (prepared 40_000_000m<eur>)

                  let crisis =
                      Population.renewExpiring
                          MarketConfig.defaults
                          IdentityConfig.defaults
                          population
                          season
                          (prepared -1_000_000_000m<eur>).CurrentDate
                          (prepared -1_000_000_000m<eur>)

                  Expect.equal
                      (contractOf target healthy |> Option.map _.ExpiryYear)
                      (Some(season + 3))
                      "a healthy club renews the player ranked 20"

                  Expect.equal
                      (contractOf target crisis |> Option.map _.ExpiryYear)
                      (Some season)
                      "a club in crisis offers terms only to its best 18"

              testCase "a club in crisis lists its top earners on a Monday; a healthy identical club lists none"
              <| fun _ ->
                  let gs0 = world.Value
                  let club = aiClub gs0

                  let monday =
                      Seq.initInfinite (fun i -> DateTime(gs0.Season, 10, 1).AddDays(float i))
                      |> Seq.find (fun d -> d.DayOfWeek = DayOfWeek.Monday)

                  let withCash (cash: Money) =
                      { richClub club gs0 with
                          CurrentDate = monday
                          Clubs =
                              (richClub club gs0).Clubs
                              |> Map.change
                                  club
                                  (Option.map (fun c ->
                                      { c with
                                          Finance = { c.Finance with Cash = cash } })) }

                  let listedOf (gs: GameState) =
                      GameState.getSquad club gs |> List.filter (fun p -> p.Mood.TransferListed)

                  let upkeep (gs: GameState) =
                      SquadUpkeep.run (WorldTestContext.withMarket market gs) gs

                  let crisis = upkeep (withCash -1_000_000_000m<eur>) |> listedOf
                  let healthy = upkeep (withCash 40_000_000m<eur>) |> listedOf

                  Expect.isNonEmpty crisis "the club in crisis lists players for sale"
                  Expect.isEmpty healthy "the healthy club lists none on an ordinary Monday"

                  let squad =
                      GameState.getSquad club (withCash -1_000_000_000m<eur>)
                      |> List.filter (fun p -> (Player.contractOf p).IsSome)

                  let median =
                      squad
                      |> List.map (fun p -> Player.contractOf p |> Option.map _.Salary |> Option.defaultValue 0m<eur>)
                      |> List.sort
                      |> fun xs -> xs[xs.Length / 2]

                  for p in crisis do
                      Expect.isGreaterThan
                          (Player.contractOf p |> Option.map _.Salary |> Option.defaultValue 0m<eur>)
                          median
                          "only earners above the median are listed"

              testCase
                  "on the first Monday of a window a club below its ceiling takes the youngster with the most potential, and not a weak one"
              <| fun _ ->
                  let gs0 = withoutFreeAgents world.Value
                  let club = aiClub gs0
                  let season = gs0.Season
                  let template = GameState.getSquad club gs0 |> List.head

                  let windowMonday =
                      Seq.initInfinite (fun i -> DateTime(season, 7, 1).AddDays(float i))
                      |> Seq.find (fun d -> d.DayOfWeek = DayOfWeek.Monday)

                  // Four outfield players leave the club for good, so it sits below its ceiling; the squad median is 120. They are
                  // retired rather than freed, so no senior free agent competes with the youngsters for the week's signing.
                  let outfield =
                      GameState.getSquad club gs0
                      |> List.filter (fun p -> p.Position <> GK && (Player.contractOf p).IsSome)
                      |> List.truncate 4

                  let gs = setSquadSkill club 120 (richClub club gs0)

                  let gs =
                      outfield
                      |> List.fold
                          (fun (acc: GameState) p -> setPlayer p.Id (fun q -> { q with Affiliation = Retired }) acc)
                          gs

                  let youth (id: PlayerId) (potential: int) =
                      { template with
                          Id = id
                          Position = ST
                          Birthday = DateTime(season - 19, 1, 1)
                          CurrentSkill = 60
                          PotentialSkill = potential
                          Status = Available
                          Affiliation = FreeAgent }

                  let high = nextPlayerId gs
                  let low = PlayerId(int high + 1)

                  let gs =
                      { gs with
                          CurrentDate = windowMonday
                          Players = gs.Players |> Map.add high (youth high 150) |> Map.add low (youth low 80) }

                  let squadSize =
                      GameState.getSquad club gs
                      |> List.filter (fun p -> (Player.contractOf p).IsSome)
                      |> List.length

                  Expect.isLessThan squadSize market.TargetSquadMax "the club sits below its ceiling"

                  let after = SquadUpkeep.run (WorldTestContext.withMarket market gs) gs

                  Expect.equal
                      (Player.clubOf after.Players[high])
                      (Some club)
                      "the youngster with potential above the median is signed"

                  Expect.equal (Player.clubOf after.Players[low]) None "the weak youngster is left to the market"

              testCase "a keeperless club is served before a club with two keepers when only one free keeper is left"
              <| fun _ ->
                  let gs0 = withoutFreeAgents world.Value

                  let aiClubs =
                      gs0.Clubs.Keys
                      |> Seq.filter (fun c -> c <> gs0.UserClubId)
                      |> Seq.sort
                      |> List.ofSeq

                  // The lower id is served first in id order. The club served late is keeperless; the early one keeps two
                  // keepers and is below the floor of three, so both want the single free keeper.
                  let early, late = aiClubs[0], aiClubs[1]

                  let keepersOf (club: ClubId) =
                      GameState.getSquad club gs0
                      |> List.filter (fun p -> p.Position = GK)
                      |> List.map _.Id

                  let lateKeepers = keepersOf late
                  let earlyKeepers = keepersOf early

                  let gs =
                      lateKeepers
                      |> List.fold
                          (fun (acc: GameState) id -> setPlayer id (fun q -> { q with Affiliation = Retired }) acc)
                          gs0

                  let gs =
                      earlyKeepers
                      |> List.skip 2
                      |> List.fold
                          (fun (acc: GameState) id -> setPlayer id (fun q -> { q with Affiliation = FreeAgent }) acc)
                          gs

                  let freeKeeper = earlyKeepers[2]
                  let gs = richClub late (richClub early gs)

                  let monday =
                      Seq.initInfinite (fun i -> DateTime(gs0.Season, 7, 1).AddDays(float i))
                      |> Seq.find (fun d -> d.DayOfWeek = DayOfWeek.Monday)

                  let onMonday = { gs with CurrentDate = monday }
                  let after = SquadUpkeep.run (WorldTestContext.withMarket market onMonday) onMonday

                  Expect.equal
                      (Player.clubOf after.Players[freeKeeper])
                      (Some late)
                      "the keeperless club takes the one free keeper"

              ]
