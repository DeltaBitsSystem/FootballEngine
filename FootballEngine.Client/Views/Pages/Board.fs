namespace FootballEngine.Views

open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Render
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.World.Pulse
open FootballEngine.Views.Ui

module BoardView =

    let private tr key = Localization.resolve key []

    /// The colour a zone or band reads as. The thresholds come from `Pages.Board`, the rules shared with the tests.
    let private zoneColor (key: TranslationKey) : Color =
        match key with
        | TranslationKey.BoardZoneUltimatum -> Palette.danger
        | TranslationKey.BoardZoneWarning -> Palette.warning
        | _ -> Palette.success

    let private fansColor (key: TranslationKey) : Color =
        match key with
        | TranslationKey.FansBandFurious -> Palette.danger
        | TranslationKey.FansBandRestless -> Palette.warning
        | TranslationKey.FansBandEuphoric -> Palette.accent
        | _ -> Palette.success

    /// The board's own patience: the line and the verdict word the gauge shows.
    let private patienceKey (patience: int) : TranslationKey =
        if patience >= 65 then TranslationKey.BoardPatienceHigh
        elif patience <= 35 then TranslationKey.BoardPatienceLow
        else TranslationKey.BoardPatienceMid

    let private objectiveKey (objective: BoardObjective) : TranslationKey =
        match objective with
        | LeagueObjective Survival -> TranslationKey.ObjectiveSurvival
        | LeagueObjective MidTable -> TranslationKey.ObjectiveMidTable
        | LeagueObjective TopHalf -> TranslationKey.ObjectiveTopHalf
        | LeagueObjective TopFour -> TranslationKey.ObjectiveTopFour
        | LeagueObjective WinLeague -> TranslationKey.ObjectiveWinLeague
        | CupObjective WinDomesticCup -> TranslationKey.ObjectiveDomesticCup
        | CupObjective WinContinentalCup -> TranslationKey.ObjectiveContinentalCup
        | CupObjective WinChampionsLeague -> TranslationKey.ObjectiveChampionsLeague
        | BoardObjective.Promotion -> TranslationKey.ObjectivePromotion
        | BoardObjective.Relegation -> TranslationKey.ObjectiveRelegation

    let private gauge (title: TranslationKey) (value: int) (verdict: TranslationKey) (color: Color) : Element =
        Ui.card
            [ flex 1f; padding 22f; gap 10f ]
            [ Ui.eyebrowColor (tr title) Palette.textDim []
              hstack
                  [ gap 12f; align Align.Center ]
                  [ label (Palette.display 56f color) (string value) []
                    hstack [ alignSelf Align.Center ] [ Ui.badge ((tr verdict).ToUpperInvariant()) color ] ]
              Ui.progressBar (float32 value) 100f color [ widthFill; height 8f ] ]

    let private panel (title: string) (content: Element) : Element =
        Ui.card [ widthFill; padding 22f; gap 12f ] [ Ui.eyebrowColor title Palette.textDim []; content ]

    let private resultChip (outcome: MatchOutcomeTag) : Element =
        let letter, color =
            match outcome with
            | MatchOutcomeTag.Won -> tr TranslationKey.ResultLetterWin, Palette.success
            | MatchOutcomeTag.Drawn -> tr TranslationKey.ResultLetterDraw, Palette.warning
            | MatchOutcomeTag.Lost -> tr TranslationKey.ResultLetterLoss, Palette.danger

        hstack
            [ width 34f
              height 34f
              cornerRadius 6f
              align Align.Center
              justify Justify.Center
              background (fill (color.WithOpacity 0.2f))
              border (stroke (color.WithOpacity 0.53f)) ]
            [ label (Palette.bodyBold 14f color) letter [ textAlign TextAlign.Center ] ]

    let private muted (text: string) : Element = Ui.body 14f Palette.textMuted text []

    /// Pressure news about the user's club, newest first.
    let pressureNews (gs: GameState) : NewsItem list =
        gs.News
        |> List.filter (fun item ->
            item.Scope = NewsScope.UserClub
            && match item.Kind with
               | NewsKind.BoardUnrest(club, _)
               | NewsKind.FinancialCrisis club
               | NewsKind.Administration club
               | NewsKind.Takeover club
               | NewsKind.FansMood(club, _)
               | NewsKind.ManagerSacked(club, _, _) -> club = gs.UserClubId
               | _ -> false)
        |> List.truncate 5

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            match gs.Clubs |> Map.tryFind gs.UserClubId with
            | None -> label (Palette.body 13f Palette.textSub) (tr TranslationKey.NoCareerLoaded) []
            | Some club ->
                // The career's own rules, so the gauge never disagrees with the sacking logic of this save.
                let world =
                    (FootballEngine.Core.Match.WeightMergeSettings.mergeWithOverridesSave (Some state.SaveSettings))
                        .World

                let ultimatum = Pressure.ultimatumLine world.Engine.Board world.Pulse club

                let confidenceKey, _ =
                    FootballEngine.Pages.Board.zoneFor world.Pulse ultimatum club.BoardConfidence

                let fansKey, _ = FootballEngine.Pages.Board.fansBand world.Pulse club.FansMood
                let recent = club.RecentResults |> List.truncate 8
                let news = pressureNews gs

                Ui.scrollPage
                    [ Ui.pageHeader (tr TranslationKey.Board) (Some(tr TranslationKey.BoardSubtitle)) None []
                      hstack
                          [ widthFill; gap 12f ]
                          [ gauge
                                TranslationKey.BoardConfidenceTitle
                                club.BoardConfidence
                                confidenceKey
                                (zoneColor confidenceKey)
                            gauge TranslationKey.BoardFansTitle club.FansMood fansKey (fansColor fansKey) ]
                      panel
                          (tr TranslationKey.BoardObjectiveTitle)
                          (vstack
                              [ gap 6f ]
                              [ label (Palette.bodyBold 20f Palette.textMain) (tr (objectiveKey club.BoardObjective)) []
                                if club.ObjectiveExpectedRank > 0 then
                                    muted (
                                        Localization.resolve
                                            TranslationKey.BoardExpectedFinish
                                            [ "rank", string club.ObjectiveExpectedRank ]
                                    )
                                muted (
                                    tr TranslationKey.BoardPatienceTitle
                                    + ": "
                                    + tr (patienceKey club.Board.Patience)
                                ) ])
                      panel
                          (tr TranslationKey.BoardRecentForm)
                          (if recent.IsEmpty then
                               muted (tr TranslationKey.BoardNoResults)
                           else
                               hstack [ gap 8f; wrap Wrap ] (recent |> List.map resultChip))
                      panel
                          (tr TranslationKey.BoardPressureNews)
                          (if news.IsEmpty then
                               muted (tr TranslationKey.BoardNoPressure)
                           else
                               vstack [ widthFill; gap 8f ] (news |> List.map (fun item -> NewsView.card gs item)))
                      yield! ClubHistoryView.sections dispatch gs ]
        | _ -> label (Palette.body 13f Palette.textSub) (tr TranslationKey.NoCareerLoaded) []
