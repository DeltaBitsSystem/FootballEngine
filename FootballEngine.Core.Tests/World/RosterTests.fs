namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.World

module RosterTests =

    let private world = lazy (WorldGenerationTests.generate 0xC02UL [])

    let private professional (gs: GameState) : Club list =
        gs.Clubs
        |> Map.values
        |> Seq.filter (fun club -> club.Kind = ClubKind.Professional)
        |> List.ofSeq

    /// The squad as the definition states it, from contracts and loans alone: the club's contracted and youth players,
    /// minus those on loan elsewhere, plus those on loan to it.
    let private expectedSquad (gs: GameState) (club: ClubId) : Set<PlayerId> =
        let owned =
            gs.Players
            |> Map.values
            |> Seq.filter (fun p -> Player.clubOf p = Some club && not (gs.Market.Loans.ContainsKey p.Id))
            |> Seq.map _.Id

        let loanedIn =
            gs.Market.Loans
            |> Map.values
            |> Seq.filter (fun loan -> loan.Destination = club)
            |> Seq.map _.Player

        Set.union (Set.ofSeq owned) (Set.ofSeq loanedIn)

    let private mismatches (gs: GameState) : string list =
        [ for club in professional gs do
              let listed = Set.ofList club.Squad
              let expected = expectedSquad gs club.Id

              if club.Squad.Length <> listed.Count then
                  yield $"club {int club.Id} lists a player twice"

              if listed <> expected then
                  yield $"club {int club.Id} squad {Set.toList listed} <> definition {Set.toList expected}" ]

    let private expectDefinition (what: string) (gs: GameState) =
        Expect.isEmpty (mismatches gs) $"{what}: every professional squad matches contracts and loans"

    let private contractedAt (club: ClubId) (gs: GameState) : Player =
        gs.Players
        |> Map.values
        |> Seq.find (fun p ->
            Player.contractOf p |> Option.isSome
            && Player.clubOf p = Some club
            && not (gs.Market.Loans.ContainsKey p.Id))

    let private twoClubs (gs: GameState) : ClubId * ClubId =
        match professional gs with
        | a :: b :: _ -> a.Id, b.Id
        | _ -> failtest "the world needs two professional clubs"

    let private loanOf (player: PlayerId) (origin: ClubId) (destination: ClubId) (gs: GameState) : LoanAgreement =
        { Player = player
          Origin = origin
          Destination = destination
          Starts = gs.CurrentDate
          Ends = gs.CurrentDate.AddMonths 6
          WageShareOrigin = 0.5m
          WageShareDestination = 0.5m
          BuyOption = None
          RecallDate = None }

    let private withLoan (loan: LoanAgreement) (gs: GameState) : GameState =
        match TransferMarket.startLoan loan gs.Market with
        | Ok market -> { gs with Market = market }
        | Error reason -> failtestf "loan did not start: %A" reason

    let private squadSet (club: ClubId) (gs: GameState) = Set.ofList gs.Clubs[club].Squad

    let private seasonViolations (gs: GameState) =
        WorldInvariants.check WorldEngineConfig.defaults gs
        |> List.filter (fun v -> v.Code = "SQUAD-AFFILIATION" || v.Code = "PLAYER-TWO-CLUBS")

    let tests =
        testList
            "Roster"
            [ testCase "a generated world satisfies the squad definition"
              <| fun _ -> expectDefinition "generated world" (world.Force())

              testCase "sign moves the player out of the old squad and into the new one exactly once"
              <| fun _ ->
                  let gs = world.Force()
                  let seller, buyer = twoClubs gs
                  let player = contractedAt seller gs

                  let contract =
                      { Salary = 1000m<eur>
                        ExpiryYear = gs.Season + 2
                        Clauses = ContractClauses.none }

                  let signed = Roster.sign buyer contract player.Id gs

                  Expect.isFalse (signed.Clubs[seller].Squad |> List.contains player.Id) "gone from the seller"

                  Expect.equal
                      (signed.Clubs[buyer].Squad |> List.filter ((=) player.Id))
                      [ player.Id ]
                      "listed once by the buyer"

                  Expect.equal
                      signed.Players[player.Id].Affiliation
                      (Contracted(buyer, contract))
                      "contracted to the buyer"

                  let twice = Roster.sign buyer contract player.Id signed

                  Expect.equal
                      (twice.Clubs[buyer].Squad |> List.filter ((=) player.Id))
                      [ player.Id ]
                      "signing again does not duplicate"

                  expectDefinition "after sign" signed

              testCase "a player out on loan cannot be sold until the loan ends"
              <| fun _ ->
                  let gs = world.Force()

                  let origin, destination, buyer =
                      match professional gs with
                      | a :: b :: c :: _ -> a.Id, b.Id, c.Id
                      | _ -> failtest "the world needs three professional clubs"

                  let player = contractedAt origin gs
                  let loaned = gs |> withLoan (loanOf player.Id origin destination gs)

                  let sale =
                      Transfer.complete
                          loaned.Clubs[buyer]
                          loaned.Clubs[origin]
                          loaned.Players[player.Id]
                          (Money.ofDecimal 1000m)
                          (Money.ofDecimal 1000m)
                          2
                          ContractClauses.none
                          loaned

                  Expect.isError sale "the lender cannot sell a player another club is fielding"
                  Expect.isEmpty (seasonViolations loaned) "the loan alone keeps him in one squad"

              testCase "release, enrolProspect and retire keep every squad equal to the definition"
              <| fun _ ->
                  let gs = world.Force()
                  let club, other = twoClubs gs
                  let player = contractedAt club gs

                  let released = Roster.release player.Id gs
                  Expect.equal released.Players[player.Id].Affiliation FreeAgent "release makes a free agent"
                  expectDefinition "after release" released

                  let enrolled = Roster.enrolProspect other player.Id released
                  Expect.equal enrolled.Players[player.Id].Affiliation (YouthProspect other) "a prospect of the club"
                  Expect.contains enrolled.Clubs[other].Squad player.Id "the prospect joins the squad"
                  expectDefinition "after enrolProspect" enrolled

                  let retired = Roster.retire player.Id enrolled
                  Expect.equal retired.Players[player.Id].Affiliation Retired "retire makes a retiree"
                  expectDefinition "after retire" retired

              testCase "loanOut then loanBack restores both squads"
              <| fun _ ->
                  let gs = world.Force()
                  let origin, destination = twoClubs gs
                  let player = contractedAt origin gs
                  let loan = loanOf player.Id origin destination gs

                  let loaned = Roster.loanOut player.Id destination gs |> withLoan loan

                  Expect.equal
                      loaned.Players[player.Id].Affiliation
                      player.Affiliation
                      "the contract owner is unchanged"

                  Expect.isFalse (squadSet origin loaned |> Set.contains player.Id) "out of the origin squad"
                  Expect.isTrue (squadSet destination loaned |> Set.contains player.Id) "in the destination squad"
                  expectDefinition "while on loan" loaned

                  let back =
                      { Roster.loanBack player.Id loaned with
                          Market =
                              { loaned.Market with
                                  Loans = loaned.Market.Loans.Remove player.Id } }

                  Expect.equal (squadSet origin back) (squadSet origin gs) "origin squad restored"
                  Expect.equal (squadSet destination back) (squadSet destination gs) "destination squad restored"
                  expectDefinition "after loanBack" back

              testCase "a season roll keeps a youth prospect and a loaned-in player in the right squads"
              <| fun _ ->
                  let gs = world.Force()
                  let origin, destination = twoClubs gs
                  let loanee = contractedAt origin gs
                  let prospect = contractedAt destination gs

                  let prepared =
                      Roster.release prospect.Id gs
                      |> Roster.enrolProspect destination prospect.Id
                      |> Roster.loanOut loanee.Id destination
                      |> withLoan (loanOf loanee.Id origin destination gs)

                  Expect.isEmpty (seasonViolations prepared) "the setup itself is lawful"

                  // Season 0 closes before any contract can run out, so only the rebuild itself is exercised.
                  let rolled = Roster.expireContracts 0 id prepared

                  Expect.contains rolled.Clubs[destination].Squad prospect.Id "the prospect stays in his club's squad"

                  Expect.contains
                      rolled.Clubs[destination].Squad
                      loanee.Id
                      "the loaned-in player stays in the destination"

                  Expect.isFalse
                      (squadSet origin rolled |> Set.contains loanee.Id)
                      "and is not back in the origin squad"

                  expectDefinition "after the roll" rolled
                  Expect.isEmpty (seasonViolations rolled) "no squad violation after the roll"

                  let expiring = Roster.expireContracts prepared.Season id prepared
                  Expect.isEmpty (seasonViolations expiring) "no squad violation after expiries"

              testCase "a call-up fills a national squad without touching contracts, and dissolving empties it"
              <| fun _ ->
                  let gs = world.Force()
                  let club, _ = twoClubs gs

                  let national =
                      { gs.Clubs[club] with
                          Id = ClubId 9999
                          Kind = ClubKind.NationalTeam(CountryCode "TST")
                          Squad = [] }

                  let withNational =
                      { gs with
                          Clubs = gs.Clubs |> Map.add national.Id national }

                  let called = gs.Clubs[club].Squad |> List.truncate 3
                  let up = Roster.callUp national.Id called withNational
                  Expect.equal up.Clubs[national.Id].Squad called "the call-up is the squad"
                  Expect.equal up.Players withNational.Players "no affiliation changed"
                  Expect.equal up.Clubs[club].Squad gs.Clubs[club].Squad "the club keeps its players"

                  let dissolved = Roster.dissolveCallUp national.Id up
                  Expect.isEmpty dissolved.Clubs[national.Id].Squad "dissolved" ]

    /// A full season simulation, so it runs only in the full tier.
    let seasonTests =
        testList
            "Roster season"
            [ testCase "a season advance ends with no squad or ownership violation"
              <| fun _ ->
                  let balance = BalanceConfig.defaultConfig

                  match WorldRunner.simulateRestOfSeasonWithBalance balance (WorldClockOps.init ()) (world.Force()) with
                  | Error error -> failtestf "season did not simulate: %A" error
                  | Ok result ->
                      Expect.isEmpty (seasonViolations result.SeasonFinalGs) "before the roll"
                      Expect.isEmpty (seasonViolations result.NextSeasonGs) "after the roll" ]
