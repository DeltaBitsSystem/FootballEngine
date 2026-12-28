module FootballEngine.Client.Tests.NavigationTests

open Expecto
open FootballEngine
open FootballEngine.Views
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.Routing

let private played (gs: GameState) =
    let matchId, fixture =
        gs.Competitions
        |> Map.toSeq
        |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
        |> Seq.filter (fun (_, fixture) -> MatchFixture.involves gs.UserClubId fixture)
        |> Seq.minBy (fun (_, fixture) -> fixture.ScheduledDate)

    let competitions =
        gs.Competitions
        |> Map.map (fun _ competition ->
            match Map.tryFind matchId competition.Fixtures with
            | Some _ ->
                { competition with
                    Fixtures =
                        Map.add
                            matchId
                            { fixture with
                                Played = true
                                HomeScore = Some 1
                                AwayScore = Some 2 }
                            competition.Fixtures }
            | None -> competition)

    matchId, fixture, { gs with Competitions = competitions }

let private everyCase () =
    [ Navigation.Today
      Navigation.Inbox
      Navigation.News
      Navigation.Career
      Navigation.Squad
      Navigation.Tactics
      Navigation.Training
      Navigation.Academy
      Navigation.CallUps
      Navigation.Fixtures
      Navigation.LastMatch
      Navigation.Transfers
      Navigation.Scouting
      Navigation.Finances
      Navigation.Board
      Navigation.World
      Navigation.Settings ]

/// The same career with the user's post turned into a national team's.
let private coachingACountry (gs: GameState) =
    let club = gs.Clubs[gs.UserClubId]

    { gs with
        Clubs =
            gs.Clubs
            |> Map.add
                club.Id
                { club with
                    Kind = ClubKind.NationalTeam "ARG" } }

let private withLocale action =
    let before = Localization.active ()

    try
        for locale in [ Locale.Es; Locale.En ] do
            Localization.setActive locale
            action locale
    finally
        Localization.setActive before

let tests =
    testList
        "FootballEngine.Client.NavigationTests"
        [ testCase "each job shows its own entries, and every one lights up when it is opened"
          <| fun _ ->
              let _, _, club = played (LiveMatchTests.scheduledCareer () |> snd)

              let onlyClubs =
                  [ Navigation.Squad
                    Navigation.Training
                    Navigation.Academy
                    Navigation.Transfers
                    Navigation.Scouting
                    Navigation.Finances ]

              for name, gs, hidden in
                  [ "a club", club, [ Navigation.CallUps ]
                    "a national team", coachingACountry club, onlyClubs ] do
                  let shown =
                      Navigation.menuItems
                      |> List.choose (fun item ->
                          Navigation.target gs item.Destination
                          |> Option.map (fun route -> item.Destination, route))

                  Expect.equal
                      (shown |> List.map fst |> List.sort)
                      (everyCase () |> List.except hidden |> List.sort)
                      $"the entries of {name}"

                  for destination, route in shown do
                      Expect.equal (Navigation.destinationOf route) (Some destination) $"{name}: {destination}"

                  let routes = shown |> List.map snd
                  Expect.equal (List.distinct routes).Length routes.Length $"{name}: one way to reach each page"

          testCase "the sidebar lists every entry once"
          <| fun _ ->
              let destinations = Navigation.menuItems |> List.map _.Destination
              Expect.equal (List.sort destinations) (List.sort (everyCase ())) "each case is one entry"

          testCase "the last match entry opens the newest played match and is hidden before the first one"
          <| fun _ ->
              let gs = LiveMatchTests.scheduledCareer () |> snd
              Expect.isNone (Navigation.target gs Navigation.LastMatch) "nothing played yet"

              let matchId, _, playedGs = played gs

              Expect.equal
                  (Navigation.target playedGs Navigation.LastMatch)
                  (Some(Route.Match(matchId, MatchPhase.Postmatch)))
                  "its post-match page"

          testCase "every cause reads as a full sentence in both languages, naming the manager's team as his"
          <| fun _ ->
              let _, fixture, gs = played (LiveMatchTests.scheduledCareer () |> snd)

              let userSide =
                  if fixture.HomeClubId = gs.UserClubId then
                      ClubSide.Home
                  else
                      ClubSide.Away

              let rivalSide =
                  if userSide = ClubSide.Home then
                      ClubSide.Away
                  else
                      ClubSide.Home

              let rivalId =
                  if fixture.HomeClubId = gs.UserClubId then
                      fixture.AwayClubId
                  else
                      fixture.HomeClubId

              // A clock that ran from kick-off without a stop, so a tick of play is its own minute.
              let clock =
                  MatchReport.clockOf
                      [ { Tick = 0<subtick>
                          Data = EventData.PlayClockChanged(true, 0<subtick>) } ]

              let somebody = gs.Players |> Map.toSeq |> Seq.head |> fst

              let causes side =
                  [ MatchCause.TiredAndKept(side, somebody, 2400<subtick> * 70, 2)
                    MatchCause.BeatenAndKept(side, somebody, 2400<subtick> * 70, 1)
                    MatchCause.Finishing(side, 3, 0.9)
                    MatchCause.Finishing(side, 0, 2.1)
                    MatchCause.Woodwork(side, 1)
                    MatchCause.SetPieceGoals(side, 2)
                    MatchCause.ManDown(side, somebody, 1)
                    MatchCause.PlanChange(side, ManagerShift.ChaseGame, 1)
                    MatchCause.RivalRead(side, ManagerAnswer.AttackTiredDefender, Some somebody, 1)
                    MatchCause.RivalRead(side, ManagerAnswer.OverTheTop, None, 1)
                    MatchCause.SubstituteDecided(side, somebody, 1, 0)
                    MatchCause.WingCrosses(side, 2) ]

              withLocale (fun locale ->
                  let yours = Localization.resolve TranslationKey.CauseYourTeam []

                  for cause in causes userSide do
                      let text = CausePhrases.sentence gs fixture clock cause
                      Expect.isTrue (text.StartsWith yours || text.Contains yours) $"{locale} {cause}: {text}"
                      Expect.isFalse (text.Contains "{") $"{locale} {cause} has no unfilled placeholder"

                  for cause in causes rivalSide do
                      let text = CausePhrases.sentence gs fixture clock cause
                      Expect.stringContains text gs.Clubs[rivalId].Name $"{locale} {cause} names the rival"
                      Expect.isFalse (text.Contains yours) $"{locale} {cause} is not the manager's"

                  let advised side =
                      causes side
                      |> List.filter (fun cause -> (CausePhrases.advice userSide cause).IsSome)

                  Expect.equal
                      (advised userSide)
                      [ MatchCause.TiredAndKept(userSide, somebody, 2400<subtick> * 70, 2)
                        MatchCause.BeatenAndKept(userSide, somebody, 2400<subtick> * 70, 1)
                        MatchCause.Finishing(userSide, 0, 2.1)
                        MatchCause.ManDown(userSide, somebody, 1) ]
                      $"{locale}: his own mistakes come with what he can do"

                  Expect.equal
                      (advised rivalSide)
                      [ MatchCause.SetPieceGoals(rivalSide, 2)
                        MatchCause.PlanChange(rivalSide, ManagerShift.ChaseGame, 1)
                        MatchCause.RivalRead(rivalSide, ManagerAnswer.AttackTiredDefender, Some somebody, 1)
                        MatchCause.RivalRead(rivalSide, ManagerAnswer.OverTheTop, None, 1)
                        MatchCause.WingCrosses(rivalSide, 2) ]
                      $"{locale}: and so do the rival's merits he can answer")

              withLocale (fun locale ->
                  if locale = Locale.En then
                      let tired =
                          CausePhrases.sentence
                              gs
                              fixture
                              clock
                              (MatchCause.TiredAndKept(userSide, somebody, 2400<subtick> * 30, 2))

                      Expect.stringContains tired "31'" "minute counted from 1 like the scoreboard"
                      Expect.stringContains tired "2 goals" "plural"

                      Expect.stringContains
                          (CausePhrases.sentence gs fixture clock (MatchCause.Woodwork(userSide, 1)))
                          "1 shot."
                          "singular") ]
