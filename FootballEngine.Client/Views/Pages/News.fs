namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Views.Ui

module NewsView =

    let private tr key = Localization.resolve key []

    /// The day headings read as the career's language does, so they follow the Settings locale.
    let private culture () =
        System.Globalization.CultureInfo.GetCultureInfo(
            if Localization.active () = Locale.Es then
                "es-AR"
            else
                "en-GB"
        )

    let private kindChip (kind: NewsKind) : TranslationKey * Color =
        match kind with
        | NewsKind.BigWin _
        | NewsKind.Upset _
        | NewsKind.Streak _
        | NewsKind.NewLeader _
        | NewsKind.Clasico _ -> TranslationKey.CategoryMatch, Palette.accentAlt
        | NewsKind.BoardUnrest _
        | NewsKind.CoachPoached _
        | NewsKind.FinancialCrisis _
        | NewsKind.ManagerSacked _
        | NewsKind.ManagerAppointed _
        | NewsKind.FansMood _
        | NewsKind.Administration _
        | NewsKind.FinanceAlert _
        | NewsKind.WageCapImposed _
        | NewsKind.RegistrationEmbargoed _
        | NewsKind.ControlsLifted _
        | NewsKind.Takeover _ -> TranslationKey.CategoryBoard, Palette.warning
        | NewsKind.TransferDone _
        | NewsKind.ReleaseClausePaid _
        | NewsKind.PreContractMove _
        | NewsKind.Homecoming _
        | NewsKind.Rumour _
        | NewsKind.Outbid _
        | NewsKind.Released _
        | NewsKind.LeftOnFree _
        | NewsKind.WindowOpened _
        | NewsKind.DeadlineSummary _
        | NewsKind.TransferRequest _
        | NewsKind.ContractRunningOut _ -> TranslationKey.CategoryTransfer, Palette.success
        | NewsKind.HatTrick _
        | NewsKind.CallUp _
        | NewsKind.FirstCap _
        | NewsKind.HiddenGem _
        | NewsKind.InjuryReturn _
        | NewsKind.ScoringRun _
        | NewsKind.Milestone _
        | NewsKind.Breakout _
        | NewsKind.ReturnsToHaunt _
        | NewsKind.Retirement _ -> TranslationKey.NewsChipPlayer, Palette.accent
        | NewsKind.ClubRising _
        | NewsKind.FallingGiant _
        | NewsKind.Award _
        | NewsKind.Promotion _
        | NewsKind.Relegation _
        | NewsKind.MatchdayPreview _
        | NewsKind.RoundReview _
        | NewsKind.TableWatch _
        | NewsKind.OpponentFocus _
        | NewsKind.RivalryBorn _
        | NewsKind.PlayerOfMonth _
        | NewsKind.ManagerOfMonth _ -> TranslationKey.CategoryMatch, Palette.accentAlt
        | NewsKind.Champion _
        | NewsKind.SeasonPreview _
        | NewsKind.LeagueFinale _ -> TranslationKey.NewsChipSeason, Palette.hot

    /// One story of the feed. The headline item gets the accent edge and a lifted background, as in the original.
    let card (gs: GameState) (item: NewsItem) : Element =
        let headline, body = NewsText.render gs item
        let isHeadline = item.Importance = NewsImportance.Headline
        let category, color = kindChip item.Kind
        let clubs = item.Clubs |> List.truncate 2

        hstack
            [ widthFill
              cornerRadius 10f
              overflow Overflow.Hidden
              background (fill (if isHeadline then Palette.bgCardHover else Palette.bgCard))
              border (stroke Palette.border) ]
            [ hstack
                  [ width 3f
                    shrink 0f
                    background (fill (if isHeadline then Palette.accent else Color.Transparent)) ]
                  []
              hstack
                  [ widthFill; gap 16f; padding 16f; align Align.Center ]
                  [ hstack
                        [ gap 6f; shrink 0f ]
                        [ for clubId in clubs do
                              Ui.crest (ClubIdentity.kitOf gs clubId) 40f ]
                    vstack
                        [ gap 6f; flex 1f ]
                        [ hstack
                              [ gap 6f; align Align.Center ]
                              [ if item.Importance >= NewsImportance.Major then
                                    Ui.badge ((tr TranslationKey.NewsMajorChip).ToUpperInvariant()) Palette.hot
                                Ui.badge ((tr category).ToUpperInvariant()) color ]
                          label
                              (if isHeadline then
                                   Palette.bodyBold 20f Palette.textMain
                               else
                                   Palette.bodyBold 16f Palette.textMain)
                              headline
                              [ textWrap true ]
                          Ui.body 13f Palette.textMuted body [ textWrap true ] ] ] ]

    let private filterButton (state: State) (dispatch: Msg -> unit) (filter: NewsFilter) (labelKey: TranslationKey) =
        let action () =
            dispatch (NewsMsg(NewsMsg.SetNewsFilter filter))

        if state.News.Filter = filter then
            Ui.primaryButton (tr labelKey) None action
        else
            Ui.secondaryButton (tr labelKey) None action

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            let days =
                gs.News
                |> FootballEngine.Pages.News.visible state.News.Filter
                |> List.truncate 120
                |> FootballEngine.Pages.News.byDay

            let sections =
                [ for day, items in days do
                      yield Ui.eyebrowColor (day.ToString("dddd d MMMM", culture ())) Palette.textDim [ paddingTop 14f ]

                      yield vstack [ widthFill; gap 8f ] [ for item in items -> card gs item ] ]

            Ui.scrollPage
                [ Ui.pageHeader
                      (tr TranslationKey.News)
                      (Some(tr TranslationKey.NewsSubtitle))
                      None
                      [ filterButton state dispatch NewsMyClub TranslationKey.NewsFilterClub
                        filterButton state dispatch NewsMyLeague TranslationKey.NewsFilterLeague
                        filterButton state dispatch NewsWorld TranslationKey.NewsFilterWorld
                        filterButton state dispatch NewsEverything TranslationKey.NewsFilterAll ]
                  if days.IsEmpty then
                      Ui.emptyState
                          IconKind.Bullhorn
                          (tr TranslationKey.NewsEmptyTitle)
                          (tr TranslationKey.NewsEmptySub)
                  else
                      yield! sections ]
        | _ -> label (Palette.body 13f Palette.textSub) (tr TranslationKey.NoCareerLoaded) []
