namespace FootballEngine.Views

open System
open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open FootballEngine
open FootballEngine.Routing
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Domain.TransferNegotiation
open FootballEngine.Views.Ui
open FootballEngine.World.Supervisors
open Fenix.Icons

module TransfersView =

    // The market list pages through a fixed window; the engine returns the whole filtered list.
    let private pageSize = 100

    let private tr (key: TranslationKey) : string = Localization.resolve key []

    let private trWith (key: TranslationKey) (parameters: (string * string) list) : string =
        Localization.resolve key parameters

    let private upper (text: string) : string = text.ToUpperInvariant()

    let private positionFilterKey (filter: TransferFilter) : TranslationKey =
        match filter with
        | AllPositions -> TranslationKey.TransferFilterAll
        | Goalkeepers -> TranslationKey.TransferFilterGk
        | Defenders -> TranslationKey.TransferFilterDef
        | Midfielders -> TranslationKey.TransferFilterMid
        | Attackers -> TranslationKey.TransferFilterAtt
        | FreeAgents -> TranslationKey.TransferFilterFree

    let private tabKey (tab: TransferTab) : TranslationKey =
        match tab with
        | MarketSearch -> TranslationKey.Market
        | MyWatchlist -> TranslationKey.TransferTabWatchlist
        | IncomingOffers -> TranslationKey.TransferTabIncoming
        | OutgoingOffers -> TranslationKey.TransferTabOutgoing
        | TransferHistory -> TranslationKey.TransferTabHistory

    let private tabIcon (tab: TransferTab) : IconKind =
        match tab with
        | MarketSearch -> IconKind.Search
        | MyWatchlist -> IconKind.StarFilled
        | IncomingOffers -> IconKind.Plus
        | OutgoingOffers -> IconKind.ArrowsExchange
        | TransferHistory -> IconKind.FileText

    // Mirrors the colours Ui.positionBadge uses, so the panel and the badge agree.
    let private positionColor (position: Position) : Color =
        match position with
        | GK -> Palette.warning
        | DC
        | DL
        | DR
        | WBL
        | WBR -> Palette.accentAlt
        | DM
        | MC
        | ML
        | MR -> Palette.success
        | AMC
        | AML
        | AMR
        | ST -> Palette.hot

    let private levelColor (level: int) : Color =
        if level >= 140 then Palette.accent
        elif level >= 110 then Palette.accentAlt
        elif level >= 85 then Palette.warning
        else Palette.textMuted

    let private marketTracks =
        [ Dim.Px 36f
          Dim.Fr 2.1f
          Dim.Px 50f
          Dim.Fr 0.5f
          Dim.Fr 1.2f
          Dim.Fr 1.2f
          Dim.Fr 0.7f
          Dim.Fr 0.9f
          Dim.Fr 1f
          Dim.Px 28f ]

    let private listHeader () : Element =
        Ui.tableHeader
            marketTracks
            [ ""
              tr TranslationKey.ColPlayer
              tr TranslationKey.TransferColPos
              tr TranslationKey.SortByAge
              tr TranslationKey.PlayerLevel
              tr TranslationKey.ColumnPotential
              tr TranslationKey.ColumnUntil
              tr TranslationKey.ColumnWage
              tr TranslationKey.ColValue
              "" ]

    let private iconButton
        (kind: IconKind)
        (size: float32)
        (color: Color)
        (tooltipText: string)
        (action: unit -> unit)
        : Element =
        Button.icon tooltipText (UiIcons.glyph kind) [ width size; height size; foreground color; onClick action ]

    /// One market row. The watch star stops at its own click in Fenix, so selecting a row
    /// stays the only action on the rest of the row.
    let private playerRow
        (gs: GameState)
        (sight: PlayerSight)
        (clubName: string)
        (isSelected: bool)
        (isWatched: bool)
        (onSelect: unit -> unit)
        (onWatch: unit -> unit)
        : Element =
        let p = sight.Player
        let contract = Player.contractOf p

        let cell (text: string) =
            label (Palette.mono 12f Palette.textSub) text [ textMaxLines 1 ]

        let rowH = if Palette.isCompact () then 44f else 56f
        let portraitSize = if Palette.isCompact () then 34f else 42f

        Ui.tableRow
            marketTracks
            [ height rowH
              cursor Fenix.Platform.Cursor.Hand
              background (
                  fill (
                      if isSelected then
                          Palette.accent.WithOpacity(if Palette.isDark () then 0.14f else 0.10f)
                      else
                          Color.Transparent
                  )
              )
              onClick onSelect ]
            [ Ui.portrait gs p portraitSize
              vstack
                  [ gap 2f ]
                  [ label (Palette.bodyBold 13f Palette.textMain) p.Name [ textMaxLines 1 ]
                    label (Palette.body 11f Palette.textMuted) clubName [ textMaxLines 1 ] ]
              hstack [] [ Ui.positionBadge p.Position ]
              cell (string (Player.age gs.CurrentDate p))
              vstack
                  [ gap 4f ]
                  [ label (Palette.monoBold 12.5f Palette.textMain) (PlayerEye.range sight.Skill) [ textMaxLines 1 ]
                    Ui.rangeBar
                        sight.Skill
                        Player.maxSkill
                        (levelColor (PlayerSight.middle sight.Skill))
                        [ widthFill; height 4f ] ]
              cell (PlayerEye.potential sight)
              cell (
                  contract
                  |> Option.map (_.ExpiryYear >> ContractEnd.year >> string)
                  |> Option.defaultValue "—"
              )
              cell (contract |> Option.map (_.Salary >> Formatters.money) |> Option.defaultValue "—")
              cell (PlayerEye.worth sight)
              iconButton
                  IconKind.StarFilled
                  16f
                  (if isWatched then Palette.warning else Palette.textMuted)
                  (tr TranslationKey.TransferTabWatchlist)
                  onWatch ]

    let private statBar (name: string) (value: int * int) (color: Color) : Element =
        hstack
            [ widthFill; gap 8f; align Align.Center; paddingVertical 3f ]
            [ label (Palette.body 11f Palette.textMuted) name [ width 100f; shrink 0f; textMaxLines 1 ]
              Ui.rangeBar value 20 color [ flex 1f; height 6f ]
              label
                  (Palette.bodyBold 11f Palette.textMain)
                  (PlayerEye.range value)
                  [ width 48f; shrink 0f; textAlign TextAlign.Right ] ]

    let private statGroup (title: string) (stats: (string * (int * int)) list) (color: Color) : Element =
        vstack
            [ widthFill; gap 4f; paddingBottom 14f ]
            [ Label.overline title ([ textColor _.Muted ] @ [ paddingBottom 4f ])
              for name, value in stats do
                  statBar name value color ]

    let private infoRow (labelText: string) (value: string) (valueColor: Color) : Element =
        hstack
            [ widthFill; align Align.Center; paddingVertical 4f ]
            [ label (Palette.body 12f Palette.textMuted) labelText []
              hstack [ flex 1f ] []
              label (Palette.bodyBold 12f valueColor) value [] ]

    let private statusBanner (level: Tone) (kind: IconKind) (text: string) : Element =
        Banner.create level (UiIcons.glyph kind) text "" []

    let private actionRow (left: Element) (right: Element) : Element =
        hstack [ widthFill; gap 8f; align Align.Center; paddingVertical 8f ] [ left; hstack [ flex 1f ] []; right ]

    let private es' (es: string) (en: string) =
        if Localization.active () = Locale.Es then es else en

    let private engine = WorldEngineConfig.defaults

    /// The other clubs bidding for the same player, best bid first, and the day the seller answers them all.
    let private rivalsPanel (gs: GameState) (neg: Negotiation) (fee: Money) (dispatch: Msg -> unit) : Element list =
        let rivals =
            gs.PendingNegotiations.Values
            |> Seq.choose (fun n ->
                match n.Stage with
                | NegotiationStage.OfferMade bid when n.PlayerId = neg.PlayerId && n.Id <> neg.Id ->
                    Some(n.BuyerClubId, bid)
                | _ -> None)
            |> Seq.sortBy (fun (club, bid) -> -bid, club)
            |> List.ofSeq

        [ match neg.BidsClose with
          | Some day -> infoRow (es' "El club contesta" "The club answers") (Formatters.dayDate day) Palette.textMain
          | None -> ()
          match rivals with
          | [] -> ()
          | (_, best) :: _ ->
              Label.overline (es' "También lo quieren" "They want him too") [ textColor _.Muted; paddingTop 6f ]

              for club, bid in rivals do
                  hstack
                      [ widthFill; gap 8f; align Align.Center ]
                      [ Ui.clubLink
                            (Formatters.clubName gs club)
                            club
                            (Palette.body 13f Palette.textSub)
                            dispatch
                            [ flex 1f ]
                        Ui.bold 13f (if bid >= fee then Palette.warning else Palette.textMain) (Formatters.money bid) [] ]

              if best >= fee then
                  // The same step the other clubs raise by.
                  let raised =
                      Money.ofDecimal (Math.Round(Money.toDecimal best * (1m + decimal engine.Market.BidRaiseStep), 2))

                  Button.primary
                      (es' $"Subir a {Formatters.money raised}" $"Raise to {Formatters.money raised}")
                      [ widthFill
                        onClick (fun () -> dispatch (TransferMsg(CounterOffer(neg.Id, raised, None)))) ] ]

    /// How many more times the other side will listen, once it has said no.
    let private patienceLine (neg: Negotiation) : Element =
        let text =
            match engine.Market.TalksPatience - neg.Refusals with
            | left when left <= 0 -> es' "Se cansaron: no escuchan más ofertas." "They have had enough: no more offers."
            | 1 -> es' "Escuchan una oferta más." "They will hear one more offer."
            | left -> es' $"Escuchan {left} ofertas más." $"They will hear {left} more offers."

        Ui.body 12.5f Palette.textMuted text [ textWrap true; widthFill ]

    let private negotiationPanel
        (gs: GameState)
        (sight: PlayerSight)
        (buyer: Club)
        (neg: Negotiation)
        (dispatch: Msg -> unit)
        : Element =
        let p = sight.Player

        let stepContent: Element list =
            match neg.Stage with
            | NegotiationStage.OfferMade fee ->
                let canAffordIt = canAfford buyer fee (PlayerEye.wage buyer sight)

                [ infoRow (tr TranslationKey.TransferOfferedFee) (Formatters.money fee) Palette.accent
                  infoRow (tr TranslationKey.TransferMarketValue) (PlayerEye.worth sight) Palette.textSub
                  infoRow
                      (tr TranslationKey.TransferCapacity)
                      (Formatters.money (Finance.availableForTransfers buyer.Finance))
                      Palette.accent
                  Divider.horizontal []
                  if not canAffordIt then
                      statusBanner Tone.Danger IconKind.AlertTriangle (tr TranslationKey.TransferInsufficientBudget)
                  statusBanner Tone.Warning IconKind.Hourglass (tr TranslationKey.TransferWaitingClub)
                  yield! rivalsPanel gs neg fee dispatch
                  actionRow
                      (Button.ghost
                          (tr TranslationKey.TransferWithdraw)
                          [ onClick (fun () -> dispatch (TransferMsg(WithdrawOffer neg.Id))) ])
                      (hstack [] []) ]

            | NegotiationStage.RejectedByClub(fee, reason) ->
                // No fee buys a player his club cannot spare, so there is nothing to raise.
                let canRaise = Transfers.listens engine.Market neg && reason <> ClubRefusal.NeedsHim

                [ statusBanner Tone.Danger IconKind.AlertCircleFilled (MarketText.clubRefusal gs reason)
                  infoRow (tr TranslationKey.TransferYourFee) (Formatters.money fee) Palette.textSub
                  infoRow (tr TranslationKey.TransferMarketValue) (PlayerEye.worth sight) Palette.textSub
                  if reason <> ClubRefusal.NeedsHim then
                      patienceLine neg
                  actionRow
                      (Button.ghost
                          (tr TranslationKey.TransferGiveUp)
                          [ onClick (fun () -> dispatch (TransferMsg(ClearNegotiation neg.Id))) ])
                      (if canRaise then
                           let higher = max fee (PlayerSight.worth sight) * 1.15m

                           Button.create
                               ButtonVariant.Primary
                               (Ui.buttonIcon (Some IconKind.Plus))
                               (es' $"Ofrecer {Formatters.money higher}" $"Offer {Formatters.money higher}")
                               [ onClick (fun () -> dispatch (TransferMsg(CounterOffer(neg.Id, higher, None)))) ]
                       else
                           hstack [] []) ]

            | NegotiationStage.CounterReceived(fee, counter) ->
                [ statusBanner
                      Tone.Info
                      IconKind.InfoCircle
                      (trWith TranslationKey.TransferCounterMade [ "amount", Formatters.money counter ])
                  infoRow (tr TranslationKey.TransferYourFee) (Formatters.money fee) Palette.textSub
                  infoRow (tr TranslationKey.TransferCounter) (Formatters.money counter) Palette.accentAlt
                  actionRow
                      (Button.ghost
                          (tr TranslationKey.TransferReject)
                          [ onClick (fun () -> dispatch (TransferMsg(ClearNegotiation neg.Id))) ])
                      (Button.create
                          ButtonVariant.Primary
                          (Ui.buttonIcon (Some IconKind.CircleCheckFilled))
                          (tr TranslationKey.TransferAcceptCounter)
                          [ onClick (fun () -> dispatch (TransferMsg(CounterOffer(neg.Id, counter, None)))) ]) ]

            | NegotiationStage.AwaitingPlayerResponse(fee, salary) ->
                let currentSalary =
                    Player.contractOf p |> Option.map _.Salary |> Option.defaultValue 0m<eur>

                [ statusBanner Tone.Warning IconKind.Hourglass (tr TranslationKey.TransferWaitingPlayer)
                  infoRow (tr TranslationKey.TransferFeeLabel) (Formatters.money fee) Palette.accent
                  infoRow (tr TranslationKey.TransferSalary) (Formatters.salary salary) Palette.textSub
                  infoRow
                      (tr TranslationKey.TransferPlayerCurrentSalary)
                      (Formatters.salary currentSalary)
                      Palette.textMuted ]

            | NegotiationStage.RejectedByPlayer(fee, salary, reason) ->
                // What he said he needs, or a fifth more when the wage was not what held him back.
                let better =
                    match reason with
                    | PlayerRefusal.WageBelow floor -> Some(max floor salary)
                    | PlayerRefusal.PrefersToStay _ -> Some(salary * 1.2m)
                    | PlayerRefusal.KeptByHisClub -> None
                    |> Option.filter (fun _ -> Transfers.listens engine.Market neg)

                [ statusBanner Tone.Danger IconKind.AlertCircleFilled (MarketText.playerRefusal reason)
                  infoRow (tr TranslationKey.TransferFeeLabel) (Formatters.money fee) Palette.textSub
                  infoRow (tr TranslationKey.TransferSalaryOffered) (Formatters.salary salary) Palette.danger
                  if reason <> PlayerRefusal.KeptByHisClub then
                      patienceLine neg
                  actionRow
                      (Button.ghost
                          (tr TranslationKey.TransferAbandon)
                          [ onClick (fun () -> dispatch (TransferMsg(ClearNegotiation neg.Id))) ])
                      (match better with
                       | Some wage ->
                           Button.create
                               ButtonVariant.Primary
                               (Ui.buttonIcon (Some IconKind.Plus))
                               (es' $"Ofrecer {Formatters.salary wage}" $"Offer {Formatters.salary wage}")
                               [ onClick (fun () -> dispatch (TransferMsg(CounterOffer(neg.Id, fee, Some wage)))) ]
                       | None -> hstack [] []) ]

            | NegotiationStage.Agreed(fee, salary, years) ->
                [ statusBanner Tone.Success IconKind.CircleCheckFilled (tr TranslationKey.TransferAgreed)
                  infoRow (tr TranslationKey.TransferFeeLabel) (Formatters.money fee) Palette.accent
                  infoRow (tr TranslationKey.TransferSalary) (Formatters.salary salary) Palette.textSub
                  infoRow
                      (tr TranslationKey.TransferContract)
                      (trWith TranslationKey.TransferUntil [ "until", string (ContractEnd.year (gs.Season + years)) ])
                      Palette.textSub ]

            | NegotiationStage.Collapsed reason ->
                [ statusBanner
                      Tone.Danger
                      IconKind.AlertCircleFilled
                      (trWith TranslationKey.TransferCollapsed [ "reason", MarketText.collapse reason ])
                  actionRow
                      (hstack [] [])
                      (Button.create
                          ButtonVariant.Primary
                          (Ui.buttonIcon (Some IconKind.X))
                          (tr TranslationKey.TransferDismiss)
                          [ onClick (fun () -> dispatch (TransferMsg(ClearNegotiation neg.Id))) ]) ]

            | NegotiationStage.Approaching ->
                [ statusBanner Tone.Warning IconKind.Hourglass (tr TranslationKey.TransferPreparing) ]

        Card.create
            [ widthFill; padding 16f; gap 10f ]
            [ hstack
                  [ gap 8f; align Align.Center ]
                  [ UiIcons.draw IconKind.ArrowsExchange 18f Palette.accent
                    label (Palette.bodyBold 13f Palette.textMain) (tr TranslationKey.TransferNegotiationTitle) [] ]
              vstack [ widthFill; gap 12f ] stepContent ]

    let private pendingOfferPanel (draft: PendingOffer) (dispatch: Msg -> unit) : Element =
        Card.create
            [ widthFill; padding 16f; gap 10f ]
            [ label (Palette.bodyBold 13f Palette.textMain) (tr TranslationKey.TransferReviewTitle) []
              label (Palette.body 12f Palette.textMuted) (tr TranslationKey.TransferReviewSub) [ textWrap true ]
              infoRow (tr TranslationKey.TransferFeeLabel) (Formatters.money draft.Fee) Palette.accent
              infoRow (tr TranslationKey.TransferSalary) (Formatters.salary draft.Salary) Palette.textSub
              actionRow
                  (hstack [] [])
                  (Button.create
                      ButtonVariant.Primary
                      (Ui.buttonIcon (Some IconKind.CircleCheckFilled))
                      (tr TranslationKey.TransferSendOffer)
                      [ onClick (fun () -> dispatch (TransferMsg TransferMsg.SubmitOffer)) ]) ]

    let private playerDetail
        (sight: PlayerSight)
        (clubName: string)
        (isWatched: bool)
        (gs: GameState)
        (activeNeg: Negotiation option)
        (pendingOffer: PendingOffer option)
        (dispatch: Msg -> unit)
        : Element =
        let p = sight.Player
        let buyer = gs.Clubs[gs.UserClubId]
        let posColor = positionColor p.Position

        // A player without a club has no wage to show, but the one he would sign for is known.
        let salary =
            match Player.contractOf p with
            | Some contract -> Formatters.salary contract.Salary
            | None ->
                match PlayerEye.freeAgent gs p with
                | Ok terms -> Formatters.salary terms.Salary
                | Error _ -> "—"

        let header =
            vstack
                [ widthFill
                  gap 10f
                  padding 14f
                  paddingBottom 12f
                  background (fill Palette.bgCard)
                  borderBottom (stroke Palette.border) ]
                [ hstack
                      [ widthFill; gap 12f; align Align.Center ]
                      [ Ui.portrait gs p 60f
                        vstack
                            [ flex 1f; gap 4f ]
                            [ Ui.playerLink p.Name p.Id (Palette.display 15f Palette.textMain) dispatch []
                              hstack
                                  [ gap 8f; align Align.Center ]
                                  [ Badge.color posColor ((string p.Position).ToUpperInvariant()) []
                                    match Player.clubOf p with
                                    | Some cid ->
                                        Ui.clubLink clubName cid (Palette.body 11f Palette.textMuted) dispatch []
                                    | None -> label (Palette.body 11f Palette.textMuted) clubName [ textMaxLines 1 ] ] ] ]
                  autoGrid
                      140f
                      [ widthFill; gap 10f ]
                      [ for title, value, tone in
                            [ tr TranslationKey.PlayerLevel, PlayerEye.range sight.Skill, Tone.Accent
                              tr TranslationKey.ColumnPotential, PlayerEye.potential sight, Tone.Neutral
                              tr TranslationKey.ColValue, PlayerEye.worth sight, Tone.Neutral
                              tr TranslationKey.ColWage, salary, Tone.Neutral ] ->
                            Stat.view
                                { Stat.spec title value with
                                    Tone = tone
                                    ValueSize = Some 16f }
                                [] ]
                  Ui.body 11.5f Palette.textMuted (PlayerEye.source sight) [ textWrap true; widthFill ] ]

        let watchButton =
            Button.create
                ButtonVariant.Secondary
                (Ui.buttonIcon (Some IconKind.StarFilled))
                (if isWatched then
                     tr TranslationKey.TransferOnWatchlist
                 else
                     tr TranslationKey.TransferAddWatchlist)
                [ onClick (fun () -> dispatch (TransferMsg(TransferMsg.ToggleShortlist p.Id))) ]

        let scoutButton =
            Button.create
                ButtonVariant.Secondary
                (Ui.buttonIcon (Some IconKind.Binoculars))
                (tr TranslationKey.SightScout)
                [ onClick (fun () -> dispatch (TransferMsg(ScoutPlayer p.Id))) ]

        let offerButton =
            Button.create
                ButtonVariant.Primary
                (Ui.buttonIcon (Some IconKind.ArrowsExchange))
                (tr TranslationKey.TransferMakeOffer)
                [ onClick (fun () ->
                      dispatch (
                          TransferMsg(TransferMsg.MakeOffer(p.Id, PlayerSight.worth sight, PlayerEye.wage buyer sight))
                      )) ]

        let freeAgentOffer =
            match PlayerEye.freeAgent gs p with
            | Ok terms ->
                [ Ui.body
                      11.5f
                      Palette.textSub
                      (trWith
                          TranslationKey.FreeAgentTerms
                          [ "until", string (ContractEnd.year (gs.Season + terms.Years))
                            "wage", Formatters.salary terms.Salary
                            "fee", Formatters.money terms.SigningFee ])
                      [ textWrap true; widthFill ]
                  Button.create
                      ButtonVariant.Primary
                      (Ui.buttonIcon (Some IconKind.CircleCheckFilled))
                      (tr TranslationKey.FreeAgentSign)
                      [ onClick (fun () -> dispatch (TransferMsg(TransferMsg.SignFreeAgent p.Id))) ] ]
            | Error reason ->
                [ Ui.body
                      12.5f
                      Palette.warning
                      (SituationText.freeAgentRefusal WorldEngineConfig.defaults reason)
                      [ textWrap true; widthFill ] ]

        let actions =
            match activeNeg, pendingOffer with
            | Some neg, _ when neg.PlayerId = p.Id -> negotiationPanel gs sight buyer neg dispatch
            | _, Some draft when draft.PlayerId = p.Id -> pendingOfferPanel draft dispatch
            | _ ->
                vstack
                    [ widthFill; gap 8f; paddingTop 8f ]
                    [ autoGrid 120f [ widthFill; gap 8f ] [ watchButton; scoutButton ]
                      if p.Affiliation = FreeAgent then
                          yield! freeAgentOffer
                      else
                          offerButton ]

        let primaryStats =
            if p.Position = GK then
                statGroup (tr TranslationKey.AttrGroupGoalkeeping) (PlayerEye.goalkeeping sight) Palette.warning
            else
                statGroup (tr TranslationKey.AttrGroupTechnical) (PlayerEye.technical sight) Palette.accentAlt

        let body =
            ScrollContainer.create
                [ widthFill; flex 1f; minHeight 0f ]
                [ vstack
                      [ widthFill; gap 0f; padding 20f; paddingBottom 28f ]
                      [ primaryStats
                        statGroup (tr TranslationKey.AttrGroupPhysical) (PlayerEye.physical sight) Palette.accent
                        statGroup (tr TranslationKey.AttrGroupMental) (PlayerEye.mental sight) Palette.warning ] ]

        let footer =
            vstack
                [ widthFill
                  shrink 0f
                  padding 16f
                  paddingTop 10f
                  background (fill Palette.bgCard)
                  borderTop (stroke Palette.border) ]
                [ actions ]

        vstack [ widthFill; heightFill; minHeight 0f; overflow Overflow.Hidden ] [ header; body; footer ]

    let private pager (page: int) (total: int) (dispatch: Msg -> unit) : Element =
        let totalPages = max 1 ((total + pageSize - 1) / pageSize)

        if totalPages <= 1 then
            vstack [ height 0f ] []
        else
            hstack
                [ widthFill
                  gap 8f
                  paddingVertical 10f
                  align Align.Center
                  justify Justify.Center
                  background (fill Palette.bgSidebar)
                  borderBottom (stroke Palette.border) ]
                [ iconButton IconKind.ChevronLeft 16f Palette.textMuted (tr TranslationKey.Back) (fun () ->
                      if page > 0 then
                          dispatch (TransferMsg(PageChange(page - 1))))
                  label (Palette.mono 12f Palette.textMuted) $"{page + 1} / {totalPages}" []
                  iconButton IconKind.ChevronRight 16f Palette.textMuted (tr TranslationKey.Forward) (fun () ->
                      if page < totalPages - 1 then
                          dispatch (TransferMsg(PageChange(page + 1)))) ]

    let private tabButton (tab: TransferTab) (isActive: bool) (dispatch: Msg -> unit) : Element =
        let color = if isActive then Palette.accent else Palette.textMuted

        let textStyle =
            if isActive then
                Palette.bodyBold 12f color
            else
                Palette.body 12f color

        hstack
            [ paddingHorizontal 14f
              paddingVertical 12f
              gap 6f
              align Align.Center
              cursor Fenix.Platform.Cursor.Hand
              borderBottom (stroke (if isActive then Palette.accent else Color.Transparent))
              onClick (fun () -> dispatch (TransferMsg(TabChange tab))) ]
            [ UiIcons.draw (tabIcon tab) 14f color; label textStyle (tr (tabKey tab)) [] ]

    let private nameOf (players: Map<PlayerId, Player>) (pid: PlayerId) : string =
        players
        |> Map.tryFind pid
        |> Option.map _.Name
        |> Option.defaultValue (tr TranslationKey.TransferUnknown)

    let private clubNameOf (clubs: Map<ClubId, Club>) (cid: ClubId) : string =
        clubs
        |> Map.tryFind cid
        |> Option.map _.Name
        |> Option.defaultValue (tr TranslationKey.TransferUnknown)

    let private historyTracks = [ Dim.Fr 0.8f; Dim.Fr 1.6f; Dim.Fr 2.4f; Dim.Fr 0.8f ]

    /// The world's completed moves, newest first, the user's own business marked.
    let private historyView (gs: GameState) (dispatch: Msg -> unit) : Element =
        let moves =
            gs.Market.Completed |> List.sortByDescending _.Date |> List.truncate pageSize

        let row (move: CompletedTransfer) : Element =
            let isOurs = move.To = gs.UserClubId || move.From = Some gs.UserClubId

            Ui.tableRow
                historyTracks
                [ background (
                      fill (
                          if isOurs then
                              Palette.accent.WithOpacity 0.08f
                          else
                              Color.Transparent
                      )
                  ) ]
                [ label (Palette.body 12f Palette.textMuted) (Formatters.fullDate move.Date) []
                  Ui.playerLink
                      (nameOf gs.Players move.Player)
                      move.Player
                      (Palette.bodyBold 13f Palette.textMain)
                      dispatch
                      []
                  hstack
                      [ gap 8f; align Align.Center ]
                      [ match move.From with
                        | Some club ->
                            Ui.clubLink (clubNameOf gs.Clubs club) club (Palette.body 12.5f Palette.textSub) dispatch []
                        | None -> label (Palette.body 12.5f Palette.textMuted) (tr TranslationKey.ScoutingFreeAgent) []
                        label (Palette.body 12.5f Palette.textDim) "→" []
                        Ui.clubLink
                            (clubNameOf gs.Clubs move.To)
                            move.To
                            (Palette.bodyBold 12.5f Palette.textMain)
                            dispatch
                            [] ]
                  label (Palette.bodyBold 12.5f Palette.textMain) (Formatters.fee move.Fee) [] ]

        if moves.IsEmpty then
            EmptyState.create
                (UiIcons.glyph IconKind.FileText)
                (tr TranslationKey.TransferNoHistoryTitle)
                (tr TranslationKey.TransferNoHistorySub)
                []
        else
            vstack
                [ widthFill; flex 1f ]
                [ Ui.tableHeader
                      historyTracks
                      [ tr TranslationKey.ColumnDate
                        tr TranslationKey.ColumnPlayer
                        tr TranslationKey.ColumnMove
                        tr TranslationKey.ColumnFee ]
                  ScrollContainer.create [ widthFill; flex 1f ] [ vstack [ widthFill ] (moves |> List.map row) ] ]

    /// Bids other clubs have made for the user's players. A bid waiting for the user carries Accept and Reject;
    /// the rest only show how far the talks have come.
    let private incomingOffersView (gs: GameState) (dispatch: Msg -> unit) : Element =
        let incoming =
            gs.PendingNegotiations
            |> Map.values
            |> Seq.filter (fun n -> n.SellerClubId = gs.UserClubId && not (Negotiation.isClosed n))
            |> Seq.sortBy _.Id
            |> List.ofSeq

        let statusOf (stage: NegotiationStage) : Money * TranslationKey * Color =
            match stage with
            | NegotiationStage.OfferMade fee -> fee, TranslationKey.TransferAwaitingReply, Palette.warning
            | NegotiationStage.AwaitingPlayerResponse(fee, _) ->
                fee, TranslationKey.TransferStatusWaitingPlayer, Palette.accent
            | NegotiationStage.Agreed(fee, _, _) -> fee, TranslationKey.TransferStatusAgreed, Palette.accent
            | NegotiationStage.CounterReceived(fee, _) -> fee, TranslationKey.TransferStatusCounter, Palette.accentAlt
            | _ -> Money.zero, TranslationKey.TransferStatusApproaching, Palette.textMuted

        // Clubs paying a clause have nothing to ask the user, but he can still talk to his player.
        let clauseAnswer (neg: Negotiation) =
            let decides =
                match neg.BidsClose, neg.Stage with
                | Some day, NegotiationStage.OfferMade _ ->
                    es'
                        $"Paga la cláusula. Él decide el {Formatters.dayDate day}."
                        $"They pay the clause. He decides on {Formatters.dayDate day}."
                | _ -> es' "Paga la cláusula. Él está por decidir." "They pay the clause. He is about to decide."

            let current =
                gs.Players
                |> Map.tryFind neg.PlayerId
                |> Option.bind Player.contractOf
                |> Option.map _.Salary

            let line text =
                Ui.body 12.5f Palette.textSub text [ textWrap true; widthFill ]

            vstack
                [ width 380f; shrink 1f; gap 6f ]
                [ Ui.body 12.5f Palette.warning decides [ textWrap true; widthFill ]
                  match Renewals.keepTerms engine gs neg with
                  | Ok terms when Some terms.Salary = current ->
                      line (es' "Hoy elegiría quedarse, sin cambiarle nada." "Today he would choose to stay as he is.")
                  | Ok terms ->
                      line (
                          es'
                              $"Se queda por {Formatters.salary terms.Salary} hasta junio de {ContractEnd.year terms.ExpiryYear}."
                              $"He stays for {Formatters.salary terms.Salary} until June {ContractEnd.year terms.ExpiryYear}."
                      )

                      Button.primary
                          (es' "Mejorarle el contrato" "Offer him better terms")
                          [ onClick (fun () -> dispatch (TransferMsg(KeepOurPlayer neg.Id))) ]
                  | Error reason -> line (SituationText.renewalRefusal reason) ]

        if incoming.IsEmpty then
            EmptyState.create
                (UiIcons.glyph IconKind.Plus)
                (tr TranslationKey.TransferNoIncomingTitle)
                (tr TranslationKey.TransferNoIncomingSub)
                []
        else
            ScrollContainer.create
                [ widthFill; flex 1f ]
                [ vstack
                      [ widthFill ]
                      [ for neg in incoming do
                            let fee, statusKey, color = statusOf neg.Stage

                            let isAwaitingUser =
                                match neg.Stage with
                                | NegotiationStage.OfferMade _ -> true
                                | _ -> false

                            hstack
                                [ widthFill
                                  paddingHorizontal 16f
                                  paddingVertical 12f
                                  gap 12f
                                  align Align.Center
                                  borderBottom (stroke Palette.border) ]
                                [ vstack
                                      [ flex 1f; gap 2f ]
                                      [ label
                                            (Palette.bodyBold 13f Palette.textMain)
                                            (nameOf gs.Players neg.PlayerId)
                                            []
                                        label
                                            (Palette.body 11f Palette.textMuted)
                                            (trWith
                                                TranslationKey.TransferFrom
                                                [ "club", clubNameOf gs.Clubs neg.BuyerClubId ])
                                            [] ]
                                  label (Palette.bodyBold 12f Palette.textSub) (Formatters.money fee) []
                                  // A paid clause waits for the player, not for the user, and says so in its own words.
                                  if not (Transfers.paysClause gs neg) then
                                      Badge.color color ((tr statusKey).ToUpperInvariant()) []

                                  if Transfers.paysClause gs neg then
                                      clauseAnswer neg
                                  elif isAwaitingUser then
                                      hstack
                                          [ gap 6f ]
                                          [ Button.primary
                                                (tr TranslationKey.TransferAccept)
                                                [ onClick (fun () -> dispatch (TransferMsg(AcceptIncomingOffer neg.Id))) ]
                                            Button.danger
                                                (tr TranslationKey.TransferReject)
                                                [ onClick (fun () -> dispatch (TransferMsg(RejectIncomingOffer neg.Id))) ] ]
                                  else
                                      hstack [] [] ] ] ]

    /// The user's own talks: the list on the left, and everything he can do about the one he picked on the right.
    let private outgoingNegotiationsView
        (activeId: NegotiationId option)
        (gs: GameState)
        (dispatch: Msg -> unit)
        : Element =
        let active =
            gs.PendingNegotiations
            |> Map.toList
            |> List.map snd
            |> List.filter (fun n -> n.BuyerClubId = gs.UserClubId)
            |> List.sortBy (fun n -> Negotiation.isClosed n, n.Id)

        let statusOf (stage: NegotiationStage) : TranslationKey * Color =
            match stage with
            | NegotiationStage.Approaching -> TranslationKey.TransferStatusApproaching, Palette.textMuted
            | NegotiationStage.OfferMade _ -> TranslationKey.TransferStatusWaitingClub, Palette.warning
            | NegotiationStage.RejectedByClub _ -> TranslationKey.TransferStatusRejectedClub, Palette.danger
            | NegotiationStage.CounterReceived _ -> TranslationKey.TransferStatusCounter, Palette.accentAlt
            | NegotiationStage.AwaitingPlayerResponse _ -> TranslationKey.TransferStatusWaitingPlayer, Palette.accent
            | NegotiationStage.RejectedByPlayer _ -> TranslationKey.TransferStatusRejectedPlayer, Palette.danger
            | NegotiationStage.Agreed _ -> TranslationKey.TransferStatusAgreed, Palette.accent
            | NegotiationStage.Collapsed _ -> TranslationKey.TransferStatusCollapsed, Palette.textMuted

        let feeOf (neg: Negotiation) : Money =
            match neg.Stage with
            | NegotiationStage.OfferMade f
            | NegotiationStage.CounterReceived(f, _)
            | NegotiationStage.AwaitingPlayerResponse(f, _)
            | NegotiationStage.RejectedByClub(f, _)
            | NegotiationStage.RejectedByPlayer(f, _, _)
            | NegotiationStage.Agreed(f, _, _) -> f
            | _ -> Money.zero

        if active.IsEmpty then
            EmptyState.create
                (UiIcons.glyph IconKind.ArrowsExchange)
                (tr TranslationKey.TransferNoOutgoingTitle)
                (tr TranslationKey.TransferNoOutgoingSub)
                []
        else
            let selected =
                activeId
                |> Option.bind (fun id -> active |> List.tryFind (fun n -> n.Id = id))
                |> Option.defaultValue active.Head

            let list =
                ScrollContainer.create
                    [ flex 1f; heightFill ]
                    [ vstack
                          [ widthFill ]
                          [ for neg in active do
                                let statusKey, color = statusOf neg.Stage

                                hstack
                                    [ widthFill
                                      paddingHorizontal 16f
                                      paddingVertical 12f
                                      gap 12f
                                      align Align.Center
                                      cursor Fenix.Platform.Cursor.Hand
                                      background (
                                          fill (
                                              if neg.Id = selected.Id then
                                                  Palette.accent.WithOpacity 0.12f
                                              else
                                                  Color.Transparent
                                          )
                                      )
                                      onClick (fun () ->
                                          dispatch (Navigate(Route.Transfers(TransferRoute.Negotiation neg.Id))))
                                      borderBottom (stroke Palette.border) ]
                                    [ vstack
                                          [ flex 1f; minWidth 0f; gap 2f ]
                                          [ label
                                                (Palette.bodyBold 13f Palette.textMain)
                                                (nameOf gs.Players neg.PlayerId)
                                                []
                                            Ui.body
                                                11.5f
                                                Palette.textMuted
                                                (MarketText.answer gs neg.Stage)
                                                [ textMaxLines 1; widthFill ] ]
                                      label (Palette.bodyBold 12f Palette.textSub) (Formatters.money (feeOf neg)) []
                                      Badge.color color ((tr statusKey).ToUpperInvariant()) [] ] ] ]

            let detail =
                match gs.Players |> Map.tryFind selected.PlayerId with
                | Some player ->
                    negotiationPanel gs (PlayerEye.reader gs player) gs.Clubs[gs.UserClubId] selected dispatch
                | None -> vstack [] []

            hstack
                [ widthFill; heightFill; flex 1f ]
                [ list
                  ScrollContainer.create
                      [ width 380f
                        shrink 0f
                        heightFill
                        padding 16f
                        borderLeft (stroke Palette.border) ]
                      [ detail ] ]

    let private cachedClubName (ts: TransferState) (p: Player) : string =
        ts.ClubNameCache
        |> Map.tryFind p.Id
        |> Option.defaultWith (fun () ->
            tr (
                if p.Affiliation = FreeAgent then
                    TranslationKey.ScoutingFreeAgent
                else
                    TranslationKey.TransferUnknown
            ))

    let private watchlistView (ts: TransferState) (gs: GameState) (dispatch: Msg -> unit) : Element =
        match ScoutingSlice.shortlist gs with
        | [] ->
            EmptyState.create
                (UiIcons.glyph IconKind.StarFilled)
                (tr TranslationKey.TransferWatchlistEmptyTitle)
                (tr TranslationKey.TransferWatchlistEmptySub)
                []
        | ids ->
            let watched =
                ts.CachedPlayers |> List.filter (fun p -> List.contains p.Player.Id ids)

            let userNeg =
                ts.ActiveNegotiationId
                |> Option.bind (fun id -> gs.PendingNegotiations |> Map.tryFind id)

            let selected =
                ts.SelectedPlayerId
                |> Option.filter (fun pid -> watched |> List.exists (fun p -> p.Player.Id = pid))
                |> Option.orElseWith (fun () -> watched |> List.tryHead |> Option.map _.Player.Id)

            let detail =
                match
                    selected
                    |> Option.bind (fun pid -> watched |> List.tryFind (fun p -> p.Player.Id = pid))
                with
                | None ->
                    EmptyState.create
                        (UiIcons.glyph IconKind.Target)
                        (tr TranslationKey.TransferNoSelectionTitle)
                        (tr TranslationKey.TransferNoSelectionSub)
                        []
                | Some p -> playerDetail p (cachedClubName ts p.Player) true gs userNeg ts.PendingOffer dispatch

            hstack
                [ widthFill; flex 1f ]
                [ vstack
                      [ flex 1f; heightFill; borderRight (stroke Palette.border) ]
                      [ listHeader ()
                        ScrollContainer.create
                            [ widthFill; flex 1f ]
                            [ vstack
                                  [ widthFill ]
                                  [ for p in watched do
                                        playerRow
                                            gs
                                            p
                                            (cachedClubName ts p.Player)
                                            (selected = Some p.Player.Id)
                                            true
                                            (fun () -> dispatch (TransferMsg(PlayerSelect p.Player.Id)))
                                            (fun () -> dispatch (TransferMsg(TransferMsg.ToggleShortlist p.Player.Id))) ] ] ]
                  vstack
                      [ width 340f
                        heightFill
                        background (fill Palette.bgCard)
                        borderLeft (stroke Palette.border) ]
                      [ detail ] ]

    let private marketView (ts: TransferState) (gs: GameState) (dispatch: Msg -> unit) : Element =
        let pagedPlayers =
            ts.FilteredPlayers |> List.skip (ts.Page * pageSize) |> List.truncate pageSize

        let shortlist = ScoutingSlice.shortlist gs

        let effectiveSelectedId =
            ts.SelectedPlayerId
            |> Option.orElseWith (fun () -> pagedPlayers |> List.tryHead |> Option.map _.Player.Id)

        let list =
            if ts.IsLoading then
                EmptyState.loading (UiIcons.glyph IconKind.ClockHour4) (tr TranslationKey.Loading) []
            elif pagedPlayers.IsEmpty then
                EmptyState.create
                    (UiIcons.glyph IconKind.Search)
                    (tr TranslationKey.TransferNoPlayersTitle)
                    (tr TranslationKey.TransferNoPlayersSub)
                    []
            else
                ScrollContainer.create
                    [ widthFill; flex 1f ]
                    [ vstack
                          [ widthFill ]
                          [ for p in pagedPlayers do
                                playerRow
                                    gs
                                    p
                                    (cachedClubName ts p.Player)
                                    (effectiveSelectedId = Some p.Player.Id)
                                    (List.contains p.Player.Id shortlist)
                                    (fun () -> dispatch (TransferMsg(PlayerSelect p.Player.Id)))
                                    (fun () -> dispatch (TransferMsg(TransferMsg.ToggleShortlist p.Player.Id))) ] ]

        let detail =
            match effectiveSelectedId with
            | None ->
                EmptyState.create
                    (UiIcons.glyph IconKind.Target)
                    (tr TranslationKey.TransferNoSelectionTitle)
                    (tr TranslationKey.TransferNoSelectionSub)
                    []
            | Some pid ->
                match ts.CachedPlayers |> List.tryFind (fun p -> p.Player.Id = pid) with
                | None ->
                    EmptyState.create
                        (UiIcons.glyph IconKind.AlertCircleFilled)
                        (tr TranslationKey.TransferPlayerNotFoundTitle)
                        ""
                        []
                | Some p ->
                    let userNeg =
                        ts.ActiveNegotiationId
                        |> Option.bind (fun id -> gs.PendingNegotiations |> Map.tryFind id)

                    playerDetail
                        p
                        (cachedClubName ts p.Player)
                        (List.contains pid shortlist)
                        gs
                        userNeg
                        ts.PendingOffer
                        dispatch

        let stepPlayer (delta: int) =
            if not pagedPlayers.IsEmpty then
                let idx =
                    effectiveSelectedId
                    |> Option.bind (fun id -> pagedPlayers |> List.tryFindIndex (fun p -> p.Player.Id = id))
                    |> Option.defaultValue 0

                let nextIdx = max 0 (min (pagedPlayers.Length - 1) (idx + delta))
                dispatch (TransferMsg(PlayerSelect pagedPlayers[nextIdx].Player.Id))

        hstack
            [ widthFill; flex 1f ]
            [ Ui.keyboardListBindings
                  (fun () -> stepPlayer -1)
                  (fun () -> stepPlayer 1)
                  (effectiveSelectedId
                   |> Option.map (fun pid () -> dispatch (Navigate(Route.Player pid))))
              vstack
                  [ flex 1f; heightFill; borderRight (stroke Palette.border) ]
                  [ listHeader (); list; pager ts.Page ts.FilteredPlayers.Length dispatch ]
              vstack [ width 340f; heightFill; background (fill Palette.bgCard) ] [ detail ] ]

    let private filterBar (ts: TransferState) (dispatch: Msg -> unit) : Element =
        hstack
            [ widthFill
              paddingHorizontal 16f
              paddingVertical 10f
              gap 12f
              align Align.Center
              background (fill Palette.bgSidebar)
              borderBottom (stroke Palette.border) ]
            [ TextInput.create
                  ts.SearchQuery
                  (tr TranslationKey.TransferSearchPlaceholder)
                  [ flex 1f; height 36f ]
                  (fun text -> dispatch (TransferMsg(Search text)))
              hstack
                  [ gap 6f; align Align.Center ]
                  [ for filter in [ AllPositions; Goalkeepers; Defenders; Midfielders; Attackers; FreeAgents ] do
                        let label' = tr (positionFilterKey filter)

                        if ts.PositionFilter = filter then
                            Button.primary label' [ onClick (fun () -> dispatch (TransferMsg(FilterChange filter))) ]
                        else
                            Button.ghost label' [ onClick (fun () -> dispatch (TransferMsg(FilterChange filter))) ] ] ]

    let view (state: State) (dispatch: Msg -> unit) : Element =
        match state.Mode with
        | InGame(gs, _) ->
            let ts = state.Transfer
            let buyer = gs.Clubs[gs.UserClubId]
            let userBudget = Finance.availableForTransfers buyer.Finance

            let header =
                PageHeader.create
                    (tr TranslationKey.TransfersTitle)
                    (Some(tr TranslationKey.TransfersSubtitle))
                    [ Stat.view
                          { Stat.spec (tr TranslationKey.TransfersBudget) (Formatters.money userBudget) with
                              Tone = Tone.Accent
                              ValueSize = Some 22f }
                          [] ]
                    []

            let tabBar =
                hstack
                    [ widthFill
                      paddingHorizontal 20f
                      background (fill Palette.bgCard)
                      borderBottom (stroke Palette.border) ]
                    [ for tab in [ MarketSearch; MyWatchlist; IncomingOffers; OutgoingOffers; TransferHistory ] do
                          tabButton tab (ts.ActiveTab = tab) dispatch ]

            let showsFilters = ts.ActiveTab = MarketSearch || ts.ActiveTab = MyWatchlist

            let content =
                match ts.ActiveTab with
                | MarketSearch -> marketView ts gs dispatch
                | MyWatchlist -> watchlistView ts gs dispatch
                | IncomingOffers -> incomingOffersView gs dispatch
                | OutgoingOffers -> outgoingNegotiationsView ts.ActiveNegotiationId gs dispatch
                | TransferHistory -> historyView gs dispatch

            let allTabs =
                [ MarketSearch; MyWatchlist; IncomingOffers; OutgoingOffers; TransferHistory ]

            let stepTab (delta: int) =
                let idx = allTabs |> List.tryFindIndex ((=) ts.ActiveTab) |> Option.defaultValue 0
                let next = allTabs[(idx + delta + allTabs.Length) % allTabs.Length]
                dispatch (TransferMsg(TabChange next))

            vstack
                [ widthFill; heightFill; background (fill Palette.bgMain) ]
                [ Ui.keyboardTabBindings (fun () -> stepTab -1) (fun () -> stepTab 1)
                  vstack [ widthFill; paddingHorizontal 24f; paddingTop 20f ] [ header ]
                  match DeadlineDay.card state gs dispatch with
                  | Some card -> vstack [ widthFill; paddingHorizontal 24f; paddingBottom 12f ] [ card ]
                  | None -> ()
                  tabBar
                  if showsFilters then
                      filterBar ts dispatch
                  vstack [ widthFill; heightFill; flex 1f ] [ content ] ]
        | _ -> EmptyState.loading (UiIcons.glyph IconKind.ClockHour4) (tr TranslationKey.Loading) []
