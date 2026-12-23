module FootballEngine.Client.Tests.ScoutingAssignmentsTests

open System
open Expecto
open FootballEngine
open FootballEngine.Data
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World.Supervisors

// A generated career, so the managed club has real players and staff for the assignment rows to read.
let private career () =
    let country =
        """{"id":"test.scouting:country/tst","kind":"country","schema":1,"code":"TST","confederation":"UEFA","nameKey":"test.scouting:country/tst.name","domain":{"Country":{"Code":"TST","Name":"Testland","Confederation":"UEFA"},"Names":{"FirstNames":["Alex","Sam"],"LastNames":["Stone","River"]},"LeagueNames":["Test League"],"LeagueRules":[{"PointsForWin":3,"PointsForDraw":1,"Tiebreakers":["GD","GS"],"Promotion":[],"Relegation":[]}],"Clubs":[{"Name":"North FC","LeagueLevel":0,"Reputation":7000},{"Name":"South FC","LeagueLevel":0,"Reputation":6500},{"Name":"East FC","LeagueLevel":0,"Reputation":6000},{"Name":"West FC","LeagueLevel":0,"Reputation":6000}],"Cups":[]}}"""

    let package: ModPackage =
        { Manifest =
            { Id = ModId "test.scouting"
              Version = "1.0.0"
              Dependencies = []
              Priority = 0
              Before = []
              After = [] }
          PackageSha256 = "test-scouting"
          SportsContent = Map.ofList [ ContentId "test.scouting:country/tst", country ]
          Translations = Map.empty
          Assets = Map.empty
          Patches = [] }

    let resolved =
        match
            ModResolution.resolve
                [ { RelativePath = "test-scouting.femod"
                    Package = package } ]
        with
        | Ok value -> value
        | Error error -> failtestf "Cannot resolve career: %A" error

    match WorldGen.generateNewGame resolved 0x5C1UL (DateTime(2026, 7, 1)) "TST" "Scouting Manager" [] with
    | Ok value -> value
    | Error error -> failtestf "Cannot generate career: %A" error

let tests =
    testList
        "Scouting assignments view state"
        [ testCase "a ready assignment shows its own report, and a later assignment on the same player shows none yet"
          <| fun _ ->
              let gs = career ()
              let day0 = gs.CurrentDate.Date
              let player = gs.Players.Values |> Seq.find (fun p -> (Player.clubOf p).IsSome)
              let scout = gs.Staff.Values |> Seq.head

              let first =
                  ScoutingAssignment.assign
                      (ScoutingAssignmentId 1)
                      (PlayerTarget player.Id)
                      scout.Id
                      0m<eur>
                      day0
                      (day0.AddDays 7.0)

              let second =
                  ScoutingAssignment.assign
                      (ScoutingAssignmentId 2)
                      (PlayerTarget player.Id)
                      scout.Id
                      0m<eur>
                      (day0.AddDays 7.0)
                      (day0.AddDays 14.0)

              let market =
                  match TransferMarket.assignScouting first gs.UserClubId gs.Market with
                  | Error error -> failtestf "first assignment not stored: %A" error
                  | Ok market ->
                      match TransferMarket.assignScouting second gs.UserClubId market with
                      | Error error -> failtestf "second assignment not stored: %A" error
                      | Ok market -> market

              let due =
                  { gs with
                      Market = market
                      CurrentDate = day0.AddDays 7.0 }

              let ready =
                  ScoutingSupervisor.resolve
                      (FootballEngine.World.WorldContext.outsideDay
                          FootballEngine.Core.Match.BalanceConfig.defaultConfig
                          due)
                      due

              let rows = ScoutingSlice.assignmentRows ready

              let rowOf id =
                  rows |> List.find (fun r -> r.Assignment.Id = ScoutingAssignmentId id)

              let firstRow = rowOf 1
              let secondRow = rowOf 2

              Expect.isSome firstRow.Knowledge "the due assignment shows the report it produced"

              Expect.equal
                  (ScoutingSlice.status firstRow)
                  (Localization.resolve TranslationKey.AssignmentReported [])
                  "and is marked done"

              Expect.isNone secondRow.Knowledge "the open assignment does not inherit the first report"

              Expect.equal
                  (ScoutingSlice.status secondRow)
                  (Localization.resolve TranslationKey.AssignmentGiven [])
                  "and is still assigned"

          testCase "the better he reads the game, the nearer the report on the next rival is to what they do"
          <| fun _ ->
              let gs = LiveMatchTests.scheduledCareer () |> snd
              let balance = FootballEngine.Core.Match.BalanceConfig.defaultConfig
              let config = balance.World.Engine.Character
              let rival = ScoutingSlice.nextOpponent gs |> Option.get

              let truth =
                  { PatternVector.empty with
                      CorridorLeft = 0.5
                      CorridorCenter = 0.5
                      CorridorRight = 0.5
                      PassShort = 0.5
                      PassLong = 0.5
                      ShotNear = 0.5
                      CrossRate = 0.5
                      Directness = 0.5 }

              let club = gs.Clubs[gs.UserClubId]

              let studied =
                  { gs with
                      Clubs =
                          gs.Clubs
                          |> Map.add
                              club.Id
                              { club with
                                  ScoutingMemory =
                                      Map.ofList
                                          [ rival,
                                            { OpponentId = rival
                                              Pattern = truth
                                              Weighted = truth
                                              MatchesSeen = 20.0
                                              LastSeen = gs.CurrentDate } ] } }

              // Many days, because one day's report can be right by luck.
              let error points =
                  [ for day in 0..40 ->
                        let state =
                            { studied with
                                CurrentDate = gs.CurrentDate.AddTicks(int64 day)
                                Manager =
                                    { studied.Manager with
                                        Points = Map.ofList [ ManagerAbility.ReadingTheGame, points ] } }

                        match ScoutingSlice.rivalReport balance state with
                        | Some report -> report.Findings |> List.sumBy (fun f -> abs (f.Strength - 0.5))
                        | None -> failtest "a rival seen this often has a report" ]
                  |> List.sum

              let newcomer, master = error 0, error 10_000

              Expect.isGreaterThan newcomer 0.0 "a newcomer's report has doubt in it"

              // A figure stops at 0 and 1, so the widest errors of the newcomer are cut a little short.
              Expect.floatClose
                  { absolute = 0.01; relative = 0.0 }
                  (master / newcomer)
                  (1.0
                   - ManagerAbilities.effectAt config ManagerAbility.ReadingTheGame config.AbilityMaxLevel)
                  "the page promises the share of error that goes" ]
