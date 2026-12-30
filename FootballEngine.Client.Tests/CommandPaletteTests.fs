namespace FootballEngine.Client.Tests

open Expecto
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Settings

module CommandPaletteTests =

    let private demoState () =
        let _, gs = LiveMatchTests.scheduledCareer ()
        let state = AppTypes.initialState ()

        { state with
            Mode = InGame(gs, Employed gs.UserClubId)
            Navigation =
                { state.Navigation with
                    Current = Routing.Route.Home } }

    let tests =
        testList
            "CommandPalette"
            [ test "normalize folds diacritics and casing so queries match accented names" {
                  Expect.equal (CommandPalette.normalize "  Martínez  ") "martinez" "accents removed"
                  Expect.isSome (CommandPalette.fuzzyScore "martinez" "Lautaro Martínez") "matches accented surname"
                  Expect.isSome (CommandPalette.fuzzyScore "lmt" "Lautaro Martínez") "subsequence matches initials"
              }

              test "empty query returns actions and core pages" {
                  let state = demoState ()
                  let results = CommandPalette.search state
                  Expect.isNonEmpty results "returns default featured commands"

                  Expect.isTrue
                      (results
                       |> List.exists (fun r -> r.Category = CommandPalette.CommandCategory.Action))
                      "includes quick actions"

                  Expect.isTrue
                      (results
                       |> List.exists (fun r -> r.Category = CommandPalette.CommandCategory.Page))
                      "includes core pages"
              }

              test "searching for a theme name surfaces the matching theme action" {
                  let state =
                      let s = demoState ()

                      { s with
                          CommandPalette =
                              { s.CommandPalette with
                                  IsOpen = true
                                  Query = "matchday paper" } }

                  let results = CommandPalette.search state
                  Expect.isNonEmpty results "finds theme action"

                  Expect.equal results.Head.Action (CommandSetTheme ThemePreset.MatchdayPaper) "Matchday Paper ranks #1"
              }

              test "searching finds players and clubs in the live career" {
                  let state = demoState ()

                  let gs =
                      match state.Mode with
                      | InGame(g, _) -> g
                      | _ -> failwith "expected InGame"

                  let sampleClub = gs.Clubs[gs.UserClubId]

                  let clubState =
                      { state with
                          CommandPalette =
                              { state.CommandPalette with
                                  IsOpen = true
                                  Query = sampleClub.Name } }

                  let clubResults = CommandPalette.search clubState

                  Expect.isTrue
                      (clubResults
                       |> List.exists (fun r -> r.Action = CommandNavigate(Routing.Route.Club gs.UserClubId)))
                      "finds managed club by name"

                  let samplePlayer =
                      gs.Players
                      |> Map.toSeq
                      |> Seq.map snd
                      |> Seq.find (fun p -> Domain.Player.clubOf p = Some gs.UserClubId)

                  let playerState =
                      { state with
                          CommandPalette =
                              { state.CommandPalette with
                                  IsOpen = true
                                  Query = samplePlayer.Name } }

                  let playerResults = CommandPalette.search playerState

                  Expect.isTrue
                      (playerResults
                       |> List.exists (fun r -> r.Action = CommandNavigate(Routing.Route.Player samplePlayer.Id)))
                      "finds squad player by name"
              }

              test "executing a command closes palette and records recent history" {
                  let state =
                      let s = demoState ()

                      { s with
                          CommandPalette =
                              { s.CommandPalette with
                                  IsOpen = true
                                  Query = "tactical slate" } }

                  let next, _ = AppState.update (CommandPaletteMsg ExecuteSelected) state
                  Expect.isFalse next.CommandPalette.IsOpen "closes after executing"
                  Expect.equal next.CommandPalette.Query "" "clears query"
                  Expect.contains next.CommandPalette.RecentIds "action.theme.slate" "recorded in recents"
              }

              test "CycleThemePreset and ToggleUiDensity update settings immediately" {
                  let state = demoState ()
                  let s1, _ = AppState.update CycleThemePreset state
                  Expect.equal s1.Settings.Appearance.Theme ThemePreset.TacticalSlate "cycles to next preset"

                  let s2, _ = AppState.update ToggleUiDensity s1
                  Expect.equal s2.Settings.Appearance.Density UiDensity.Compact "toggles to compact"

                  let s3, _ = AppState.update ToggleSidebar s2
                  Expect.isTrue s3.SidebarCollapsed "collapses sidebar"
              }

              test "HandleEscape closes palette before shortcuts help before page detail" {
                  let state = demoState ()

                  let withPalette =
                      { state with
                          CommandPalette =
                              { state.CommandPalette with
                                  IsOpen = true }
                          ShortcutsHelpOpen = true }

                  let after1, _ = AppState.update HandleEscape withPalette
                  Expect.isFalse after1.CommandPalette.IsOpen "closes palette first"
                  Expect.isTrue after1.ShortcutsHelpOpen "keeps help open until next Esc"

                  let after2, _ = AppState.update HandleEscape after1
                  Expect.isFalse after2.ShortcutsHelpOpen "closes help on second Esc"
              } ]
