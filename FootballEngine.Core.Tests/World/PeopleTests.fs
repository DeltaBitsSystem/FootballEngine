namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World.Pulse

/// What people remember: the spells players keep at clubs, the homecomings and revenge stories those spells make
/// possible, and the coach moves a sacking sets off.
module PeopleTests =

    let private market = WorldEngineConfig.defaults.Market
    let private people = PeopleConfig.defaults
    let private day = WorldGenerationTests.startDate.Date

    let private world () =
        WorldGenerationTests.generate 0x9E0UL []

    let private aiClubs (gs: GameState) : Club list =
        gs.Clubs.Values
        |> Seq.filter (fun c -> c.Id <> gs.UserClubId)
        |> Seq.sortBy _.Id
        |> List.ofSeq

    let private withClub (id: ClubId) (update: Club -> Club) (gs: GameState) : GameState =
        { gs with
            Clubs = gs.Clubs |> Map.add id (update gs.Clubs[id]) }

    let private spell (club: ClubId) (from: DateTime) (until: DateTime option) (youth: bool) : PlayerSpell =
        { Club = club
          From = from
          Until = until
          Appearances = 0
          Goals = 0
          Youth = youth
          SkillAtJoin = 0 }

    /// A contracted player of `club` with the given history, newest first.
    let private playerAt (club: ClubId) (history: PlayerSpell list) (gs: GameState) : Player =
        let player = GameState.getSquad club gs |> List.head

        { player with
            History = history
            Affiliation =
                Contracted(
                    club,
                    { Salary = 100_000m<eur>
                      ExpiryYear = 2040
                      Clauses = ContractClauses.none }
                )
            Mood =
                { player.Mood with
                    TransferListed = false
                    ClubListed = false
                    Unrest = None } }

    let private accepted (status: PlayerResponse) =
        match status with
        | ContractOffered _ -> true
        | _ -> false

    let private spellTests =
        testList
            "Player spells"
            [ testCase "a transfer closes the old spell and opens a new one at the buyer"
              <| fun _ ->
                  let gs = world ()
                  let clubs = aiClubs gs
                  let seller = List.head clubs
                  let buyer = List.item 1 clubs
                  let player = GameState.getSquad seller.Id gs |> List.head

                  let moved =
                      Transfer.signPlayer buyer.Id 50_000m<eur> 3 ContractClauses.none player.Id gs

                  let history = moved.Players[player.Id].History

                  match history with
                  | current :: previous :: _ ->
                      Expect.equal current.Club buyer.Id "the new spell names the buyer"
                      Expect.isNone current.Until "the new spell is still open"
                      Expect.equal previous.Club seller.Id "the spell at the seller is kept"
                      Expect.equal previous.Until (Some gs.CurrentDate) "the old spell ends on the transfer day"
                  | _ -> failtest $"a transfer must leave two spells, found {history.Length}"

              testCase "a release leaves no spell open, and the history is kept as memory"
              <| fun _ ->
                  let gs = world ()
                  let seller = List.head (aiClubs gs)
                  let player = GameState.getSquad seller.Id gs |> List.head

                  let released = Transfer.release player.Id gs
                  let history = released.Players[player.Id].History

                  Expect.isFalse history.IsEmpty "the spell he had is still remembered"
                  Expect.isTrue (history |> List.forall (fun s -> s.Until.IsSome)) "no spell is left open"

              testCase "a player's history is bounded, newest first"
              <| fun _ ->
                  let gs = world ()
                  let club = List.head (aiClubs gs)
                  let other = List.item 1 (aiClubs gs)
                  let player = GameState.getSquad club.Id gs |> List.head

                  let older =
                      [ for i in 1..39 -> spell club.Id (day.AddYears(-i - 1)) (Some(day.AddYears(-i))) false ]

                  let current = spell club.Id (day.AddYears -1) None false

                  let moved =
                      PlayerSpells.moveTo
                          day
                          (Some other.Id)
                          false
                          { player with
                              History = current :: older }

                  Expect.equal moved.History.Length 30 "the history keeps at most 30 spells"

                  Expect.equal
                      (PlayerSpells.current moved |> Option.map _.Club)
                      (Some other.Id)
                      "the newest spell is first"

              testCase "staying at the club he is at changes nothing"
              <| fun _ ->
                  let gs = world ()
                  let club = List.head (aiClubs gs)
                  let player = GameState.getSquad club.Id gs |> List.head
                  let history = [ spell club.Id (day.AddYears -1) None true ]

                  let kept =
                      PlayerSpells.moveTo day (Some club.Id) false { player with History = history }

                  Expect.equal kept.History history "a promoted prospect keeps his youth spell" ]

    let private homecomingTests =
        testList
            "Homecoming"
            [ testCase "a former home at three seasons takes the discount and ignores the reputation gap"
              <| fun _ ->
                  let gs = world ()
                  let clubs = aiClubs gs
                  let former = List.item 0 clubs
                  let other = List.item 1 clubs
                  let seller = List.item 2 clubs

                  let player =
                      playerAt
                          seller.Id
                          [ spell seller.Id (DateTime(2024, 7, 1)) None false
                            spell former.Id (DateTime(2020, 7, 1)) (Some(DateTime(2024, 7, 1))) false ]
                          gs

                  let demand = TransferNegotiation.demandOf market seller player
                  let below = demand * 0.9m
                  let strongSeller = { seller with Reputation = 9000 }
                  let weakBuyer = { other with Reputation = 1000 }

                  let respond buyer salary =
                      TransferNegotiation.playerResponse
                          market
                          people
                          (FootballEngine.Core.Tests.Infrastructure.WorldFixtures.move buyer strongSeller)
                          player
                          salary

                  Expect.isTrue
                      (accepted (respond former below))
                      "a returning player accepts a wage 15% below his demand"

                  Expect.isFalse (accepted (respond weakBuyer below)) "another club offering the same wage is refused"

                  Expect.isFalse
                      (accepted (respond weakBuyer demand))
                      "another club far below the seller is refused even at full demand"

                  Expect.isFalse
                      (accepted (respond former (demand * 0.8m)))
                      "the discount has a floor: 20% below demand is still refused at home"

              testCase "a youth spell makes a club home whatever its length"
              <| fun _ ->
                  let gs = world ()
                  let clubs = aiClubs gs
                  let academy = List.item 0 clubs
                  let seller = List.item 2 clubs

                  let player =
                      playerAt
                          seller.Id
                          [ spell seller.Id (DateTime(2024, 7, 1)) None false
                            spell academy.Id (DateTime(2023, 7, 1)) (Some(DateTime(2024, 7, 1))) true ]
                          gs

                  let demand = TransferNegotiation.demandOf market seller player

                  Expect.isTrue
                      (accepted (
                          TransferNegotiation.playerResponse
                              market
                              people
                              (FootballEngine.Core.Tests.Infrastructure.WorldFixtures.move
                                  academy
                                  { seller with Reputation = 9000 })
                              player
                              (demand * 0.9m)
                      ))
                      "one youth season is enough for the academy to be home" ]

    let private hauntTests =
        testList
            "Returns to haunt"
            [ testCase "a former youth player who scores against his youth club is a story; a stranger is not"
              <| fun _ ->
                  let gs0 = world ()
                  let clubs = aiClubs gs0
                  let youthClub = List.item 0 clubs
                  let scoringClub = List.item 1 clubs

                  let cup =
                      gs0.Competitions.Values
                      |> Seq.find (fun c ->
                          match c.Type with
                          | NationalCup _ -> true
                          | _ -> false)

                  let alumnus =
                      playerAt
                          scoringClub.Id
                          [ spell scoringClub.Id (DateTime(2025, 7, 1)) None false
                            spell youthClub.Id (DateTime(2020, 7, 1)) (Some(DateTime(2025, 7, 1))) true ]
                          gs0

                  let stranger =
                      playerAt scoringClub.Id [ spell scoringClub.Id (DateTime(2025, 7, 1)) None false ] gs0

                  let scoredBy (scorer: Player) =
                      let goal: FootballEngine.Core.Match.MatchEvent =
                          { Tick = 0<FootballEngine.Core.Match.subtick>
                            Data =
                              FootballEngine.Core.Match.EventData.Goal(
                                  FootballEngine.Core.Match.ClubSide.Home,
                                  Some scorer.Id,
                                  None,
                                  0.1
                              ) }

                      let fixture: MatchFixture =
                          { Id = MatchId 900_001
                            CompetitionId = cup.Id
                            Round = Some(KnockoutRound 8)
                            HomeClubId = scoringClub.Id
                            AwayClubId = youthClub.Id
                            ScheduledDate = day
                            Played = true
                            HomeScore = Some 1
                            AwayScore = Some 0
                            Events = [ goal ]
                            Review = None
                            Plans = None }

                      { gs0 with
                          Players = gs0.Players |> Map.add scorer.Id scorer
                          Competitions =
                              gs0.Competitions
                              |> Map.map (fun id c ->
                                  if id = cup.Id then
                                      { c with
                                          Fixtures = c.Fixtures |> Map.add fixture.Id fixture }
                                  else
                                      c) }

                  let detect gs =
                      (MatchStories.returnsToHaunt WorldEngineConfig.defaults) gs day

                  let isHaunting (scorer: Player) (kind: NewsKind) =
                      match kind with
                      | NewsKind.ReturnsToHaunt(p, scored, former) ->
                          p = scorer.Id && scored = scoringClub.Id && former = youthClub.Id
                      | _ -> false

                  Expect.isTrue
                      (detect (scoredBy alumnus)
                       |> List.exists (fun (kind, _, _, _, _) -> isHaunting alumnus kind))
                      "the alumnus scoring against his academy is news"

                  Expect.isFalse
                      (detect (scoredBy stranger)
                       |> List.exists (fun (kind, _, _, _, _) -> isHaunting stranger kind))
                      "a player who never belonged to the club is not news" ]

    let private coachTests =
        testList
            "Coach careers"
            [ testCase "a sacking at a big club poaches a coach from a smaller club, which then hires"
              <| fun _ ->
                  let gs0 = world ()

                  let big = List.head (aiClubs gs0)

                  // Every other club is far below the big one, and every coach has the maximal ambition, so the step
                  // is certain and the test is about the chain, not the roll.
                  let gs =
                      gs0.Clubs.Keys
                      |> Seq.fold
                          (fun state id ->
                              if id = big.Id then
                                  withClub id (fun c -> { c with Reputation = 9000 }) state
                              else
                                  withClub id (fun c -> { c with Reputation = 5000 }) state)
                          gs0
                      |> fun state ->
                          { state with
                              Staff =
                                  state.Staff
                                  |> Map.map (fun _ s ->
                                      { s with
                                          Mind = { s.Mind with Pride = 20 } }) }

                  let coach = GameState.headCoach big.Id gs |> Option.get

                  let replaced () =
                      Pressure.replaceCoach
                          WorldEngineConfig.defaults
                          WorldPulseConfig.defaults
                          day
                          big.Id
                          coach
                          Set.empty
                          gs

                  match replaced () with
                  | None -> failtest "the sacking produced no replacement"
                  | Some(next, news, hires) ->
                      let poached = GameState.headCoach big.Id next |> Option.get

                      Expect.notEqual poached.Id coach.Id "the sacked coach is not hired back"

                      let moves =
                          news
                          |> List.choose (fun (kind, _, _, _, _) ->
                              match kind with
                              | NewsKind.CoachPoached(from, toClub, c) -> Some(from, toClub, c)
                              | _ -> None)

                      match moves with
                      | [ from, toClub, moved ] ->
                          Expect.equal toClub big.Id "the move is to the sacking club"
                          Expect.equal moved poached.Id "the coach who moved is the new head coach"
                          Expect.notEqual from big.Id "he comes from another club"

                          let replacement = GameState.headCoach from next

                          Expect.isSome replacement "the club he left has a head coach again"
                          Expect.notEqual (Option.get replacement).Id poached.Id "and it is not the coach who left"

                          Expect.contains (hires |> List.map _.Id) poached.Id "the hires list names the coach who moved"
                      | other -> failtest $"expected one poach, found {other.Length}"

              testCase "the same sacking on the same day makes the same moves"
              <| fun _ ->
                  let gs0 = world ()
                  let big = List.head (aiClubs gs0)

                  let gs =
                      gs0.Clubs.Keys
                      |> Seq.fold
                          (fun state id ->
                              withClub
                                  id
                                  (fun c ->
                                      { c with
                                          Reputation = (if id = big.Id then 9000 else 5000) })
                                  state)
                          gs0

                  let coach = GameState.headCoach big.Id gs |> Option.get

                  let outcome () =
                      Pressure.replaceCoach
                          WorldEngineConfig.defaults
                          WorldPulseConfig.defaults
                          day
                          big.Id
                          coach
                          Set.empty
                          gs
                      |> Option.map (fun (_, news, hires) -> news, hires |> List.map _.Id)

                  Expect.equal (outcome ()) (outcome ()) "the roll is seeded by the day and the coaches" ]

    [<Tests>]
    let tests =
        testList "People" [ spellTests; homecomingTests; hauntTests; coachTests ]
