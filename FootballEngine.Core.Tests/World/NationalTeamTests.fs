namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World
open FootballEngine.World.Phases
open FootballEngine.World.Pulse

module NationalTeamTests =

    let private config = WorldEngineConfig.defaults

    // ── Two generated countries with one confederation, so they form a series ─────────────────────────────────────

    let private countryJson (code: string) (name: string) =
        """{"id":"test.world:country/LOWER","kind":"country","schema":1,"code":"CODE","confederation":"UEFA","nameKey":"test.world:country/LOWER.name","domain":{"Country":{"Code":"CODE","Name":"NAME","Confederation":"UEFA"},"Names":{"FirstNames":["Alex","Sam"],"LastNames":["Stone","River"]},"LeagueNames":["Test League"],"LeagueRules":[{"PointsForWin":3,"PointsForDraw":1,"Tiebreakers":["GD","GS"],"Promotion":[],"Relegation":[]}],"Clubs":[{"Name":"CODE North FC","LeagueLevel":0,"Reputation":7000},{"Name":"CODE South FC","LeagueLevel":0,"Reputation":6500},{"Name":"CODE East FC","LeagueLevel":0,"Reputation":null},{"Name":"CODE West FC","LeagueLevel":0,"Reputation":null}],"Cups":[{"Name":"Test Cup","Format":"SK:SingleLeg:ExtraTimeThenPenalties"}]}}"""
            .Replace("LOWER", code.ToLowerInvariant())
            .Replace("CODE", code)
            .Replace("NAME", name)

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
          PackageSha256 = "sha-test-national-world"
          SportsContent =
            Map.ofList
                [ ContentId "test.world:country/tst", countryJson "TST" "Testland"
                  ContentId "test.world:country/tsv", countryJson "TSV" "Vestland"
                  ContentId "test.world:competition/test-cup", competitionJson ]
          Translations = Map.empty
          Assets = Map.empty
          Patches = [] }

    let private resolved: ResolvedDataSet =
        match
            ModResolution.resolve
                [ { RelativePath = "test-national-world.femod"
                    Package = package } ]
        with
        | Ok value -> value
        | Error error -> failwithf "test dataset did not resolve: %A" error

    /// A season 2028 world: a Nations Cup year, since the tournament comes round every fourth season.
    let private generated: Lazy<GameState> =
        lazy
            (match WorldGen.generateNewGame resolved 0xA7E5UL (DateTime(2028, 7, 1)) "TST" "Test Manager" [ "TSV" ] with
             | Ok value -> value
             | Error error -> failtestf "generation failed: %A" error)

    let private nationalClub (code: string) (gs: GameState) : Club option =
        gs.Clubs.Values
        |> Seq.tryFind (fun club -> club.Kind = ClubKind.NationalTeam code)

    let private isNational (club: Club) = Club.isNationalTeam club

    let private dayText (day: DateTime) = day.ToString "yyyy-MM-dd"

    // ── Continental places read the last table ───────────────────────────────────────────────────────────────────

    let private rules =
        { PointsForWin = 3
          PointsForDraw = 1
          Tiebreakers = [ TiebreakerRule.GoalDifference ]
          Promotion = []
          Relegation = [] }

    let private league (id: int) (clubIds: ClubId list) (points: (ClubId * int) list) : Competition =
        { Id = (CompetitionId id)
          Name = "Test League"
          BroadcastIdentity = BroadcastIdentity.generated "test/league"
          Type = NationalLeague(LeagueLevel 0, rules)
          Country = Some "TST"
          Season = 2026
          ClubIds = clubIds
          Fixtures = Map.empty
          Standings =
            points
            |> List.map (fun (club, pts) ->
                club,
                { ClubId = club
                  Played = 10
                  Won = 0
                  Drawn = 0
                  Lost = 0
                  GoalsFor = 0
                  GoalsAgainst = 0
                  Points = pts })
            |> Map.ofList
          KnockoutTies = Map.empty }

    // ── Calendar: a cup round never leaves its season ────────────────────────────────────────────────────────────

    let private lastWeekOfSeason (clubs: ClubId list) : MatchFixture list =
        [ for club in clubs do
              for day in 1..30 ->
                  FixtureGen.makeFixture
                      (int club * 100 + day)
                      (CompetitionId 0)
                      (DateTime(2027, 6, day))
                      None
                      club
                      club ]

    // ── The user as a national coach ─────────────────────────────────────────────────────────────────────────────

    let private world = FootballEngine.Core.Match.BalanceConfig.defaultConfig.World

    let private inCharge () =
        let gs = generated.Force()
        let team = nationalClub "TST" gs |> Option.get
        let manager = gs.Staff[gs.UserStaffId]

        let free =
            { gs with
                Staff =
                    gs.Staff
                    |> Map.add
                        gs.UserStaffId
                        { manager with
                            Contract = None
                            Status = StaffStatus.Unemployed }
                JobOffers =
                    [ { Id = JobOfferId 1
                        ClubId = team.Id
                        Offered = gs.CurrentDate
                        Expires = gs.CurrentDate.AddDays 30.0
                        Salary = 60_000m<eur>
                        ContractYears = 2
                        Approach = false
                        Because = None } ]
                Ids = { gs.Ids with JobOffer = 2 } }

        match JobMarket.accept WorldPulseConfig.defaults gs.CurrentDate (JobOfferId 1) free with
        | Ok hired -> hired
        | Error error -> failtestf "the offer was not accepted: %s" error

    let private ordered command gs =
        match ManagerCommands.handle config gs command with
        | Ok next -> next
        | Error error -> failtestf "%A was refused: %A" command error

    let private firstWindow (gs: GameState) =
        SeasonCalendar.internationalWindows config gs.Season |> List.map fst |> List.min

    /// The squad of the user's country on the first day of the season's first window.
    let private gathered (gs: GameState) : Set<PlayerId> =
        let day = firstWindow gs
        let called = NationalTeams.callUp world day { gs with CurrentDate = day }
        called.Clubs[gs.UserClubId].Squad |> Set.ofList

    let tests =
        testList
            "NationalTeams"
            [ testCase "continental places go to the top of the last table, not to the first listed clubs"
              <| fun _ ->
                  // Clubs are listed in id order, so the old index rule would pick 10 and 11.
                  let comps =
                      Map.ofList
                          [ CompetitionId 1,
                            league
                                1
                                [ (ClubId 10); ClubId 11; ClubId 12; ClubId 13 ]
                                [ (ClubId 12), 40; (ClubId 11), 33; (ClubId 10), 20; (ClubId 13), 5 ] ]

                  let qualified =
                      WorldGen.resolveSlots [ LeaguePosition(LeagueLevel 0, 1, 2) ] None [] (fun _ -> 0) comps (fun _ ->
                          [])

                  Expect.equal qualified [ (ClubId 12); ClubId 11 ] "the two places follow the table"

              testCase "a world's first season has no table, so its places follow reputation"
              <| fun _ ->
                  let comps =
                      Map.ofList [ CompetitionId 1, league 1 [ (ClubId 10); ClubId 11; ClubId 12; ClubId 13 ] [] ]

                  let reputation club =
                      match int club with
                      | 13 -> 9000
                      | 12 -> 8000
                      | _ -> 1000

                  let qualified =
                      WorldGen.resolveSlots [ LeaguePosition(LeagueLevel 0, 1, 1) ] None [] reputation comps (fun _ ->
                          [])

                  Expect.equal qualified [ (ClubId 13) ] "the strongest club by reputation takes the place"

              testCase "a late cup round stays inside its season: no fixture is dated past the season's last day"
              <| fun _ ->
                  // Every club is busy on every day of June, so the round has no free slot and must fall back.
                  let clubs = [ 1..8 ] |> List.map ClubId

                  let ctx: FixtureGen.CupContext =
                      { Config = config
                        Cup = (CompetitionId 99)
                        Season = 2026
                        Midweek = DayOfWeek.Tuesday
                        ExecutionSeed = 0xC0FFEEUL
                        Today = DateTime(2027, 6, 30)
                        Reputation = fun _ -> 0
                        GroupSlot = fun _ -> None
                        Busy = lastWeekOfSeason clubs }

                  let knockout =
                      FixtureGen.forCupFormat
                          ctx
                          clubs
                          (StraightKnockout(SingleLeg ExtraTimeThenPenalties))
                          (DateTime(2027, 6, 30))
                          1

                  let groups =
                      FixtureGen.forCupFormat
                          ctx
                          clubs
                          (GroupThenKnockout(
                              { GroupCount = 2
                                TeamsPerGroup = 4
                                QualifyPerGroup = 2
                                PointsForWin = 3
                                PointsForDraw = 1
                                Tiebreakers = [ TiebreakerRule.GoalDifference ] },
                              SingleLeg ExtraTimeThenPenalties
                          ))
                          (DateTime(2027, 6, 30))
                          1

                  let seasonStart = DateTime(2026, 7, 1)
                  let seasonEnd = DateTime(2027, 7, 1)

                  for stage in [ knockout; groups ] do
                      Expect.isNonEmpty stage.Fixtures "the cup has fixtures"

                      for fixture in stage.Fixtures do
                          Expect.isTrue
                              (fixture.ScheduledDate >= seasonStart && fixture.ScheduledDate < seasonEnd)
                              $"fixture {fixture.Id} is dated {dayText (fixture.ScheduledDate)}, outside the season"

              testCase "no league round falls inside an international window"
              <| fun _ ->
                  let windows = SeasonCalendar.internationalWindows config 2026
                  Expect.hasLength windows 4 "four windows are configured"

                  for clubs in [ 10; 20; 28; 40 ] do
                      let rounds = FixtureGen.leagueRounds clubs
                      let dates = SeasonCalendar.leagueRoundDates config 2026 rounds
                      Expect.equal dates.Length rounds "every round gets a date"

                      for date in dates do
                          Expect.isFalse
                              (SeasonCalendar.isInternationalDay config 2026 date)
                              $"{clubs} clubs: a round is dated {dayText (date)} inside a window"

              testCase "each country with a full squad has a national team, and the squads start empty"
              <| fun _ ->
                  let gs = generated.Force()

                  let codes =
                      gs.Clubs.Values
                      |> Seq.choose (fun club ->
                          match club.Kind with
                          | ClubKind.NationalTeam code -> Some code
                          | ClubKind.Professional -> None)
                      |> Set.ofSeq

                  Expect.equal codes (Set.ofList [ "TST"; "TSV" ]) "both countries field a squad"

                  for club in gs.Clubs.Values |> Seq.filter isNational do
                      Expect.isEmpty club.Squad "a squad holds only the current call-up list"

                  let tooMany =
                      NationalTeamGen.eligibleCountries
                          { config.NationalTeams with
                              SquadSize = 100_000 }
                          gs.Players.Values
                          gs.Countries.Values

                  Expect.isEmpty tooMany "no country reaches an impossible squad size"

              testCase "a call-up picks a squad of 23 with three keepers, the best fit players of the nationality"
              <| fun _ ->
                  let gs = generated.Force()
                  let squadConfig = config.NationalTeams
                  let chosen = NationalSquad.select squadConfig Map.empty "TST" gs |> Set.ofList

                  Expect.equal chosen.Count squadConfig.SquadSize "a full squad is named"

                  let picked =
                      chosen |> Seq.choose (fun pid -> gs.Players |> Map.tryFind pid) |> List.ofSeq

                  Expect.isTrue
                      (picked
                       |> List.forall (fun p -> p.Nationality = "TST" && p.Affiliation <> Retired))
                      "every called-up player is of the nationality and not retired"

                  let keepers =
                      picked |> List.filter (fun p -> p.Position = Position.GK) |> List.length

                  Expect.isGreaterThanOrEqual keepers squadConfig.MinGoalkeepers "the squad carries its keepers"

                  let score = PlayerHealth.freshSkill

                  let eligibleOutfield =
                      gs.Players.Values
                      |> Seq.filter (fun p ->
                          p.Nationality = "TST"
                          && p.Affiliation <> Retired
                          && p.Position <> Position.GK
                          && (match p.Status with
                              | PlayerStatus.Injured _ -> false
                              | _ -> true))
                      |> List.ofSeq

                  let outfieldChosen = picked |> List.filter (fun p -> p.Position <> Position.GK)

                  let unchosen = eligibleOutfield |> List.filter (fun p -> not (chosen.Contains p.Id))

                  if not outfieldChosen.IsEmpty && not unchosen.IsEmpty then
                      let weakestChosen = outfieldChosen |> List.map score |> List.min
                      let strongestLeft = unchosen |> List.map score |> List.max

                      Expect.isGreaterThanOrEqual
                          weakestChosen
                          strongestLeft
                          "no player left out scores above a player who was named"

              testCase "no club fixture of a generated season falls inside an international window"
              <| fun _ ->
                  let gs = generated.Force()

                  let clubFixtures =
                      gs.Competitions.Values
                      |> Seq.filter (fun comp ->
                          match comp.Type with
                          | NationalTeamSeries _
                          | NationsCup _ -> false
                          | _ -> true)
                      |> Seq.collect (fun comp -> comp.Fixtures.Values)
                      |> List.ofSeq

                  Expect.isNonEmpty clubFixtures "the season has club fixtures"

                  for fixture in clubFixtures do
                      Expect.isFalse
                          (SeasonCalendar.isInternationalDay config gs.Season fixture.ScheduledDate)
                          $"club fixture {fixture.Id} is dated {dayText (fixture.ScheduledDate)} inside a window"

              testCase "a generated season plays the series, crowns a Nations Cup champion and counts caps"
              <| fun _ ->
                  let gs = generated.Force()
                  let balance = FootballEngine.Core.Match.BalanceConfig.defaultConfig

                  let result =
                      match WorldRunner.simulateRestOfSeasonWithBalance balance (WorldClockOps.init ()) gs with
                      | Ok value -> value
                      | Error error -> failtestf "season did not simulate: %A" error

                  let finished = result.SeasonFinalGs

                  let seriesMatches =
                      finished.Competitions.Values
                      |> Seq.filter (fun comp ->
                          match comp.Type with
                          | NationalTeamSeries _ -> true
                          | _ -> false)
                      |> Seq.sumBy (fun comp -> comp.Fixtures.Values |> Seq.filter _.Played |> Seq.length)

                  // Two squads, four windows, two matches per window: eight matches in all.
                  Expect.equal seriesMatches 8 "every window's two matches are played"

                  let champion =
                      finished.Competitions.Values
                      |> Seq.tryFind (fun comp ->
                          match comp.Type with
                          | NationsCup _ -> true
                          | _ -> false)
                      |> Option.bind (fun comp ->
                          comp.KnockoutTies.Values
                          |> Seq.tryFind (fun tie -> tie.Round = Final)
                          |> Option.bind _.WinnerId)

                  Expect.isSome champion "the Nations Cup has a champion"

                  let caps = finished.InternationalRecords.Values |> Seq.sumBy _.InternationalCaps

                  Expect.isGreaterThan caps 0 "players earn caps for their national teams"

              testCase "a national team is in no league table and pays no wages"
              <| fun _ ->
                  let gs = generated.Force()
                  let balance = FootballEngine.Core.Match.BalanceConfig.defaultConfig
                  let before = nationalClub "TST" gs |> Option.get

                  let result =
                      match WorldRunner.simulateRestOfSeasonWithBalance balance (WorldClockOps.init ()) gs with
                      | Ok value -> value
                      | Error error -> failtestf "season did not simulate: %A" error

                  let finished = result.SeasonFinalGs

                  for comp in finished.Competitions.Values do
                      match comp.Type with
                      | NationalLeague _ ->
                          for club in comp.ClubIds do
                              let isSquad = finished.Clubs |> Map.tryFind club |> Option.exists isNational

                              Expect.isFalse isSquad "a league table holds no national squad"
                      | _ -> ()

                  // A squad's wage bill is an obligation; a squad with no contracts books none.
                  let after = nationalClub "TST" finished |> Option.get
                  Expect.isEmpty before.Finance.Obligations "no obligation before the season"
                  Expect.isEmpty after.Finance.Obligations "no wage obligation after the season"

              testCase "accepting a national team's offer makes that squad the managed club"
              <| fun _ ->
                  let gs = generated.Force()
                  let squad = nationalClub "TST" gs |> Option.get

                  // The user is unemployed: his contract is gone, and a squad's offer is open to him.
                  let manager = gs.Staff[gs.UserStaffId]

                  let unemployed =
                      { gs with
                          Staff =
                              gs.Staff
                              |> Map.add
                                  gs.UserStaffId
                                  { manager with
                                      Contract = None
                                      Status = StaffStatus.Unemployed } }

                  let offer: JobOffer =
                      { Id = JobOfferId 1
                        ClubId = squad.Id
                        Offered = gs.CurrentDate
                        Expires = gs.CurrentDate.AddDays 30.0
                        Salary = 60_000m<eur>
                        ContractYears = 2
                        Approach = false
                        Because = None }

                  let state =
                      { unemployed with
                          JobOffers = [ offer ]
                          Ids = { unemployed.Ids with JobOffer = 2 } }

                  Expect.isNone (GameState.managedClub state) "the user has no club before the offer"

                  match JobMarket.accept WorldPulseConfig.defaults gs.CurrentDate (JobOfferId 1) state with
                  | Error error -> failtestf "the offer was not accepted: %s" error
                  | Ok after ->
                      Expect.equal (GameState.managedClub after) (Some squad.Id) "the squad is now managed"
                      Expect.equal after.UserClubId squad.Id "the squad is the user's club"

              testCase "the coach's word decides who travels, and form fills the places he leaves open"
              <| fun _ ->
                  let gs = inCharge ()
                  let ranked = NationalSquad.candidates "TST" gs
                  let best = ranked.Head
                  let outsider = List.last ranked

                  let said =
                      gs
                      |> ordered (SetCallUp(best.Id, Some false))
                      |> ordered (SetCallUp(outsider.Id, Some true))

                  let squad = gathered said
                  Expect.equal squad.Count config.NationalTeams.SquadSize "the places are filled"
                  Expect.isFalse (squad.Contains best.Id) "the best one stays at home"
                  Expect.isTrue (squad.Contains outsider.Id) "the last one of the ranking travels"

                  let byForm = said |> ordered (SetCallUp(best.Id, None)) |> gathered
                  Expect.isTrue (byForm.Contains best.Id) "with no word on him he goes by form again"

                  let hurt =
                      said
                      |> GameState.updatePlayer
                          { said.Players[outsider.Id] with
                              Status = PlayerStatus.Injured(Minor, said.CurrentDate.AddDays 90.0) }

                  Expect.isFalse ((gathered hurt).Contains outsider.Id) "an injured player is not dragged along"

              testCase "the list has its limits: nationality, 23 names and a squad that is already together"
              <| fun _ ->
                  let gs = inCharge ()

                  let refused command state =
                      match ManagerCommands.handle config state command with
                      | Error error -> error
                      | Ok _ -> failtestf "accepted %A" command

                  let ranked = NationalSquad.candidates "TST" gs
                  let foreigner = gs.Players.Values |> Seq.find (fun p -> p.Nationality <> "TST")
                  Expect.equal (refused (SetCallUp(foreigner.Id, Some true)) gs) OtherNationality "a foreigner"

                  let full =
                      ranked
                      |> List.truncate config.NationalTeams.SquadSize
                      |> List.fold (fun state p -> ordered (SetCallUp(p.Id, Some true)) state) gs

                  let next = ranked[config.NationalTeams.SquadSize]
                  Expect.equal (refused (SetCallUp(next.Id, Some true)) full) CallUpListFull "one too many"
                  let _ = ordered (SetCallUp(ranked.Head.Id, Some true)) full

                  let together =
                      NationalTeams.callUp world (firstWindow gs) { gs with CurrentDate = firstWindow gs }

                  Expect.equal
                      (refused (SetCallUp(next.Id, Some true)) together)
                      SquadAlreadyGathered
                      "the list is closed once they have travelled"

                  Expect.equal
                      (refused (SetCallUp(next.Id, Some true)) (generated.Force()))
                      NoNationalTeam
                      "a club manager names nobody"

              testCase "a player remembers who called him first, once, and only when the user did it"
              <| fun _ ->
                  let calls state =
                      state.ManagerMemories
                      |> Map.toList
                      |> List.collect snd
                      |> List.filter (fun m -> m.Kind = ManagerMemoryKind.FirstCallUp)
                      |> List.length

                  let day = firstWindow (generated.Force())

                  let call gs =
                      NationalTeams.callUp world day { gs with CurrentDate = day }

                  let once = call (inCharge ())
                  Expect.equal (calls once) config.NationalTeams.SquadSize "everybody's first call"
                  Expect.equal (calls (call once)) (calls once) "the second list is not a first call"
                  Expect.equal (calls (call (generated.Force()))) 0 "another coach's list leaves nothing"

              testCase "the coach is told once that the list closes, and the notice stops asking when it does"
              <| fun _ ->
                  let start = inCharge ()
                  let day = firstWindow start

                  let agenda gs on =
                      let gs = { gs with CurrentDate = on }
                      NationalTeams.onAgenda world (WorldAgenda.eventsOn config gs on) gs

                  let notices gs =
                      gs.Inbox
                      |> List.filter (fun m ->
                          match m.Content with
                          | InboxContent.CallUpListCloses(_, gathers) -> gathers = day
                          | _ -> false)

                  let before =
                      [ -8.0 .. -1.0 ] |> List.fold (fun gs d -> agenda gs (day.AddDays d)) start

                  Expect.equal (notices before).Length 1 "one notice"
                  Expect.isTrue ((notices before).Head.RequiresAction) "it stops an advance"
                  Expect.equal (notices before).Head.ActionTaken None "still open"

                  let after = agenda before day
                  Expect.isNonEmpty after.Clubs[after.UserClubId].Squad "the squad has gathered"
                  Expect.equal (notices after).Head.ActionTaken (Some true) "nothing left to decide"

              testCase "a club asks for its tired star a week before the squad gathers, and only then"
              <| fun _ ->
                  let start = inCharge ()
                  let day = firstWindow start
                  let ask = day.AddDays(-(float config.Situations.RestAskDays))

                  let star =
                      NationalSquad.candidates "TST" start |> PlayerStories.bySkill |> List.head

                  let shape condition =
                      { start with
                          Players =
                              start.Players
                              |> Map.map (fun id p ->
                                  { p with
                                      Fitness =
                                          { p.Fitness with
                                              Condition = if id = star.Id then condition else 100 } }) }

                  let raised on gs =
                      let gs, _ =
                          Situations.apply config WorldPulseConfig.defaults [] on { gs with CurrentDate = on }

                      gs,
                      gs.Situations
                      |> List.filter (fun s ->
                          match s.Kind with
                          | SituationKind.ClubWantsRest(pid, _) -> pid = star.Id
                          | _ -> false)

                  let tired = config.Situations.RestCondition - 1
                  Expect.isEmpty (raised ask (shape 100) |> snd) "a fresh star is not asked for"
                  Expect.isEmpty (raised (ask.AddDays 1.0) (shape tired) |> snd) "nor on another day"

                  let asked, found = raised ask (shape tired)
                  let situation = Expect.wantSome (List.tryHead found) "his club asks"
                  Expect.isLessThan situation.Expires day "the answer is due before the list closes"

                  let after choice =
                      match Situations.answer config WorldPulseConfig.defaults situation.Id choice asked with
                      | Ok next -> next
                      | Error reason -> failtestf "refused: %A" reason

                  Expect.isTrue ((gathered (after SituationChoice.CallHimAnyway)).Contains star.Id) "called, he goes"

                  let spared = after SituationChoice.SpareHim
                  Expect.isFalse ((gathered spared).Contains star.Id) "spared, he stays"

                  let due = (spared.Situations.Head.FollowUp |> Option.get |> SituationRules.dueOf)

                  Expect.isFalse
                      ((raised due spared |> fst).CallUpWord.ContainsKey star.Id)
                      "for one window, not for ever"

              testCase "a promised call-up is judged by the matches of the next window"
              <| fun _ ->
                  let start = inCharge ()
                  let team = start.UserClubId

                  let left =
                      NationalSquad.candidates "TST" start
                      |> List.item (config.NationalTeams.SquadSize + 2)

                  let kind = SituationKind.AsksForCallUp left.Id

                  let messageId, gs =
                      GameState.postInboxMessage
                          (Inbox.create start.CurrentDate InboxContent.Decision InboxMessageCategory.Situation true)
                          start

                  let id, gs = GameState.nextSituationId gs

                  let gs =
                      { gs with
                          Situations =
                              [ { Id = id
                                  Kind = kind
                                  Season = gs.Season
                                  Created = gs.CurrentDate
                                  Expires = gs.CurrentDate.AddDays 14.0
                                  MessageId = messageId
                                  Options = SituationRules.optionsFor kind
                                  Default = SituationRules.defaultFor kind
                                  Resolved = None
                                  ResolvedOn = None
                                  FollowUp = None } ] }

                  let promised =
                      match Situations.answer config WorldPulseConfig.defaults id SituationChoice.PromiseCallUp gs with
                      | Ok next -> next
                      | Error reason -> failtestf "refused: %A" reason

                  Expect.isTrue ((gathered promised).Contains left.Id) "he is on the list"

                  let _, last = SeasonCalendar.internationalWindows config gs.Season |> List.minBy fst

                  // The window's matches of his team, played.
                  let played =
                      { promised with
                          Competitions =
                              promised.Competitions
                              |> Map.map (fun _ comp ->
                                  { comp with
                                      Fixtures =
                                          comp.Fixtures
                                          |> Map.map (fun _ f ->
                                              if MatchFixture.involves team f && f.ScheduledDate.Date <= last then
                                                  { f with
                                                      Played = true
                                                      HomeScore = Some 1
                                                      AwayScore = Some 1 }
                                              else
                                                  f) }) }

                  let verdict gs =
                      let due = last.AddDays 2.0

                      let after, _ =
                          Situations.apply config WorldPulseConfig.defaults [] due { gs with CurrentDate = due }

                      after.Inbox
                      |> List.tryPick (fun m ->
                          match m.Content with
                          | InboxContent.SituationOutcome(_, _, _, result) -> Some result
                          | _ -> None)

                  Expect.equal (verdict played) (Some SituationResult.WentBadly) "he sat out both matches"

                  let capped =
                      { played with
                          InternationalRecords =
                              played.InternationalRecords
                              |> Map.add
                                  left.Id
                                  { InternationalCaps = SituationTerms.caps played left.Id + 1
                                    InternationalGoals = 0 } }

                  Expect.equal (verdict capped) (Some SituationResult.WentWell) "he played"
                  Expect.equal (verdict promised) None "no match, no verdict"

              testCase "a month without matches brings a report, and a month with them does not"
              <| fun _ ->
                  let start = inCharge ()

                  let star = NationalSquad.candidates "TST" start |> List.head

                  let grown =
                      GameState.updatePlayer
                          { star with
                              SeasonStartSkill = star.CurrentSkill - 4 }
                          start

                  let reports (month: DateTime) gs =
                      let monday =
                          [ 0.0 .. 6.0 ]
                          |> List.map month.AddDays
                          |> List.find (fun d -> d.DayOfWeek = DayOfWeek.Monday)

                      let gs = { gs with CurrentDate = monday }

                      (NationalTeams.onAgenda world (WorldAgenda.eventsOn config gs monday) gs).Inbox
                      |> List.choose (fun m ->
                          match m.Content with
                          | InboxContent.NationalReport(rising, _) -> Some rising
                          | _ -> None)

                  let december = DateTime(start.Season, 12, 1)
                  let october = DateTime(start.Season, 10, 1)
                  Expect.exists (reports december grown |> List.concat) ((=) (star.Id, 4)) "he is named with his gain"
                  Expect.isEmpty (reports october grown) "the squad plays in October"
                  Expect.isEmpty (reports december (generated.Force())) "a club manager gets none"

              testCase "the user's formation and instructions outlive an injured starter and a new squad"
              <| fun _ ->
                  let gs = NationalTeams.callUp world (firstWindow (inCharge ())) (inCharge ())
                  let team = gs.Clubs[gs.UserClubId]
                  let sheet = team.TeamSheet.Value

                  let mine =
                      { sheet with
                          Formation = F352
                          Slots =
                              LineupOps.matchSlots
                                  (fun p -> float p.CurrentSkill)
                                  F352
                                  (team.Squad |> List.map (fun id -> gs.Players[id])) }

                  let hurt = mine.Slots |> List.pick _.PlayerId

                  let repaired =
                      { gs with
                          Clubs = gs.Clubs |> Map.add team.Id { team with TeamSheet = Some mine } }
                      |> GameState.updatePlayer
                          { gs.Players[hurt] with
                              Status = PlayerStatus.Injured(Minor, gs.CurrentDate.AddDays 90.0) }
                      |> LineupOps.ensureForClub team.Id

                  let after = repaired.Clubs[team.Id].TeamSheet.Value
                  Expect.equal after.Formation F352 "the formation is his"
                  Expect.equal after.Instructions mine.Instructions "so are the instructions"
                  let ids (l: Lineup) = l.Slots |> List.choose _.PlayerId
                  Expect.equal (ids after |> List.distinct).Length 11 "eleven different players"
                  Expect.isFalse (ids after |> List.contains hurt) "the injured one is out"

                  Expect.equal
                      (List.zip mine.Slots after.Slots |> List.filter (fun (a, b) -> a <> b)).Length
                      1
                      "only his place changed" ]
