namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World

module TransfersTests =

    let private market = WorldEngineConfig.defaults.Market
    let private engine = WorldEngineConfig.defaults

    let private world = lazy (WorldGenerationTests.generate 0xC02UL [])

    let private nextDay (date: DateTime) = date.AddDays 1.0

    let private firstDay (isOpen: bool) (from: DateTime) =
        Seq.initInfinite (float >> from.AddDays)
        |> Seq.find (fun date -> MarketConfig.windowOpen market date = isOpen)

    /// The generated world moved to a day on which the window is open, with a user club that can pay anything.
    let private openState () : GameState =
        let gs: GameState = world.Value
        let user = gs.Clubs[gs.UserClubId]

        { gs with
            CurrentDate = firstDay true gs.CurrentDate
            Clubs =
                gs.Clubs
                |> Map.add
                    user.Id
                    { user with
                        Finance =
                            { user.Finance with
                                TransferBudget = 1_000_000_000m<eur>
                                WageBudget = user.Finance.WageCommitment + 1_000_000_000m<eur> } } }

    let private closedState () : GameState =
        let gs = openState ()

        { gs with
            CurrentDate = firstDay false gs.CurrentDate }

    /// Players of AI clubs, in a fixed order, each with the club that holds him.
    let private targets (gs: GameState) : Player list =
        gs.Players.Values
        |> Seq.filter (fun p ->
            match Player.clubOf p with
            | Some club -> club <> gs.UserClubId && (Player.contractOf p).IsSome
            | None -> false)
        |> Seq.sortBy _.Id
        |> List.ofSeq

    let private decide gs command = Transfers.decide engine gs command

    let private handle gs command = Transfers.handle engine gs command

    let private expectOk (result: Result<'a, TransferError>) : 'a =
        match result with
        | Ok value -> value
        | Error error -> failtestf "expected Ok, got %A" error

    let private withNegotiation (stage: NegotiationStage) (gs: GameState) : GameState * Negotiation =
        let player = (targets gs).Head
        let seller = (Player.clubOf player).Value

        let negotiation =
            Transfers.newNegotiation gs gs.UserClubId seller player.Id stage gs.CurrentDate

        Transfers.register negotiation gs, negotiation

    let private stageOf (gs: GameState) (id: NegotiationId) = gs.PendingNegotiations[id].Stage

    let private offerTests =
        testList
            "MakeOffer"
            [ testCase "outside the window the offer is refused and nothing changes"
              <| fun _ ->
                  let gs = closedState ()
                  let player = (targets gs).Head

                  Expect.equal
                      (handle gs (MakeOffer(gs.UserClubId, player.Id, 1_000m<eur>)))
                      (Error WindowClosed)
                      "the window is closed"

              testCase "a buyer who cannot pay the fee is refused"
              <| fun _ ->
                  let gs = openState ()
                  let player = (targets gs).Head

                  Expect.equal
                      (handle gs (MakeOffer(gs.UserClubId, player.Id, 10_000_000_000m<eur>)))
                      (Error CannotAfford)
                      "the fee is beyond the budget"

              testCase "an offer opens one negotiation in OfferMade with the fee and the deadline"
              <| fun _ ->
                  let gs = openState ()
                  let player = (targets gs).Head
                  let fee = 1_000_000m<eur>
                  let next = handle gs (MakeOffer(gs.UserClubId, player.Id, fee)) |> expectOk

                  Expect.equal next.PendingNegotiations.Count (gs.PendingNegotiations.Count + 1) "one more negotiation"

                  let opened =
                      next.PendingNegotiations.Values
                      |> Seq.find (fun n -> not (gs.PendingNegotiations.ContainsKey n.Id))

                  Expect.equal opened.Stage (OfferMade fee) "the fee is on the table"
                  Expect.equal opened.BuyerClubId gs.UserClubId "the user is the buyer"
                  Expect.equal opened.SellerClubId (Player.clubOf player).Value "the holder is the seller"

                  Expect.equal
                      opened.Deadline
                      (gs.CurrentDate.AddDays(float market.NegotiationDays))
                      "the talks lapse after NegotiationDays"

              testCase "two successive offers get distinct ids"
              <| fun _ ->
                  let gs = openState ()
                  let first, second = (targets gs).[0], (targets gs).[1]

                  let both =
                      handle gs (MakeOffer(gs.UserClubId, first.Id, 1_000_000m<eur>))
                      |> expectOk
                      |> fun next -> handle next (MakeOffer(gs.UserClubId, second.Id, 1_000_000m<eur>)) |> expectOk

                  let ids = both.PendingNegotiations |> Map.keys |> List.ofSeq

                  Expect.equal (List.distinct ids |> List.length) (gs.PendingNegotiations.Count + 2) "distinct ids"
                  Expect.isTrue (both.Ids.Negotiation > gs.Ids.Negotiation + 1) "the counter moved past both" ]

    let private reviseTests =
        let fee0, salary0 = 1_000m<eur>, 500m<eur>
        let newFee, newSalary = 2_000m<eur>, 700m<eur>

        let case (name: string) (stage: NegotiationStage) (salary: Money option) (expected: NegotiationStage) =
            testCase name
            <| fun _ ->
                let gs, negotiation = withNegotiation stage (openState ())
                let next = handle gs (Revise(negotiation.Id, newFee, salary)) |> expectOk
                Expect.equal (stageOf next negotiation.Id) expected "the stage after the revision"

        testList
            "Revise"
            [ case
                  "a player who refused takes a new wage"
                  (RejectedByPlayer(fee0, salary0, PlayerRefusal.WageBelow newSalary))
                  (Some newSalary)
                  (AwaitingPlayerResponse(newFee, newSalary))
              case
                  "a player who refused, no new wage, is bid again"
                  (RejectedByPlayer(fee0, salary0, PlayerRefusal.WageBelow newSalary))
                  None
                  (OfferMade newFee)
              case
                  "a refused club is bid again"
                  (RejectedByClub(fee0, ClubRefusal.FeeTooLow))
                  (Some newSalary)
                  (OfferMade newFee)
              case "a counter is answered with a new bid" (CounterReceived(fee0, 1_500m<eur>)) None (OfferMade newFee)
              case
                  "a waiting player keeps the fee and gets the new wage"
                  (AwaitingPlayerResponse(fee0, salary0))
                  (Some newSalary)
                  (AwaitingPlayerResponse(fee0, newSalary))
              case
                  "a waiting player without a new wage is bid again"
                  (AwaitingPlayerResponse(fee0, salary0))
                  None
                  (OfferMade newFee)
              testCase "a better offer after a refusal is answered instead of lapsing overnight"
              <| fun _ ->
                  let day = openState().CurrentDate

                  // The day a window opens, so the talks have weeks ahead of them.
                  let opens = firstDay true (firstDay false day)

                  let start =
                      { openState () with
                          CurrentDate = opens }

                  let player = (targets start).Head
                  let value = Player.playerValue player.CurrentSkill

                  let tomorrow (gs: GameState) =
                      let next =
                          { gs with
                              CurrentDate = gs.CurrentDate.AddDays 1.0 }

                      let ctx =
                          WorldContext.create FootballEngine.Core.Match.BalanceConfig.defaultConfig [] next

                      FootballEngine.World.Supervisors.TransferSupervisor.advance ctx next

                  let id = Transfers.nextNegotiationId start

                  let refused =
                      handle start (MakeOffer(start.UserClubId, player.Id, value * 0.01m))
                      |> expectOk
                      |> fun gs -> [ 1 .. market.BidWindowDays ] |> List.fold (fun state _ -> tomorrow state) gs

                  match stageOf refused id with
                  | RejectedByClub _ -> ()
                  | other -> failtestf "a hundredth of his value should be refused, got %A" other

                  let improved =
                      handle refused (Revise(id, value * 1.1m, None)) |> expectOk |> tomorrow

                  match stageOf improved id with
                  | OfferMade fee -> Expect.equal fee (value * 1.1m) "the new bid is on the table"
                  | other -> failtestf "the new bid should wait for its answer, got %A" other

              testCase "an unknown negotiation is refused"
              <| fun _ ->
                  Expect.equal
                      (handle (openState ()) (Revise(NegotiationId 999_999, newFee, None)))
                      (Error UnknownNegotiation)
                      "nothing to revise" ]

    let private closeTests =
        testList
            "Clear and Withdraw"
            [ testCase "an open negotiation cannot be cleared"
              <| fun _ ->
                  let gs, negotiation = withNegotiation (OfferMade 1_000m<eur>) (openState ())
                  Expect.equal (handle gs (Clear negotiation.Id)) (Error NegotiationNotOpen) "still alive"

              testCase "a collapsed negotiation is removed"
              <| fun _ ->
                  let gs, negotiation =
                      withNegotiation (Collapsed CollapseReason.NoFunds) (openState ())

                  let next = handle gs (Clear negotiation.Id) |> expectOk
                  Expect.isFalse (next.PendingNegotiations.ContainsKey negotiation.Id) "removed"

              testCase "withdrawing collapses the talks on today's date"
              <| fun _ ->
                  let gs, negotiation = withNegotiation (OfferMade 1_000m<eur>) (openState ())
                  let next = handle gs (Withdraw negotiation.Id) |> expectOk
                  Expect.equal (stageOf next negotiation.Id) (Collapsed CollapseReason.Withdrawn) "withdrawn"
                  Expect.equal next.PendingNegotiations[negotiation.Id].Deadline gs.CurrentDate "closed today" ]

    let private answerTests =
        testList
            "AnswerBid"
            [ testCase "a bid for a player of another club is not the user's to answer"
              <| fun _ ->
                  let gs, negotiation = withNegotiation (OfferMade 1_000m<eur>) (openState ())

                  Expect.notEqual negotiation.SellerClubId gs.UserClubId "the user is not the seller"
                  Expect.equal (handle gs (AnswerBid(negotiation.Id, true))) (Error NotYourNegotiation) "refused"

              testCase "only a bid on the table can be answered"
              <| fun _ ->
                  let gs, negotiation =
                      withNegotiation (Collapsed CollapseReason.NoFunds) (openState ())

                  Expect.equal (handle gs (AnswerBid(negotiation.Id, false))) (Error NegotiationNotOpen) "closed" ]

    let private completedTests =
        testList
            "Completed transfers"
            [ testCase "a completed fee deal is recorded once with its fee"
              <| fun _ ->
                  let gs = openState ()
                  let player = (targets gs).Head
                  let seller = gs.Clubs[(Player.clubOf player).Value]
                  let buyer = gs.Clubs[gs.UserClubId]
                  let fee = 1_000m<eur>

                  let done' =
                      match Transfer.complete buyer seller player fee 500m<eur> 3 ContractClauses.none gs with
                      | Ok state -> state
                      | Error reason -> failtestf "the transfer should complete: %s" reason

                  Expect.equal
                      done'.Market.Completed
                      [ { Player = player.Id
                          From = Some seller.Id
                          To = buyer.Id
                          Fee = fee
                          Date = gs.CurrentDate
                          Route = TransferPath.Negotiated } ]
                      "one record, newest first"

              testCase "a failed completion records nothing"
              <| fun _ ->
                  let gs = openState ()
                  let player = (targets gs).Head
                  let seller = gs.Clubs[(Player.clubOf player).Value]

                  let missing =
                      { gs.Clubs[gs.UserClubId] with
                          Id = ClubId 987_654 }

                  match Transfer.complete missing seller player 1_000m<eur> 500m<eur> 3 ContractClauses.none gs with
                  | Ok _ -> failtest "a club outside the game cannot buy"
                  | Error _ -> Expect.isEmpty gs.Market.Completed "nothing was recorded"

              testCase "a free agent signing is recorded with no fee and no previous club"
              <| fun _ ->
                  let gs = openState ()
                  let player = (targets gs).Head
                  let released = Transfer.release player.Id gs

                  let signed =
                      Transfer.signFreeAgent gs.UserClubId 500m<eur> 2 ContractClauses.none player.Id released

                  Expect.equal
                      signed.Market.Completed
                      [ { Player = player.Id
                          From = None
                          To = gs.UserClubId
                          Fee = Money.zero
                          Date = gs.CurrentDate
                          Route = TransferPath.FreeAgent } ]
                      "the signing is in the market's record"

              testCase "the season roll keeps this season and the one before only"
              <| fun _ ->
                  let record year =
                      { Player = PlayerId 1
                        From = None
                        To = ClubId 1
                        Fee = Money.zero
                        Date = DateTime(year, 8, 1)
                        Route = TransferPath.FreeAgent }

                  let market =
                      { MarketState.empty with
                          Completed = [ record 2034; record 2033; record 2032 ] }

                  Expect.equal
                      (MarketState.pruneCompleted 2034 market).Completed
                      [ record 2034; record 2033 ]
                      "the season before the previous one is dropped" ]

    let tests =
        testList "Transfers" [ offerTests; reviseTests; closeTests; answerTests; completedTests ]
