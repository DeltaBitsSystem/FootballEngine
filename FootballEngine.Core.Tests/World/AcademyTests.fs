namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World
open FootballEngine.World.Pulse

module AcademyTests =

    let private config = WorldEngineConfig.defaults
    let private population = config.Population
    let private world = lazy (WorldGenerationTests.generate 0xACADUL [])

    let private prospectsOf club (gs: GameState) =
        GameState.getSquad club gs |> List.filter (Prospects.isOf club)

    let private handled gs command =
        match ManagerCommands.handle config gs command with
        | Ok next -> next
        | Error error -> failtestf "command refused: %A" error

    let private refused gs command expected =
        Expect.equal (ManagerCommands.handle config gs command) (Error expected) "the command is refused"

    let private withPlan school (gs: GameState) =
        let plan =
            { School = school
              Before = school
              Since = 0 }

        { gs with
            Clubs =
                gs.Clubs
                |> Map.change gs.UserClubId (Option.map (fun c -> { c with AcademyPlan = plan })) }

    /// Boys brought in one after another by the user's academy under one school.
    let private intake count school =
        let gs = withPlan school (world.Force())

        ([ 1..count ], gs)
        ||> List.foldBack (fun _ acc -> YouthGen.generateOne population InfrastructureConfig.defaults gs.UserClubId acc)
        |> prospectsOf gs.UserClubId
        |> List.filter (fun p -> not (gs.Players.ContainsKey p.Id))

    let private worldTests =
        testList
            "a world is born with its academies"
            [ testCase "every club has an intake of each age it keeps, behind its seniors"
              <| fun _ ->
                  let gs = world.Force()

                  for club in gs.Clubs.Values |> Seq.filter (fun c -> c.Kind = ClubKind.Professional) do
                      let ages =
                          prospectsOf club.Id gs
                          |> List.countBy (fun p -> gs.Season - p.Birthday.Year)
                          |> Map.ofList

                      for age in 16..18 do
                          Expect.equal
                              (ages |> Map.tryFind age)
                              (Some(YouthGen.intakeSize population club))
                              $"{club.Name}, age {age}"

                      Expect.isTrue
                          (Player.contractOf gs.Players[club.Squad.Head]).IsSome
                          "the squad list still opens with a senior"

              testCase "an ordinary first week makes news of no prospect"
              <| fun _ ->
                  let gs = world.Force()
                  let _, news = PlayerStories.breakouts WorldPulseConfig.defaults gs.CurrentDate gs
                  Expect.isEmpty news "nobody has learnt anything yet"

              testCase "a boy fills out until he is grown and no longer"
              <| fun _ ->
                  let gs = world.Force()
                  let boy = prospectsOf gs.UserClubId gs |> List.head
                  let onBirthday age = boy.Birthday.AddYears age

                  let grown =
                      (boy, [ 17..21 ]) ||> List.fold (fun p age -> Player.fillOut (onBirthday age) p)

                  Expect.isGreaterThan grown.Weight (boy.Weight + 3) "five years of growing up"
                  Expect.isLessThan grown.Weight (boy.Weight + 9) "and not another man"
                  Expect.equal (Player.fillOut (onBirthday 22) grown) grown "a grown man stays as he is" ]

    let private schoolTests =
        testList
            "schools"
            [ testCase "a school makes a different player, not a better one"
              <| fun _ ->
                  let total (p: Player) =
                      PlayerAttributes.outfield |> List.sumBy (fun lens -> lens.Get p)

                  let taught idea (p: Player) =
                      PlayerAttributes.taughtBy idea |> List.sumBy (fun lens -> lens.Get p)

                  let boys =
                      intake 40 AcademyPlan.general.School |> List.filter (fun p -> p.Position <> GK)

                  for idea in
                      [ Philosophy.Possession
                        Philosophy.Pressing
                        Philosophy.Counter
                        Philosophy.Direct
                        Philosophy.Fortress
                        Philosophy.Fluid ] do
                      for boy in boys do
                          let schooled = PlayerAttributes.school 2 idea boy
                          Expect.equal (total schooled) (total boy) "the same total"
                          Expect.isGreaterThan (taught idea schooled) (taught idea boy) $"more of what {idea} asks"

              testCase "an academy that recruits for a line brings far more of it, and still other players"
              <| fun _ ->
                  let share line =
                      let boys = intake 400 { Idea = None; Line = line }

                      let attackers =
                          boys |> List.filter (fun p -> List.contains p.Position [ ST; AML; AMR ])

                      float attackers.Length / float boys.Length

                  let ordinary, attacking = share AcademyLine.Everywhere, share AcademyLine.Attack
                  Expect.isGreaterThan attacking (1.5 * ordinary) "clearly more attackers"
                  Expect.isLessThan attacking 0.75 "and still somebody to defend"

              testCase "a change of school takes three intakes, and a change of mind starts from where the academy was"
              <| fun _ ->
                  let turn = population.AcademyTurnSeasons

                  let school idea =
                      { Idea = Some idea
                        Line = AcademyLine.Everywhere }

                  let first =
                      AcademyPlan.decide turn 2030 (school Philosophy.Direct) AcademyPlan.general

                  Expect.equal (AcademyPlan.turned turn 2030 first) 0.0 "nothing yet"
                  Expect.isLessThan (AcademyPlan.turned turn 2031 first) 0.5 "a few after a year"
                  Expect.equal (AcademyPlan.turned turn 2033 first) 1.0 "all of them after three"

                  let early = AcademyPlan.decide turn 2031 (school Philosophy.Fluid) first
                  Expect.equal early.Before AcademyPlan.general.School "one year in, it was still the old academy"
                  let late = AcademyPlan.decide turn 2033 (school Philosophy.Fluid) first
                  Expect.equal late.Before (school Philosophy.Direct) "three years in, it was the new one"
                  Expect.equal (AcademyPlan.decide turn 2040 first.School first) first "the same school changes nothing" ]

    let private rich (gs: GameState) =
        { gs with
            Clubs =
                gs.Clubs
                |> Map.change
                    gs.UserClubId
                    (Option.map (fun c ->
                        { c with
                            Finance =
                                { c.Finance with
                                    WageBudget = c.Finance.WageCommitment + 50_000_000m<eur> } })) }

    let private commandTests =
        testList
            "the manager's academy"
            [ testCase "a promotion signs him, is charged to the wage budget at once and pleases him"
              <| fun _ ->
                  let gs = rich (world.Force())
                  let boy = prospectsOf gs.UserClubId gs |> List.head
                  let next = handled gs (PromoteProspect boy.Id)
                  let signed = next.Players[boy.Id]

                  let commitment (s: GameState) =
                      s.Clubs[s.UserClubId].Finance.WageCommitment

                  match Player.contractOf signed with
                  | None -> failtest "he has no contract"
                  | Some contract ->
                      Expect.equal
                          (commitment next - commitment gs)
                          (Finance.annualWage contract.Salary)
                          "his wage, once"

                  Expect.isGreaterThan signed.Mood.Morale boy.Mood.Morale "he is glad"
                  refused next (PromoteProspect boy.Id) NotYourProspect

              testCase "a club without wage room cannot promote"
              <| fun _ ->
                  let gs = world.Force()
                  let boy = prospectsOf gs.UserClubId gs |> List.head

                  let broke =
                      { gs with
                          Clubs =
                              gs.Clubs
                              |> Map.change
                                  gs.UserClubId
                                  (Option.map (fun c ->
                                      { c with
                                          Finance =
                                              { c.Finance with
                                                  WageBudget = c.Finance.WageCommitment } })) }

                  refused broke (PromoteProspect boy.Id) (PromotionRefused WageCapacityExceeded)

              testCase "a boy let go leaves as a free agent, and only the manager's own prospects answer to him"
              <| fun _ ->
                  let gs = world.Force()
                  let boy = prospectsOf gs.UserClubId gs |> List.head
                  let next = handled gs (ReleaseProspect boy.Id)
                  Expect.equal next.Players[boy.Id].Affiliation FreeAgent "free"
                  Expect.isFalse (List.contains boy.Id next.Clubs[gs.UserClubId].Squad) "off the list"

                  let stranger =
                      gs.Players.Values
                      |> Seq.find (fun p ->
                          match p.Affiliation with
                          | YouthProspect club -> club <> gs.UserClubId
                          | _ -> false)

                  refused gs (ReleaseProspect stranger.Id) NotYourProspect
                  refused gs (PromoteProspect stranger.Id) NotYourProspect

              testCase "a player is lent to a club that plays him more, inside a window only"
              <| fun _ ->
                  let gs = world.Force()

                  // A big club, and a league with wage room to borrow from it.
                  let gs =
                      { gs with
                          Clubs =
                              gs.Clubs
                              |> Map.map (fun id c ->
                                  { c with
                                      Reputation = if id = gs.UserClubId then 9500 else c.Reputation
                                      Finance =
                                          { c.Finance with
                                              WageBudget = c.Finance.WageCommitment + 50_000_000m<eur> } }) }

                  let summer =
                      { gs with
                          CurrentDate = DateTime(gs.Season, 7, 20) }

                  let autumn =
                      { gs with
                          CurrentDate = DateTime(gs.Season, 10, 20) }

                  let seniors = Loans.contracted gs.UserClubId summer

                  let player, destination =
                      seniors
                      |> List.tryPick (fun p ->
                          match Loans.destination config.Market summer p with
                          | Ok club -> Some(p, club)
                          | Error _ -> None)
                      |> Option.defaultWith (fun () ->
                          failtest
                              $"nobody in the squad can be lent: %A{gs.Clubs.Values
                                                                    |> Seq.map (fun c ->
                                                                        c.Nationality,
                                                                        c.Reputation,
                                                                        (Loans.contracted c.Id gs).Length,
                                                                        c.Finance.WageBudget - c.Finance.WageCommitment,
                                                                        c.Finance.Control)
                                                                    |> List.ofSeq} %A{seniors |> List.countBy (Loans.destination config.Market summer)}")

                  refused autumn (LendPlayer player.Id) (LoanRefused LoanRefusal.WindowShut)

                  let next = handled summer (LendPlayer player.Id)
                  Expect.equal next.Market.Loans[player.Id].Destination destination "where the market said"
                  Expect.isTrue (List.contains player.Id next.Clubs[destination].Squad) "he trains there"
                  Expect.isFalse (List.contains player.Id next.Clubs[gs.UserClubId].Squad) "and not here"

                  let minutes squad =
                      TransferNegotiation.minutesShare config.Market squad player

                  Expect.isGreaterThan (minutes (Loans.contracted destination summer)) (minutes seniors) "he plays more"

                  let boy = prospectsOf gs.UserClubId gs |> List.head
                  refused summer (LendPlayer boy.Id) (LoanRefused LoanRefusal.NotUnderContract) ]

    /// The user's club with one old player of `age` who left after `appearances` matches there.
    let private withFormer age appearances (gs: GameState) =
        let former =
            { Id = PlayerId 9_000_001
              Name = "Aldo de la Vega"
              Nationality = gs.Clubs[gs.UserClubId].Nationality
              Birthday = gs.CurrentDate.AddYears(-age).AddDays -1.0
              Position = MC
              RetiredOn = gs.CurrentDate
              LastClub = Some gs.UserClubId
              Appearances = appearances
              Goals = 0
              LeftFootball = false }

        { gs with
            FormerPlayers = Map.ofList [ former.Id, former ] }

    let private always =
        { population with
            SonChance = 1.0
            BrotherChance = 0.0 }

    /// The boys the user's club gains from one intake whose relatives `config` looks for.
    let private familiesOf config before =
        let after =
            ([ 1..4 ], before)
            ||> List.foldBack (fun _ acc ->
                YouthGen.generateOne population InfrastructureConfig.defaults before.UserClubId acc)
            |> Families.join config before

        after,
        after.Players.Values
        |> Seq.filter (fun p -> p.Kin.IsSome && not (before.Players.ContainsKey p.Id))
        |> List.ofSeq

    let private familyTests =
        testList
            "families"
            [ testCase "an old player brings one son, who wears his surname"
              <| fun _ ->
                  let before = world.Force() |> withFormer 40 200
                  let _, sons = familiesOf always before

                  match sons with
                  | [ son ] ->
                      Expect.equal son.Kin (Some(Kinship.SonOf(PlayerId 9_000_001))) "he knows his father"
                      Expect.stringEnds son.Name " de la Vega" "the whole surname"
                  | other -> failtestf "expected one son, got %d" other.Length

              testCase "a father is old enough, and the club remembers him"
              <| fun _ ->
                  for age, appearances in [ 30, 200; 40, 3 ] do
                      let _, sons = familiesOf always (world.Force() |> withFormer age appearances)
                      Expect.isEmpty sons $"{age} years old with {appearances} matches"

              testCase "a brother came through the same academy before him"
              <| fun _ ->
                  let gs = world.Force()

                  let after, boys =
                      familiesOf
                          { population with
                              SonChance = 0.0
                              BrotherChance = 1.0 }
                          gs

                  Expect.isNonEmpty boys "the club has boys of 17 and 18"

                  for boy in boys do
                      match boy.Kin with
                      | Some(Kinship.BrotherOf id) ->
                          let brother = after.Players[id]
                          Expect.isLessThan brother.Birthday boy.Birthday "the elder came first"

                          Expect.equal
                              (boy.Name.Substring(boy.Name.IndexOf ' '))
                              (brother.Name.Substring(brother.Name.IndexOf ' '))
                              "one surname"
                      | other -> failtestf "expected a brother, got %A" other

              testCase "the son's first match for the club is news, once"
              <| fun _ ->
                  let after, sons = familiesOf always (world.Force() |> withFormer 40 200)
                  let son = sons.Head

                  let newsAfter matches =
                      let played =
                          { handled (rich after) (PromoteProspect son.Id) with
                              PulseQueues =
                                  { after.PulseQueues with
                                      Appearances =
                                          [ { Player = son.Id
                                              Matches = matches
                                              GoalsAfter = 0
                                              GoalsInMatch = 0 } ] } }

                      let _, news =
                          Situations.apply config WorldPulseConfig.defaults [] played.CurrentDate played

                      news
                      |> List.filter (fun (kind, _, _, _, _) ->
                          kind = NewsKind.FamilyDebut(son.Id, son.Kin.Value, after.UserClubId))
                      |> List.length

                  Expect.equal (newsAfter 1) 1 "his debut"
                  Expect.equal (newsAfter 2) 0 "his second match is one more match" ]

    let tests =
        testList "Academy" [ worldTests; schoolTests; commandTests; familyTests ]
