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
                  "and is still assigned" ]
