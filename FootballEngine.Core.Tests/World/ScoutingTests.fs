namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.World
open FootballEngine.World.Agents
open FootballEngine.World.Phases
open FootballEngine.World.Supervisors

module WorldScoutingTests =

    let private config = WorldEngineConfig.defaults.Scouting
    let private population = WorldEngineConfig.defaults.Population
    let private day0 = WorldGenerationTests.startDate.Date

    let private baseWorld () =
        WorldGenerationTests.generate 0x5C0UL []

    let private contracted (gs: GameState) : Player list =
        gs.Players.Values
        |> Seq.filter (fun p -> (Player.clubOf p).IsSome)
        |> List.ofSeq

    /// A staff member of the world turned into a scout with the given judging, so the report reads a known judge.
    let private withScout (judging: int) (gs: GameState) : StaffId * GameState =
        let template = gs.Staff.Values |> Seq.head
        let id = StaffId(int (Seq.max gs.Staff.Keys) + 1)

        let scout =
            { template with
                Id = id
                Role = Scout
                Knowledge =
                    { template.Knowledge with
                        JudgingPlayerAbility = judging
                        JudgingPlayerPotential = judging } }

        id,
        { gs with
            Staff = gs.Staff |> Map.add id scout }

    let private commission (assignmentId: int) (playerId: PlayerId) (scoutId: StaffId) (days: int) (gs: GameState) =
        let assignment =
            ScoutingAssignment.assign
                (ScoutingAssignmentId assignmentId)
                (PlayerTarget playerId)
                scoutId
                0m<eur>
                day0
                (day0.AddDays(float days))

        match TransferMarket.assignScouting assignment gs.UserClubId gs.Market with
        | Ok market -> { gs with Market = market }
        | Error error -> failtestf "assignment not stored: %A" error

    let private onDay (offset: int) (gs: GameState) =
        let onDay =
            { gs with
                CurrentDate = day0.AddDays(float offset) }

        ScoutingSupervisor.resolve (WorldTestContext.at onDay) onDay

    let private reportsIn (gs: GameState) =
        gs.Market.Events
        |> List.filter (function
            | ReportReady _ -> true
            | _ -> false)
        |> List.length

    let private assignmentOf (id: int) (gs: GameState) =
        gs.Market.Assignments.[ScoutingAssignmentId id]

    let private rangeWidth (knowledge: PlayerKnowledge) =
        let low, high = knowledge.CurrentSkillRange
        high - low

    let tests =
        testList
            "Scouting"
            [ testCase "an assignment is in progress after its first day and ready on its due day, with one report"
              <| fun _ ->
                  let gs0 = baseWorld ()
                  let player = contracted gs0 |> List.head
                  let scoutId, withScoutGs = withScout 12 gs0
                  let gs = commission 1 player.Id scoutId 7 withScoutGs
                  let inboxBefore = gs.Inbox.Length

                  let sameDay = onDay 0 gs

                  Expect.equal
                      (assignmentOf 1 sameDay).Status
                      AssignmentAssigned
                      "nothing happens on the day it was given"

                  let started = onDay 1 gs
                  Expect.equal (assignmentOf 1 started).Status AssignmentInProgress "worked from the day after"
                  Expect.isNone (started.Market.Knowledge.TryFind player.Id) "no report while in progress"

                  let due = onDay 7 gs
                  Expect.equal (assignmentOf 1 due).Status AssignmentReady "ready on the due day"
                  Expect.equal (reportsIn due) 1 "exactly one report event"
                  Expect.equal due.Inbox.Length (inboxBefore + 1) "one inbox message for the report"
                  Expect.isSome (due.Market.Knowledge.TryFind player.Id) "the report is stored"

                  let later = onDay 9 due
                  Expect.equal (reportsIn later) 1 "two more days later there is still one report"
                  Expect.equal later.Inbox.Length (inboxBefore + 1) "and still one message"

                  Expect.equal
                      later.Market.Knowledge.[player.Id]
                      due.Market.Knowledge.[player.Id]
                      "the ready report is not rewritten"

              testCase "a better judge gives a narrower range than a worse one for the same player and days"
              <| fun _ ->
                  let gs0 = baseWorld ()
                  let player = contracted gs0 |> List.find (fun p -> p.CurrentSkill > 40)

                  let report (judging: int) =
                      let scoutId, withScoutGs = withScout judging gs0

                      let gs =
                          commission
                              1
                              player.Id
                              scoutId
                              7
                              { withScoutGs with
                                  ExecutionSeed = 0xA11CEUL }

                      (onDay 7 gs).Market.Knowledge.[player.Id]

                  let expert = report 20
                  let novice = report 5

                  Expect.isLessThan (rangeWidth expert) (rangeWidth novice) "judging 20 narrows more than judging 5"

              testCase "a longer assignment narrows the range for the same scout and player"
              <| fun _ ->
                  let gs0 = baseWorld ()
                  let player = contracted gs0 |> List.find (fun p -> p.CurrentSkill > 40)

                  let report (days: int) =
                      let scoutId, withScoutGs = withScout 10 gs0

                      let gs =
                          commission
                              1
                              player.Id
                              scoutId
                              days
                              { withScoutGs with
                                  ExecutionSeed = 0xA11CEUL }

                      (onDay days gs).Market.Knowledge.[player.Id]

                  let week = report 7
                  let month = report 28

                  Expect.isLessThan (rangeWidth month) (rangeWidth week) "four weeks narrow the range"

              testCase "the true skill and potential lie inside the report for 200 seeded players"
              <| fun _ ->
                  let gs0 = baseWorld ()
                  let players = contracted gs0 |> List.truncate 200

                  for seed in [ 0x1UL; 0x2UL; 0x3UL ] do
                      let scoutId, withScoutGs = withScout 8 gs0

                      let commissioned =
                          players
                          |> List.indexed
                          |> List.fold (fun acc (i, p) -> commission (i + 1) p.Id scoutId 7 acc) withScoutGs

                      let ready =
                          onDay
                              7
                              { commissioned with
                                  ExecutionSeed = seed }

                      for i, p in List.indexed players do
                          let k = ready.Market.Knowledge.[p.Id]
                          let low, high = k.CurrentSkillRange
                          let plow, phigh = k.PotentialRange

                          Expect.isTrue
                              (low <= p.CurrentSkill && p.CurrentSkill <= high)
                              $"skill {p.CurrentSkill} outside {low}-{high} (player {i}, seed {seed})"

                          Expect.isTrue
                              (plow <= p.PotentialSkill && p.PotentialSkill <= phigh)
                              $"potential {p.PotentialSkill} outside {plow}-{phigh} (player {i}, seed {seed})"

              testCase
                  "without a report the manager sees a wide range, with one a narrower one, and always the truth inside"
              <| fun _ ->
                  let gs = baseWorld ()

                  let outsiders =
                      contracted gs
                      |> List.filter (fun p -> Player.clubOf p <> Some gs.UserClubId)
                      |> List.truncate 200

                  let hearsay =
                      PlayerSight.reader
                          { WorldEngineConfig.defaults with
                              Scouting = config }
                          gs

                  for p in outsiders do
                      let sight = hearsay p
                      let low, high = sight.Skill

                      Expect.isTrue
                          (low <= p.CurrentSkill && p.CurrentSkill <= high)
                          $"skill {p.CurrentSkill} outside {low}-{high}"

                      Expect.isNone sight.Potential "nobody judged his potential"
                      let from, until = PlayerSight.attribute sight 3 p.Physical.Pace

                      Expect.isTrue
                          (from <= p.Physical.Pace && p.Physical.Pace <= until)
                          $"pace {p.Physical.Pace} outside {from}-{until}"

                  let exactCentres =
                      outsiders
                      |> List.filter (fun p -> PlayerSight.middle (hearsay p).Skill = p.CurrentSkill)
                      |> List.length

                  Expect.isLessThan exactCentres (outsiders.Length / 4) "the middle of the range does not give him away"

                  let target = outsiders |> List.find (fun p -> p.CurrentSkill > 60)
                  let scoutId, withScoutGs = withScout 15 gs
                  let reported = commission 1 target.Id scoutId 14 withScoutGs |> onDay 14

                  let seen =
                      PlayerSight.reader
                          { WorldEngineConfig.defaults with
                              Scouting = config }
                          reported
                          target

                  let width (range: int * int) = snd range - fst range

                  Expect.isLessThan (width seen.Skill) (width (hearsay target).Skill) "a report narrows the range"
                  Expect.isSome seen.Potential "and judges how far he can go"

              testCase "the staff doubt a boy's ceiling far more than a grown man's, and less every year"
              <| fun _ ->
                  let gs = baseWorld ()
                  let own = Roster.squadOf gs.UserClubId gs |> List.head

                  let widthAt age =
                      let player =
                          { own with
                              CurrentSkill = 60
                              PotentialSkill = 120
                              Birthday = gs.CurrentDate.AddYears(-age).AddDays -1.0 }

                      match (PlayerSight.reader WorldEngineConfig.defaults gs player).Potential with
                      | None -> failtest "his staff have an opinion"
                      | Some(low, high) ->
                          Expect.isTrue (low <= 120 && 120 <= high) $"the truth is outside {low} to {high} at {age}"
                          high - low

                  let widths = [ 16..21 ] |> List.map widthAt
                  Expect.equal widths (List.sortDescending widths) "the doubt only closes"
                  Expect.isGreaterThan widths.Head (3 * List.last widths) "a boy of sixteen is a guess"
                  Expect.equal (widthAt 30) (List.last widths) "a grown man is read as well at any age"

              testCase "the manager reads his own players exactly today, but their potential only as a range"
              <| fun _ ->
                  let gs = baseWorld ()

                  let read =
                      PlayerSight.reader
                          { WorldEngineConfig.defaults with
                              Scouting = config }
                          gs

                  for p in Roster.squadOf gs.UserClubId gs do
                      let sight = read p
                      Expect.equal sight.Skill (p.CurrentSkill, p.CurrentSkill) "his level is known"

                      match sight.Potential with
                      | None -> failtest "his staff have an opinion on every player of the squad"
                      | Some(low, high) ->
                          Expect.isTrue
                              (low <= p.PotentialSkill && p.PotentialSkill <= high)
                              $"potential {p.PotentialSkill} outside {low}-{high}"

              testCase "the same seed gives the same report"
              <| fun _ ->
                  let gs0 = baseWorld ()
                  let player = contracted gs0 |> List.head
                  let scoutId, withScoutGs = withScout 9 gs0

                  let run () =
                      commission
                          1
                          player.Id
                          scoutId
                          7
                          { withScoutGs with
                              ExecutionSeed = 0x5EEDUL }
                      |> onDay 7
                      |> fun gs -> gs.Market.Knowledge.[player.Id]

                  Expect.equal (run ()) (run ()) "a replay of the same seed reads the same ranges"

              testCase
                  "a report on a prospect of a hidden academy reveals it, and a report on an ordinary academy does not"
              <| fun _ ->
                  let gs0 = baseWorld ()
                  let user = gs0.UserClubId

                  let hidden =
                      gs0
                      |> fun gs ->
                          { gs with
                              Clubs =
                                  gs.Clubs
                                  |> Map.add
                                      user
                                      { gs.Clubs.[user] with
                                          AcademyQuality = population.AcademyQualityMax } }

                  let withProspect =
                      YouthGen.generateOne population InfrastructureConfig.defaults user hidden

                  let prospect =
                      withProspect.Players.Values
                      |> Seq.filter (fun p -> p.Affiliation = YouthProspect user)
                      |> Seq.maxBy _.Id

                  let scoutId, withScoutGs = withScout 15 withProspect
                  let gs = commission 1 prospect.Id scoutId 7 withScoutGs

                  Expect.isFalse gs.Clubs.[user].AcademyRevealed "nothing is known before the report"

                  let reported = onDay 7 gs
                  Expect.isTrue reported.Clubs.[user].AcademyRevealed "the report reveals the academy"

                  Expect.equal
                      (Academy.view reported.Clubs.[user])
                      AcademyView.AboveAverage
                      "and says it is above average"

                  let other = gs0.Clubs.Keys |> Seq.find (fun c -> c <> user)
                  Expect.isFalse reported.Clubs.[other].AcademyRevealed "another club's academy stays hidden"

                  let ordinary =
                      gs0
                      |> fun gs ->
                          { gs with
                              Clubs =
                                  gs.Clubs
                                  |> Map.add
                                      user
                                      { gs.Clubs.[user] with
                                          AcademyQuality = 1.0 } }

                  let plainProspect =
                      YouthGen.generateOne population InfrastructureConfig.defaults user ordinary

                  let plain =
                      plainProspect.Players.Values
                      |> Seq.filter (fun p -> p.Affiliation = YouthProspect user)
                      |> Seq.maxBy _.Id

                  let plainScoutId, plainScoutGs = withScout 15 plainProspect
                  let plainReported = commission 2 plain.Id plainScoutId 7 plainScoutGs |> onDay 7

                  Expect.isFalse plainReported.Clubs.[user].AcademyRevealed "an ordinary academy has nothing to reveal"

              testCase "commissioning a scout charges the club's cash once"
              <| fun _ ->
                  let gs = baseWorld ()
                  let user = gs.UserClubId
                  let player = contracted gs |> List.head
                  let scoutId, _ = withScout 10 gs

                  let assignment =
                      ScoutingAssignment.assign
                          (ScoutingAssignmentId 1)
                          (PlayerTarget player.Id)
                          scoutId
                          1000m<eur>
                          day0
                          (day0.AddDays 7.0)

                  let cashBefore = gs.Clubs.[user].Finance.Cash

                  match TransferMarket.chargeScouting user assignment gs with
                  | Error error -> failtestf "charge refused: %A" error
                  | Ok charged ->
                      Expect.equal charged.Clubs.[user].Finance.Cash (cashBefore - 1000m<eur>) "the fee leaves the cash"

                      match TransferMarket.chargeScouting user assignment charged with
                      | Error error -> failtestf "second charge refused: %A" error
                      | Ok again ->
                          Expect.equal
                              again.Clubs.[user].Finance.Cash
                              charged.Clubs.[user].Finance.Cash
                              "a repeated commission charges nothing more" ]
