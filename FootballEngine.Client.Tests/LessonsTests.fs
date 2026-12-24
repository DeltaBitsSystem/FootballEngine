namespace FootballEngine.Client.Tests

open Expecto
open FootballEngine
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.Settings

module LessonsTests =

    let private condition value (gs: GameState) =
        let squad = GameState.getUserSquad gs |> List.map _.Id |> Set.ofList

        { gs with
            Players =
                gs.Players
                |> Map.map (fun id player ->
                    if squad.Contains id then
                        { player with
                            Fitness =
                                { player.Fitness with
                                    Condition = value } }
                    else
                        player) }

    let private shown settings gs route =
        Lessons.forPage settings.Lessons gs route |> Option.map _.Id

    let tests =
        testList
            "FootballEngine.Client.Lessons"
            [ testCase "a lesson is shown until it is read, and reading it leaves the other pages theirs"
              <| fun _ ->
                  let gs = TransferOffersTests.career ()
                  let fresh = GlobalSettings.defaults
                  Expect.equal (shown fresh gs Route.Home) (Some "home") "a new manager sees it"

                  let after =
                      Lessons.forPage fresh.Lessons gs Route.Home
                      |> Option.map (fun lesson -> Lessons.read lesson fresh)
                      |> Option.defaultValue fresh

                  let kept =
                      GlobalSettings.toJson after
                      |> GlobalSettings.fromJson
                      |> Result.defaultValue GlobalSettings.defaults

                  Expect.isNone (shown kept gs Route.Home) "read once, also after closing the game"
                  Expect.equal (shown kept gs Route.Board) (Some "board") "the others are still to come"

              testCase "the lesson about tired legs waits for tired legs"
              <| fun _ ->
                  let gs = TransferOffersTests.career ()
                  let page = Route.Training TrainingRoute.Overview
                  Expect.isNone (shown GlobalSettings.defaults (condition 100 gs) page) "nobody is tired"

                  Expect.equal
                      (shown GlobalSettings.defaults (condition 30 gs) page)
                      (Some "tired")
                      "now there is something to decide"

              testCase "turned off they are silent, and turned on they start again"
              <| fun _ ->
                  let gs = TransferOffersTests.career ()

                  let off =
                      { GlobalSettings.defaults with
                          Lessons = { Enabled = true; Read = [ "home" ] } }
                      |> Lessons.turn false

                  Expect.isNone (shown off gs Route.Board) "off means none"
                  Expect.equal (shown (Lessons.turn true off) gs Route.Home) (Some "home") "on means from the start" ]
