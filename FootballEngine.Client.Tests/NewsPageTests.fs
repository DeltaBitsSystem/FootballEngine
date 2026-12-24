module FootballEngine.Client.Tests.NewsPageTests

open System
open Expecto
open FSharp.Reflection
open FootballEngine
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Pages
open FootballEngine.Routing

let internal emptyState: GameState =
    { CurrentDate = DateTime(2026, 8, 1)
      Rivalries = Map.empty
      InternationalRecords = Map.empty
      Situations = []
      Manager = ManagerCharacter.newcomer
      Chronicle = Chronicle.empty
      ManagerMemories = Map.empty
      Season = 2026
      TrainingWeeksApplied = 0
      Clubs = Map.empty
      Players = Map.empty
      Staff = Map.empty
      Competitions = Map.empty
      Countries = Map.empty
      DataLock = Unchecked.defaultof<_>
      UserClubId = ClubId 1
      UserStaffId = StaffId 0
      PrimaryCountry = "TST"
      Inbox = []
      Ids = IdCounters.initial
      PendingNegotiations = Map.empty
      PlayerExperiences = Map.empty
      TeamEmphasis = EmPossession
      SeasonHistory = []
      CareerHistory = []
      ExecutionSeed = 1UL
      MatchSeeds = Map.empty
      News = []
      PulseProcessed = Set.empty
      PulseQueues = PulseQueues.empty
      JobOffers = []
      UserStudy = []
      CallUpWord = Map.empty
      FormerPlayers = Map.empty
      Market = MarketState.empty }

/// One sample per NewsKind case; the reflection count below fails the suite when a new case lacks a sample.
let private sampleKinds: NewsKind list =
    let c = ClubId
    let p = PlayerId
    let s = StaffId
    let k = CompetitionId

    let remembered kind weight : ManagerMemory =
        { Date = DateTime(2031, 6, 30)
          Club = c 1
          Kind = kind
          Weight = weight }

    [ NewsKind.BigWin(c 1, c 2, 5, 0)
      NewsKind.Upset(c 1, c 2, 2, 1)
      NewsKind.Streak(c 1, StreakKind.Wins, 5)
      NewsKind.Streak(c 1, StreakKind.Unbeaten, 8)
      NewsKind.Streak(c 1, StreakKind.Winless, 6)
      NewsKind.Streak(c 1, StreakKind.Losses, 4)
      NewsKind.NewLeader(c 1, k 1)
      NewsKind.Clasico(c 1, c 2)
      NewsKind.HatTrick(p 1, c 1, 3)
      NewsKind.ScoringRun(p 1, 4)
      NewsKind.BoardUnrest(c 1, 27)
      NewsKind.FinancialCrisis(c 1)
      NewsKind.ManagerSacked(c 1, s 1, 12)
      NewsKind.ManagerAppointed(c 1, s 1)
      NewsKind.FansMood(c 1, FansMoodBand.Furious)
      NewsKind.FansMood(c 1, FansMoodBand.Euphoric)
      NewsKind.TransferRequest(p 1, c 1, UnrestReason.LackOfMinutes)
      NewsKind.TransferRequest(p 1, c 1, UnrestReason.ContractStalled)
      NewsKind.TransferRequest(p 1, c 1, UnrestReason.BiggerClubInterest)
      NewsKind.ContractRunningOut(p 1, c 1, 5)
      NewsKind.Milestone(p 1, MilestoneKind.Debut, 1)
      NewsKind.Milestone(p 1, MilestoneKind.Appearances, 100)
      NewsKind.Milestone(p 1, MilestoneKind.Goals, 50)
      NewsKind.Breakout(p 1, c 1)
      NewsKind.Retirement(p 1, 37)
      NewsKind.Rumour(p 1, c 1, c 2)
      NewsKind.TransferDone(p 1, Some(c 1), c 2, 12_500_000m<eur>)
      NewsKind.TransferDone(p 1, None, c 2, 0m<eur>)
      NewsKind.Award(AwardKind.TopScorer, Some(p 1), None, k 1)
      NewsKind.Award(AwardKind.ManagerOfSeason, None, Some(s 1), k 1)
      NewsKind.Promotion(c 1, k 1)
      NewsKind.Relegation(c 1, k 1)
      NewsKind.Champion(c 1, k 1)
      NewsKind.Outbid(c 1, c 2, p 1)
      NewsKind.Released(p 1, c 1)
      NewsKind.LeftOnFree(p 1, c 1)
      NewsKind.WindowOpened WindowKind.Summer
      NewsKind.DeadlineSummary(WindowKind.Winter, 4, 12_000_000m<eur>, c 1)
      NewsKind.SeasonPreview(k 1, [ c 1; c 2; c 3 ], Some 5)
      NewsKind.LeagueFinale(k 1, c 1, c 2, true)
      NewsKind.MatchdayPreview(k 1, c 1, c 2, 1, 4)
      NewsKind.RoundReview(k 1, c 2, 3, c 1, 4)
      NewsKind.TableWatch(k 1, c 2, c 3, 4, 2)
      NewsKind.TableWatch(k 1, c 2, c 3, 1, -3)
      NewsKind.OpponentFocus(c 1, c 2, 5, 10, 5)
      NewsKind.Homecoming(p 1, c 2)
      NewsKind.ReturnsToHaunt(p 1, c 2, c 3)
      for memory in
          [ remembered ManagerMemoryKind.LetGoForFree -28
            remembered ManagerMemoryKind.GaveDebut 20 ] do
          NewsKind.RemembersManager(p 1, MemoryOccasion.Faces(c 2), memory)
          NewsKind.RemembersManager(p 1, MemoryOccasion.Bids, memory)
          NewsKind.RemembersManager(p 1, MemoryOccasion.Signs, memory)
          NewsKind.SettlesScore(p 1, c 2, true, true, memory)
          NewsKind.SettlesScore(p 1, c 2, false, true, memory)
          NewsKind.SettlesScore(p 1, c 2, true, false, memory)
      NewsKind.CoachPoached(c 1, c 2, s 3)
      NewsKind.RivalryBorn(c 1, c 2)
      NewsKind.CallUp(p 1, c 2)
      NewsKind.FirstCap(p 1, c 2)
      NewsKind.HiddenGem(p 1, c 2)
      NewsKind.FamilyDebut(p 1, Kinship.SonOf(p 2), c 2)
      NewsKind.FamilyDebut(p 1, Kinship.BrotherOf(p 2), c 2)
      NewsKind.InjuryReturn(p 1, c 2)
      NewsKind.PlayerOfMonth(p 1, c 2, 3, 1)
      NewsKind.ManagerOfMonth(c 2, s 3, 21)
      NewsKind.ClubRising(c 1, 430)
      NewsKind.FallingGiant(c 1, -410)
      NewsKind.Administration(c 1)
      NewsKind.Takeover(c 1)
      NewsKind.ReleaseClausePaid(p 1, c 1, c 2, 30_000_000m<eur>)
      NewsKind.PreContractMove(p 1, c 1, c 2)
      NewsKind.FinanceAlert(c 1)
      NewsKind.WageCapImposed(c 1)
      NewsKind.RegistrationEmbargoed(c 1)
      NewsKind.ControlsLifted(c 1) ]

let private item (id: int) kind scope importance : NewsItem =
    { Id = NewsId id
      Date = DateTime(2026, 8, 1)
      Kind = kind
      Importance = importance
      Scope = scope
      Clubs = [ ClubId 1 ]
      Players = [] }

let private withLocale locale f =
    let before = Localization.active ()
    Localization.setActive locale

    try
        f ()
    finally
        Localization.setActive before

let private caseName (kind: NewsKind) =
    (fst (FSharpValue.GetUnionFields(kind, typeof<NewsKind>))).Name

[<Tests>]
let tests =
    // Localization.active is process-global; tests that switch locale must not interleave with each other.
    testSequenced
    <| testList
        "News page"
        [ testCase "samples cover every NewsKind case"
          <| fun _ ->
              let covered = sampleKinds |> List.map caseName |> Set.ofList

              let all =
                  FSharpType.GetUnionCases typeof<NewsKind> |> Array.map _.Name |> Set.ofArray

              Expect.equal covered all "every NewsKind case has a text sample"

          testCase "NewsText renders a headline and body for every kind in both languages, every variant"
          <| fun _ ->
              for locale in [ Locale.Es; Locale.En ] do
                  withLocale locale (fun () ->
                      for kind in sampleKinds do
                          let count = NewsText.variantCount emptyState kind
                          Expect.isGreaterThanOrEqual count 2 $"{caseName kind} has at least two phrasings"

                          for id in 0 .. count - 1 do
                              let headline, body =
                                  NewsText.render emptyState (item id kind NewsScope.World NewsImportance.Minor)

                              Expect.isNotEmpty headline $"{caseName kind}/{locale}/{id} headline"
                              Expect.isNotEmpty body $"{caseName kind}/{locale}/{id} body"

                              Expect.isFalse
                                  (headline.Contains "{")
                                  $"{caseName kind}/{locale} headline has no placeholder"

                              Expect.isFalse (body.Contains "{") $"{caseName kind}/{locale} body has no placeholder")

          testCase "Spanish and English headlines differ"
          <| fun _ ->
              let kind = NewsKind.BigWin(ClubId 1, ClubId 2, 5, 0)
              let it = item 1 kind NewsScope.World NewsImportance.Minor
              let es = withLocale Locale.Es (fun () -> NewsText.render emptyState it)
              let en = withLocale Locale.En (fun () -> NewsText.render emptyState it)
              Expect.notEqual es en "locale selects the phrasing"

          testCase "variant choice is deterministic by Id and cycles through the phrasings"
          <| fun _ ->
              let kind = NewsKind.BigWin(ClubId 1, ClubId 2, 3, 0)
              let n = NewsText.variantCount emptyState kind

              let render id =
                  withLocale Locale.Es (fun () ->
                      NewsText.render emptyState (item id kind NewsScope.World NewsImportance.Minor))

              Expect.equal (render 7) (render 7) "same id, same text"
              Expect.equal (render 7) (render (7 + n)) "ids congruent modulo the variant count share a phrasing"
              Expect.notEqual (render 0) (render 1) "adjacent ids use different phrasings"
              Expect.equal (NewsText.variantIndex 7 n) (7 % n) "index is Id modulo count"

          testCase "transfer headline carries the formatted fee"
          <| fun _ ->
              let it =
                  item
                      0
                      (NewsKind.TransferDone(PlayerId 1, Some(ClubId 1), ClubId 2, 12_500_000m<eur>))
                      NewsScope.World
                      NewsImportance.Major

              let headline, body = withLocale Locale.En (fun () -> NewsText.render emptyState it)
              Expect.isTrue ((headline + body).Contains(Formatters.money 12_500_000m<eur>)) "fee shown"

          testCase "the weekly stories read places as English ordinals and a single point in the singular"
          <| fun _ ->
              let text kind =
                  withLocale Locale.En (fun () ->
                      let headline, body =
                          NewsText.render emptyState (item 0 kind NewsScope.UserLeague NewsImportance.Notable)

                      headline + " " + body)

              let chase = text (NewsKind.TableWatch(CompetitionId 1, ClubId 2, ClubId 3, 11, 1))
              Expect.stringContains chase "11th" "eleventh, not 11st"
              Expect.stringContains chase "1 point behind" "one point is singular"

              let focus = text (NewsKind.OpponentFocus(ClubId 1, ClubId 2, 22, 1, 1))
              Expect.stringContains focus "22nd" "twenty-second"
              Expect.stringContains focus "1 point from its only match" "one match is singular"

          testCase "news filters select by scope"
          <| fun _ ->
              let items =
                  [ item 1 (NewsKind.Clasico(ClubId 1, ClubId 2)) NewsScope.UserClub NewsImportance.Minor
                    item 2 (NewsKind.Clasico(ClubId 1, ClubId 2)) NewsScope.UserLeague NewsImportance.Minor
                    item 3 (NewsKind.Clasico(ClubId 1, ClubId 2)) NewsScope.World NewsImportance.Minor
                    item 4 (NewsKind.Clasico(ClubId 1, ClubId 2)) NewsScope.UserClub NewsImportance.Minor ]

              let ids filter =
                  News.visible filter items |> List.map (_.Id >> NewsId.value)

              Expect.equal (ids NewsMyClub) [ 1; 4 ] "my club"
              Expect.equal (ids NewsMyLeague) [ 2 ] "my league"
              Expect.equal (ids NewsWorld) [ 3 ] "world"
              Expect.equal (ids NewsEverything) [ 1; 2; 3; 4 ] "everything"

          testCase "home headlines are the latest day's most important items"
          <| fun _ ->
              let day d id imp =
                  { item id (NewsKind.Clasico(ClubId 1, ClubId 2)) NewsScope.World imp with
                      Date = DateTime(2026, 8, d) }

              let items =
                  [ day 2 5 NewsImportance.Minor
                    day 2 4 NewsImportance.Headline
                    day 2 3 NewsImportance.Major
                    day 2 2 NewsImportance.Notable
                    day 1 1 NewsImportance.Headline ]

              Expect.equal
                  (News.topItems 3 items |> List.map (_.Id >> NewsId.value))
                  [ 4; 3; 2 ]
                  "latest day, ranked by importance"

              Expect.isEmpty (News.topItems 3 []) "no news, no headlines"

          testCase "board gauges use the world pulse thresholds"
          <| fun _ ->
              let p = WorldPulseConfig.defaults

              Expect.equal
                  (fst (Board.confidenceZone p (p.UltimatumThreshold - 1)))
                  TranslationKey.BoardZoneUltimatum
                  "ultimatum"

              Expect.equal
                  (fst (Board.confidenceZone p p.UltimatumThreshold))
                  TranslationKey.BoardZoneWarning
                  "warning starts at ultimatum"

              Expect.equal (fst (Board.confidenceZone p p.BoardWarningThreshold)) TranslationKey.BoardZoneSafe "safe"
              Expect.equal (fst (Board.fansBand p (p.FansFuriousBelow - 1))) TranslationKey.FansBandFurious "furious"
              Expect.equal (fst (Board.fansBand p p.FansFuriousBelow)) TranslationKey.FansBandRestless "restless"
              Expect.equal (fst (Board.fansBand p p.FansRestlessBelow)) TranslationKey.FansBandContent "content"
              Expect.equal (fst (Board.fansBand p p.FansEuphoricFrom)) TranslationKey.FansBandEuphoric "euphoric"

          testCase "News stays open without a club; the Board belongs to the club you manage"
          <| fun _ ->
              for route in [ Route.News; Route.Board ] do
                  Expect.equal (Route.fromPath (Route.toPath route)) (Some route) "round-trips"

              Expect.isTrue (Route.canNavigate false Route.News) "news while unemployed"
              Expect.isFalse (Route.canNavigate false Route.Board) "no board without a club"
              Expect.isTrue (Route.canNavigate true Route.Board) "board when employed" ]
