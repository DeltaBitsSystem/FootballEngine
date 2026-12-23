namespace FootballEngine.Core.Tests.World

open Expecto
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.World.Agents

/// Coaches changing their idea of football between seasons, on a generated world whose results are written by hand.
module CoachLearningTests =

    /// The generated test world has a handful of benches, so a few meetings must be enough to convince them.
    let private cfg =
        { BalanceConfig.defaultConfig.RivalManager with
            StyleEvidencePrior = 1.0
            StyleSwitchRate = 10.0 }

    let private baseState = lazy (WorldGenerationTests.generate 0xC02UL [])

    let private headCoaches (gs: GameState) =
        gs.Clubs.Values
        |> Seq.filter (fun club -> club.Kind = ClubKind.Professional && Some club.Id <> GameState.managedClub gs)
        |> Seq.choose (fun club -> GameState.headCoach club.Id gs)
        |> List.ofSeq

    /// A world whose coaches play Direct and Counter in turn, and in which Counter beat Direct by `margin` every time.
    let private counterBeatDirect (margin: int) (adaptability: int) : GameState =
        let gs = baseState.Value
        let coaches = headCoaches gs

        let styleOf index =
            if index % 2 = 0 then
                Philosophy.Direct
            else
                Philosophy.Counter

        let record mine : RivalRecord =
            { Played = 1
              Won = (if mine > 0 then 1 else 0)
              Drawn = (if mine = 0 then 1 else 0)
              Lost = (if mine < 0 then 1 else 0)
              GoalsFor = max 0 mine
              GoalsAgainst = max 0 -mine
              LastMargin = mine
              LastMet = gs.CurrentDate.AddDays -30.0 }

        (gs, List.indexed coaches)
        ||> List.fold (fun state (index, coach) ->
            let own = styleOf index

            let meetings =
                coaches
                |> List.indexed
                |> List.filter (fun (other, _) -> other <> index)
                |> List.map (fun (other, rival) ->
                    let mine =
                        match own, styleOf other with
                        | Philosophy.Counter, Philosophy.Direct -> margin
                        | Philosophy.Direct, Philosophy.Counter -> -margin
                        | _ -> 0

                    rival.Id, record mine)
                |> Map.ofList

            GameState.updateStaff
                { coach with
                    CurrentSkill = 190
                    PotentialSkill = 200
                    Mental =
                        { coach.Mental with
                            Adaptability = adaptability }
                    Mind =
                        { coach.Mind with
                            Philosophy = own
                            Rivals = meetings } }
                state)

    let private count (style: Philosophy) (gs: GameState) =
        headCoaches gs
        |> List.filter (fun c -> c.Mind.Philosophy = style)
        |> List.length

    let tests =
        testList
            "CoachLearning"
            [ testCase "an idea that keeps losing to another loses followers to it" (fun _ ->
                  let before = counterBeatDirect 2 20
                  let after = CoachLearning.closeSeason cfg before
                  let gained = count Philosophy.Counter after - count Philosophy.Counter before
                  let lost = count Philosophy.Direct before - count Philosophy.Direct after
                  Expect.isGreaterThan gained 0 "some coaches take the idea that won"
                  Expect.isGreaterThan lost 0 "and the beaten one loses them")

              testCase "with level results nobody has a reason to move but his own misjudgement" (fun _ ->
                  let level = counterBeatDirect 0 20
                  let clear = counterBeatDirect 2 20

                  let moved (before: GameState) =
                      let after = CoachLearning.closeSeason cfg before

                      headCoaches before
                      |> List.filter (fun c -> after.Staff[c.Id].Mind.Philosophy <> c.Mind.Philosophy)
                      |> List.length

                  Expect.isLessThan (moved level) (moved clear) "evidence moves more coaches than noise does")

              testCase "a coach who does not adapt keeps his idea whatever the results" (fun _ ->
                  let before = counterBeatDirect 3 0
                  let after = CoachLearning.closeSeason cfg before

                  for coach in headCoaches before do
                      Expect.equal
                          after.Staff[coach.Id].Mind.Philosophy
                          coach.Mind.Philosophy
                          "he plays what he always played")

              testCase "a coach who changes his idea starts the season with its plan" (fun _ ->
                  let before = counterBeatDirect 2 20
                  let after = CoachLearning.closeSeason cfg before

                  let changed =
                      after.Clubs.Values
                      |> Seq.choose (fun club ->
                          GameState.headCoach club.Id after |> Option.map (fun coach -> club, coach))
                      |> Seq.filter (fun (_, coach) -> before.Staff[coach.Id].Mind.Philosophy <> coach.Mind.Philosophy)
                      |> List.ofSeq

                  Expect.isNonEmpty changed "someone changed"

                  for club, coach in changed do
                      match club.TeamSheet with
                      | Some sheet ->
                          Expect.equal sheet.Philosophy coach.Mind.Philosophy "the sheet names the new idea"

                          Expect.equal
                              sheet.Instructions
                              (Philosophy.instructions coach.Mind.Philosophy)
                              "and carries its instructions"
                      | None -> ())

              testCase "the same season teaches the same lesson" (fun _ ->
                  let before = counterBeatDirect 2 12

                  let style (gs: GameState) =
                      headCoaches gs |> List.map _.Mind.Philosophy

                  Expect.equal
                      (style (CoachLearning.closeSeason cfg before))
                      (style (CoachLearning.closeSeason cfg before))
                      "a career replays exactly") ]
