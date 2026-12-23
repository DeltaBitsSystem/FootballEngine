namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.Core.Match
open FootballEngine.World
open FootballEngine.World.Phases

module WorldGenerationTests =
    let private countryJson =
        """{"id":"test.world:country/tst","kind":"country","schema":1,"code":"TST","confederation":"UEFA","nameKey":"test.world:country/tst.name","domain":{"Country":{"Code":"TST","Name":"Testland","Confederation":"UEFA"},"Names":{"FirstNames":["Alex","Sam"],"LastNames":["Stone","River"]},"LeagueNames":["Test League"],"LeagueRules":[{"PointsForWin":3,"PointsForDraw":1,"Tiebreakers":["GD","GS"],"Promotion":[],"Relegation":[]}],"Clubs":[{"Name":"North FC","LeagueLevel":0,"Reputation":7000},{"Name":"South FC","LeagueLevel":0,"Reputation":6500},{"Name":"East FC","LeagueLevel":0,"Reputation":null},{"Name":"West FC","LeagueLevel":0,"Reputation":null}],"Cups":[{"Name":"Test Cup","Format":"SK:SingleLeg:ExtraTimeThenPenalties"}]}}"""

    let private competitionJson =
        """{"id":"test.world:competition/test-cup","kind":"competition","schema":1,"nameKey":"test.world:competition/test-cup.name","domain":{"Name":"Test International","Confederation":"UEFA","Format":"GTK:2;2;1;3;1;GD,GS,H2H~TwoLegs:ExtraTimeThenPenalties","Qualification":[{"Kind":"LeaguePosition","Level":0,"FromPos":1,"ToPos":2,"CompetitionName":null,"Slots":null},{"Kind":"CupWinner","Level":null,"FromPos":null,"ToPos":null,"CompetitionName":"Test Cup","Slots":null}]}}"""

    let private package: ModPackage =
        { Manifest =
            { Id = ModId "test.world"
              Version = "1.0.0"
              Dependencies = []
              Priority = 0
              Before = []
              After = [] }
          PackageSha256 = "sha-test-world"
          SportsContent =
            Map.ofList
                [ ContentId "test.world:country/tst", countryJson
                  ContentId "test.world:competition/test-cup", competitionJson ]
          Translations = Map.empty
          Assets = Map.empty
          Patches = [] }

    let private resolved: ResolvedDataSet =
        match
            ModResolution.resolve
                [ { RelativePath = "test-world.femod"
                    Package = package } ]
        with
        | Ok value -> value
        | Error error -> failwithf "test dataset did not resolve: %A" error

    let startDate = DateTime(2034, 3, 17, 9, 30, 0, DateTimeKind.Utc)

    let generate seed secondary =
        match WorldGen.generateNewGame resolved seed startDate "TST" "Test Manager" secondary with
        | Ok value -> value
        | Error error -> failtestf "generation failed: %A" error

    /// Ages the first contracted player to 40 so a season roll has a retirement by construction, not by a lucky draw.
    let withAgedRetiree (gs: GameState) : GameState =
        let target =
            gs.Players.Values
            |> Seq.find (fun p ->
                match p.Affiliation with
                | Contracted _ -> true
                | _ -> false)

        { gs with
            Players =
                gs.Players
                |> Map.add
                    target.Id
                    { target with
                        Birthday = gs.CurrentDate.AddYears -40 } }

    let private completedUserJob () =
        let generated = generate 0xC02UL []

        let matchId, fixture =
            generated.Competitions
            |> Map.toSeq
            |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
            |> Seq.find (fun (_, fixture) ->
                MatchFixture.isPending fixture
                && MatchFixture.involves generated.UserClubId fixture)

        let state =
            { generated with
                CurrentDate = fixture.ScheduledDate.Date }

        let clock = WorldClockOps.init ()

        let job =
            match WorldRunner.prepareUserMatchJobWithBalance BalanceConfig.defaultConfig clock state matchId with
            | Ok value -> value
            | Error error -> failtestf "user match preparation failed: %s" error

        let outcome, commands =
            match MatchSession.create Scheduler.systems job.Input MatchRunMode.Fast with
            | Error error -> failtestf "user match session creation failed: %A" error
            | Ok session ->
                let command =
                    { EffectiveTick = 400<subtick>
                      Sequence = 0UL
                      Revision = job.Input.EffectiveConfig.Revision
                      Manager = job.Input.Context.HomeClub.Id
                      Action =
                        ChangeTactics
                            { job.Input.Context.HomeClub.BaseTactics with
                                Tempo = 0.8f } }

                MatchSession.receive command session
                |> function
                    | Ok() -> ()
                    | Error error -> failtestf "managerial command was rejected: %A" error

                match MatchSession.finish session with
                | Ok value -> value, session.Commands
                | Error error -> failtestf "user match did not finish: %A" error

        state, clock, WorldRunner.matchJobResult job commands outcome

    let worldGenerationTests =
        testList
            "World generation"
            [ testCase "a club still listing a sold starter in its squad fields eleven of its own players"
              <| fun _ ->
                  let generated = generate 0xC02UL []

                  let fixture =
                      generated.Competitions.Values
                      |> Seq.collect _.Fixtures.Values
                      |> Seq.find (fun f -> MatchFixture.isPending f && not (GameState.isUserFixture generated f))

                  let club = generated.Clubs[fixture.HomeClubId]
                  let buyer = fixture.AwayClubId

                  let sold =
                      club.TeamSheet.Value.Slots
                      |> List.pick _.PlayerId
                      |> generated.Players.TryFind
                      |> Option.get

                  let contract =
                      match sold.Affiliation with
                      | Contracted(_, contract) -> contract
                      | other -> failtestf "starter is not contracted: %A" other

                  let moved =
                      { generated with
                          Players =
                              generated.Players
                              |> Map.add
                                  sold.Id
                                  { sold with
                                      Affiliation = Contracted(buyer, contract) } }

                  Expect.isNone
                      (MatchContextBuilder.build moved fixture BalanceConfig.defaultConfig)
                      "the stale team sheet cannot be fielded"

                  let ready = LineupOps.ensureForClub fixture.HomeClubId moved

                  Expect.isSome
                      (MatchContextBuilder.build ready fixture BalanceConfig.defaultConfig)
                      "the repaired team sheet is fielded, so the fixture is played"

              testCase "the first season's objectives follow each club's expected finish"
              <| fun _ ->
                  let gs = generate 0x0B7UL []

                  let topFlight =
                      gs.Competitions.Values
                      |> Seq.find (fun comp ->
                          match comp.Type with
                          | NationalLeague(LeagueLevel 0, _) -> true
                          | _ -> false)

                  let clubs = topFlight.ClubIds |> List.map (fun id -> gs.Clubs[id])

                  Expect.all clubs (fun c -> c.ObjectiveExpectedRank > 0) "every league club has an expected finish"

                  let slots =
                      match topFlight.Type with
                      | NationalLeague(_, rules) -> FootballEngine.World.Phases.Reputation.promotionPlaces rules
                      | _ -> 0

                  for club in clubs do
                      Expect.equal
                          club.BoardObjective
                          (FootballEngine.World.Phases.Reputation.objectiveFor
                              WorldEngineConfig.defaults.Board
                              0
                              slots
                              clubs.Length
                              club.ObjectiveExpectedRank
                              club.Board.Ambition)
                          $"{club.Name}'s objective is the one its expected finish asks for"

              testCase "the first club listed in a division starts with a stronger squad than the last"
              <| fun _ ->
                  let meanSkill (gs: GameState) name =
                      let club = gs.Clubs.Values |> Seq.find (fun c -> c.Name = name)
                      club.Squad |> List.averageBy (fun id -> float gs.Players[id].CurrentSkill)

                  let gap =
                      [ 0xC02UL; 0xC03UL; 0xC04UL ]
                      |> List.averageBy (fun seed ->
                          let gs = generate seed []
                          meanSkill gs "North FC" - meanSkill gs "West FC")

                  Expect.isGreaterThan gap 10.0 "a division's biggest club outranks its smallest by squad"

              testCase "saturated club memory follows actual accepted chronology and the next kickoff"
              <| fun _ ->
                  let cfg = BalanceConfig.defaultConfig
                  let generated = generate 0xC02UL []

                  let prior =
                      Map.ofList
                          [ for key in 0..23 ->
                                key,
                                ({ Samples = cfg.CollectiveAttack.EvidenceCap
                                   RewardSum = cfg.CollectiveAttack.EvidenceCap * 0.75 }
                                : AttackEstimate) ]

                  let populated =
                      { generated with
                          Clubs =
                              generated.Clubs
                              |> Map.map (fun _ club ->
                                  { club with
                                      CoordinationMemory =
                                          { club.CoordinationMemory with
                                              AttackLearning = prior } }) }

                  let fixtures =
                      populated.Competitions
                      |> Map.toSeq
                      |> Seq.collect (fun (_, c) -> c.Fixtures |> Map.toSeq)
                      |> Seq.filter (fun (_, f) ->
                          MatchFixture.isPending f && MatchFixture.involves populated.UserClubId f)
                      |> Seq.sortBy (fun (id, f) -> f.ScheduledDate, id)
                      |> Seq.truncate 6
                      |> Seq.toArray

                  Expect.hasLength fixtures 6 "six consecutive pending fixtures, never selected by their outcomes"
                  let mutable state = populated
                  let mutable clock = WorldClockOps.init ()
                  let mutable samples = Map.empty

                  let unwrap =
                      function
                      | Ok value -> value
                      | Error e -> failtestf "%A" e

                  for index in 0 .. fixtures.Length - 1 do
                      let fixtureId, fixture = fixtures[index]

                      state <-
                          { state with
                              CurrentDate = fixture.ScheduledDate.Date }

                      let job =
                          WorldRunner.prepareUserMatchJobWithBalance cfg clock state fixtureId |> unwrap

                      let session =
                          MatchSession.create Scheduler.systems job.Input MatchRunMode.Fast |> unwrap

                      let outcome = MatchSession.finish session |> unwrap

                      let learnedEvents =
                          outcome.Events
                          |> List.filter (fun e ->
                              match e.Data with
                              | EventData.CollectiveAttack(_, _, Ended(_, _, Some _)) -> true
                              | _ -> false)

                      if index = 0 then
                          Expect.isGreaterThan
                              learnedEvents.Length
                              (int cfg.CollectiveAttack.EvidenceCap)
                              "real execution exceeds the cap, not fabricated sample rewards"

                      for event in learnedEvents do
                          match event.Data with
                          | EventData.CollectiveAttack(side, _, Ended(_, _, Some key)) ->
                              let club =
                                  if side = ClubSide.Home then
                                      job.Input.Context.HomeClub.Id
                                  else
                                      job.Input.Context.AwayClub.Id

                              samples <-
                                  samples
                                  |> Map.change (club, key) (fun count -> Some(1 + Option.defaultValue 0 count))
                          | _ -> ()

                      let result = WorldRunner.matchJobResult job [] outcome

                      let committed =
                          WorldRunner.commitUserMatchJobWithBalance cfg clock state result |> unwrap

                      for side, final in [ ClubSide.Home, outcome.Final.Home; ClubSide.Away, outcome.Final.Away ] do
                          let club =
                              if side = ClubSide.Home then
                                  job.Input.Context.HomeClub
                              else
                                  job.Input.Context.AwayClub

                          let saved =
                              committed.DayResult.GameState.Clubs[ClubId(int club.Id)].CoordinationMemory.AttackLearning

                          Expect.equal
                              saved
                              final.Attack.Estimates
                              "every accepted policy equals chronological online updates, including saturated cells"

                      Expect.isError
                          (WorldRunner.commitUserMatchJobWithBalance
                              cfg
                              committed.DayResult.WorldClock
                              committed.DayResult.GameState
                              result)
                          "duplicate result cannot multiply learning"

                      // The next kickoff picks its lineups the way the runner does, since a player injured in this
                      // match can no longer start.
                      let nextState =
                          committed.DayResult.GameState
                          |> LineupOps.ensureForClub fixture.HomeClubId
                          |> LineupOps.ensureForClub fixture.AwayClubId

                      let nextCtx = MatchContextBuilder.build nextState fixture cfg |> Option.get

                      Expect.equal
                          nextCtx.HomeClub.AttackPrior
                          outcome.Final.Home.Attack.Estimates
                          "next kickoff uses exactly accepted memory"

                      if index = 0 then
                          Expect.notEqual
                              (MatchJob.inputHash job.Input)
                              (MatchJob.inputHash { job.Input with Context = nextCtx })
                              "learned kickoff identity differs, while original archive remains immutable"

                      state <- committed.DayResult.GameState
                      clock <- committed.DayResult.WorldClock

                  let largestCell = samples |> Map.values |> Seq.max

                  Expect.isGreaterThan
                      largestCell
                      (int cfg.CollectiveAttack.EvidenceCap)
                      "the sequence exceeds cap in an actual club/context cell; no football reward is fabricated to reach saturation"

              testCase "same resolved snapshot, seed and inputs produce the same state"
              <| fun _ ->
                  let first = generate 0xC02UL []
                  let second = generate 0xC02UL []
                  Expect.equal first second "generation is structurally deterministic"
                  Expect.equal first.DataLock resolved.DataLock "the resolved lock is frozen in the state"

              testCase "a different seed changes generated world data"
              <| fun _ ->
                  let first = generate 0xC02UL []
                  let second = generate 0xC03UL []
                  Expect.isTrue (first <> second) "different seeds must not collapse to one world"

              testCase "execution seeds split fixtures independently of scheduling order"
              <| fun _ ->
                  let fixtures = [ MatchId 3; MatchId 14; MatchId 7; MatchId 100 ]

                  let seedMap order =
                      order
                      |> List.map (fun id -> id, MatchContextBuilder.seedOf 92UL id)
                      |> Map.ofList

                  Expect.equal (seedMap fixtures) (seedMap (List.rev fixtures)) "parallel order has no sporting effect"

                  let attempts =
                      [ 1UL .. 10000UL ]
                      |> List.map (fun seed -> MatchContextBuilder.seedOf seed (MatchId 14))

                  Expect.equal
                      (Set.ofList attempts |> Set.count)
                      attempts.Length
                      "repeated attempts have independent streams"

              testCase "rerolling a pending fixture changes its accepted input without changing the world"
              <| fun _ ->
                  let generated = generate 0xC02UL []

                  let matchId, fixture =
                      generated.Competitions
                      |> Map.toSeq
                      |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
                      |> Seq.find (fun (_, fixture) -> MatchFixture.involves generated.UserClubId fixture)

                  let state =
                      { generated with
                          CurrentDate = fixture.ScheduledDate.Date }

                  let clock = WorldClockOps.init ()

                  let prepare state =
                      WorldRunner.prepareUserMatchJobWithBalance BalanceConfig.defaultConfig clock state matchId
                      |> function
                          | Ok job -> job
                          | Error error -> failtest error

                  let first = prepare state
                  let repeated = prepare state

                  let rerolled =
                      prepare
                          { state with
                              ExecutionSeed = state.ExecutionSeed + 1UL }

                  Expect.equal first repeated "worker slices reuse the same execution"
                  Expect.notEqual first.Input.Seed rerolled.Input.Seed "new attempts reroll the stream"
                  Expect.notEqual first.InputHash rerolled.InputHash "old results cannot masquerade as the new attempt"

                  let sameWeather =
                      { rerolled.Input.Context with
                          Config = first.Input.Context.Config
                          Environment = first.Input.Context.Environment }

                  Expect.equal first.Input.Context sameWeather "rerolling alters only the weather the new seed draws"

              testCase "the explicit start date is preserved"
              <| fun _ ->
                  let state = generate 0xC02UL []
                  Expect.equal state.CurrentDate startDate "generation uses the supplied date"
                  Expect.equal state.Season startDate.Year "season comes from the supplied date year"

              testCase "a missing primary country returns diagnostics without a state"
              <| fun _ ->
                  match WorldGen.generateNewGame resolved 0xC02UL startDate "MISSING" "Test Manager" [] with
                  | Ok state -> failtestf "generation unexpectedly produced a state: %A" state
                  | Error error ->
                      Expect.isTrue
                          (error.Diagnostics
                           |> List.exists (fun diagnostic -> diagnostic.Code = "WORLD-COUNTRY-MISSING"))
                          "the missing primary country is explicit"

              testCase "a missing secondary country is an explicit error"
              <| fun _ ->
                  match WorldGen.generateNewGame resolved 0xC02UL startDate "TST" "Test Manager" [ "MISSING" ] with
                  | Ok state -> failtestf "generation unexpectedly produced a state: %A" state
                  | Error error ->
                      Expect.isTrue
                          (error.Diagnostics
                           |> List.exists (fun diagnostic -> diagnostic.Code = "WORLD-SECONDARY-COUNTRY-MISSING"))
                          "the missing secondary country is not silently discarded"

              testCase "generated match context contains eligible starters and a real bench"
              <| fun _ ->
                  let state = generate 0xC02UL []

                  let fixtureId, fixture =
                      state.Competitions
                      |> Map.toSeq
                      |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
                      |> Seq.head

                  let ready = LineupOps.ensureForFixtures [ fixtureId, fixture ] state

                  match MatchContextBuilder.build ready fixture BalanceConfig.defaultConfig with
                  | None -> failtest "generated fixture could not cross the match boundary"
                  | Some context ->
                      Expect.equal context.HomeLineup.StarterCount 11 "home has eleven starters"
                      Expect.equal context.AwayLineup.StarterCount 11 "away has eleven starters"
                      Expect.isGreaterThan context.HomeLineup.SlotCount 11 "home has a real bench"
                      Expect.isGreaterThan context.AwayLineup.SlotCount 11 "away has a real bench"
                      Expect.hasLength context.HomeParticipants.Starters 11 "home boundary exposes eleven starters"
                      Expect.hasLength context.AwayParticipants.Starters 11 "away boundary exposes eleven starters"

                      Expect.isTrue
                          (context.HomeParticipants.Substitutes |> Array.forall _.Eligible)
                          "home substitutes are eligible"

                      Expect.isTrue
                          (context.AwayParticipants.Substitutes |> Array.forall _.Eligible)
                          "away substitutes are eligible"

              // Generated ratings are 1..20 while every engine formula reads 0..100; a raw copy made
              // generated squads play as if every rating were near zero and real matches had no shots.
              testCase "generated players reach the match engine on its 0..100 rating scale"
              <| fun _ ->
                  let state = generate 0xC02UL []

                  let fixtureId, fixture =
                      state.Competitions
                      |> Map.toSeq
                      |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
                      |> Seq.head

                  let ready = LineupOps.ensureForFixtures [ fixtureId, fixture ] state

                  match MatchContextBuilder.build ready fixture BalanceConfig.defaultConfig with
                  | None -> failtest "generated fixture could not cross the match boundary"
                  | Some context ->
                      let starters (lineup: Lineup) =
                          lineup.Profiles |> Array.take lineup.StarterCount

                      let profiles =
                          Array.append (starters context.HomeLineup) (starters context.AwayLineup)

                      let ratings (profile: PlayerProfile) =
                          [ profile.Passing
                            profile.Finishing
                            profile.Dribbling
                            profile.Vision
                            profile.Composure ]

                      for profile in profiles do
                          for rating in ratings profile do
                              Expect.isTrue
                                  (rating >= 0.0f && rating <= 100.0f)
                                  $"rating {rating} stays on the engine scale"

                      let meanPassing = profiles |> Array.averageBy (fun p -> float p.Passing)
                      Expect.isGreaterThan meanPassing 25.0 "an average professional is not rated near zero"

                      let generatedPlayer = ready.Players |> Map.toSeq |> Seq.head |> snd
                      let projected = Projection.toProfile generatedPlayer

                      Expect.equal
                          projected.Passing
                          (float32 generatedPlayer.Technical.Passing * 5.0f)
                          "a 1..20 rating maps linearly onto 0..100"

              // The tactics board is drawn attacking up the screen; reading its width as pitch length put
              // goalkeepers on the halfway line and full-backs near opposite goals, unevenly per side.
              testCase "generated lineups enter the engine in the team's attacking frame"
              <| fun _ ->
                  let state = generate 0xC02UL []

                  let fixtureId, fixture =
                      state.Competitions
                      |> Map.toSeq
                      |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
                      |> Seq.head

                  let ready = LineupOps.ensureForFixtures [ fixtureId, fixture ] state

                  match MatchContextBuilder.build ready fixture BalanceConfig.defaultConfig with
                  | None -> failtest "generated fixture could not cross the match boundary"
                  | Some context ->
                      for lineup in [ context.HomeLineup; context.AwayLineup ] do
                          let starters =
                              Array.init lineup.StarterCount (fun i -> lineup.Profiles[i].Role, lineup.BasePositions[i])

                          let keeperX =
                              starters
                              |> Array.find (fun (role, _) -> role = SlotRole.Goalkeeper)
                              |> snd
                              |> _.X

                          let outfield =
                              starters |> Array.filter (fun (role, _) -> role <> SlotRole.Goalkeeper)

                          Expect.isLessThan keeperX -35.0<meter> "the goalkeeper starts in front of his own goal"

                          Expect.isTrue
                              (outfield |> Array.forall (fun (_, p) -> p.X > keeperX))
                              "every outfield player starts ahead of the goalkeeper"

                          let mostAdvanced = outfield |> Array.maxBy (fun (_, p) -> p.X) |> fst

                          Expect.contains
                              [ SlotRole.Striker; SlotRole.AttackingMid; SlotRole.Winger ]
                              mostAdvanced
                              "an attacker leads the shape"

                          let meanDefenderX =
                              outfield
                              |> Array.filter (fun (role, _) -> role = SlotRole.Defender || role = SlotRole.FullBack)
                              |> Array.averageBy (fun (_, p) -> float p.X)

                          let meanAttackerX =
                              outfield
                              |> Array.filter (fun (role, _) -> role = SlotRole.Striker)
                              |> Array.averageBy (fun (_, p) -> float p.X)

                          Expect.isGreaterThan
                              (meanAttackerX - meanDefenderX)
                              25.0
                              "the back line sits well behind the strikers"

                          Expect.isTrue
                              (starters
                               |> Array.forall (fun (_, p) -> abs (float p.Y) <= float Pitch.HalfWidth))
                              "the shape spans the width, inside the touchlines"

              // Kits come from data mods; a club without one is drawn with a generated kit in the UI.
              testCase "a data mod kit reaches the generated club and a malformed one is rejected"
              <| fun _ ->
                  let withKit (kitJson: string) =
                      let json =
                          countryJson.Replace(
                              "{\"Name\":\"North FC\",\"LeagueLevel\":0,\"Reputation\":7000}",
                              "{\"Name\":\"North FC\",\"LeagueLevel\":0,\"Reputation\":7000,\"Kit\":"
                              + kitJson
                              + "}"
                          )

                      Expect.notEqual json countryJson "the fixture club was found in the country document"

                      ModResolution.resolve
                          [ { RelativePath = "test-world.femod"
                              Package =
                                { package with
                                    SportsContent =
                                        Map.add (ContentId "test.world:country/tst") json package.SportsContent } } ]

                  match withKit "{\"Primary\":\"#FFFFFF\",\"Secondary\":\"#E2353B\",\"Pattern\":\"Sash\"}" with
                  | Error error -> failtestf "a valid kit was rejected: %A" error
                  | Ok dataset ->
                      match WorldGen.generateNewGame dataset 0xC02UL startDate "TST" "Test Manager" [] with
                      | Error error -> failtestf "generation failed: %A" error
                      | Ok state ->
                          let north =
                              state.Clubs
                              |> Map.toSeq
                              |> Seq.map snd
                              |> Seq.find (fun club -> club.Name = "North FC")

                          let south =
                              state.Clubs
                              |> Map.toSeq
                              |> Seq.map snd
                              |> Seq.find (fun club -> club.Name = "South FC")

                          Expect.equal
                              north.Kit
                              (Some
                                  { Primary = "#FFFFFF"
                                    Secondary = "#E2353B"
                                    // No trim in the mod: a white shirt takes its dark second colour as trim.
                                    Trim = "#E2353B"
                                    Pattern = Sash })
                              "the mod's kit is the club's kit"

                          Expect.isNone south.Kit "a club without a kit stays without one"

                  // Content is validated when the world is materialized from the resolved mods.
                  match withKit "{\"Primary\":\"red\",\"Secondary\":\"#E2353B\",\"Pattern\":\"Zigzag\"}" with
                  | Error error ->
                      Expect.stringContains (sprintf "%A" error) "MOD-CONTENT-VALUE" "colour and pattern are validated"
                  | Ok dataset ->
                      match WorldGen.generateNewGame dataset 0xC02UL startDate "TST" "Test Manager" [] with
                      | Ok _ -> failtest "a malformed kit must not reach a career"
                      | Error error ->
                          let text = sprintf "%A" error
                          Expect.stringContains text "MOD-CONTENT-VALUE" "colour and pattern are validated"
                          Expect.stringContains text "/Kit/Primary" "the diagnostic points at the bad colour"

              // A culture and a club identity are authored in the mod and decide who the world produces.
              testCase "a mod's culture and club identity reach the world and a malformed culture is rejected"
              <| fun _ ->
                  let withCulture (cultureJson: string) =
                      let json =
                          countryJson
                              .Replace(
                                  "{\"Name\":\"North FC\",\"LeagueLevel\":0,\"Reputation\":7000}",
                                  "{\"Name\":\"North FC\",\"LeagueLevel\":0,\"Reputation\":7000,\"Identity\":\"Fortress\"}"
                              )
                              .Replace("\"Cups\":[", "\"Culture\":" + cultureJson + ",\"Cups\":[")

                      Expect.notEqual json countryJson "the fixture club and cups were found in the country document"

                      ModResolution.resolve
                          [ { RelativePath = "test-world.femod"
                              Package =
                                { package with
                                    SportsContent =
                                        Map.add (ContentId "test.world:country/tst") json package.SportsContent } } ]

                  let culture =
                      """{"Philosophies":{"Direct":3,"Counter":1},"Technique":-2,"Physique":3,"Pace":0,"Defending":1}"""

                  match withCulture culture with
                  | Error error -> failtestf "a valid culture was rejected: %A" error
                  | Ok dataset ->
                      match WorldGen.generateNewGame dataset 0xC02UL startDate "TST" "Test Manager" [] with
                      | Error error -> failtestf "generation failed: %A" error
                      | Ok state ->
                          let country = state.Countries |> Map.find (CountryCode "TST")

                          Expect.equal
                              country.Culture
                              { Philosophies = [ Philosophy.Direct, 3; Philosophy.Counter, 1 ]
                                Technique = -2
                                Physique = 3
                                Pace = 0
                                Defending = 1 }
                              "the authored culture is the country's"

                          let identityOf name =
                              state.Clubs
                              |> Map.toSeq
                              |> Seq.map snd
                              |> Seq.find (fun club -> club.Name = name)
                              |> _.Identity.Philosophy

                          Expect.equal
                              (identityOf "North FC")
                              (Some Philosophy.Fortress)
                              "the authored identity is kept"

                          Expect.isNone (identityOf "South FC") "a club without an identity has none"

                  // A shift beyond the academy range is a content error, not a silently clamped value.
                  match
                      withCulture """{"Philosophies":{"Direct":3},"Technique":7,"Physique":0,"Pace":0,"Defending":0}"""
                  with
                  | Ok dataset ->
                      match WorldGen.generateNewGame dataset 0xC02UL startDate "TST" "Test Manager" [] with
                      | Ok _ -> failtest "a culture outside its range must not reach a career"
                      | Error error ->
                          Expect.stringContains (sprintf "%A" error) "MOD-CONTENT-VALUE" "the culture is validated"
                  | Error error ->
                      Expect.stringContains (sprintf "%A" error) "MOD-CONTENT-VALUE" "the culture is validated"

              // The national schools set which coaches a country produces; a club identity pulls as hard as all of them.
              testCase "a coach follows his country's schools and a club identity pulls about half of them"
              <| fun _ ->
                  let culture =
                      { PlayingCulture.neutral with
                          Philosophies = [ Philosophy.Possession, 4; Philosophy.Counter, 1 ] }

                  let share identity philosophy =
                      let picks =
                          [ for seed in 1UL .. 600UL ->
                                let _, mind = StaffGen.traitsFor culture identity (Rng.ofSeed seed)
                                mind.Philosophy ]

                      float (picks |> List.filter ((=) philosophy) |> List.length)
                      / float picks.Length

                  Expect.isTrue
                      (abs (share None Philosophy.Possession - 0.8) < 0.06)
                      $"four in five coaches follow the dominant school (got {share None Philosophy.Possession:F2})"

                  Expect.equal (share None Philosophy.Fortress) 0.0 "a school the country lacks produces nobody"

                  let fortress = share (Some Philosophy.Fortress) Philosophy.Fortress

                  Expect.isTrue
                      (abs (fortress - 0.5) < 0.06)
                      $"a club identity weighs as much as the national schools together (got {fortress:F2})"

              // An academy's tilt moves the mean of its group of qualities and leaves the others alone.
              testCase "a technical culture raises passing and leaves heading alone"
              <| fun _ ->
                  let world = generate 0xC02UL []
                  let country = world.Countries |> Map.find (CountryCode "TST")

                  let mean shift (attribute: Player -> int) =
                      let culture =
                          { PlayingCulture.neutral with
                              Technique = shift }

                      [ for i in 1..500 ->
                            PlayerGen.create (PlayerId i) MC (ClubId 1) { country with Culture = culture } 1 0.5 2034
                            |> attribute ]
                      |> List.averageBy float

                  let passing shift = mean shift _.Technical.Passing
                  let heading shift = mean shift _.Technical.Heading

                  Expect.isGreaterThan
                      (passing PlayingCulture.MaxShift - passing -PlayingCulture.MaxShift)
                      4.0
                      "six points of tilt move passing by more than four"

                  Expect.isLessThan
                      (abs (heading PlayingCulture.MaxShift - heading -PlayingCulture.MaxShift))
                      1.0
                      "heading is not a technical quality"

              // A generated world is a snapshot of careers in progress: a teenager is not yet as good as he will be.
              testCase "generated bodies are footballers': stature follows the position and weight follows stature"
              <| fun () ->
                  let players =
                      [ for seed in [ 0xB0D1UL; 0xB0D2UL; 0xB0D3UL ] do
                            let world = generate seed []

                            for player in world.Players.Values ->
                                player,
                                Player.physique world.CurrentDate player,
                                float player.Weight / (float player.Height / 100.0) ** 2.0 ]

                  let stature position =
                      players
                      |> List.filter (fun (player, _, _) -> player.Position = position)
                      |> List.averageBy (fun (player, _, _) -> float player.Height)

                  // Real squads put keepers and centre backs well above wide players (Petri et al. 2024).
                  Expect.isGreaterThan (stature GK) (stature DR + 5.0) "keepers tower over full backs"
                  Expect.isGreaterThan (stature DC) (stature DR + 3.0) "so do centre backs"

                  // Drawn apart from height, weight gave indices from 17 to 30; no professional is either.
                  for player, _, index in players do
                      Expect.isTrue
                          (index > 18.0 && index < 27.0)
                          $"{player.Height} cm and {player.Weight} kg is a footballer"

                  let grown =
                      players
                      |> List.filter (fun (_, body, _) -> body.Age >= 22)
                      |> List.averageBy (fun (_, _, i) -> i)

                  let young =
                      players
                      |> List.filter (fun (_, body, _) -> body.Age <= 18)
                      |> List.averageBy (fun (_, _, i) -> i)

                  Expect.floatClose { absolute = 0.5; relative = 0.0 } grown 23.2 "a grown squad's mean index"
                  Expect.isLessThan young (grown - 0.4) "a teenager has not filled out yet"
              testCase "a generated teenager starts below the level his division gives a player at his peak"
              <| fun _ ->
                  let world = generate 0xC02UL []
                  let country = world.Countries |> Map.find (CountryCode "TST")
                  let population = WorldEngineConfig.defaults.Population
                  let start = DateTime(2034, 7, 1)

                  let players =
                      [ for i in 1..3000 -> PlayerGen.create (PlayerId i) MC (ClubId 1) country 0 0.5 2034 ]

                  let meanSkill (ages: int -> bool) =
                      players
                      |> List.filter (fun p -> ages (Player.age start p))
                      |> List.averageBy (fun p -> float p.CurrentSkill)

                  let teenagers = meanSkill (fun a -> a <= population.GeneratedMaturityStartAge + 1)
                  let prime = meanSkill (fun a -> a >= population.GeneratedPeakAge)
                  let ratio = teenagers / prime

                  Expect.isTrue
                      (ratio > population.GeneratedMaturityStartShare - 0.03
                       && ratio < population.GeneratedMaturityStartShare + 0.1)
                      $"teenagers play near the start share of the prime level (got {ratio:F2})"

                  Expect.isTrue
                      (players |> List.forall (fun p -> p.PotentialSkill >= p.CurrentSkill))
                      "no player starts above his potential"

              testCase "applying one fixture outcome twice is idempotent"
              <| fun _ ->
                  let state = generate 0xC02UL []

                  let fixtureId, fixture =
                      state.Competitions
                      |> Map.toSeq
                      |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
                      |> Seq.head

                  let outcome: MatchOutcome.FixtureOutcome =
                      { FixtureId = fixtureId
                        Fixture =
                          { fixture with
                              Played = true
                              HomeScore = Some 1
                              AwayScore = Some 0 }
                        HomeScore = 1
                        AwayScore = 0
                        InjuredPlayers = Set.empty
                        HomePlayerStats = [||]
                        AwayPlayerStats = [||] }

                  let fixtureToComp = MatchOutcome.fixtureToCompMap state

                  let once =
                      MatchOutcome.applyOutcomes
                          BalanceConfig.defaultConfig.CollectiveAttack
                          fixtureToComp
                          [| outcome |]
                          state

                  let twice =
                      MatchOutcome.applyOutcomes
                          BalanceConfig.defaultConfig.CollectiveAttack
                          fixtureToComp
                          [| outcome |]
                          once

                  Expect.equal twice once "standings, morale and fixture state are not applied twice"

              testCase "a completed user job commits exactly once"
              <| fun _ ->
                  let state, clock, result = completedUserJob ()

                  match WorldRunner.commitUserMatchJobWithBalance BalanceConfig.defaultConfig clock state result with
                  | Error error -> failtestf "valid result was rejected: %s" error
                  | Ok committed ->
                      Expect.hasLength committed.DayResult.PlayedMatches 1 "one fixture is committed"
                      let cfg = BalanceConfig.defaultConfig.CollectiveAttack

                      for side, club in
                          [ ClubSide.Home, result.Input.Context.HomeClub
                            ClubSide.Away, result.Input.Context.AwayClub ] do
                          let expected = AttackLearning.applyEvents cfg side club.AttackPrior result.Events

                          Expect.equal
                              committed.DayResult.GameState.Clubs[ClubId(int club.Id)].CoordinationMemory.AttackLearning
                              expected
                              "accepted actual match evidence is merged without multiplying kickoff priors"

                      Expect.isNonEmpty
                          (AttackLearning.fromEvents cfg ClubSide.Home result.Events)
                          "actual simulation produces functional adaptive evidence"

                      match
                          WorldRunner.commitUserMatchJobWithBalance
                              BalanceConfig.defaultConfig
                              committed.DayResult.WorldClock
                              committed.DayResult.GameState
                              result
                      with
                      | Error error -> Expect.equal error "Match result was already committed" "replay is rejected"
                      | Ok _ -> failtest "the same result was committed twice"

              testCase "recorded replay owns the original seed football input and managerial commands"
              <| fun _ ->
                  let state, clock, result = completedUserJob ()

                  let committed =
                      WorldRunner.commitUserMatchJobWithBalance BalanceConfig.defaultConfig clock state result
                      |> function
                          | Ok committed -> committed.DayResult
                          | Error error -> failtest error

                  Expect.equal
                      committed.GameState.MatchSeeds[result.MatchId]
                      result.Input.Seed
                      "the actual seed is retained"

                  let changed =
                      { committed.GameState with
                          ExecutionSeed = 999UL
                          Players = Map.empty
                          Staff = Map.empty
                          CurrentDate = committed.GameState.CurrentDate.AddDays(20.0) }

                  let job =
                      WorldRunner.prepareReplayJob committed.WorldClock changed result.MatchId
                      |> function
                          | Ok job -> job
                          | Error error -> failtest error

                  Expect.equal job.Input result.Input "replay never rebuilds from today's career"

                  let session =
                      MatchSession.create Scheduler.systems job.Input (MatchRunMode.Archive 40<tickDelta>)
                      |> function
                          | Ok session -> session
                          | Error error -> failtestf "%A" error

                  let _, commands = committed.WorldClock.MatchExecutions[result.MatchId]
                  Expect.equal commands result.Commands "accepted managerial actions are retained"

                  for command in commands do
                      MatchSession.receive command session
                      |> function
                          | Ok() -> ()
                          | Error error -> failtestf "%A" error

                  let replay =
                      MatchSession.finish session
                      |> function
                          | Ok outcome -> outcome
                          | Error error -> failtestf "%A" error

                  Expect.equal replay.EventsHash result.EventsHash "the replay reproduces every sporting event"

                  Expect.equal
                      (replay.Final.State.HomeScore, replay.Final.State.AwayScore)
                      (result.HomeScore, result.AwayScore)
                      "the score follows that execution"

                  let nextSeason =
                      WorldRunner.advanceToNextSeasonWithBalance
                          BalanceConfig.defaultConfig
                          committed.WorldClock
                          committed.GameState

                  Expect.equal
                      nextSeason.NextSeasonClock.MatchExecutions
                      committed.WorldClock.MatchExecutions
                      "season rollover cannot forget recorded executions"

                  Expect.equal
                      nextSeason.NextSeasonGs.MatchSeeds
                      committed.GameState.MatchSeeds
                      "completed seeds survive a new fixture schedule"

                  for KeyValue(id, club) in committed.GameState.Clubs do
                      let retained =
                          AttackLearning.retain
                              BalanceConfig.defaultConfig.CollectiveAttack
                              club.CoordinationMemory.AttackLearning

                      Expect.equal
                          nextSeason.NextSeasonGs.Clubs[id].CoordinationMemory.AttackLearning
                          retained
                          "season rollover decays actual bounded football memory"

              testCase "an unrecorded fixture cannot be presented as a recorded replay"
              <| fun _ ->
                  let state = generate 0xC02UL []

                  Expect.isError
                      (WorldRunner.prepareReplayJob (WorldClockOps.init ()) state (MatchId 1))
                      "replays must not invent a new simulation"

              testCase "a user job rejects stale revisions, unknown fixtures and invalid hashes"
              <| fun _ ->
                  let state, clock, result = completedUserJob ()

                  let staleClock =
                      { clock with
                          Revision = clock.Revision + 1UL }

                  Expect.equal
                      (WorldRunner.commitUserMatchJobWithBalance BalanceConfig.defaultConfig staleClock state result)
                      (Error "Match result is stale for the current world revision")
                      "stale revision is rejected"

                  Expect.equal
                      (WorldRunner.commitUserMatchJobWithBalance
                          BalanceConfig.defaultConfig
                          clock
                          state
                          { result with
                              MatchId = (MatchId 999999) })
                      (Error "Match result references an unknown fixture")
                      "unknown fixture is rejected"

                  Expect.equal
                      (WorldRunner.commitUserMatchJobWithBalance
                          BalanceConfig.defaultConfig
                          clock
                          state
                          { result with
                              InputHash = result.InputHash + 1UL })
                      (Error "Match result input hash does not match the current fixture input")
                      "input hash is validated"

                  Expect.equal
                      (WorldRunner.commitUserMatchJobWithBalance
                          BalanceConfig.defaultConfig
                          clock
                          state
                          { result with
                              HomeScore = result.HomeScore + 1 })
                      (Error "Match result hash is invalid")
                      "result facts are validated"

              testCase "a generated world starts with pulse state and a quiet day publishes no news yet"
              <| fun _ ->
                  let world = generate 0xC02UL []
                  Expect.isEmpty world.News "new careers start without news"
                  Expect.equal world.Ids.News 1 "ids start at one"

                  Expect.all
                      world.Clubs.Values
                      (fun club ->
                          club.BoardConfidence = WorldPulseConfig.defaults.InitialBoardConfidence
                          && club.FansMood = WorldPulseConfig.defaults.InitialFansMood
                          && club.RecentResults.IsEmpty
                          && club.ManagerSince = Some startDate)
                      "every club starts with configured pressure state"

                  Expect.all world.Players.Values (fun p -> p.Mood.Unrest.IsNone) "nobody starts unhappy"

                  match
                      WorldScheduler.executeDayWithBalance (
                          BalanceConfig.defaultConfig,
                          RunThroughMatches,
                          WorldClockOps.init (),
                          world
                      )
                  with
                  | Error failure -> failtest failure.Message
                  | Ok day ->
                      Expect.isEmpty day.State.News "no detectors are registered in phase 1"
                      Expect.equal day.State.Ids.News 1 "no ids are consumed" ]
