namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Views.Ui
open Fenix.Icons

module NewsView =

    let private tr key = Localization.resolve key []

    /// The day headings read as the career's language does, so they follow the Settings locale.
    let private culture = Localization.culture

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
        | NewsKind.FamilyDebut _
        | NewsKind.InjuryReturn _
        | NewsKind.ScoringRun _
        | NewsKind.Milestone _
        | NewsKind.Breakout _
        | NewsKind.ReturnsToHaunt _
        | NewsKind.RemembersManager _
        | NewsKind.SettlesScore _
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
                                    Badge.create
                                        Tone.Highlight
                                        ((tr TranslationKey.NewsMajorChip).ToUpperInvariant())
                                        []
                                Badge.color color ((tr category).ToUpperInvariant()) [] ]
                          label
                              (if isHeadline then
                                   Palette.bodyBold 20f Palette.textMain
                               else
                                   Palette.bodyBold 16f Palette.textMain)
                              headline
                              [ textWrap true ]
                          Ui.body 13f Palette.textMuted body [ textWrap true ] ] ] ]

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
                      yield
                          Label.overline
                              (day.ToString("dddd d MMMM", culture ()))
                              ([ textColor _.Dim ] @ [ paddingTop 14f ])

                      yield Ui.cards 460f [ for item in items -> card gs item ] ]

            Ui.scrollPage
                [ PageHeader.create
                      (tr TranslationKey.News)
                      (Some(tr TranslationKey.NewsSubtitle))
                      [ Button.toggle
                            (state.News.Filter = NewsMyClub)
                            (tr TranslationKey.NewsFilterClub)
                            [ onClick (fun () -> dispatch (NewsMsg(NewsMsg.SetNewsFilter NewsMyClub))) ]
                        Button.toggle
                            (state.News.Filter = NewsMyLeague)
                            (tr TranslationKey.NewsFilterLeague)
                            [ onClick (fun () -> dispatch (NewsMsg(NewsMsg.SetNewsFilter NewsMyLeague))) ]
                        Button.toggle
                            (state.News.Filter = NewsWorld)
                            (tr TranslationKey.NewsFilterWorld)
                            [ onClick (fun () -> dispatch (NewsMsg(NewsMsg.SetNewsFilter NewsWorld))) ]
                        Button.toggle
                            (state.News.Filter = NewsEverything)
                            (tr TranslationKey.NewsFilterAll)
                            [ onClick (fun () -> dispatch (NewsMsg(NewsMsg.SetNewsFilter NewsEverything))) ] ]
                      []
                  if days.IsEmpty then
                      EmptyState.create
                          (UiIcons.glyph IconKind.Speakerphone)
                          (tr TranslationKey.NewsEmptyTitle)
                          (tr TranslationKey.NewsEmptySub)
                          []
                  else
                      yield! sections ]
        | _ -> label (Palette.body 13f Palette.textSub) (tr TranslationKey.NoCareerLoaded) []
