namespace FootballEngine.Core.Tests.World.Pulse

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Phases
open FootballEngine.World.Pulse
open FootballEngine.Core.Tests.World

module ProjectStoriesTests =

    let private engine = WorldEngineConfig.defaults
    let private config = WorldPulseConfig.defaults
    let private world = lazy (WorldGenerationTests.generate 0xC02UL [])

    let private setClub id (f: Club -> Club) (gs: GameState) =
        { gs with
            Clubs = gs.Clubs |> Map.add id (f gs.Clubs[id]) }

    // A small club, so bigger ones exist to come for the user.
    let private opened () =
        let gs = world.Value

        gs
        |> setClub gs.UserClubId (fun c -> { c with Reputation = 2500 })
        |> ProjectStories.ensureProject engine.Economy engine.Rivalry

    let private project (gs: GameState) = gs.Chronicle.Project.Value

    let private kinds (gs: GameState) = (project gs).Moments |> List.map _.Kind

    let private leagueOf (gs: GameState) (clubId: ClubId) =
        gs.Competitions.Values
        |> Seq.find (fun c ->
            match c.Type with
            | NationalLeague _ -> List.contains clubId c.ClubIds
            | _ -> false)

    let private played (gs: GameState) (id: int) (home: ClubId) (away: ClubId) (hg: int) (ag: int) =
        let comp = leagueOf gs home

        let fixture: MatchFixture =
            { Id = MatchId id
              CompetitionId = comp.Id
              Round = None
              HomeClubId = home
              AwayClubId = away
              ScheduledDate = gs.CurrentDate
              Played = true
              HomeScore = Some hg
              AwayScore = Some ag
              Events = []
              Review = None
              Plans = None }

        ({ Id = fixture.Id
           Competition = comp
           Fixture = fixture
           HomeGoals = hg
           AwayGoals = ag }
        : MatchFacts.PlayedMatch)

    /// A giant of the user's league, with the user's club set far below it.
    let private withGiant () =
        let gs = opened ()
        let user = gs.UserClubId
        let comp = leagueOf gs user

        let giant =
            Reputation.topGiants gs
            |> Seq.tryFind (fun id -> id <> user && List.contains id comp.ClubIds)
            |> Option.defaultWith (fun () -> Reputation.topGiants gs |> Seq.find ((<>) user))

        let gs =
            gs
            |> setClub user (fun c ->
                { c with
                    Reputation = max 0 (gs.Clubs[giant].Reputation - config.GiantReputationGap - 100) })

        gs, user, giant

    let private openingTests =
        testList
            "opening"
            [ testCase "taking a club opens its project with the day as origin, once"
              <| fun _ ->
                  let gs = opened ()
                  let p = project gs
                  Expect.equal p.Club gs.UserClubId "the user's club"
                  Expect.equal p.Origin.Season gs.Season "origin season"
                  Expect.equal (kinds gs) [ MomentKind.Arrived ] "arrived"
                  Expect.isSome p.Origin.Position "an expected place before a ball is kicked"
                  let again = ProjectStories.ensureProject engine.Economy engine.Rivalry gs
                  Expect.equal again.Chronicle gs.Chronicle "idempotent"

              testCase "leaving the club closes the project into the legacy"
              <| fun _ ->
                  let gs = opened ()
                  let left = Career.resign gs.CurrentDate gs.UserStaffId gs
                  let closed = ProjectStories.ensureProject engine.Economy engine.Rivalry left
                  Expect.isNone closed.Chronicle.Project "no project without a club"
                  Expect.equal closed.Chronicle.Past.Length 1 "one past project"
                  Expect.equal closed.Chronicle.Past.Head.Club gs.UserClubId "the club left"

                  Expect.equal
                      (Chronicle.legacy closed.Season closed.Chronicle)
                      closed.Chronicle.Past
                      "the legacy is the past alone" ]

    let private matchTests =
        testList
            "matches"
            [ testCase "beating a giant from far below is a moment, recorded once"
              <| fun _ ->
                  let gs, user, giant = withGiant ()

                  let first =
                      ProjectStories.daily engine config [ played gs 990_001 user giant 2 1 ] gs

                  let second =
                      ProjectStories.daily engine config [ played first 990_002 giant user 0 1 ] first

                  let slain =
                      kinds second
                      |> List.filter (function
                          | MomentKind.GiantSlain _ -> true
                          | _ -> false)

                  Expect.equal slain [ MomentKind.GiantSlain giant ] "once"

                  Expect.isTrue
                      (first.Inbox
                       |> List.exists (fun m ->
                           match m.Content with
                           | InboxContent.ProjectMoment moment -> moment.Kind = MomentKind.GiantSlain giant
                           | _ -> false))
                      "the user hears of it"

              testCase "a draw against a giant is no moment"
              <| fun _ ->
                  let gs, user, giant = withGiant ()

                  let after =
                      ProjectStories.daily engine config [ played gs 990_003 user giant 1 1 ] gs

                  Expect.equal (kinds after) [ MomentKind.Arrived ] "nothing new"

              testCase "records keep the biggest win and the unbeaten run"
              <| fun _ ->
                  let gs, user, giant = withGiant ()

                  let rival =
                      (leagueOf gs user).ClubIds |> List.find (fun id -> id <> user && id <> giant)

                  let after =
                      [ played gs 990_010 user rival 3 0
                        played gs 990_011 rival user 1 1
                        played gs 990_012 user rival 1 0
                        played gs 990_013 rival user 2 0
                        played gs 990_014 user rival 4 3 ]
                      |> List.fold (fun state m -> ProjectStories.daily engine config [ m ] state) gs

                  let records = (project after).Records
                  Expect.equal records.LongestUnbeaten 3 "three before the defeat"
                  Expect.equal records.Unbeaten 1 "one since"

                  match records.BiggestWin with
                  | Some(opponent, f, a, _) -> Expect.equal (opponent, f, a) (rival, 3, 0) "the 3-0 stays the biggest"
                  | None -> failtest "no biggest win"

                  Expect.equal (project after).SeasonHomeMatches 3 "three home gates"
                  Expect.isGreaterThan records.BestAttendance 0 "a best crowd" ]

    let private finishedSeason (gs: GameState) (promoted: ClubId list) (winners: (CompetitionId * ClubId) list) =
        let record =
            { Season = gs.Season
              CompetitionIds = []
              Winners = winners
              Promoted = promoted
              Relegated = []
              CompletedOn = gs.CurrentDate }

        { gs with
            SeasonHistory = record :: gs.SeasonHistory }

    let private seasonTests =
        testList
            "season close"
            [ testCase "a closed season adds a chapter, its promotion and a message"
              <| fun _ ->
                  let gs = opened ()
                  let rolled = finishedSeason gs [ gs.UserClubId ] []

                  let after =
                      ProjectStories.closeSeason WorldEngineConfig.defaults.Character config gs rolled

                  let p = project after
                  Expect.equal p.Chapters.Length 1 "one chapter"

                  Expect.isTrue
                      (p.Moments
                       |> List.exists (fun m ->
                           match m.Kind with
                           | MomentKind.Promoted _ -> true
                           | _ -> false))
                      "promoted"

                  Expect.isTrue
                      (after.Inbox
                       |> List.exists (fun m ->
                           match m.Content with
                           | InboxContent.SeasonChapter(club, season) -> club = gs.UserClubId && season = gs.Season
                           | _ -> false))
                      "the chapter message"

                  Expect.equal (Chronicle.legacy after.Season after.Chronicle).Head.Promotions 1 "legacy counts it"

              testCase "a promotion brings a bigger club's approach, kept while employed"
              <| fun _ ->
                  let gs = opened ()
                  let rolled = finishedSeason gs [ gs.UserClubId ] []

                  let after =
                      ProjectStories.closeSeason WorldEngineConfig.defaults.Character config gs rolled

                  let approaches = after.JobOffers |> List.filter _.Approach
                  Expect.equal approaches.Length 1 "one approach"
                  let suitor = after.Clubs[approaches.Head.ClubId]

                  Expect.isGreaterThanOrEqual
                      suitor.Reputation
                      (after.Clubs[gs.UserClubId].Reputation + config.ApproachReputationGap)
                      "a step up"

                  let refreshed =
                      JobMarket.refresh WorldEngineConfig.defaults.Character config true after.CurrentDate after

                  Expect.equal (refreshed.JobOffers |> List.filter _.Approach) approaches "still open"

              testCase "turning an approach down is a moment of the project"
              <| fun _ ->
                  let gs = opened ()

                  let after =
                      ProjectStories.closeSeason
                          WorldEngineConfig.defaults.Character
                          config
                          gs
                          (finishedSeason gs [ gs.UserClubId ] [])

                  let offer = after.JobOffers |> List.find _.Approach
                  let declined = JobMarket.decline offer.Id after
                  Expect.isTrue (Chronicle.offersDeclined (project declined) = 1) "stayed"
                  Expect.isSome (GameState.managedClub declined) "still at his club"

              testCase "an approach left to run out is a moment too"
              <| fun _ ->
                  let gs = opened ()

                  let after =
                      ProjectStories.closeSeason
                          WorldEngineConfig.defaults.Character
                          config
                          gs
                          (finishedSeason gs [ gs.UserClubId ] [])

                  let late = after.CurrentDate.AddDays(float config.ApproachDays + 1.0)

                  let expired =
                      JobMarket.refresh WorldEngineConfig.defaults.Character config true late after

                  Expect.isEmpty expired.JobOffers "gone"
                  Expect.equal (Chronicle.offersDeclined (project expired)) 1 "stayed"

              testCase "taking an approach leaves the club and starts a new project"
              <| fun _ ->
                  let gs = opened ()

                  let after =
                      ProjectStories.closeSeason
                          WorldEngineConfig.defaults.Character
                          config
                          gs
                          (finishedSeason gs [ gs.UserClubId ] [])

                  let offer = after.JobOffers |> List.find _.Approach

                  match JobMarket.accept config after.CurrentDate offer.Id after with
                  | Error e -> failtest e
                  | Ok hired ->
                      Expect.equal (GameState.managedClub hired) (Some offer.ClubId) "new club"
                      let moved = ProjectStories.ensureProject engine.Economy engine.Rivalry hired
                      Expect.equal (project moved).Club offer.ClubId "new project"
                      Expect.equal moved.Chronicle.Past.Head.Club gs.UserClubId "old one in the legacy"
                      Expect.equal moved.Chronicle.Past.Head.Promotions 1 "with its promotion"

              testCase "a season as expected brings no approach"
              <| fun _ ->
                  let gs = opened ()

                  let after =
                      ProjectStories.closeSeason
                          WorldEngineConfig.defaults.Character
                          config
                          gs
                          (finishedSeason gs [] [])

                  Expect.isEmpty (after.JobOffers |> List.filter _.Approach) "no approach" ]

    let private legendTests =
        testList
            "legends"
            [ testCase "a player of long service through the project becomes a legend once"
              <| fun _ ->
                  let gs = opened ()
                  let user = gs.UserClubId

                  let veteran =
                      GameState.getSquad user gs
                      |> List.filter (fun p -> Player.clubOf p = Some user)
                      |> List.head

                  let from = DateTime(gs.Season - 8, 8, 1)

                  let spell =
                      { Club = user
                        From = from
                        Until = None
                        Appearances = 200
                        Goals = 20
                        Youth = false
                        SkillAtJoin = veteran.CurrentSkill }

                  let gs =
                      { gs with
                          Players = gs.Players |> Map.add veteran.Id { veteran with History = [ spell ] } }

                  let chapter = (project gs).Origin

                  let gs =
                      { gs with
                          Chronicle =
                              { gs.Chronicle with
                                  Project =
                                      Some
                                          { project gs with
                                              Baseline = Map.empty
                                              Chapters =
                                                  [ for back in 1 .. config.LegendSeasons - 1 ->
                                                        { chapter with
                                                            Season = gs.Season - back } ] } } }

                  let once =
                      ProjectStories.closeSeason
                          WorldEngineConfig.defaults.Character
                          config
                          gs
                          (finishedSeason gs [] [])

                  let twice =
                      ProjectStories.closeSeason
                          WorldEngineConfig.defaults.Character
                          config
                          once
                          (finishedSeason once [] [])

                  let named =
                      (project twice).Moments
                      |> List.filter (fun m ->
                          match m.Kind with
                          | MomentKind.LegendNamed(id, _) -> id = veteran.Id
                          | _ -> false)

                  Expect.equal named.Length 1 "named once"
                  let legend = (project twice).Legends |> List.find (fun l -> l.Player = veteran.Id)
                  Expect.equal legend.Appearances 200 "his numbers"
                  Expect.isGreaterThanOrEqual legend.Seasons config.LegendSeasons "seasons of the project"

              testCase "matches played before the user arrived do not make a legend"
              <| fun _ ->
                  let gs = opened ()
                  let user = gs.UserClubId

                  let veteran =
                      GameState.getSquad user gs
                      |> List.filter (fun p -> Player.clubOf p = Some user)
                      |> List.head

                  let spell =
                      { Club = user
                        From = DateTime(gs.Season - 8, 8, 1)
                        Until = None
                        Appearances = 300
                        Goals = 40
                        Youth = false
                        SkillAtJoin = veteran.CurrentSkill }

                  let gs =
                      { gs with
                          Players = gs.Players |> Map.add veteran.Id { veteran with History = [ spell ] } }

                  let chapter = (project gs).Origin

                  let gs =
                      { gs with
                          Chronicle =
                              { gs.Chronicle with
                                  Project =
                                      Some
                                          { project gs with
                                              Baseline = Map.add veteran.Id (290, 39) Map.empty
                                              Chapters =
                                                  [ for back in 1 .. config.LegendSeasons - 1 ->
                                                        { chapter with
                                                            Season = gs.Season - back } ] } } }

                  let after =
                      ProjectStories.closeSeason
                          WorldEngineConfig.defaults.Character
                          config
                          gs
                          (finishedSeason gs [] [])

                  Expect.isEmpty (project after).Legends "ten matches of the user's time are not enough" ]

    let tests =
        testList "ProjectStories" [ openingTests; matchTests; seasonTests; legendTests ]
