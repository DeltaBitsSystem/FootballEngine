namespace FootballEngine.Views

open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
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
        Card.create
            [ flex 1f; padding 22f; gap 10f ]
            [ Label.overline (tr title) [ textColor _.Dim ]
              hstack
                  [ gap 12f; align Align.Center ]
                  [ Label.display (string value) [ fontSize 56f; foreground color ]
                    hstack [ alignSelf Align.Center ] [ Badge.color color ((tr verdict).ToUpperInvariant()) [] ] ]
              Ui.progressBar (float32 value) 100f color [ widthFill; height 8f ] ]

    /// Pressure news about the user's club, newest first. Only the latest fan-mood and board-unrest updates are kept
    /// so contradictory or superseded pressure cards never appear side by side.
    let pressureNews (gs: GameState) : NewsItem list =
        let mutable seenFansMood = false
        let mutable seenBoardUnrest = false

        gs.News
        |> List.filter (fun item ->
            item.Scope = NewsScope.UserClub
            && match item.Kind with
               | NewsKind.FinancialCrisis club
               | NewsKind.Administration club
               | NewsKind.Takeover club
               | NewsKind.ManagerSacked(club, _, _) -> club = gs.UserClubId
               | NewsKind.BoardUnrest(club, _) when club = gs.UserClubId ->
                   if seenBoardUnrest then
                       false
                   else
                       seenBoardUnrest <- true
                       true
               | NewsKind.FansMood(club, _) when club = gs.UserClubId ->
                   if seenFansMood then
                       false
                   else
                       seenFansMood <- true
                       true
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
                    (FootballEngine.Core.Match.CareerBalance.forSave (Some state.SaveSettings)).World

                let ultimatum = Pressure.ultimatumLine world.Engine.Board world.Pulse club

                let confidenceKey, _ =
                    FootballEngine.Pages.Board.zoneFor world.Pulse ultimatum club.BoardConfidence

                let fansKey, _ = FootballEngine.Pages.Board.fansBand world.Pulse club.FansMood
                let recent = club.RecentResults |> List.truncate 8
                let news = pressureNews gs

                // A federation judges by results alone: it sets no league target and owns no ground.
                let national = Club.isNationalTeam club

                Ui.scrollPage
                    [ PageHeader.create (tr TranslationKey.Board) (Some(tr TranslationKey.BoardSubtitle)) [] []
                      hstack
                          [ widthFill; gap 12f ]
                          [ gauge
                                TranslationKey.BoardConfidenceTitle
                                club.BoardConfidence
                                confidenceKey
                                (zoneColor confidenceKey)
                            gauge TranslationKey.BoardFansTitle club.FansMood fansKey (fansColor fansKey) ]
                      Ui.cards
                          230f
                          [ if not national then
                                Panel.create
                                    (tr TranslationKey.BoardObjectiveTitle)
                                    [ padding 22f ]
                                    [ vstack
                                          [ gap 6f ]
                                          [ label
                                                (Palette.bodyBold 20f Palette.textMain)
                                                (tr (objectiveKey club.BoardObjective))
                                                []
                                            if club.ObjectiveExpectedRank > 0 then
                                                Label.muted
                                                    (Localization.resolve
                                                        TranslationKey.BoardExpectedFinish
                                                        [ "rank", string club.ObjectiveExpectedRank ])
                                                    [ textWrap true; widthFill ]
                                            Label.muted
                                                (tr TranslationKey.BoardPatienceTitle
                                                 + ": "
                                                 + tr (patienceKey club.Board.Patience))
                                                [] ] ]
                            Panel.create
                                (tr TranslationKey.BoardRecentForm)
                                [ padding 22f ]
                                [ if recent.IsEmpty then
                                      Label.muted (tr TranslationKey.BoardNoResults) []
                                  else
                                      hstack
                                          [ gap 8f; wrap Wrap ]
                                          (recent |> List.map (fun outcome -> Ui.resultChip outcome 34f)) ]
                            if news.IsEmpty then
                                Panel.create
                                    (tr TranslationKey.BoardPressureNews)
                                    [ padding 22f ]
                                    [ Label.muted (tr TranslationKey.BoardNoPressure) [ textWrap true ] ] ]
                      if not news.IsEmpty then
                          Panel.create
                              (tr TranslationKey.BoardPressureNews)
                              [ padding 22f ]
                              [ Ui.cards 460f (news |> List.map (NewsView.card gs)) ]
                      if not national then
                          yield! StadiumView.sections world.Engine state.StadiumWork dispatch gs club
                      yield! ClubHistoryView.sections dispatch gs ]
        | _ -> label (Palette.body 13f Palette.textSub) (tr TranslationKey.NoCareerLoaded) []
