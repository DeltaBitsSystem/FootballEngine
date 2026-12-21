namespace FootballEngine.Views

open Fenix.Core
open Fenix.Dsl
open Fenix.Dsl.Props
open Fenix.Controls
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Domain.TransferNegotiation
open FootballEngine.Views.Ui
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

    // Mirrors the colours Ui.positionBadge uses, so the avatar and the badge agree.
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

    let private avatar (name: string) (position: Position) (size: float32) : Element =
        let color = positionColor position

        let initial =
            if System.String.IsNullOrEmpty name then
                "?"
            else
                name.Substring(0, 1).ToUpperInvariant()

        hstack
            [ width size
              height size
              cornerRadius (size / 2f)
              align Align.Center
              justify Justify.Center
              shrink 0f
              background (fill (color.WithOpacity 0.14f))
              border (stroke (color.WithOpacity 0.4f)) ]
            [ label (Palette.display (size * 0.4f) color) initial [] ]

    let private caBar (ca: int) : Element =
        let color =
            if ca >= 140 then Palette.accent
            elif ca >= 110 then Palette.accentAlt
            elif ca >= 85 then Palette.warning
            else Palette.textMuted

        Ui.progressBar (float32 ca) 200f color [ width 64f; height 4f ]

    let private columnHeader (text: string) (widthValue: float32) : Element =
        label (Palette.bodyBold 10f Palette.textMuted) (upper text) [ width widthValue; textAlign TextAlign.Left ]

    let private listHeader () : Element =
        hstack
            [ widthFill
              height 36f
              paddingHorizontal 16f
              gap 12f
              align Align.Center
              background (fill Palette.bgSidebar)
              borderBottom (stroke Palette.border) ]
            [ hstack [ width 36f ] []
              hstack
                  [ flex 1f ]
                  [ label
                        (Palette.bodyBold 10f Palette.textMuted)
                        (upper (tr TranslationKey.ColPlayer))
                        [ widthFill; textAlign TextAlign.Left ] ]
              hstack [ width 54f ] [ columnHeader (tr TranslationKey.TransferColPos) 54f ]
              hstack
                  [ width 80f ]
                  [ label
                        (Palette.bodyBold 10f Palette.textMuted)
                        (upper (tr TranslationKey.TransferColCa))
                        [ width 80f; textAlign TextAlign.Center ] ]
              hstack
                  [ width 100f ]
                  [ label
                        (Palette.bodyBold 10f Palette.textMuted)
                        (upper (tr TranslationKey.ColValue))
                        [ width 100f; textAlign TextAlign.Right ] ]
              hstack [ width 32f ] [] ]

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
        (p: Player)
        (clubName: string)
        (isSelected: bool)
        (isWatched: bool)
        (onSelect: unit -> unit)
        (onWatch: unit -> unit)
        : Element =
        hstack
            [ widthFill
              height 56f
              paddingHorizontal 16f
              gap 12f
              align Align.Center
              cursor Fenix.Platform.Cursor.Hand
              borderBottom (stroke Palette.border)
              background (
                  fill (
                      if isSelected then
                          Palette.accent.WithOpacity 0.12f
                      else
                          Color.Transparent
                  )
              )
              onClick onSelect ]
            [ avatar p.Name p.Position 36f
              vstack
                  [ flex 1f; gap 2f; shrink 1f ]
                  [ label (Palette.bodyBold 13f Palette.textMain) p.Name [ textMaxLines 1 ]
                    label (Palette.body 11f Palette.textMuted) clubName [ textMaxLines 1 ] ]
              hstack [ width 54f; align Align.Center ] [ Ui.positionBadge p.Position ]
              vstack
                  [ width 80f; gap 3f; align Align.Center ]
                  [ label (Palette.bodyBold 13f Palette.textMain) (string p.CurrentSkill) []
                    caBar p.CurrentSkill ]
              label
                  (Palette.body 12f Palette.textSub)
                  (Formatters.money (Player.playerValue p.CurrentSkill))
                  [ width 100f; textAlign TextAlign.Right ]
              hstack
                  [ width 32f; align Align.Center ]
                  [ iconButton
                        IconKind.StarFilled
                        16f
                        (if isWatched then Palette.warning else Palette.textMuted)
                        (tr TranslationKey.TransferTabWatchlist)
                        onWatch ] ]

    let private statBar (name: string) (value: int) (color: Color) : Element =
        hstack
            [ widthFill; gap 8f; align Align.Center; paddingVertical 3f ]
            [ label (Palette.body 11f Palette.textMuted) name [ width 90f ]
              Ui.progressBar (float32 value) 20f color [ width 120f; height 6f ]
              label (Palette.bodyBold 11f Palette.textMain) (string value) [ width 30f; textAlign TextAlign.Right ] ]

    let private statGroup (title: string) (stats: (string * int) list) (color: Color) : Element =
        vstack
            [ widthFill; gap 4f; paddingBottom 14f ]
            [ Label.overline title ([ textColor _.Muted ] @ [ paddingBottom 4f ])
              yield! stats |> List.map (fun (name, value) -> statBar name value color) ]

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

    let private negotiationPanel (p: Player) (buyer: Club) (neg: Negotiation) (dispatch: Msg -> unit) : Element =
        let stepContent: Element list =
            match neg.Stage with
            | NegotiationStage.OfferMade fee ->
                let canAffordIt = canAfford buyer fee (suggestedSalary p)

                [ infoRow (tr TranslationKey.TransferOfferedFee) (Formatters.money fee) Palette.accent
                  infoRow
                      (tr TranslationKey.TransferMarketValue)
                      (Formatters.money (Player.playerValue p.CurrentSkill))
                      Palette.textSub
                  infoRow
                      (tr TranslationKey.TransferCapacity)
                      (Formatters.money (Finance.availableForTransfers buyer.Finance))
                      Palette.accent
                  Divider.horizontal []
                  if not canAffordIt then
                      statusBanner Tone.Danger IconKind.AlertTriangle (tr TranslationKey.TransferInsufficientBudget)
                  statusBanner Tone.Warning IconKind.Hourglass (tr TranslationKey.TransferWaitingClub)
                  actionRow
                      (Button.ghost
                          (tr TranslationKey.TransferWithdraw)
                          [ onClick (fun () -> dispatch (TransferMsg(WithdrawOffer neg.Id))) ])
                      (hstack [] []) ]

            | NegotiationStage.RejectedByClub(_, reason) ->
                [ statusBanner Tone.Danger IconKind.AlertCircleFilled reason
                  infoRow
                      (tr TranslationKey.TransferMarketValue)
                      (Formatters.money (Player.playerValue p.CurrentSkill))
                      Palette.textSub
                  actionRow
                      (Button.ghost
                          (tr TranslationKey.TransferGiveUp)
                          [ onClick (fun () -> dispatch (TransferMsg(ClearNegotiation neg.Id))) ])
                      (Button.create
                          ButtonVariant.Primary
                          (Ui.buttonIcon (Some IconKind.Plus))
                          (tr TranslationKey.TransferCounterOffer)
                          [ onClick (fun () ->
                                let higherFee = Player.playerValue p.CurrentSkill * 1.15m
                                dispatch (TransferMsg(CounterOffer(neg.Id, higherFee, None)))) ]) ]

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
                [ statusBanner Tone.Danger IconKind.AlertCircleFilled reason
                  infoRow (tr TranslationKey.TransferFeeLabel) (Formatters.money fee) Palette.textSub
                  infoRow (tr TranslationKey.TransferSalaryOffered) (Formatters.salary salary) Palette.danger
                  actionRow
                      (Button.ghost
                          (tr TranslationKey.TransferAbandon)
                          [ onClick (fun () -> dispatch (TransferMsg(ClearNegotiation neg.Id))) ])
                      (Button.create
                          ButtonVariant.Primary
                          (Ui.buttonIcon (Some IconKind.Plus))
                          (tr TranslationKey.TransferImproveSalary)
                          [ onClick (fun () -> dispatch (TransferMsg(CounterOffer(neg.Id, fee, Some(salary * 1.2m))))) ]) ]

            | NegotiationStage.Agreed(fee, salary, years) ->
                [ statusBanner Tone.Success IconKind.CircleCheckFilled (tr TranslationKey.TransferAgreed)
                  infoRow (tr TranslationKey.TransferFeeLabel) (Formatters.money fee) Palette.accent
                  infoRow (tr TranslationKey.TransferSalary) (Formatters.salary salary) Palette.textSub
                  infoRow
                      (tr TranslationKey.TransferContract)
                      (trWith TranslationKey.TransferYears [ "years", string years ])
                      Palette.textSub ]

            | NegotiationStage.Collapsed reason ->
                [ statusBanner
                      Tone.Danger
                      IconKind.AlertCircleFilled
                      (trWith TranslationKey.TransferCollapsed [ "reason", reason ])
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
        (p: Player)
        (clubName: string)
        (isWatched: bool)
        (buyer: Club)
        (activeNeg: Negotiation option)
        (pendingOffer: PendingOffer option)
        (dispatch: Msg -> unit)
        : Element =
        let posColor = positionColor p.Position

        let contractSalary =
            Player.contractOf p |> Option.map _.Salary |> Option.defaultValue 0m<eur>

        let header =
            vstack
                [ widthFill
                  gap 14f
                  padding 20f
                  paddingBottom 16f
                  background (fill Palette.bgCard)
                  borderBottom (stroke Palette.border) ]
                [ hstack
                      [ widthFill; gap 14f; align Align.Center ]
                      [ avatar p.Name p.Position 52f
                        vstack
                            [ flex 1f; gap 4f ]
                            [ Ui.playerLink p.Name p.Id (Palette.display 16f Palette.textMain) dispatch []
                              hstack
                                  [ gap 8f; align Align.Center ]
                                  [ Badge.color posColor ((string p.Position).ToUpperInvariant()) []
                                    match Player.clubOf p with
                                    | Some cid ->
                                        Ui.clubLink clubName cid (Palette.body 11f Palette.textMuted) dispatch []
                                    | None -> label (Palette.body 11f Palette.textMuted) clubName [ textMaxLines 1 ] ] ] ]
                  hstack
                      [ widthFill; gap 12f ]
                      [ hstack
                            [ flex 1f ]
                            [ Stat.view
                                  { Stat.spec
                                        (tr TranslationKey.TransferColCaPa)
                                        $"{p.CurrentSkill} / {p.PotentialSkill}" with
                                      Tone = Tone.Accent
                                      ValueSize = Some 18f }
                                  [] ]
                        hstack
                            [ flex 1f ]
                            [ Stat.view
                                  { Stat.spec
                                        (tr TranslationKey.ColValue)
                                        (Formatters.money (Player.playerValue p.CurrentSkill)) with
                                      Tone = Tone.Neutral
                                      ValueSize = Some 18f }
                                  [] ]
                        hstack
                            [ flex 1f ]
                            [ Stat.view
                                  { Stat.spec (tr TranslationKey.ColWage) (Formatters.salary contractSalary) with
                                      Tone = Tone.Neutral
                                      ValueSize = Some 18f }
                                  [] ] ] ]

        let watchButton =
            Button.create
                ButtonVariant.Secondary
                (Ui.buttonIcon (Some IconKind.StarFilled))
                (if isWatched then
                     tr TranslationKey.TransferOnWatchlist
                 else
                     tr TranslationKey.TransferAddWatchlist)
                [ onClick (fun () -> dispatch (TransferMsg(WatchToggle p.Id))) ]

        let offerButton =
            Button.create
                ButtonVariant.Primary
                (Ui.buttonIcon (Some IconKind.ArrowsExchange))
                (tr TranslationKey.TransferMakeOffer)
                [ onClick (fun () ->
                      dispatch (TransferMsg(TransferMsg.MakeOffer(p.Id, suggestedFee p, suggestedSalary p)))) ]

        let actions =
            match activeNeg, pendingOffer with
            | Some neg, _ when neg.PlayerId = p.Id -> negotiationPanel p buyer neg dispatch
            | _, Some draft when draft.PlayerId = p.Id -> pendingOfferPanel draft dispatch
            // Stacked: the side panel is 300 wide and two side-by-side kit buttons clip at its edge.
            | _ -> vstack [ widthFill; gap 8f; paddingTop 8f ] [ watchButton; offerButton ]

        let primaryStats =
            if p.Position = GK then
                statGroup
                    (tr TranslationKey.AttrGroupGoalkeeping)
                    [ tr TranslationKey.AttrReflexes, p.Goalkeeping.Reflexes
                      tr TranslationKey.AttrHandling, p.Goalkeeping.Handling
                      tr TranslationKey.AttrKicking, p.Goalkeeping.Kicking
                      tr TranslationKey.AttrOneOnOne, p.Goalkeeping.OneOnOne
                      tr TranslationKey.AttrAerialReach, p.Goalkeeping.AerialReach ]
                    Palette.warning
            else
                statGroup
                    (tr TranslationKey.AttrGroupTechnical)
                    [ tr TranslationKey.AttrFinishing, p.Technical.Finishing
                      tr TranslationKey.AttrDribbling, p.Technical.Dribbling
                      tr TranslationKey.AttrPassing, p.Technical.Passing
                      tr TranslationKey.AttrBallControl, p.Technical.BallControl
                      tr TranslationKey.AttrTackling, p.Technical.Tackling
                      tr TranslationKey.AttrMarking, p.Technical.Marking ]
                    Palette.accentAlt

        let body =
            ScrollContainer.create
                [ widthFill; flex 1f ]
                [ vstack
                      [ widthFill; gap 0f; padding 20f ]
                      [ primaryStats
                        statGroup
                            (tr TranslationKey.AttrGroupPhysical)
                            [ tr TranslationKey.AttrPace, p.Physical.Pace
                              tr TranslationKey.AttrStamina, p.Physical.Stamina
                              tr TranslationKey.AttrStrength, p.Physical.Strength
                              tr TranslationKey.AttrAgility, p.Physical.Agility ]
                            Palette.accent
                        statGroup
                            (tr TranslationKey.AttrGroupMental)
                            [ tr TranslationKey.AttrVision, p.Mental.Vision
                              tr TranslationKey.AttrComposure, p.Mental.Composure
                              tr TranslationKey.AttrPositioning, p.Mental.Positioning
                              tr TranslationKey.AttrWorkRate, p.Mental.WorkRate ]
                            Palette.warning ] ]

        let footer =
            vstack
                [ widthFill
                  padding 16f
                  paddingTop 10f
                  background (fill Palette.bgCard)
                  borderTop (stroke Palette.border) ]
                [ actions ]

        vstack [ widthFill; heightFill ] [ header; body; footer ]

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
                  label (Palette.body 12f Palette.textMuted) $"{page + 1} / {totalPages}" []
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

    let private historyRow (record: TransferRecord) : Element =
        hstack
            [ widthFill
              paddingHorizontal 16f
              paddingVertical 12f
              gap 12f
              align Align.Center
              borderBottom (stroke Palette.border) ]
            [ vstack
                  [ flex 1f; gap 2f ]
                  [ label (Palette.bodyBold 13f Palette.textMain) record.PlayerName []
                    label (Palette.body 11f Palette.textMuted) $"{record.FromClubName} → {record.ToClubName}" [] ]
              label (Palette.bodyBold 12f Palette.textSub) (Formatters.money record.Fee) []
              label
                  (Palette.body 11f Palette.textMuted)
                  (trWith TranslationKey.TransferSeason [ "season", string record.Season ])
                  [] ]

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
                                  Badge.color color ((tr statusKey).ToUpperInvariant()) []
                                  if isAwaitingUser then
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

    let private outgoingNegotiationsView (gs: GameState) (dispatch: Msg -> unit) : Element =
        let active =
            gs.PendingNegotiations
            |> Map.toList
            |> List.map snd
            |> List.filter (fun n -> n.BuyerClubId = gs.UserClubId)
            |> List.filter (fun n ->
                match n.Stage with
                | NegotiationStage.Collapsed _ -> false
                | _ -> true)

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
            ScrollContainer.create
                [ widthFill; flex 1f ]
                [ vstack
                      [ widthFill ]
                      [ for neg in active do
                            let statusKey, color = statusOf neg.Stage

                            // Rejections are closed for good, so there is nothing left to withdraw.
                            let canWithdraw =
                                match neg.Stage with
                                | NegotiationStage.RejectedByClub _
                                | NegotiationStage.RejectedByPlayer _ -> false
                                | _ -> true

                            hstack
                                [ widthFill
                                  paddingHorizontal 16f
                                  paddingVertical 12f
                                  gap 12f
                                  align Align.Center
                                  borderBottom (stroke Palette.border) ]
                                [ label
                                      (Palette.bodyBold 13f Palette.textMain)
                                      (nameOf gs.Players neg.PlayerId)
                                      [ flex 1f ]
                                  label (Palette.bodyBold 12f Palette.textSub) (Formatters.money (feeOf neg)) []
                                  Badge.color color ((tr statusKey).ToUpperInvariant()) []
                                  if canWithdraw then
                                      iconButton
                                          IconKind.X
                                          16f
                                          Palette.danger
                                          (tr TranslationKey.TransferWithdraw)
                                          (fun () -> dispatch (TransferMsg(WithdrawOffer neg.Id)))
                                  else
                                      hstack [ width 16f ] [] ] ] ]

    let private cachedClubName (ts: TransferState) (pid: PlayerId) : string =
        ts.ClubNameCache
        |> Map.tryFind pid
        |> Option.defaultValue (tr TranslationKey.TransferUnknown)

    let private watchlistView (ts: TransferState) (gs: GameState) (dispatch: Msg -> unit) : Element =
        match ts.WatchlistIds with
        | [] ->
            EmptyState.create
                (UiIcons.glyph IconKind.StarFilled)
                (tr TranslationKey.TransferWatchlistEmptyTitle)
                (tr TranslationKey.TransferWatchlistEmptySub)
                []
        | ids ->
            let watched = ts.CachedPlayers |> List.filter (fun p -> List.contains p.Id ids)
            let buyer = gs.Clubs[gs.UserClubId]

            let userNeg =
                ts.ActiveNegotiationId
                |> Option.bind (fun id -> gs.PendingNegotiations |> Map.tryFind id)

            let selected =
                ts.SelectedPlayerId
                |> Option.orElseWith (fun () -> watched |> List.tryHead |> Option.map _.Id)

            let detail =
                match
                    selected
                    |> Option.bind (fun pid -> watched |> List.tryFind (fun p -> p.Id = pid))
                with
                | None ->
                    EmptyState.create
                        (UiIcons.glyph IconKind.Target)
                        (tr TranslationKey.TransferNoSelectionTitle)
                        (tr TranslationKey.TransferNoSelectionSub)
                        []
                | Some p -> playerDetail p (cachedClubName ts p.Id) true buyer userNeg ts.PendingOffer dispatch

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
                                            p
                                            (cachedClubName ts p.Id)
                                            (selected = Some p.Id)
                                            true
                                            (fun () -> dispatch (TransferMsg(PlayerSelect p.Id)))
                                            (fun () -> dispatch (TransferMsg(WatchToggle p.Id))) ] ] ]
                  vstack
                      [ width 300f
                        heightFill
                        background (fill Palette.bgCard)
                        borderLeft (stroke Palette.border) ]
                      [ detail ] ]

    let private marketView (ts: TransferState) (gs: GameState) (dispatch: Msg -> unit) : Element =
        let pagedPlayers =
            ts.FilteredPlayers |> List.skip (ts.Page * pageSize) |> List.truncate pageSize

        let effectiveSelectedId =
            ts.SelectedPlayerId
            |> Option.orElseWith (fun () -> pagedPlayers |> List.tryHead |> Option.map _.Id)

        let buyer = gs.Clubs[gs.UserClubId]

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
                                    p
                                    (ts.ClubNameCache
                                     |> Map.tryFind p.Id
                                     |> Option.defaultValue (tr TranslationKey.TransferUnknown))
                                    (effectiveSelectedId = Some p.Id)
                                    (List.contains p.Id ts.WatchlistIds)
                                    (fun () -> dispatch (TransferMsg(PlayerSelect p.Id)))
                                    (fun () -> dispatch (TransferMsg(WatchToggle p.Id))) ] ]

        let detail =
            match effectiveSelectedId with
            | None ->
                EmptyState.create
                    (UiIcons.glyph IconKind.Target)
                    (tr TranslationKey.TransferNoSelectionTitle)
                    (tr TranslationKey.TransferNoSelectionSub)
                    []
            | Some pid ->
                match ts.CachedPlayers |> List.tryFind (fun p -> p.Id = pid) with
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
                        (ts.ClubNameCache
                         |> Map.tryFind pid
                         |> Option.defaultValue (tr TranslationKey.TransferUnknown))
                        (List.contains pid ts.WatchlistIds)
                        buyer
                        userNeg
                        ts.PendingOffer
                        dispatch

        hstack
            [ widthFill; flex 1f ]
            [ vstack
                  [ flex 1f; heightFill; borderRight (stroke Palette.border) ]
                  [ listHeader (); list; pager ts.Page ts.FilteredPlayers.Length dispatch ]
              vstack [ width 300f; heightFill; background (fill Palette.bgCard) ] [ detail ] ]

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
                  [ for filter in [ AllPositions; Goalkeepers; Defenders; Midfielders; Attackers ] do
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
                | OutgoingOffers -> outgoingNegotiationsView gs dispatch
                | TransferHistory ->
                    if ts.TransferHistory.IsEmpty then
                        EmptyState.create
                            (UiIcons.glyph IconKind.FileText)
                            (tr TranslationKey.TransferNoHistoryTitle)
                            (tr TranslationKey.TransferNoHistorySub)
                            []
                    else
                        ScrollContainer.create
                            [ widthFill; flex 1f ]
                            [ vstack
                                  [ widthFill ]
                                  [ for record in ts.TransferHistory do
                                        historyRow record ] ]

            vstack
                [ widthFill; heightFill; background (fill Palette.bgMain) ]
                [ vstack [ widthFill; paddingHorizontal 24f; paddingTop 20f ] [ header ]
                  tabBar
                  if showsFilters then
                      filterBar ts dispatch
                  vstack [ widthFill; heightFill; flex 1f ] [ content ] ]
        | _ -> EmptyState.loading (UiIcons.glyph IconKind.ClockHour4) (tr TranslationKey.Loading) []
