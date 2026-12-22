namespace FootballEngine.Views

open Fenix.Core
open Fenix.Controls
open Fenix.Dsl
open Fenix.Dsl.Props
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.Views.Ui
open Fenix.Icons

/// The rival head coach before a match, shown the same way on the home page and before kickoff: who he is, what
/// happened between the two coaches, how he will set up and what his staff has seen of the user's side.
module RivalCard =

    let private tr key = Localization.resolve key []

    // The coach is scored against every formation, too heavy to repeat on each render; the inputs are immutable
    // values, so one entry keyed by reference is enough.
    let mutable private cache: (obj * obj * Locale * RivalCoachPresenter.RivalCoachVM option) option =
        None

    let private coachFor (state: State) (gs: GameState) =
        let locale = Localization.active ()

        match cache with
        | Some(cachedGs, cachedSettings, cachedLocale, vm) when
            obj.ReferenceEquals(cachedGs, gs)
            && obj.ReferenceEquals(cachedSettings, state.SaveSettings)
            && cachedLocale = locale
            ->
            vm
        | _ ->
            let balance = CareerBalance.forSave (Some state.SaveSettings)
            let vm = RivalCoachPresenter.project (locale = Locale.Es) balance gs
            cache <- Some(box gs, box state.SaveSettings, locale, vm)
            vm

    /// The memory the engine itself reads when the rival prepares his counters, so the card never promises
    /// knowledge the match will not use.
    let private memoryOfUser (gs: GameState) (rivalId: ClubId) =
        gs.Clubs
        |> Map.tryFind rivalId
        |> Option.bind (fun rival -> Map.tryFind gs.UserClubId rival.ScoutingMemory)
        |> Option.filter (fun memory -> memory.MatchesSeen > 0.0)

    let private styleTags (pattern: PatternVector) : string list =
        let passing =
            [ pattern.PassShort, TranslationKey.StyleShortPassing
              pattern.PassMedium, TranslationKey.StyleMixedPassing
              pattern.PassLong, TranslationKey.StyleLongBalls ]
            |> List.maxBy fst
            |> snd

        [ yield tr passing
          if pattern.Directness > 0.55 then
              yield tr TranslationKey.StyleDirect
          if pattern.CrossRate > 0.35 then
              yield tr TranslationKey.StyleCrosses ]

    let private column (title: string) (content: Element list) : Element =
        vstack [ gap 4f; widthFill ] (Label.overline title [ textColor _.Muted ] :: content)

    let private card
        (gs: GameState)
        (rivalId: ClubId)
        (vm: RivalCoachPresenter.RivalCoachVM)
        (dispatch: Msg -> unit)
        : Element =
        let record =
            match vm.RecordVs with
            | RivalCoachPresenter.FirstMeeting -> tr TranslationKey.HomeCoachFirstMeeting
            | RivalCoachPresenter.Meetings(played, won, drawn, lost) ->
                Localization.resolve
                    TranslationKey.HomeCoachRecordLine
                    [ "played", string played
                      "won", string won
                      "drawn", string drawn
                      "lost", string lost ]

        let seen: Element list =
            match memoryOfUser gs rivalId with
            | None -> []
            | Some memory ->
                let pattern = memory.Weighted

                let corridor =
                    [ pattern.CorridorLeft, TranslationKey.CorridorLeft
                      pattern.CorridorCenter, TranslationKey.CorridorCenter
                      pattern.CorridorRight, TranslationKey.CorridorRight ]
                    |> List.maxBy fst
                    |> snd

                [ column
                      (tr TranslationKey.RivalSeenTitle)
                      [ Ui.body
                            13f
                            Palette.textMain
                            (Localization.resolve
                                TranslationKey.RivalSeenBody
                                [ "count", string (max 1 (int (round memory.MatchesSeen)))
                                  "corridor", tr corridor ])
                            [ textWrap true; widthFill ]
                        hstack
                            [ gap 6f; wrap Wrap ]
                            [ for tag in styleTags pattern -> Badge.create Tone.Highlight (tag.ToUpperInvariant()) [] ] ] ]

        vstack
            [ widthFill
              gap 12f
              padding 18f
              background (fill Palette.bgSubtle)
              border (stroke Palette.border)
              cornerRadius 8f ]
            [ hstack
                  [ gap 8f; align Align.Center; widthFill ]
                  [ UiIcons.draw IconKind.Whistle 18f Palette.accent
                    Ui.bold 16f Palette.textMain vm.CoachName [ flex 1f; textMaxLines 1 ]
                    Badge.create Tone.Accent (vm.Archetype.ToUpperInvariant()) [] ]
              Ui.body 13f Palette.textSub vm.Behaviour [ textWrap true; widthFill ]
              autoGrid
                  170f
                  [ widthFill; gap 12f ]
                  [ column (tr TranslationKey.HomeCoachReading) [ Ui.stars vm.Stars ]
                    column (tr TranslationKey.HomeCoachRecord) [ Ui.body 13f Palette.textMain record [] ] ]
              column
                  (tr TranslationKey.HomeCoachPlan)
                  [ Ui.body 13f Palette.hot $"{vm.Formation} · {vm.PlanReason}" [ textWrap true; widthFill ] ]
              yield! seen
              label
                  (Palette.bodyBold 13f Palette.accent)
                  (tr TranslationKey.AdjustTactics)
                  [ cursor Fenix.Platform.Cursor.Hand
                    onClick (fun () -> dispatch (Navigate(Route.Tactics TacticsRoute.Overview))) ] ]

    /// The card for the user's next fixture, or nothing without a fixture or a coach to talk about.
    let forNextMatch (state: State) (gs: GameState) (dispatch: Msg -> unit) : Element option =
        match GameState.getUserNextFixture gs, coachFor state gs with
        | Some(_, fixture), Some vm ->
            let rivalId =
                if fixture.HomeClubId = gs.UserClubId then
                    fixture.AwayClubId
                else
                    fixture.HomeClubId

            Some(card gs rivalId vm dispatch)
        | _ -> None
