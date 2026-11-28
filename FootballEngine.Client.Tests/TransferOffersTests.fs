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
let private career () =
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
          Deadline = gs.CurrentDate.AddDays 21.0 }

    let gs =
        { gs with
            PendingNegotiations = Map.add negotiation.Id negotiation gs.PendingNegotiations
            NextNegotiationId = gs.NextNegotiationId + 1 }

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

let tests =
    testList
        "Transfer offers"
        [ testCase "accepting a bid for one of the user's players hands it to the player"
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
                                              Stage = NegotiationStage.Collapsed "withdrawn" } },
                              managerEmployment gs
                          ) }

              let next, _ =
                  AppState.update (TransferMsg(AcceptIncomingOffer negotiation.Id)) closed

              match stageOf next negotiation.Id with
              | Some(NegotiationStage.Collapsed "withdrawn") -> ()
              | other -> failtestf "a closed bid stays closed, got %A" other ]
