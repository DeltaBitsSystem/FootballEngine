module FootballEngine.Client.Tests.ProjectTextTests

open System
open Expecto
open FootballEngine
open FootballEngine.Domain

let private snapshot season level league position rank reputation : ClubSnapshot =
    { Season = season
      Level = Some level
      League = Some league
      Position = Some position
      LeagueSize = 20
      OverallRank = Some rank
      Reputation = reputation
      AverageAttendance = 4_000
      SquadValue = 1_000_000m<eur>
      WageBill = 500_000m<eur>
      BestPlayer = None
      BestSkill = 0 }

let private project (chapters: ClubSnapshot list) : ClubProject =
    { Club = ClubId 1
      ClubName = "Small Town"
      Started = DateTime(2026, 7, 1)
      Origin = snapshot 2026 2 "Third Division" 14 54 2500
      Chapters = chapters
      Moments = []
      Records = ClubRecords.empty
      Legends = []
      Baseline = Map.empty
      SeasonCrowd = 0L
      SeasonHomeMatches = 0 }

let private withProject (p: ClubProject) =
    { NewsPageTests.emptyState with
        Season = 2030
        Chronicle = { Project = Some p; Past = [] } }

let private inSpanish (f: unit -> 'T) =
    let before = Localization.active ()
    Localization.setActive Locale.Es

    try
        f ()
    finally
        Localization.setActive before

let tests =
    testList
        "ProjectText"
        [ test "a club still where it started has no journey to tell" {
              let gs = withProject (project [ snapshot 2026 2 "Third Division" 12 52 2600 ])
              Expect.isNone (ProjectText.journey gs (ClubId 1)) "no rise"
          }
          test "a club risen a division names where the user found it" {
              let gs = withProject (project [ snapshot 2029 1 "Second Division" 5 25 4200 ])

              let line = inSpanish (fun () -> ProjectText.journey gs (ClubId 1))

              Expect.equal
                  line
                  (Some "Hace 4 temporadas, cuando llegó , Small Town estaba 14.º en Third Division.")
                  "origin named"
          }
          test "only the project's club gets the journey" {
              let gs = withProject (project [ snapshot 2029 0 "First Division" 3 3 7000 ])
              Expect.isNone (ProjectText.journey gs (ClubId 2)) "another club"
          }
          test "the season chapter compares the season with the arrival" {
              let gs = withProject (project [ snapshot 2029 1 "Second Division" 5 25 4200 ])

              let struct (_, subject, body) =
                  inSpanish (fun () -> ProjectText.chapterMessage gs (ClubId 1) 2029)

              Expect.stringContains subject "2029" "the season"
              Expect.stringContains body "Llegada (2026): 14.º en Third Division" "the arrival"
              Expect.stringContains body "Temporada 2029: 5.º en Second Division" "the season"
              Expect.stringContains body "2500 → 4200" "reputation"
          } ]
