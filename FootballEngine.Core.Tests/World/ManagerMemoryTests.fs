namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Pulse
open FootballEngine.Core.Tests.Infrastructure

/// What people remember of the user's manager and the three decisions that read it.
module ManagerMemoryTests =

    let private engine = WorldEngineConfig.defaults
    let private config = engine.Memory
    let private day0 = WorldGenerationTests.startDate.Date

    let private memory (kind: ManagerMemoryKind) (date: DateTime) : ManagerMemory =
        { Date = date
          Club = ClubId 1
          Kind = kind
          Weight = ManagerMemory.weightOf config kind }

    let private world () =
        WorldGenerationTests.generate 0x3E30UL []

    let private squad (gs: GameState) =
        GameState.getUserSquad gs
        |> List.filter (fun p -> (Player.contractOf p).IsSome)
        |> PlayerStories.bySkill

    let private withPlayer (pid: PlayerId) (update: Player -> Player) (gs: GameState) : GameState =
        GameState.updatePlayer (update gs.Players[pid]) gs

    let private rememberTimes (count: int) (kind: ManagerMemoryKind) (pid: PlayerId) (gs: GameState) : GameState =
        [ 1..count ]
        |> List.fold (fun state _ -> ManagerTrust.remember config day0 kind pid state) gs

    let private kindsOf (pid: PlayerId) (gs: GameState) =
        ManagerTrust.memoriesOf gs pid |> List.map _.Kind

    let private withContract (update: ContractInfo -> ContractInfo) (p: Player) : Player =
        match p.Affiliation with
        | Contracted(club, contract) ->
            { p with
                Affiliation = Contracted(club, update contract) }
        | _ -> p

    let private withSpell (appearances: int) (club: ClubId) (p: Player) : Player =
        { p with
            History =
                [ { Club = club
                    From = day0.AddYears -3
                    Until = None
                    Appearances = appearances
                    Goals = 0
                    Youth = false
                    SkillAtJoin = p.CurrentSkill } ] }

    let private trustTests =
        testList
            "Trust"
            [ testCase "a memory loses half its weight in a half life, and an offence lasts longer than a favour"
              <| fun _ ->
                  let later years = day0.AddDays(365.25 * years)
                  let favour = memory ManagerMemoryKind.GaveDebut day0
                  let offence = memory ManagerMemoryKind.PromiseBroken day0

                  Expect.equal (ManagerMemory.trust config [ favour ] day0) config.GaveDebut "full weight on the day"

                  // A half life is counted in days, so half a day of rounding is allowed.
                  Expect.floatClose
                      { absolute = 0.01; relative = 0.0 }
                      (ManagerMemory.strength config (later config.GoodHalfLifeYears) favour)
                      (float config.GaveDebut / 2.0)
                      "half after the good half life"

                  let kept m years =
                      ManagerMemory.strength config (later years) m / float m.Weight

                  Expect.isGreaterThan (kept offence 4.0) (kept favour 4.0) "the offence is the one that lasts"

              testCase "trust stays inside -100..100 however many memories there are"
              <| fun _ ->
                  let many kind = List.replicate 50 (memory kind day0)
                  Expect.equal (ManagerMemory.trust config (many ManagerMemoryKind.PromiseBroken) day0) -100 "floor"
                  Expect.equal (ManagerMemory.trust config (many ManagerMemoryKind.GaveDebut) day0) 100 "ceiling"
                  Expect.equal (ManagerMemory.trust config [] day0) 0 "nobody remembered is neutral"

              testCase "over the cap the faintest memory goes and the deep ones stay"
              <| fun _ ->
                  let betrayal = memory ManagerMemoryKind.ReleasedYoung (day0.AddYears -2)

                  let full =
                      [ 1 .. config.MaxPerPerson + 4 ]
                      |> List.fold
                          (fun acc i ->
                              ManagerMemory.add
                                  config
                                  (memory ManagerMemoryKind.GrantedLeave (day0.AddDays(float i)))
                                  acc)
                          [ betrayal ]

                  Expect.equal full.Length config.MaxPerPerson "capped"
                  Expect.contains full betrayal "the oldest is also the deepest, and it stays"

              testCase "the season roll forgets what has faded and whoever left the game, and keeps the rest"
              <| fun _ ->
                  let gs = world ()
                  let players = squad gs
                  let faded, fresh, gone = players[0].Id, players[1].Id, players[2].Id

                  let state =
                      { gs with
                          ManagerMemories =
                              Map.ofList
                                  [ faded, [ memory ManagerMemoryKind.GrantedLeave (day0.AddYears -12) ]
                                    fresh, [ memory ManagerMemoryKind.PromiseBroken (day0.AddYears -1) ]
                                    gone, [ memory ManagerMemoryKind.PromiseBroken day0 ] ]
                          Players = gs.Players |> Map.remove gone }
                      |> ManagerTrust.prune config

                  Expect.equal (state.ManagerMemories |> Map.keys |> List.ofSeq) [ fresh ] "only the live, fresh memory"

              testCase "nobody remembers a manager without a club"
              <| fun _ ->
                  let gs = world ()
                  let pid = (squad gs).Head.Id

                  let unemployed =
                      { gs with
                          Staff =
                              gs.Staff
                              |> Map.change
                                  gs.UserStaffId
                                  (Option.map (fun s ->
                                      { s with
                                          Contract = None
                                          Status = Unemployed })) }

                  let after =
                      ManagerTrust.remember config day0 ManagerMemoryKind.PromiseBroken pid unemployed

                  Expect.isEmpty after.ManagerMemories "nothing is written" ]

    /// The user bids for a player who would say yes to a stranger by a hair, or no by a hair; memory decides.
    let private signingTests =
        let answerTo (memories: ManagerMemoryKind option) (reputationGap: int) (buyerIsUser: bool) =
            let gs = world ()
            let user = gs.Clubs[gs.UserClubId]
            let inWindow = DateTime(gs.Season, 7, 10)

            let seller =
                gs.Clubs.Values
                |> Seq.filter (fun c -> c.Kind = ClubKind.Professional && c.Id <> user.Id && c.Squad.Length > 26)
                |> Seq.head

            let buyer =
                if buyerIsUser then
                    user
                else
                    gs.Clubs.Values
                    |> Seq.filter (fun c -> c.Kind = ClubKind.Professional && c.Id <> user.Id && c.Id <> seller.Id)
                    |> Seq.head

            let target =
                GameState.getSquad seller.Id gs
                |> List.filter (fun p -> p.Position <> GK && (Player.contractOf p).IsSome)
                |> PlayerStories.bySkill
                |> List.last

            let rich (reputation: int) (club: Club) =
                { club with
                    Reputation = reputation
                    Finance =
                        { club.Finance with
                            Cash = 900_000_000m<eur>
                            TransferBudget = 500_000_000m<eur>
                            WageBudget = 900_000_000m<eur> } }

            let salary = TransferNegotiation.demandOf engine.Market buyer target

            let bid =
                Transfers.newNegotiation
                    gs
                    buyer.Id
                    seller.Id
                    target.Id
                    (NegotiationStage.AwaitingPlayerResponse(1_000_000m<eur>, salary))
                    (inWindow.AddDays 10.0)

            // No squads on either side, so only reputation and memory are weighed.
            let state =
                { gs with
                    Clubs =
                        gs.Clubs
                        |> Map.add buyer.Id (rich (5000 - reputationGap) { buyer with Squad = [] })
                        |> Map.add seller.Id (rich 5000 { seller with Squad = [ target.Id ] }) }
                |> withPlayer target.Id (fun p ->
                    { p with
                        History = []
                        Mood = PlayerMood.create 70 })
                |> fun g ->
                    match memories with
                    | Some kind -> rememberTimes 3 kind target.Id g
                    | None -> g
                |> Transfers.register bid

            let today = { state with CurrentDate = inWindow }

            let next =
                FootballEngine.World.Supervisors.TransferSupervisor.advance (WorldTestContext.at today) today

            Player.clubOf next.Players[target.Id] = Some buyer.Id

        testList
            "Signing"
            [ testCase "a player the manager lied to turns down the move a stranger accepts"
              <| fun _ ->
                  Expect.isTrue (answerTo None -300 true) "a stranger takes a small step up"
                  Expect.isFalse (answerTo (Some ManagerMemoryKind.PromiseBroken) -300 true) "he does not"

              testCase "a player who trusts the manager takes a step down a stranger refuses"
              <| fun _ ->
                  Expect.isFalse (answerTo None 300 true) "a stranger does not go down"
                  Expect.isTrue (answerTo (Some ManagerMemoryKind.GaveDebut) 300 true) "he comes for the manager"

              testCase "what he thinks of the user means nothing to another club"
              <| fun _ ->
                  Expect.isTrue
                      (answerTo (Some ManagerMemoryKind.PromiseBroken) -300 false)
                      "another club gets the stranger's answer" ]

    let private readerTests =
        testList
            "Renewals, promises and morale"
            [ testCase "trust moves the wage he asks to stay, and under the line he does not sign"
              <| fun _ ->
                  let gs = world ()
                  let pid = (squad gs |> List.item 4).Id

                  let expiring =
                      gs |> withPlayer pid (withContract (fun c -> { c with ExpiryYear = gs.Season }))

                  let asks kind =
                      match kind with
                      | None -> Renewals.terms engine expiring pid
                      | Some(kind, times) -> Renewals.terms engine (rememberTimes times kind pid expiring) pid

                  let salary result =
                      match result with
                      | Ok(terms: RenewalTerms) -> terms.Salary
                      | Error refusal -> failtest $"he refused: {refusal}"

                  let neutral = salary (asks None)
                  Expect.isLessThan (salary (asks (Some(ManagerMemoryKind.GaveDebut, 1)))) neutral "a friend asks less"

                  Expect.isGreaterThan
                      (salary (asks (Some(ManagerMemoryKind.PromiseBroken, 1))))
                      neutral
                      "a man lied to once asks more"

                  Expect.equal
                      (asks (Some(ManagerMemoryKind.PromiseBroken, 3)))
                      (Error RenewalRefusal.DoesNotTrustYou)
                      "lied to three times, he leaves"

              testCase "a renewal goes through the manager's command and changes contract, wages, mood and memory"
              <| fun _ ->
                  let gs = world ()
                  let pid = (squad gs |> List.item 4).Id

                  let expiring =
                      gs
                      |> withPlayer pid (fun p ->
                          { withContract (fun c -> { c with ExpiryYear = gs.Season }) p with
                              Mood =
                                  { PlayerMood.create 50 with
                                      Unrest = Some UnrestReason.ContractStalled
                                      UnrestWeeks = 2
                                      TransferListed = false } })

                  let terms =
                      Renewals.terms engine expiring pid
                      |> function
                          | Ok terms -> terms
                          | Error refusal -> failtest $"he refused: {refusal}"

                  match ManagerCommands.handle engine expiring (RenewContract pid) with
                  | Error error -> failtest $"the command was refused: {error}"
                  | Ok after ->
                      let contract = (Player.contractOf after.Players[pid]).Value
                      Expect.equal contract.ExpiryYear terms.ExpiryYear "the new end"
                      Expect.isGreaterThan contract.ExpiryYear gs.Season "past this season"
                      Expect.equal contract.Salary terms.Salary "the wage he asked for"
                      Expect.isNone after.Players[pid].Mood.Unrest "the grievance ends"
                      Expect.equal (kindsOf pid after) [ ManagerMemoryKind.RenewedInDoubt ] "he remembers it"

                      Expect.equal
                          after.Clubs[gs.UserClubId].Finance.WageCommitment
                          (Economy.refreshWageCommitments after).Clubs[gs.UserClubId].Finance.WageCommitment
                          "the commitment is the bill of the contracts that exist"

                      Expect.equal
                          (ManagerCommands.handle engine after (RenewContract pid))
                          (Error(RenewalRefused RenewalRefusal.AlreadyLong))
                          "nothing to renew twice"

              testCase "the user cannot renew somebody else's player"
              <| fun _ ->
                  let gs = world ()

                  let other =
                      gs.Players.Values
                      |> Seq.find (fun p -> (Player.contractOf p).IsSome && Player.clubOf p <> Some gs.UserClubId)

                  Expect.equal
                      (Renewals.terms engine gs other.Id)
                      (Error RenewalRefusal.NotYourPlayer)
                      "he is not the manager's to renew"

              testCase "a promise lifts a neutral player and does nothing for one who no longer believes"
              <| fun _ ->
                  let gs = world ()
                  let pid = (squad gs).Head.Id
                  let calm = gs |> withPlayer pid (fun p -> { p with Mood = PlayerMood.create 50 })

                  let lift state =
                      (SituationTerms.promise engine day0 MoraleCause.PlayingTimePromised 10 pid state)
                          .Players[pid]
                          .Mood.Morale
                      - 50

                  Expect.equal (lift calm) 10 "a word taken at its plain value"
                  Expect.equal (lift (rememberTimes 2 ManagerMemoryKind.PromiseBroken pid calm)) 0 "just words"
                  Expect.isGreaterThan (lift (rememberTimes 1 ManagerMemoryKind.GaveDebut pid calm)) 10 "he believes it"

              testCase "the same words land better on a friend and worse on somebody hurt"
              <| fun _ ->
                  let move trust delta =
                      ManagerTrust.moraleMove config trust delta

                  Expect.equal (move 0 -10) -10 "neutral"
                  Expect.isGreaterThan (move 80 -10) -10 "a friend takes a no better"
                  Expect.isLessThan (move -80 -10) -10 "somebody hurt takes it worse"
                  Expect.isGreaterThan (move 80 10) 10 "praise from a friend lifts more"
                  Expect.isLessThan (move -80 10) 10 "and less from somebody he does not trust" ]

    let private factTests =
        let transferOf (gs: GameState) (pid: PlayerId) (route: TransferPath) =
            let buyer =
                gs.Clubs.Values
                |> Seq.find (fun c -> c.Kind = ClubKind.Professional && c.Id <> gs.UserClubId)

            { gs with
                PulseQueues =
                    PulseQueues.recordTransfer
                        { Player = pid
                          From = Some gs.UserClubId
                          To = buyer.Id
                          Fee = 1_000_000m<eur>
                          Date = day0
                          Route = route }
                        gs.PulseQueues }

        testList
            "Facts that are remembered"
            [ testCase "a young debut at the user's club is remembered once, and a veteran or second match is not"
              <| fun _ ->
                  let gs = world ()
                  let players = squad gs

                  let youngId = players[0].Id
                  let secondId = players[1].Id
                  let vetId = players[2].Id

                  let gs =
                      gs
                      |> withPlayer youngId (fun p -> { p with Birthday = day0.AddYears(-19) })
                      |> withPlayer secondId (fun p -> { p with Birthday = day0.AddYears(-19) })
                      |> withPlayer vetId (fun p ->
                          { p with
                              Birthday = day0.AddYears(-28)
                              History = p.History |> List.filter (fun s -> not s.Youth) })

                  let played (matches: int) (pid: PlayerId) : PlayerAppearance =
                      { Player = pid
                        Matches = matches
                        GoalsAfter = 0
                        GoalsInMatch = 0 }

                  let after =
                      { gs with
                          PulseQueues =
                              { gs.PulseQueues with
                                  Appearances = [ played 1 youngId; played 2 secondId; played 1 vetId ] } }
                      |> PeopleMemories.daily engine [] day0

                  Expect.equal (kindsOf youngId after) [ ManagerMemoryKind.GaveDebut ] "the young debutant remembers"
                  Expect.isEmpty (kindsOf secondId after) "a second match is nothing new"
                  Expect.isEmpty (kindsOf vetId after) "a 28-year-old veteran is not given a career debut"

              testCase "a sale is against his will unless he asked for it or the clause was paid"
              <| fun _ ->
                  let gs = world ()
                  let pid = (squad gs).Head.Id

                  let settled =
                      gs
                      |> withPlayer pid (fun p ->
                          { withSpell 60 gs.UserClubId p with
                              Mood = PlayerMood.create 70 })

                  let remembered state =
                      PeopleMemories.daily engine [] day0 state |> kindsOf pid

                  Expect.equal
                      (remembered (transferOf settled pid TransferPath.Negotiated))
                      [ ManagerMemoryKind.SoldAgainstWill ]
                      "he never asked to go"

                  let asked =
                      settled
                      |> withPlayer pid (fun p ->
                          { p with
                              Mood = { p.Mood with TransferListed = true } })

                  Expect.equal
                      (remembered (transferOf asked pid TransferPath.Negotiated))
                      [ ManagerMemoryKind.AllowedMove ]
                      "he asked, and he was let go"

                  Expect.isEmpty
                      (remembered (transferOf settled pid TransferPath.ReleaseClause))
                      "a paid clause is nobody's decision"

                  let passing = settled |> withPlayer pid (withSpell 3 gs.UserClubId)

                  Expect.isEmpty
                      (remembered (transferOf passing pid TransferPath.Negotiated))
                      "three matches are not a home"

              testCase "two months on the bench are remembered the week they are reached"
              <| fun _ ->
                  let gs = world ()
                  let pid = (squad gs).Head.Id

                  let benched weeks =
                      gs
                      |> withPlayer pid (fun p ->
                          { p with
                              Mood = { p.Mood with BenchWeeks = weeks } })
                      |> PeopleMemories.daily engine [ WeekStarts ] day0
                      |> kindsOf pid

                  Expect.isEmpty (benched (config.LeftOutWeeks - 1)) "not yet"
                  Expect.equal (benched config.LeftOutWeeks) [ ManagerMemoryKind.LeftOut ] "two months"
                  Expect.isEmpty (benched (config.LeftOutWeeks + 1)) "already told"

              testCase
                  "at the roll a title is remembered by those who played, and a contract left to run out by its owner"
              <| fun _ ->
                  let gs = world ()
                  let players = squad gs
                  let played, spectator, forgotten = players[0].Id, players[1].Id, players[2].Id

                  let league =
                      gs.Competitions.Values
                      |> Seq.find (fun c ->
                          match c.Type with
                          | NationalLeague _ -> List.contains gs.UserClubId c.ClubIds
                          | _ -> false)

                  let finished =
                      gs
                      |> withPlayer played (withSpell 30 gs.UserClubId)
                      |> withPlayer spectator (withSpell 2 gs.UserClubId)
                      |> withPlayer forgotten (withSpell 80 gs.UserClubId)

                  let rolled =
                      { finished with
                          Season = gs.Season + 1
                          CurrentDate = DateTime(gs.Season + 1, 7, 1)
                          SeasonHistory =
                              [ { Season = gs.Season
                                  CompetitionIds = [ league.Id ]
                                  Winners = [ league.Id, gs.UserClubId ]
                                  Promoted = []
                                  Relegated = []
                                  CompletedOn = gs.CurrentDate } ] }
                      |> withPlayer forgotten (fun p -> { p with Affiliation = FreeAgent })
                      |> PeopleMemories.closeSeason engine finished

                  Expect.equal (kindsOf played rolled) [ ManagerMemoryKind.TrophyTogether ] "he won it with him"
                  Expect.isEmpty (kindsOf spectator rolled) "two matches are not a title"

                  Expect.equal
                      (kindsOf forgotten rolled)
                      [ ManagerMemoryKind.LetGoForFree; ManagerMemoryKind.TrophyTogether ]
                      "champion, and nobody called him"

              testCase "a manager's listing outlasts the week, and a grievance's does not"
              <| fun _ ->
                  let gs = world ()
                  let players = squad gs |> List.rev
                  let listed, sulking = players[0].Id, players[1].Id

                  let after =
                      gs
                      |> SituationTerms.list listed
                      |> withPlayer sulking (fun p ->
                          { p with
                              Mood = { p.Mood with TransferListed = true } })
                      |> PlayerStories.weekly WorldPulseConfig.defaults day0
                      |> fst

                  Expect.isTrue after.Players[listed].Mood.TransferListed "the manager's word stands"
                  Expect.isFalse after.Players[sulking].Mood.TransferListed "a request with no cause left is dropped" ]

    let private storyTests =
        let matchDay = day0.AddDays 1.0

        /// The user's club loses 0-1 to an opponent whose first player remembers the manager as `kind` says.
        let meeting (kind: ManagerMemoryKind option) (knockout: bool) (scores: bool) (played: bool) =
            let gs = world ()

            let league =
                gs.Competitions.Values
                |> Seq.find (fun c ->
                    match c.Type with
                    | NationalLeague _ -> List.contains gs.UserClubId c.ClubIds
                    | _ -> false)

            let opponent = league.ClubIds |> List.find ((<>) gs.UserClubId)
            let player = (GameState.getSquad opponent gs).Head

            let fixture =
                { Id = MatchId 770_001
                  CompetitionId = league.Id
                  Round = if knockout then Some(KnockoutRound 8) else None
                  HomeClubId = opponent
                  AwayClubId = gs.UserClubId
                  ScheduledDate = matchDay
                  Played = played
                  HomeScore = if played then Some 1 else None
                  AwayScore = if played then Some 0 else None
                  Events =
                    if scores then
                        [ { Tick = 0<FootballEngine.Core.Match.subtick>
                            Data =
                              FootballEngine.Core.Match.EventData.Goal(
                                  FootballEngine.Core.Match.ClubSide.Home,
                                  Some player.Id,
                                  None,
                                  0.1
                              ) } ]
                    else
                        []
                  Review = None
                  Plans = None }

            let state =
                { gs with
                    Competitions =
                        gs.Competitions
                        |> Map.add
                            league.Id
                            { league with
                                Fixtures = Map.ofList [ fixture.Id, fixture ] }
                    PulseQueues =
                        { gs.PulseQueues with
                            Appearances =
                                [ { Player = player.Id
                                    Matches = 60
                                    GoalsAfter = 0
                                    GoalsInMatch = 0 } ] } }

            let state =
                match kind with
                | Some kind -> ManagerTrust.remember config day0 kind player.Id state
                | None -> state

            player.Id, opponent, state

        let stories (date: DateTime) (state: GameState) =
            MemoryStories.detect config (MatchFacts.newlyPlayed date state) date state

        testList
            "Stories"
            [ testCase "a man let go for free who knocks the manager out is the headline, with the act and its date"
              <| fun _ ->
                  let pid, opponent, state =
                      meeting (Some ManagerMemoryKind.LetGoForFree) true true true

                  let memory = memory ManagerMemoryKind.LetGoForFree day0

                  match stories matchDay state with
                  | [ kind, importance, _, _, players ] ->
                      Expect.equal players [ pid ] "it is about him"
                      Expect.equal importance NewsImportance.Headline "nothing else that day matters more"

                      match kind with
                      | NewsKind.SettlesScore(p, club, scored, eliminated, remembered) ->
                          Expect.equal (p, club, scored, eliminated) (pid, opponent, true, true) "what he did"

                          Expect.equal
                              (remembered.Kind, remembered.Date)
                              (memory.Kind, memory.Date)
                              "and what was done to him, when"
                      | other -> failtest $"another story: {other}"
                  | other -> failtest $"expected one story, found {other.Length}"

              testCase "a goal in the league is a major story, for a grievance and for a debt of gratitude alike"
              <| fun _ ->
                  for kind in [ ManagerMemoryKind.PromiseBroken; ManagerMemoryKind.GoodFarewell ] do
                      let _, _, state = meeting (Some kind) false true true

                      match stories matchDay state with
                      | [ NewsKind.SettlesScore(_, _, true, false, m), importance, _, _, _ ] ->
                          Expect.equal m.Kind kind "the memory is named"
                          Expect.equal importance NewsImportance.Major "a major story"
                      | other -> failtest $"expected one score settled, found {other.Length}"

              testCase "playing in the side that knocks him out counts, and playing in a league win does not"
              <| fun _ ->
                  let told knockout =
                      let _, _, state = meeting (Some ManagerMemoryKind.ReleasedYoung) knockout false true
                      stories matchDay state

                  Expect.equal (told true).Length 1 "he was there"
                  Expect.isEmpty (told false) "a league match without a goal is only a match"

              testCase "a player with nothing to remember, or little, is not a story"
              <| fun _ ->
                  for kind in [ None; Some ManagerMemoryKind.GrantedLeave ] do
                      let _, _, state = meeting kind true true true
                      Expect.isEmpty (stories matchDay state) "no strong feeling"

              testCase "two days before the match the press asks him, and only then"
              <| fun _ ->
                  let pid, opponent, state =
                      meeting (Some ManagerMemoryKind.PromiseBroken) false false false

                  let days n = matchDay.AddDays(float -n)

                  match stories (days config.FacesPreviewDays) state with
                  | [ NewsKind.RemembersManager(p, occasion, m), _, _, _, _ ] ->
                      Expect.equal (p, occasion) (pid, MemoryOccasion.Faces opponent) "he is the next opponent's"
                      Expect.equal m.Kind ManagerMemoryKind.PromiseBroken "and says what for"
                  | other -> failtest $"expected one preview, found {other.Length}"

                  Expect.isEmpty (stories (days (config.FacesPreviewDays + 1)) state) "not before"
                  Expect.isEmpty (stories (days (config.FacesPreviewDays - 1)) state) "nor again"

              testCase "bidding for him and signing him each bring the memory up once"
              <| fun _ ->
                  let pid, opponent, state =
                      meeting (Some ManagerMemoryKind.PromiseBroken) false false false

                  let quiet = { state with Competitions = Map.empty }

                  let bid =
                      Transfers.newNegotiation
                          quiet
                          quiet.UserClubId
                          opponent
                          pid
                          (NegotiationStage.OfferMade 1_000_000m<eur>)
                          (day0.AddDays 10.0)

                  let occasions gs =
                      stories day0 gs
                      |> List.choose (fun (kind, _, _, _, _) ->
                          match kind with
                          | NewsKind.RemembersManager(_, occasion, _) -> Some occasion
                          | _ -> None)

                  let bidding = quiet |> Transfers.register bid
                  Expect.equal (occasions bidding) [ MemoryOccasion.Bids ] "the bid"

                  let seen =
                      { bidding with
                          PulseQueues =
                              { bidding.PulseQueues with
                                  NegotiationsSeen = Set.singleton bid.Id } }

                  Expect.isEmpty (occasions seen) "the same talks are not news twice"

                  let signed =
                      { quiet with
                          PulseQueues =
                              PulseQueues.recordTransfer
                                  { Player = pid
                                    From = Some opponent
                                    To = quiet.UserClubId
                                    Fee = 1_000_000m<eur>
                                    Date = day0
                                    Route = TransferPath.Negotiated }
                                  quiet.PulseQueues }

                  Expect.equal (occasions signed) [ MemoryOccasion.Signs ] "the signing" ]

    let tests =
        testList "Manager memory" [ trustTests; signingTests; readerTests; factTests; storyTests ]
