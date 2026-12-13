namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Phases
open FootballEngine.World.Supervisors
open FootballEngine.Core.Tests.Infrastructure.WorldFixtures

/// The indirect priority AI clubs give young players: no place is reserved for them, but a patient club rates a
/// young player's untapped potential when it picks its team, renews contracts and promotes from its academy.
module YouthPriorityTests =

    let private identity = IdentityConfig.defaults
    let private market = MarketConfig.defaults
    let private population = WorldEngineConfig.defaults.Population
    let private date = DateTime(2026, 9, 1)

    let private withPatience (patience: int) (club: Club) =
        { club with
            Identity =
                { club.Identity with
                    Patience = patience } }

    // A 19-year-old two levels below his potential, and a 30-year-old a little better today.
    let private prospect id clubId =
        { mkPlayer id clubId ST 100 1_000m<eur> with
            PotentialSkill = 160
            Birthday = DateTime(2007, 1, 1) }

    let private veteran id clubId =
        { mkPlayer id clubId ST 110 1_000m<eur> with
            Birthday = DateTime(1996, 1, 1) }

    let private scoreTests =
        testList
            "selection score"
            [ testCase
                  "a patient club rates a promising youngster above a slightly better veteran; an impatient one does not"
              <| fun _ ->
                  let club = mkClub (ClubId 1) 5000 0m<eur> []

                  let rate patience =
                      ClubPolicy.selectionScore identity date (withPatience patience club)

                  let young, old = prospect 1 (ClubId 1), veteran 2 (ClubId 1)

                  Expect.isGreaterThan (rate 75 young) (rate 75 old) "a youth developer gives him the place"
                  Expect.isLessThan (rate 25 young) (rate 25 old) "a club chasing trophies plays the veteran"
                  Expect.equal (rate 75 old) 110.0 "a veteran is rated on what he is"

              testCase "past the young age the same untapped potential earns nothing"
              <| fun _ ->
                  let club = mkClub (ClubId 1) 5000 0m<eur> [] |> withPatience 100

                  let older =
                      { prospect 1 (ClubId 1) with
                          Birthday = date.AddYears(-(identity.YoungPlayerMaxAge + 2)) }

                  Expect.equal (ClubPolicy.selectionScore identity date club older) 100.0 "no credit" ]

    let private selectionTests =
        let squadFor (clubId: ClubId) =
            // A 4-4-2 with every place but the second striker's settled by position.
            let others =
                [ mkPlayer 10 clubId GK 100 1_000m<eur>
                  mkPlayer 11 clubId DL 100 1_000m<eur>
                  mkPlayer 12 clubId DC 100 1_000m<eur>
                  mkPlayer 13 clubId DC 100 1_000m<eur>
                  mkPlayer 14 clubId DR 100 1_000m<eur>
                  mkPlayer 15 clubId ML 100 1_000m<eur>
                  mkPlayer 16 clubId MC 100 1_000m<eur>
                  mkPlayer 17 clubId MC 100 1_000m<eur>
                  mkPlayer 18 clubId MR 100 1_000m<eur>
                  mkPlayer 19 clubId ST 150 1_000m<eur> ]

            others @ [ prospect 1 clubId; veteran 2 clubId ]

        let sheetWith (players: Player list) =
            { Formation = F442
              Philosophy = Philosophy.Counter
              Instructions = Philosophy.instructions Philosophy.Counter
              Slots = LineupOps.slotsBy (fun p -> float p.CurrentSkill) F442 players }

        let picked (patience: int) =
            let players = squadFor (ClubId 1)

            let club =
                { mkClub (ClubId 1) 5000 0m<eur> (players |> List.map _.Id) with
                    TeamSheet = Some(sheetWith players) }
                |> withPatience patience

            let gs =
                { mkState date [ club ] players [] [] with
                    CurrentDate = date }

            (TeamSelection.pick identity gs club).TeamSheet.Value

        let starters (sheet: Lineup) = sheet.Slots |> List.choose _.PlayerId

        testList
            "monthly team selection"
            [ testCase "a youth developer's coach picks the prospect; a trophy chaser's keeps the veteran"
              <| fun _ ->
                  Expect.contains (starters (picked 75)) (PlayerId 1) "the prospect starts"
                  Expect.isFalse (List.contains (PlayerId 2) (starters (picked 75))) "over the veteran"
                  Expect.contains (starters (picked 25)) (PlayerId 2) "the veteran starts"

              testCase "the coach keeps his formation and philosophy when he picks again"
              <| fun _ ->
                  let sheet = picked 75
                  Expect.equal sheet.Formation F442 "same formation"
                  Expect.equal sheet.Philosophy Philosophy.Counter "same football"

              testCase "an academy prospect is not picked until he is promoted"
              <| fun _ ->
                  let players = squadFor (ClubId 1)

                  let players =
                      players
                      |> List.map (fun p ->
                          if p.Id = PlayerId 1 then
                              { p with
                                  Affiliation = YouthProspect(ClubId 1) }
                          else
                              p)

                  let club =
                      { mkClub (ClubId 1) 5000 0m<eur> (players |> List.map _.Id) with
                          TeamSheet = Some(sheetWith players) }
                      |> withPatience 100

                  let gs = mkState date [ club ] players [] []

                  Expect.isFalse
                      (List.contains (PlayerId 1) (starters (TeamSelection.pick identity gs club).TeamSheet.Value))
                      "only players under contract are picked" ]

    let private rollTests =
        testList
            "renewals and promotions"
            [ testCase "with one place left a patient club renews the young player over a slightly better veteran"
              <| fun _ ->
                  let staying =
                      [ for i in 10 .. 10 + market.TargetSquadMax - 2 ->
                            mkPlayer i (ClubId 1) (if i < 13 then GK else MC) 60 1_000m<eur> ]

                  let expiring (p: Player) =
                      match p.Affiliation with
                      | Contracted(club, contract) ->
                          { p with
                              Affiliation = Contracted(club, { contract with ExpiryYear = 2026 }) }
                      | _ -> p

                  let young, old =
                      expiring
                          { prospect 1 (ClubId 1) with
                              Birthday = DateTime(2006, 1, 1) },
                      expiring (veteran 2 (ClubId 1))

                  let renewedAt (patience: int) =
                      let players = young :: old :: staying

                      let club =
                          { mkClub (ClubId 1) 5000 50_000_000m<eur> (players |> List.map _.Id) with
                              Finance =
                                  { (mkClub (ClubId 1) 5000 50_000_000m<eur> []).Finance with
                                      WageBudget = 50_000_000m<eur> } }
                          |> withPatience patience

                      let gs =
                          { mkState (DateTime(2027, 6, 30)) [ club ] players [] [] with
                              Season = 2026 }

                      let after =
                          Population.renewExpiring market identity population 2026 gs.CurrentDate gs

                      [ young; old ]
                      |> List.filter (fun p -> (Player.contractOf after.Players[p.Id]).Value.ExpiryYear > 2026)
                      |> List.map _.Id

                  Expect.equal (renewedAt 75) [ young.Id ] "the youth developer keeps the youngster"
                  Expect.equal (renewedAt 25) [ old.Id ] "the trophy chaser keeps the veteran"

              testCase "a full squad makes room for a prospect who outrates its weakest senior, at a patient club only"
              <| fun _ ->
                  let seniors =
                      [ for i in 10 .. 10 + market.TargetSquadMax - 1 ->
                            mkPlayer i (ClubId 1) (if i < 13 then GK else MC) 100 1_000m<eur> ]

                  let kid =
                      { mkPlayer 1 (ClubId 1) MC 95 1_000m<eur> with
                          PotentialSkill = 150
                          Birthday = DateTime(2008, 1, 1)
                          Affiliation = YouthProspect(ClubId 1) }

                  let promotedAt (patience: int) =
                      let club =
                          { mkClub (ClubId 1) 5000 50_000_000m<eur> ((kid :: seniors) |> List.map _.Id) with
                              Finance =
                                  { (mkClub (ClubId 1) 5000 50_000_000m<eur> []).Finance with
                                      WageBudget = 50_000_000m<eur> } }
                          |> withPatience patience

                      let gs = mkState (DateTime(2026, 7, 1)) [ club ] (kid :: seniors) [] []
                      let after = YouthSupervisor.lifecycle population identity market None gs
                      (Player.contractOf after.Players[kid.Id]).IsSome

                  Expect.isTrue (promotedAt 75) "promoted into a full squad"
                  Expect.isFalse (promotedAt 0) "a club with no patience waits for a free place"

              testCase "a patient club promotes a prospect just under the bar an impatient club holds him to"
              <| fun _ ->
                  let seniors =
                      [ for i in 10..29 -> mkPlayer i (ClubId 1) (if i < 13 then GK else MC) 100 1_000m<eur> ]

                  // The base bar is the median (100) times the promotion share; he sits just under it.
                  let potential = int (100.0 * population.YouthPromotePotentialShare) - 1

                  let kid =
                      { mkPlayer 1 (ClubId 1) MC 60 1_000m<eur> with
                          PotentialSkill = potential
                          Birthday = DateTime(2008, 1, 1)
                          Affiliation = YouthProspect(ClubId 1) }

                  let promotedAt (patience: int) =
                      let club =
                          { mkClub (ClubId 1) 5000 50_000_000m<eur> ((kid :: seniors) |> List.map _.Id) with
                              Finance =
                                  { (mkClub (ClubId 1) 5000 50_000_000m<eur> []).Finance with
                                      WageBudget = 50_000_000m<eur> } }
                          |> withPatience patience

                      let gs = mkState (DateTime(2026, 7, 1)) [ club ] (kid :: seniors) [] []
                      let after = YouthSupervisor.lifecycle population identity market None gs
                      (Player.contractOf after.Players[kid.Id]).IsSome

                  Expect.isTrue (promotedAt 75) "the patient club takes him"
                  Expect.isFalse (promotedAt 0) "the impatient club does not" ]

    let tests =
        testList "FootballEngine.Core.World.YouthPriority" [ scoreTests; selectionTests; rollTests ]
