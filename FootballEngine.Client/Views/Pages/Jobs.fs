namespace FootballEngine.Views

open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.World.Pulse
open FootballEngine.Views.Ui

/// The unemployed manager's home: who wants him, on what terms, and the career that brought him here.
module JobsView =

    let private tr key = Localization.resolve key []

    let private muted (text: string) : Element =
        Ui.body 13f Palette.textMuted text [ textWrap true ]

    let private offerCard (gs: GameState) (dispatch: Msg -> unit) (offer: JobOffer) : Element =
        let kit = ClubIdentity.kitOf gs offer.ClubId

        let league =
            match ClubIdentity.leagueStanding gs offer.ClubId with
            | Some(name, Some position) ->
                Localization.resolve TranslationKey.JobsLeaguePlace [ "position", string position; "name", name ]
            | Some(name, None) -> name
            | None -> ""

        let confidence =
            gs.Clubs
            |> Map.tryFind offer.ClubId
            |> Option.map _.BoardConfidence
            |> Option.defaultValue 0

        let daysLeft = max 0 (int (offer.Expires.Date - gs.CurrentDate.Date).TotalDays)

        let isNational =
            gs.Clubs
            |> Map.tryFind offer.ClubId
            |> Option.exists (fun club -> club.Kind <> ClubKind.Professional)

        Ui.card
            [ widthFill; padding 22f; gap 0f ]
            [ hstack
                  [ widthFill; gap 18f; align Align.Center ]
                  [ Ui.crest kit 56f
                    vstack
                        [ gap 4f; flex 1f ]
                        [ Ui.displayColor (Formatters.clubName gs offer.ClubId) 26.0 Palette.textMain []
                          if league <> "" then
                              label (Palette.body 13f Palette.textSub) league [ textMaxLines 1 ]
                          label
                              (Palette.bodyBold 14f Palette.textMain)
                              (Localization.resolve
                                  TranslationKey.JobsTerms
                                  [ "salary", Formatters.money offer.Salary; "years", string offer.ContractYears ])
                              []
                          muted (Localization.resolve TranslationKey.JobsBoardMood [ "value", string confidence ])
                          if isNational then
                              muted (tr TranslationKey.JobsNationalSquad)
                          label
                              (Palette.body 12f Palette.textDim)
                              (Localization.resolve TranslationKey.JobsExpires [ "days", string daysLeft ])
                              [] ]
                    vstack
                        [ gap 8f; shrink 0f ]
                        [ Ui.primaryButton (tr TranslationKey.JobsAccept) None (fun () ->
                              dispatch (CareerMsg(AcceptJobOffer offer.Id)))
                          Ui.secondaryButton (tr TranslationKey.JobsDecline) None (fun () ->
                              dispatch (CareerMsg(DeclineJobOffer offer.Id))) ] ] ]

    let private careerPanel (gs: GameState) : Element =
        let reputation =
            GameState.userManager gs |> Option.map _.Reputation |> Option.defaultValue 0

        Ui.card
            [ widthFill; padding 22f; gap 10f ]
            [ Ui.eyebrowColor (tr TranslationKey.JobsCareerTitle) Palette.textDim []
              label
                  (Palette.bodyBold 15f Palette.textMain)
                  (Localization.resolve TranslationKey.JobsReputation [ "value", string reputation ])
                  []
              for event in gs.CareerHistory |> List.truncate 8 do
                  let date, text = FootballEngine.Pages.Jobs.careerLine gs event

                  hstack
                      [ widthFill; gap 12f ]
                      [ label (Palette.body 13f Palette.textDim) (date.ToString "dd/MM/yyyy") [ width 86f ]
                        label (Palette.body 13f Palette.textSub) text [ textWrap true; flex 1f ] ] ]

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            let offers = JobMarket.activeOffers gs.CurrentDate gs

            let clubName =
                gs.Clubs
                |> Map.tryFind gs.UserClubId
                |> Option.map _.Name
                |> Option.defaultValue ""

            Ui.scrollPage
                [ Ui.pageHeader
                      (tr TranslationKey.JobsTitle)
                      (Some(Localization.resolve TranslationKey.JobsSubtitle [ "club", clubName ]))
                      None
                      []
                  Ui.eyebrowColor (tr TranslationKey.JobsOffersTitle) Palette.textDim []
                  if offers.IsEmpty then
                      Ui.card
                          [ widthFill; padding 22f; gap 6f ]
                          [ Ui.displayColor (tr TranslationKey.JobsNoOffersTitle) 22.0 Palette.textMain []
                            muted (tr TranslationKey.JobsNoOffersSub) ]
                  else
                      vstack [ widthFill; gap 12f ] [ for offer in offers -> offerCard gs dispatch offer ]
                  careerPanel gs ]
        | _ -> label (Palette.body 13f Palette.textSub) (tr TranslationKey.NoCareerLoaded) []
