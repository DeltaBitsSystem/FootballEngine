namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Core.Match
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Supervisors

/// What the user lives in a transfer window: rivals who go past his bid, clauses paid for his players, sellers who stop
/// listening and a last day played by rounds.
module MarketDramaTests =

    let private balance = BalanceConfig.defaultConfig
    let private engine = balance.World.Engine
    let private market = engine.Market
    let private world = lazy (WorldGenerationTests.generate 0xC02UL [])

    let private isLastDay (date: DateTime) =
        MarketConfig.windowOpen market date
        && not (MarketConfig.windowOpen market (date.AddDays 1.0))

    let private firstDay accepts (from: DateTime) =
        Seq.initInfinite (float >> from.AddDays) |> Seq.find accepts

    let private rich (club: ClubId) (gs: GameState) =
        { gs with
            Clubs =
                gs.Clubs
                |> Map.change
                    club
                    (Option.map (fun c ->
                        { c with
                            Finance =
                                { c.Finance with
                                    TransferBudget = 1_000_000_000m<eur>
                                    WageBudget = c.Finance.WageCommitment + 1_000_000_000m<eur> } })) }

    /// The generated world with no talks open, the window open for weeks and a user who can pay anything.
    let private start () =
        let gs: GameState = world.Value

        { gs with
            CurrentDate =
                gs.CurrentDate
                |> firstDay (MarketConfig.windowOpen market >> not)
                |> firstDay (MarketConfig.windowOpen market)
            PendingNegotiations = Map.empty
            Inbox = [] }
        |> rich gs.UserClubId

    let private context gs =
        WorldContext.create balance (WorldAgenda.eventsOn engine gs gs.CurrentDate) gs

    let private tomorrow (gs: GameState) =
        let next =
            { gs with
                CurrentDate = gs.CurrentDate.AddDays 1.0 }

        TransferSupervisor.advance (context next) next

    let private days count gs =
        [ 1..count ] |> List.fold (fun state _ -> tomorrow state) gs

    let private contracted (club: ClubId) (gs: GameState) =
        GameState.getSquad club gs
        |> List.filter (fun p -> (Player.contractOf p).IsSome)
        |> List.sortByDescending _.CurrentSkill

    let private otherClubs (gs: GameState) =
        gs.Clubs.Values
        |> Seq.filter (fun c -> c.Kind = ClubKind.Professional && c.Id <> gs.UserClubId)
        |> Seq.sortBy _.Id
        |> List.ofSeq

    let private openBid (buyer: ClubId) (player: Player) (fee: Money) (ceiling: Money option) (gs: GameState) =
        let negotiation =
            { Transfers.newNegotiation
                  gs
                  buyer
                  (Player.clubOf player).Value
                  player.Id
                  (OfferMade fee)
                  (gs.CurrentDate.AddDays(float market.NegotiationDays)) with
                MaxFee = ceiling }

        negotiation.Id, Transfers.register negotiation gs

    let private stageOf id (gs: GameState) = gs.PendingNegotiations[id].Stage

    let private expectOk result =
        match result with
        | Ok value -> value
        | Error error -> failtestf "refused: %A" error

    let private rivalTests =
        /// The user's bid for a player, and a rival with a bigger one.
        let contested () =
            let gs = start ()
            let seller, rival = (otherClubs gs)[0], (otherClubs gs)[1]
            let player = (contracted seller.Id gs)[5]
            let value = Player.playerValue player.CurrentSkill
            let mine, gs = openBid gs.UserClubId player value None (rich rival.Id gs)
            let _, gs = openBid rival.Id player (value * 1.2m) (Some(value * 1.3m)) gs
            mine, rival.Id, player, value, gs

        let beaten (gs: GameState) =
            gs.Inbox |> List.filter _.Content.IsBidBeaten

        testList
            "rivals"
            [ testCase "a rival who goes past the user's bid is named once, with his fee and the day of the answer"
              <| fun _ ->
                  let _, rival, player, value, gs = contested ()
                  let first = tomorrow gs

                  match beaten first with
                  | [ { Content = InboxContent.BidBeaten(club, about, fee, closes) } as message ] ->
                      Expect.equal (club, about, fee) (rival, player.Id, value * 1.2m) "who, for whom and how much"
                      Expect.isGreaterThan closes first.CurrentDate "there is time to answer"
                      Expect.isTrue message.RequiresAction "an advance stops for it"
                  | other -> failtestf "one message was expected, got %A" other

                  Expect.equal (beaten (TransferSupervisor.advance (context first) first)).Length 1 "not told twice"

              testCase "raising answers the message, and the raise that leads is the one the seller weighs"
              <| fun _ ->
                  let mine, _, _, value, gs = contested ()
                  let first = tomorrow gs

                  let raised =
                      Transfers.handle engine first (Revise(mine, value * 5m, None)) |> expectOk

                  Expect.equal (beaten raised).Head.ActionTaken (Some true) "answered"

                  Expect.equal
                      raised.PendingNegotiations[mine].BidsClose
                      first.PendingNegotiations[mine].BidsClose
                      "the seller answers on the same day"

                  match stageOf mine (tomorrow raised) with
                  | AwaitingPlayerResponse(fee, _) -> Expect.equal fee (value * 5m) "his bid won"
                  | other -> failtestf "the best bid should go through, got %A" other

              testCase "a user who does nothing loses to the rival by name"
              <| fun _ ->
                  let mine, rival, _, _, gs = contested ()

                  match stageOf mine (days market.BidWindowDays gs) with
                  | RejectedByClub(_, ClubRefusal.Outbid winner) -> Expect.equal winner rival "the one who won"
                  | other -> failtestf "outbid was expected, got %A" other

              testCase "after enough refusals the seller stops listening"
              <| fun _ ->
                  let gs = start ()
                  let player = (contracted (otherClubs gs).Head.Id gs)[5]
                  let low = Player.playerValue player.CurrentSkill * 0.01m
                  let id, opened = openBid gs.UserClubId player low None gs

                  let refusedAgain gs =
                      Transfers.handle engine gs (Revise(id, low, None))
                      |> expectOk
                      |> days market.BidWindowDays

                  let refused =
                      [ 2 .. market.TalksPatience ]
                      |> List.fold (fun state _ -> refusedAgain state) (days market.BidWindowDays opened)

                  Expect.equal refused.PendingNegotiations[id].Refusals market.TalksPatience "every no counts once"

                  Expect.equal
                      (Transfers.handle engine refused (Revise(id, low * 1000m, None)))
                      (Error TalksBroken)
                      "no fee reopens the talks"

                  Expect.isEmpty
                      (refused.Inbox
                       |> List.filter (fun m -> m.RequiresAction && m.ActionTaken <> Some true))
                      "and nothing is left asking for an answer" ]

    let private clauseTests =
        /// A club `gap` of reputation above the user's, paying `wages` times the going rate, meets the clause of his
        /// player number `index`.
        let paid (index: int) (gap: int) (wages: float) =
            let gs = start ()
            let buyer = (otherClubs gs)[0]
            let own = gs.Clubs[gs.UserClubId]
            let player = (contracted own.Id gs)[index]

            let clause =
                ContractRules.releaseClauseOf player
                |> Option.defaultWith (fun () -> failtest "he should have a clause")

            let gs = rich buyer.Id gs

            let gs =
                { gs with
                    Clubs =
                        gs.Clubs
                        |> Map.change
                            buyer.Id
                            (Option.map (fun c ->
                                { c with
                                    Reputation = own.Reputation + gap
                                    Finance = { c.Finance with WageScale = wages } })) }

            let id, gs = openBid buyer.Id player clause (Some clause) gs
            id, player, gs

        testList
            "release clause"
            [ testCase "the user is told once and has the whole answer time before his player decides"
              <| fun _ ->
                  let id, player, gs = paid 4 500 1.0
                  let first = tomorrow gs

                  let told (gs: GameState) =
                      gs.Inbox
                      |> List.choose (fun m ->
                          match m.Content with
                          | InboxContent.ClausePaid(_, p, _, closes) when p = player.Id -> Some closes
                          | _ -> None)

                  let closes = List.exactlyOne (told first)
                  Expect.equal (closes - first.CurrentDate.Date).Days (market.ClauseAnswerDays - 1) "the days left"
                  let eve = days (market.ClauseAnswerDays - 1) gs
                  Expect.equal (told eve).Length 1 "told once"
                  Expect.isTrue (stageOf id eve).IsOfferMade "still time"
                  Expect.isTrue (stageOf id (tomorrow eve)).IsAwaitingPlayerResponse "now it is the player's choice"

              testCase "the smallest raise that works keeps him, once, and is paid"
              <| fun _ ->
                  // A club a little bigger: enough to tempt him, not enough to beat a raise.
                  let id, player, gs =
                      List.allPairs [ 0..15 ] [ 0..250..3000 ]
                      |> Seq.map (fun (index, gap) -> paid index gap 1.0)
                      |> Seq.find (fun (id, player, gs) ->
                          match Renewals.keepTerms engine gs gs.PendingNegotiations[id] with
                          | Ok terms -> terms.Salary > (Player.contractOf player).Value.Salary
                          | Error _ -> false)

                  let wage (gs: GameState) =
                      (Player.contractOf gs.Players[player.Id]).Value.Salary

                  let kept = ManagerCommands.handle engine gs (KeepPlayer id) |> expectOk

                  Expect.equal
                      (kept.Clubs[gs.UserClubId].Finance.WageCommitment
                       - gs.Clubs[gs.UserClubId].Finance.WageCommitment)
                      (Finance.annualWage (wage kept - wage gs))
                      "the raise is on the wage bill"

                  Expect.equal
                      (Player.clubOf (days 8 kept).Players[player.Id])
                      (Some gs.UserClubId)
                      "he is still here a week later"

                  Expect.notEqual
                      (Player.clubOf (days 8 gs).Players[player.Id])
                      (Some gs.UserClubId)
                      "without it he leaves"

                  Expect.isError (ManagerCommands.handle engine kept (KeepPlayer id)) "the bid is over"

              testCase "no raise keeps a player from a club far above"
              <| fun _ ->
                  let id, _, gs = paid 4 8000 20.0

                  Expect.equal
                      (ManagerCommands.handle engine gs (KeepPlayer id))
                      (Error(KeepRefused RenewalRefusal.MindMadeUp))
                      "his mind is made up" ]

    let private deadlineTests =
        /// A bid no seller refuses, made on a day the window accepts or not.
        let bidOn accepts =
            let gs = start ()

            let gs =
                { gs with
                    CurrentDate = firstDay accepts gs.CurrentDate
                    // A club players want to join, so only the clock can spoil the deal.
                    Clubs =
                        gs.Clubs
                        |> Map.change
                            gs.UserClubId
                            (Option.map (fun c ->
                                { c with
                                    Reputation = 9_500
                                    Finance = { c.Finance with WageScale = 3.0 } })) }

            let player =
                otherClubs gs
                |> List.collect (fun c -> contracted c.Id gs)
                |> List.find (fun p ->
                    let buyer = gs.Clubs[gs.UserClubId]
                    let seller = gs.Clubs[(Player.clubOf p).Value]

                    not (TransferNegotiation.sellWouldBreakSquad market (contracted seller.Id gs) p.Id)
                    && (TransferNegotiation.playerResponse
                            market
                            engine.People
                            (Transfers.moveOf engine gs buyer seller p.Id)
                            p
                            (TransferNegotiation.offerSalaryFor market engine.People buyer p))
                        .IsContractOffered)

            let _, gs =
                openBid gs.UserClubId player (Player.playerValue player.CurrentSkill * 5m) None gs

            player.Id, gs

        testList
            "deadline day"
            [ testCase "a bid made on the last day can be signed before midnight, and no round is left over"
              <| fun _ ->
                  let player, gs = bidOn isLastDay

                  let night =
                      [ 1 .. market.DeadlineRounds + 2 ]
                      |> List.fold (fun state _ -> TransferSupervisor.playRound (context state) state) gs

                  Expect.equal (Player.clubOf night.Players[player]) (Some gs.UserClubId) "signed on the day"
                  Expect.equal night.CurrentDate gs.CurrentDate "without the date moving"
                  Expect.equal night.Market.DeadlineRounds market.DeadlineRounds "no more rounds than the day has"
                  Expect.equal (TransferSupervisor.roundsLeft market night) 0 "none left"

              testCase "a user who leaves the day early gets the same last hours"
              <| fun _ ->
                  let player, gs = bidOn isLastDay

                  match
                      WorldScheduler.executeDayWithBalance (balance, RunThroughMatches, WorldClockOps.init (), gs)
                  with
                  | Ok day ->
                      Expect.equal (Player.clubOf day.State.Players[player]) (Some gs.UserClubId) "signed overnight"
                      Expect.equal day.State.Market.DeadlineRounds 0 "a new day starts the count again"
                  | Error failure -> failtestf "the day failed: %A" failure

              testCase "an ordinary day has no rounds"
              <| fun _ ->
                  let _, gs = bidOn (fun d -> MarketConfig.windowOpen market d && not (isLastDay d))
                  Expect.equal (TransferSupervisor.roundsLeft market gs) 0 "none"

                  Expect.equal
                      (TransferSupervisor.playRound (context gs) gs).PendingNegotiations
                      gs.PendingNegotiations
                      "nobody answers early" ]

    let tests = testList "MarketDrama" [ rivalTests; clauseTests; deadlineTests ]
