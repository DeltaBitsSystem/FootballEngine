module FootballEngine.Client.Tests.TransferOffersTests

open System
open Expecto
open FootballEngine
open FootballEngine.AppMsgs
open FootballEngine.AppTypes
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.Routing

// The same generated career the jobs tests use: a managed club with squads, so an incoming bid has a real seller.
let career () =
    let country =
        """{"id":"test.offers:country/tst","kind":"country","schema":1,"code":"TST","confederation":"UEFA","nameKey":"test.offers:country/tst.name","domain":{"Country":{"Code":"TST","Name":"Testland","Confederation":"UEFA"},"Names":{"FirstNames":["Alex","Sam"],"LastNames":["Stone","River"]},"LeagueNames":["Test League"],"LeagueRules":[{"PointsForWin":3,"PointsForDraw":1,"Tiebreakers":["GD","GS"],"Promotion":[],"Relegation":[]}],"Clubs":[{"Name":"North FC","LeagueLevel":0,"Reputation":7000},{"Name":"South FC","LeagueLevel":0,"Reputation":6500},{"Name":"East FC","LeagueLevel":0,"Reputation":6000},{"Name":"West FC","LeagueLevel":0,"Reputation":6000}],"Cups":[]}}"""

    let package: ModPackage =
        { Manifest =
            { Id = ModId "test.offers"
              Version = "1.0.0"
              Dependencies = []
              Priority = 0
              Before = []
              After = [] }
          PackageSha256 = "test-offers"
          SportsContent = Map.ofList [ ContentId "test.offers:country/tst", country ]
          Translations = Map.empty
          Assets = Map.empty
          Patches = [] }

    let resolved =
        match
            ModResolution.resolve
                [ { RelativePath = "test-offers.femod"
                    Package = package } ]
        with
        | Ok value -> value
        | Error error -> failtestf "Cannot resolve career: %A" error

    match WorldGen.generateNewGame resolved 0xC03UL (DateTime(2026, 7, 1)) "TST" "Offers Manager" [] with
    | Ok value -> value
    | Error error -> failtestf "Cannot generate career: %A" error

/// The user's club has one player who attracted a bid from a rival, waiting for the user's answer.
let private withIncomingBid () =
    let gs = career ()
    let seller = gs.Clubs[gs.UserClubId]
    let buyer = gs.Clubs |> Map.values |> Seq.find (fun c -> c.Id <> gs.UserClubId)
    let player = GameState.getSquad seller.Id gs |> List.head

    let negotiation =
        { Id = Transfers.nextNegotiationId gs
          BuyerClubId = buyer.Id
          SellerClubId = seller.Id
          PlayerId = player.Id
          Stage = NegotiationStage.OfferMade(Player.playerValue player.CurrentSkill)
          Deadline = gs.CurrentDate.AddDays 21.0
          MaxFee = None
          BidsClose = None
          Refusals = 0 }

    let gs = Transfers.register negotiation gs

    { AppTypes.initialState () with
        Mode = InGame(gs, managerEmployment gs)
        Navigation =
            { Current = Route.Transfers TransferRoute.IncomingOffers
              Back = []
              Forward = [] } },
    gs,
    negotiation

let private stageOf (state: State) (negId: NegotiationId) =
    match state.Mode with
    | InGame(gs, _) -> gs.PendingNegotiations |> Map.tryFind negId |> Option.map _.Stage
    | _ -> None

/// The user's club has room for one more, and one of its rival's players has just been released.
let private withFreeAgent () =
    let gs = career ()
    let rival = gs.Clubs.Values |> Seq.find (fun c -> c.Id <> gs.UserClubId)
    let player = GameState.getSquad rival.Id gs |> List.head

    let gs =
        { gs with
            Players =
                gs.Players
                |> Map.add
                    player.Id
                    { player with
                        Affiliation = FreeAgent
                        Status = Available }
            Clubs =
                gs.Clubs
                |> Map.change
                    gs.UserClubId
                    (Option.map (fun c ->
                        { c with
                            Finance =
                                { c.Finance with
                                    WageBudget = Money.ofDecimal 900_000_000m } })) }

    let players, names = UpdateTransfer.marketOf gs
    let state = AppTypes.initialState ()

    { state with
        Mode = InGame(gs, managerEmployment gs)
        Transfer =
            { state.Transfer with
                CachedPlayers = players
                FilteredPlayers = players
                ClubNameCache = names
                SelectedPlayerId = Some player.Id } },
    gs,
    player.Id

let private inLocale locale action =
    let before = Localization.active ()

    try
        Localization.setActive locale
        action ()
    finally
        Localization.setActive before

let private gameOf (state: State) =
    match state.Mode with
    | InGame(gs, _) -> gs
    | other -> failtestf "expected the career to stay in game, got %A" other

let tests =
    testList
        "Transfer offers"
        [ testCase "the free filter lists only players without a club"
          <| fun _ ->
              let state, _, pid = withFreeAgent ()
              let next, _ = AppState.update (TransferMsg(FilterChange FreeAgents)) state
              let listed = next.Transfer.FilteredPlayers |> List.map _.Player

              Expect.contains (listed |> List.map _.Id) pid "the released player is there"

              Expect.isTrue (listed |> List.forall (fun p -> p.Affiliation = FreeAgent)) "and nobody who has a club"

          testCase
              "signing a free agent puts him in the squad on the terms the page showed and takes him off the market"
          <| fun _ ->
              let state, game, pid = withFreeAgent ()

              let shown =
                  match PlayerEye.freeAgent game game.Players[pid] with
                  | Ok terms -> terms
                  | Error reason -> failtestf "he should be willing, got %A" reason

              let next, _ = AppState.update (TransferMsg(TransferMsg.SignFreeAgent pid)) state
              let after = gameOf next
              let contract = (Player.contractOf after.Players[pid]).Value

              Expect.equal (Player.clubOf after.Players[pid]) (Some game.UserClubId) "he is ours"
              Expect.equal contract.Salary shown.Salary "for the wage shown"
              Expect.isGreaterThan shown.SigningFee Money.zero "he asks a fee"

              Expect.equal
                  (after.Clubs[game.UserClubId].Finance.TransferBudget)
                  (game.Clubs[game.UserClubId].Finance.TransferBudget - shown.SigningFee)
                  "and the fee shown leaves the transfer budget"

              Expect.equal (contract.ExpiryYear - game.CurrentDate.Year) shown.Years "and the years shown"

              Expect.isFalse
                  (next.Transfer.CachedPlayers |> List.exists (fun s -> s.Player.Id = pid))
                  "he is off the market"

              Expect.isNonEmpty next.Notifications "the signing is announced"

              // Players leave at the roll after the season their contract names, so its June is in the next year.
              Expect.stringContains
                  next.Notifications.Head.Body
                  (string (game.Season + shown.Years + 1))
                  "with the June he is really free"

          testCase "a free agent the club may not sign stays where he is, and the reason is told"
          <| fun _ ->
              let state, game, pid = withFreeAgent ()

              let broke =
                  { game with
                      Clubs =
                          game.Clubs
                          |> Map.change
                              game.UserClubId
                              (Option.map (fun c ->
                                  { c with
                                      Finance =
                                          { c.Finance with
                                              WageBudget = Money.zero } })) }

              let next, _ =
                  AppState.update
                      (TransferMsg(TransferMsg.SignFreeAgent pid))
                      { state with
                          Mode = InGame(broke, managerEmployment broke) }

              Expect.equal (gameOf next).Players[pid].Affiliation FreeAgent "nothing moved"

              Expect.equal
                  next.Notifications.Head.Body
                  (SituationText.freeAgentRefusal WorldEngineConfig.defaults FreeAgentRefusal.NoWageRoom)
                  "the wage budget is the reason"

          testCase "accepting a bid for one of the user's players hands it to the player"
          <| fun _ ->
              let state, _, negotiation = withIncomingBid ()

              let next, _ =
                  AppState.update (TransferMsg(AcceptIncomingOffer negotiation.Id)) state

              match stageOf next negotiation.Id with
              | Some(NegotiationStage.AwaitingPlayerResponse _) -> ()
              | other -> failtestf "accepting should wait for the player, got %A" other

              Expect.isNonEmpty next.Notifications "the answer is announced"

          testCase "rejecting a bid ends it with the club's refusal"
          <| fun _ ->
              let state, _, negotiation = withIncomingBid ()

              let next, _ =
                  AppState.update (TransferMsg(RejectIncomingOffer negotiation.Id)) state

              match stageOf next negotiation.Id with
              | Some(NegotiationStage.RejectedByClub(_, _)) -> ()
              | other -> failtestf "rejecting should close the bid, got %A" other

          testCase "an answer to a bid that is no longer waiting changes nothing"
          <| fun _ ->
              let state, gs, negotiation = withIncomingBid ()

              let closed =
                  { state with
                      Mode =
                          InGame(
                              { gs with
                                  PendingNegotiations =
                                      gs.PendingNegotiations
                                      |> Map.add
                                          negotiation.Id
                                          { negotiation with
                                              Stage = NegotiationStage.Collapsed CollapseReason.Withdrawn } },
                              managerEmployment gs
                          ) }

              let next, _ =
                  AppState.update (TransferMsg(AcceptIncomingOffer negotiation.Id)) closed

              match stageOf next negotiation.Id with
              | Some(NegotiationStage.Collapsed CollapseReason.Withdrawn) -> ()
              | other -> failtestf "a closed bid stays closed, got %A" other

          testCase "on a window's last day an advance stops for open talks, and waiting gets them answered that day"
          <| fun _ ->
              let state, gs, negotiation = withIncomingBid ()
              let market = WorldEngineConfig.defaults.Market

              let lastDay =
                  Seq.initInfinite (float >> gs.CurrentDate.AddDays)
                  |> Seq.find (fun day ->
                      MarketConfig.windowOpen market day
                      && not (MarketConfig.windowOpen market (day.AddDays 1.0)))

              let on day (gs: GameState) = { gs with CurrentDate = day }

              let without (gs: GameState) =
                  { gs with
                      PendingNegotiations = Map.empty }

              let deadline = on lastDay gs
              let eve = on (lastDay.AddDays -1.0) gs
              Expect.isTrue (CareerFlow.newAttention eve deadline) "the day is his"
              Expect.isFalse (CareerFlow.newAttention eve (without deadline)) "no talks, no stop"
              Expect.isFalse (CareerFlow.newAttention eve eve) "nor on any other day"

              let accepted, _ =
                  { state with
                      Mode = InGame(deadline, managerEmployment deadline)
                      IsProcessing = false }
                  |> AppState.update (TransferMsg(AcceptIncomingOffer negotiation.Id))

              let waited, _ = AppState.update (TransferMsg WaitForNews) accepted

              Expect.notEqual (stageOf waited negotiation.Id) (stageOf accepted negotiation.Id) "the player answered"
              Expect.equal (gameOf waited).CurrentDate lastDay "on the same day"

              let busy, _ =
                  AppState.update (TransferMsg WaitForNews) { accepted with IsProcessing = true }

              Expect.equal (gameOf busy) (gameOf accepted) "and not while a day is being played"

          testCase "a clause cannot be refused, and keeping the player is told with his name or with the reason"
          <| fun _ ->
              let state, gs, negotiation = withIncomingBid ()
              let player = gs.Players[negotiation.PlayerId]

              let paid =
                  match ContractRules.releaseClauseOf player with
                  | Some clause -> clause
                  | None -> failtest "he should have a clause"

              let withClause =
                  { gs with
                      PendingNegotiations =
                          gs.PendingNegotiations
                          |> Map.add
                              negotiation.Id
                              { negotiation with
                                  Stage = NegotiationStage.OfferMade paid } }

              let state =
                  { state with
                      Mode = InGame(withClause, managerEmployment withClause) }

              let refused, _ =
                  AppState.update (TransferMsg(RejectIncomingOffer negotiation.Id)) state

              Expect.equal (gameOf refused) withClause "the bid stands"

              Expect.equal
                  refused.Notifications.Head.Body
                  (MarketText.orderRefusal ClauseCannotBeRefused)
                  "and the reason is told"

              let kept, _ = AppState.update (TransferMsg(KeepOurPlayer negotiation.Id)) state

              match
                  Renewals.keepTerms
                      WorldEngineConfig.defaults
                      withClause
                      withClause.PendingNegotiations[negotiation.Id]
              with
              | Ok terms ->
                  Expect.equal
                      (Player.contractOf (gameOf kept).Players[player.Id]).Value.Salary
                      terms.Salary
                      "on the terms shown"

                  Expect.stringContains kept.Notifications.Head.Title player.Name "his name"
              | Error reason ->
                  Expect.equal (gameOf kept) withClause "nothing changed"

                  Expect.equal
                      kept.Notifications.Head.Body
                      (SituationText.renewalRefusal reason)
                      "and the reason is told"

          testCase "every no is worded for its own reason, in both languages"
          <| fun _ ->
              let gs = career ()

              let weights =
                  { Wage = 0.4
                    Minutes = -0.6
                    Standing = 0.0
                    Manager = 0.0 }

              let texts () =
                  [ MarketText.clubRefusal gs ClubRefusal.NeedsHim
                    MarketText.clubRefusal gs ClubRefusal.FeeTooLow
                    MarketText.clubRefusal gs (ClubRefusal.Outbid gs.UserClubId)
                    MarketText.clubRefusal gs ClubRefusal.NotForSale
                    MarketText.playerRefusal (PlayerRefusal.WageBelow 1_000m<eur>)
                    MarketText.playerRefusal (PlayerRefusal.PrefersToStay weights)
                    MarketText.playerRefusal PlayerRefusal.KeptByHisClub ]

              let spanish = inLocale Locale.Es texts
              let english = inLocale Locale.En texts
              Expect.hasLength (List.distinct (spanish @ english)) (2 * spanish.Length) "all different"
              Expect.stringContains english[5] "play less" "what is against"
              Expect.stringContains english[5] "tempted him: the wage" "and what was for"
              Expect.isFalse (english[5].Contains "step down") "never a reason that did not count"

          test "the transfer budget is explained with the club's own numbers, and says when the cash is short" {
              let engine = WorldEngineConfig.defaults
              let gs = career ()
              let club = gs.Clubs[gs.UserClubId]

              let withCash (cash: decimal) =
                  { club with
                      Finance =
                          { club.Finance with
                              Cash = Money.ofDecimal cash
                              BoardPolicy =
                                  { club.Finance.BoardPolicy with
                                      MinimumCashReserve = Money.ofDecimal 10_000_000m } } }

              let share =
                  let profile = FootballEngine.World.ClubPolicy.profileOf engine.Identity club
                  int (Math.Round(engine.Economy.TransferCashShare * profile.TransferShare * 100.0))

              for locale in [ Locale.Es; Locale.En ] do
                  let rich =
                      inLocale locale (fun () -> LedgerText.transferBudgetReason engine (withCash 50_000_000m))

                  let poor =
                      inLocale locale (fun () -> LedgerText.transferBudgetReason engine (withCash 9_000_000m))

                  Expect.stringContains rich $"{share}%%" "the share this board gives"
                  Expect.notEqual rich poor "a club short of cash gets another reason"
                  Expect.isFalse (rich.Contains '{' || poor.Contains '{') "no hole is left unfilled"
          } ]
