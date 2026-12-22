namespace FootballEngine.Core.Tests.World

open FootballEngine

open Expecto
open FootballEngine.Domain
open FootballEngine.Core.Tests.Infrastructure
open FootballEngine.World.Phases

/// A stadium paid for by its club: what is offered, what it costs, and what changes the day it opens.
module StadiumWorksTests =

    let private config = WorldEngineConfig.defaults
    let private stadium = config.Stadium
    let private world = lazy (WorldGenerationTests.generate 0x57ADUL [])

    let private plans =
        [ for seed in 1..60 do
              for seats in [ 6000; 20000; 45000 ] -> Stadium.forCapacity seed seats ]

    let private userClub (gs: GameState) = gs.Clubs[gs.UserClubId]

    let private withUserCash cash (gs: GameState) =
        let club = userClub gs

        { gs with
            Clubs =
                gs.Clubs
                |> Map.add
                    club.Id
                    { club with
                        Finance =
                            { club.Finance with
                                Cash = cash
                                Control = FinancialControl.Clear } } }

    let private rich () =
        withUserCash 900_000_000m<eur> (world.Force())

    let private extension (gs: GameState) =
        Stadium.extensions stadium (userClub gs).Stadium |> List.head

    let private build work gs =
        ManagerCommands.handle config gs (BuildStadium work)

    let private started work gs =
        match build work gs with
        | Ok next -> next
        | Error error -> failtestf "refused: %A" error

    let private finish (gs: GameState) =
        match (userClub gs).StadiumProject with
        | None -> failtest "no works under way"
        | Some project ->
            let on date =
                let day = { gs with CurrentDate = date }
                FinancePhase.run (WorldTestContext.onAgendaDay day) day

            on (project.Opens.AddDays -1.0), on project.Opens

    let tests =
        testList
            "StadiumWorks"
            [ testCase "every extension adds seats or cover, takes time and costs money"
              <| fun _ ->
                  for plan in plans do
                      for quote in Stadium.extensions stadium plan do
                          Expect.isGreaterThan quote.Cost stadium.SiteCost $"%A{quote.Work} is priced"
                          Expect.isGreaterThan quote.Days stadium.SetupDays $"%A{quote.Work} takes time"
                          Expect.equal quote.Result.DesignSeed plan.DesignSeed "the ground keeps its character"

                          match quote.Work with
                          | RoofStand _ -> Expect.equal quote.SeatsGained 0 "a roof adds no seats"
                          | _ -> Expect.isGreaterThan quote.SeatsGained 0 $"%A{quote.Work} adds seats"

              testCase "any ground can be extended until its design is complete"
              <| fun _ ->
                  for seed in 1..40 do
                      let rec grow plan steps =
                          match Stadium.extensions stadium plan with
                          | [] -> plan, steps
                          | quotes when steps < 60 -> grow (List.last quotes).Result (steps + 1)
                          | _ -> failtest $"seed {seed} never ends"

                      let full, _ = grow (Stadium.forCapacity seed 5000) 0
                      Expect.isTrue full.CornersClosed $"seed {seed}: the corners close"

                      for side in Stadium.sides do
                          let works = Stadium.works full side
                          Expect.equal works.Phase (Stadium.lastPhase (Stadium.section seed)) $"seed {seed} %A{side}"
                          Expect.isTrue works.Roofed $"seed {seed} %A{side} is roofed"

                      Expect.isGreaterThan (Stadium.capacity full) 40000 $"seed {seed} becomes a big ground"

              testCase "new grounds look different from each other and are the same offers every day"
              <| fun _ ->
                  for plan in plans do
                      let offers = Stadium.newGrounds stadium plan
                      Expect.hasLength offers stadium.NewGroundDesigns "a choice"
                      Expect.equal (Stadium.newGrounds stadium plan) offers "the offers stand"

                      let faces =
                          offers |> List.map (fun quote -> Stadium.envelope quote.Result.DesignSeed)

                      Expect.hasLength (List.distinct faces) offers.Length "no two alike"

                      for quote in offers do
                          Expect.isGreaterThan quote.SeatsGained 0 "a move is a step up"

                          let next = Stadium.newGrounds stadium quote.Result |> List.map _.Result.DesignSeed

                          Expect.isFalse
                              (offers |> List.exists (fun old -> List.contains old.Result.DesignSeed next))
                              "after moving, the designs left behind are gone"

              testCase "building takes the money once and leaves the ground as it is until it opens"
              <| fun _ ->
                  let gs = rich ()
                  let quote = extension gs
                  let next = started quote.Work gs
                  let club = userClub next
                  Expect.equal club.Finance.Cash ((userClub gs).Finance.Cash - quote.Cost) "paid in full"
                  Expect.equal club.Stadium (userClub gs).Stadium "still the old ground"

                  let rows =
                      club.Finance.Ledger
                      |> List.filter (fun entry -> entry.Cause = LedgerCause.StadiumWorks quote.Work)

                  Expect.hasLength rows 1 "one line in the books"

                  for KeyValue(id, other) in gs.Clubs do
                      if id <> club.Id then
                          Expect.equal next.Clubs[id] other "nobody else pays"

                  Expect.equal
                      (build quote.Work next)
                      (Error(StadiumRefused StadiumRefusal.WorksUnderWay))
                      "one work at a time"

              testCase "the works open on their day, not before, and the manager is told"
              <| fun _ ->
                  let gs = rich ()
                  let quote = extension gs
                  let dayBefore, opening = finish (started quote.Work gs)
                  Expect.equal (userClub dayBefore).Stadium (userClub gs).Stadium "not yet"
                  Expect.isSome (userClub dayBefore).StadiumProject "still building"
                  Expect.equal (userClub opening).Stadium quote.Result "open"
                  Expect.isNone (userClub opening).StadiumProject "nothing under way"

                  let told (state: GameState) =
                      state.Inbox
                      |> List.filter (fun message ->
                          match message.Content with
                          | InboxContent.StadiumOpened(id, work, seats) ->
                              id = gs.UserClubId && work = quote.Work && seats = Stadium.capacity quote.Result
                          | _ -> false)
                      |> List.length

                  Expect.equal (told dayBefore, told opening) (0, 1) "one message, on the day"

              testCase "a new ground replaces the old one with the design that was chosen"
              <| fun _ ->
                  let gs = rich ()
                  let quote = Stadium.newGrounds stadium (userClub gs).Stadium |> List.item 1
                  let _, opening = finish (started quote.Work gs)
                  Expect.equal (userClub opening).Stadium quote.Result "the chosen design"

                  Expect.notEqual
                      (userClub opening).Stadium.DesignSeed
                      (userClub gs).Stadium.DesignSeed
                      "another ground"

              testCase "the board's reserve is not for building, and only offers can be ordered"
              <| fun _ ->
                  let gs = rich ()
                  let quote = extension gs
                  let reserve = (userClub gs).Finance.BoardPolicy.MinimumCashReserve
                  let short = withUserCash (quote.Cost + reserve - 1m<eur>) gs

                  Expect.equal
                      (build quote.Work short)
                      (Error(StadiumRefused(StadiumRefusal.ShortOf 1m<eur>)))
                      "one euro short"

                  Expect.isOk (build quote.Work (withUserCash (quote.Cost + reserve) gs)) "exactly enough"

                  Expect.equal
                      (build (MoveTo -5) gs)
                      (Error(StadiumRefused StadiumRefusal.NotOnOffer))
                      "a design nobody drew"

              testCase "a club run by the computer builds only when its crowd no longer fits"
              <| fun _ ->
                  let gs = rich ()
                  let club = userClub gs
                  let seats = float (Stadium.capacity club.Stadium)

                  let after crowd =
                      StadiumWorks.buildForCrowd stadium crowd gs.CurrentDate club

                  Expect.equal (after (seats * 0.9)) club "room to spare"
                  let crowded = after (seats * 1.2)
                  Expect.isSome crowded.StadiumProject "a full house builds"
                  Expect.isLessThan crowded.Finance.Cash club.Finance.Cash "and pays"
                  Expect.equal (StadiumWorks.buildForCrowd stadium (seats * 2.0) gs.CurrentDate crowded) crowded "once" ]
