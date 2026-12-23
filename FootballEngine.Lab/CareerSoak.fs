namespace FootballEngine.Lab

open FootballEngine

open System
open System.Collections.Generic
open System.IO
open FootballEngine.Core.Match
open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World
open FootballEngine.World.Agents
open FootballEngine.World.Phases
open FootballEngine.World.Pulse

/// Three managers who start at the same club of the same world and work in different ways. What they end up being known
/// for, what they are good at and who offers them a job have to differ, or the manager's character says nothing.
module CareerSoak =

    open PeopleSoak

    /// One way of managing.
    type private Manner =
        {
            Name: string
            /// The answers he gives when he can, the first one possible; none of them leaves it to luck.
            Answers: SituationChoice list
            /// Every Monday.
            Squad: GameState -> GameState
            /// Before each of his matches.
            Team: GameState -> GameState
            /// Whether he leaves his club every summer.
            Moves: bool
        }

    let private isHomegrown (gs: GameState) (p: Player) =
        p.History |> List.exists (fun s -> s.Youth && s.Club = gs.UserClubId)

    /// Sends out the best team for a shape, with `first` in it whatever their level.
    let private field (shape: Formation) (first: GameState -> Player list) (gs: GameState) : GameState =
        match GameState.managedClub gs with
        | None -> gs
        | Some club ->
            let fit = squadOf gs |> List.filter (fun p -> p.Status = Available)
            let chosen = first gs

            let isChosen (p: Player) =
                chosen |> List.exists (fun c -> c.Id = p.Id)

            // A chosen player takes the place of the best of his position, so the shape stays whole.
            let left =
                chosen
                |> List.fold
                    (fun (kept: Player list) player ->
                        kept
                        |> List.filter (fun p -> p.Position = player.Position && not (isChosen p))
                        |> List.sortByDescending _.CurrentSkill
                        |> List.tryHead
                        |> Option.map (fun rival -> kept |> List.filter (fun p -> p.Id <> rival.Id))
                        |> Option.defaultValue kept)
                    fit

            let philosophy = gs.Staff[gs.UserStaffId].Mind.Philosophy
            GameState.setLineup club (Some(LineupOps.autoLineup philosophy None left shape)) gs

    /// Youngsters of the club who have not played yet, one a match.
    let private uncapped (gs: GameState) : Player list =
        squadOf gs
        |> List.filter (fun p ->
            p.Status = Available
            && isHomegrown gs p
            && SituationTerms.appearancesFor gs.UserClubId p = 0)
        |> List.sortBy (fun p -> -p.CurrentSkill, p.Id)
        |> List.truncate 1

    /// Whoever he owes a place in the team.
    let private owedMinutes (gs: GameState) : Player list =
        SituationFollowUps.activePromises gs
        |> List.choose (fun p ->
            match p.FollowUp with
            | PlayingTimePromiseDue(player, _, _)
            | FarewellDue(player, _, _)
            | TrialDue(player, _) -> Some player
            | _ -> None)
        |> List.distinct
        |> List.choose gs.Players.TryFind
        |> List.filter (fun p -> p.Status = Available && Player.clubOf p = Some gs.UserClubId)

    /// Brings up the best of the academy, a few a year, whatever the size of the squad.
    let private promote (gs: GameState) : GameState =
        if (uncapped gs).IsEmpty && gs.CurrentDate.Day <= 7 then
            promoteBest 17 gs
        else
            gs

    /// Buys the best player the money reaches, all through the window, and sells the worst to make room for him.
    let private spend (gs: GameState) : GameState =
        let club = gs.Clubs[gs.UserClubId]

        let mine =
            gs.PendingNegotiations.Values
            |> Seq.filter (fun n -> n.BuyerClubId = club.Id && not (Negotiation.isClosed n))
            |> Seq.length

        if mine >= 3 || not (MarketConfig.windowOpen engine.Market gs.CurrentDate) then
            gs
        else
            let tried = gs.PendingNegotiations.Values |> Seq.map _.PlayerId |> Set.ofSeq

            gs.Players.Values
            |> Seq.filter (fun p ->
                not (tried.Contains p.Id)
                && Player.clubOf p
                   |> Option.exists (fun id -> id <> club.Id && gs.Clubs[id].Reputation <= club.Reputation + 500)
                && TransferNegotiation.canAfford
                    club
                    (Player.playerValue p.CurrentSkill * 1.5m)
                    (TransferNegotiation.offerSalaryFor engine.Market engine.People club p))
            |> Seq.sortBy (fun p -> -p.CurrentSkill, p.Id)
            |> Seq.tryHead
            |> Option.map (fun p ->
                command
                    (ManagerCommand.Transfer(MakeOffer(club.Id, p.Id, TransferNegotiation.suggestedFee p * 1.5m)))
                    gs)
            |> Option.defaultValue gs

    /// The builder starts low and pays what he is asked: a player nobody needs goes for less than he is worth.
    let private openingBid = 0.8m

    /// Signs the best youngster of a club no bigger than his, one talk at a time.
    let private signYoung (gs: GameState) : GameState =
        let club = gs.Clubs[gs.UserClubId]

        let talking =
            gs.PendingNegotiations.Values
            |> Seq.exists (fun n -> n.BuyerClubId = club.Id && not (Negotiation.isClosed n))

        if talking || not (MarketConfig.windowOpen engine.Market gs.CurrentDate) then
            gs
        else
            let tried = gs.PendingNegotiations.Values |> Seq.map _.PlayerId |> Set.ofSeq

            gs.Players.Values
            |> Seq.filter (fun p ->
                Player.age gs.CurrentDate p <= engine.Character.YoungAge
                && not (tried.Contains p.Id)
                && Player.clubOf p
                   |> Option.exists (fun id -> id <> club.Id && gs.Clubs[id].Reputation <= club.Reputation)
                && TransferNegotiation.canAfford
                    club
                    (Player.playerValue p.CurrentSkill)
                    (TransferNegotiation.offerSalaryFor engine.Market engine.People club p))
            |> Seq.sortBy (fun p -> -p.CurrentSkill, p.Id)
            |> Seq.tryHead
            |> Option.map (fun p ->
                command
                    (ManagerCommand.Transfer(MakeOffer(club.Id, p.Id, TransferNegotiation.suggestedFee p * openingBid)))
                    gs)
            |> Option.defaultValue gs

    let private builder =
        { Name = "youth builder"
          Answers =
            [ SituationChoice.PromoteNow
              SituationChoice.GiveHimARun
              SituationChoice.PairWithVeteran
              // He promises only what is in his hands: a place in the team, never a contract or a transfer.
              SituationChoice.RaiseSalary
              SituationChoice.RefuseDemand
              SituationChoice.GrantLeave
              SituationChoice.PromisePlayingTime
              SituationChoice.HonourMovePromise
              SituationChoice.AcceptMove
              SituationChoice.SitThemDown
              SituationChoice.GiveLastYear
              SituationChoice.PayForSettling
              SituationChoice.HoldMeeting
              SituationChoice.OfferStaffJob
              SituationChoice.AskForTime ]
          Squad = promote >> signYoung >> fill
          Team = field Formation.F433 (fun gs -> owedMinutes gs @ uncapped gs |> List.distinctBy _.Id)
          Moves = false }

    /// Skill of the free agents the spender settles for, as a share of the squad's median.
    let private benchBar = 0.7

    let private spender =
        { Name = "big spender"
          Answers =
            // He tells everybody what they want to hear and forgets it.
            [ SituationChoice.PromiseNextSummer
              SituationChoice.PromiseMoveNextSummer
              SituationChoice.GoBackOnMove
              SituationChoice.PromisePlayingTime
              SituationChoice.PrepareFarewell
              SituationChoice.LetGo
              SituationChoice.KeepTheEleven
              SituationChoice.RefuseLeave
              SituationChoice.AnswerBack
              SituationChoice.AcceptBoardTerms
              SituationChoice.DeclineMentor
              SituationChoice.TakeHimOut ]
          // Out of money he fills the bench with whoever is free, never with the club's own youngsters.
          Squad = spend >> signFree benchBar
          Team =
            fun gs ->
                let shapes = [ Formation.F442; Formation.F4231; Formation.F352; Formation.F433 ]

                field shapes[gs.CurrentDate.DayOfYear / 7 % shapes.Length] (fun _ -> []) gs
          Moves = false }

    let private hopper =
        { Name = "job hopper"
          Answers = []
          Squad = buy >> fill
          Team =
            // Whatever suits the men he finds at each club.
            fun gs -> field (LineupOps.bestFormation (squadOf gs)) (fun _ -> []) gs
          Moves = true }

    let private answer (manner: Manner) (gs: GameState) : GameState =
        gs.Situations
        |> List.filter SituationRules.isOpen
        |> List.fold
            (fun state situation ->
                let possible =
                    situation.Options
                    |> List.filter (fun o -> (Situations.refusalOf engine pulse state situation o).IsNone)

                let choice =
                    manner.Answers
                    |> List.tryFind (fun wanted -> List.contains wanted possible)
                    |> Option.orElseWith (fun () ->
                        if possible.IsEmpty then
                            None
                        else
                            let roll =
                                PulseRandom.roll (
                                    PulseRandom.seedFor
                                        state.ExecutionSeed
                                        state.CurrentDate
                                        "soak-answer"
                                        (SituationId.value situation.Id)
                                )

                            Some possible[int (roll * float possible.Length)])

                match choice with
                | Some choice ->
                    Situations.answer engine pulse situation.Id choice state
                    |> Result.defaultValue state
                | None -> state)
            gs

    /// Leaves, and takes the offer of the country he has worked in least, so his career crosses borders when it can.
    let private leave (gs: GameState) : GameState =
        let free =
            Career.resign gs.CurrentDate gs.UserStaffId gs
            |> JobMarket.refresh engine.Character pulse true gs.CurrentDate

        let worked =
            ManagerTraits.stints free
            |> List.countBy (fun s -> free.Clubs[s.Club].Nationality)
            |> Map.ofList

        let offers =
            free.JobOffers
            |> List.filter (fun o -> free.Clubs[o.ClubId].Kind = ClubKind.Professional)
            |> List.sortBy (fun o -> worked |> Map.tryFind free.Clubs[o.ClubId].Nationality |> Option.defaultValue 0)

        match offers with
        | [] -> gs
        | best :: _ -> JobMarket.accept pulse gs.CurrentDate best.Id free |> Result.defaultValue gs

    /// The clubs that would come for him if he were free today, over three months, and what each kind of them is.
    let private offersToday (gs: GameState) : (string * JobOffer) list =
        let free = Career.resign gs.CurrentDate gs.UserStaffId { gs with JobOffers = [] }

        let _, found =
            [ 0..12 ]
            |> List.fold
                (fun (state: GameState, found: JobOffer list) week ->
                    let day = gs.CurrentDate.AddDays(7.0 * float week)

                    let next =
                        JobMarket.refresh engine.Character pulse true day { state with CurrentDate = day }

                    // Offers expire and the boards ask again; each club counts once.
                    let asked = found |> List.map _.ClubId |> Set.ofList

                    let fresh = next.JobOffers |> List.filter (fun o -> not (asked.Contains o.ClubId))

                    next, found @ fresh)
                (free, [])

        found
        |> List.map (fun offer ->
            let club = gs.Clubs[offer.ClubId]

            let kind =
                [ if club.BoardConfidence < pulse.BoardWarningThreshold then
                      "in crisis"
                  if club.Reputation > ManagerStanding.at engine.Character gs club then
                      "above him"
                  if ManagerStanding.home gs <> Some club.Nationality then
                      "abroad" ]
                |> function
                    | [] -> "ordinary"
                    | kinds -> String.concat ", " kinds

            kind, offer)

    /// The study of his last match. The soak plays his matches with the quick model, which leaves no evidence; the desktop
    /// plays them with the full engine and records the shape he sent out.
    let private study (balance: BalanceConfig) (day: DateTime) (gs: GameState) : GameState =
        gs.Competitions.Values
        |> Seq.collect (fun comp -> comp.Fixtures.Values)
        |> Seq.filter (fun f ->
            f.ScheduledDate.Date = day.Date
            && MatchFixture.involves gs.UserClubId f
            && not (MatchFixture.isPending f))
        |> Seq.tryHead
        |> Option.bind (fun f -> MatchPhase.userMatchRecord balance.Scout gs f 0 0 [])
        |> Option.map (fun record -> GamePlanner.recordUserMatch balance.RivalManager record gs)
        |> Option.defaultValue gs

    /// What clubs spend on fees in two seasons over their wage budget: the scale the big spender is measured on.
    let private spendingScale (out: TextWriter) (gs: GameState) =
        let paid =
            gs.Market.Completed
            |> List.groupBy _.To
            |> List.map (fun (club, bought) -> club, bought |> List.sumBy (fun t -> Money.toFloat t.Fee))
            |> Map.ofList

        let shares =
            gs.Clubs.Values
            |> Seq.filter (fun c -> c.Kind = ClubKind.Professional && c.Finance.WageBudget > 0m<eur>)
            |> Seq.map (fun c ->
                (paid.TryFind c.Id |> Option.defaultValue 0.0)
                / Money.toFloat c.Finance.WageBudget)
            |> Seq.sort
            |> Array.ofSeq

        let at share =
            int (100.0 * shares[int (share * float (shares.Length - 1))])

        fprintfn
            out
            "    fees over wage budget, two seasons, all clubs: median %d%%, 75th %d%%, 90th %d%%, 97th %d%%, top %d%%"
            (at 0.5)
            (at 0.75)
            (at 0.9)
            (at 0.97)
            (at 1.0)

    /// What a fee is worth against the player's value, and how far a signing grows, in every club's deals: the scales
    /// good business and a good eye are measured on.
    let private marketScale (out: TextWriter) (gs: GameState) =
        let quantiles name (values: float seq) =
            let sorted = values |> Seq.sort |> Array.ofSeq

            if sorted.Length > 0 then
                let at share =
                    sorted[int (share * float (sorted.Length - 1))]

                fprintfn
                    out
                    "    %s (%d): 5th %.2f, 25th %.2f, median %.2f, 75th %.2f, 95th %.2f"
                    name
                    sorted.Length
                    (at 0.05)
                    (at 0.25)
                    (at 0.5)
                    (at 0.75)
                    (at 0.95)

        gs.Market.Completed
        |> Seq.filter (fun t -> t.Fee > 0m<eur> && t.Route = TransferPath.Negotiated)
        |> Seq.choose (fun t ->
            gs.Players.TryFind t.Player
            |> Option.map (fun p -> Money.toFloat t.Fee / Money.toFloat (Player.playerValue p.CurrentSkill)))
        |> quantiles "fee over value"

        gs.Players.Values
        |> Seq.collect (fun p ->
            p.History
            |> Seq.filter (fun s ->
                Player.clubOf p = Some s.Club
                && s.Until.IsNone
                && not s.Youth
                && (gs.CurrentDate - s.From).TotalDays > 365.0)
            |> Seq.map (fun s -> float (p.CurrentSkill - s.SkillAtJoin)))
        |> quantiles "growth since signing, a year or more"

    // The band the market is held to in `market`, over the settled seasons. A managed career needs its own reading: the
    // days the user plays run in another order, and rivals once lost their gates on them without any other run noticing.
    let private rivalsPaidBand = 1.0, 4.0
    let private settledFrom = 3

    /// Moves for a fee this season into each top-division club the user does not manage.
    let private rivalsPaid (gs: GameState) : float =
        let opened = WorldInvariants.seasonStart engine gs.Season

        let top =
            Economy.leagueIndex gs
            |> Map.filter (fun id (level, _) -> level = 0 && id <> gs.UserClubId)

        let paid =
            gs.Market.Completed
            |> List.filter (fun t -> t.Date >= opened && t.Fee > 0m<eur> && top.ContainsKey t.To)

        float paid.Length / float (max 1 top.Count)

    type private Outcome =
        { Manner: string
          RivalsPaid: float list
          Known: Set<ManagerTrait>
          Kinds: Map<string, int>
          Reasons: Map<ManagerTrait, int>
          Failure: string option
          Report: string }

    let private describe (out: TextWriter) (gs: GameState) =
        let config = engine.Character

        fprintfn
            out
            "    abilities: %s"
            (ManagerAbilities.all
             |> List.map (fun a ->
                 $"{a} {ManagerAbilities.level config gs a} ({gs.Manager.Points |> Map.tryFind a |> Option.defaultValue 0} points)")
             |> String.concat ", ")

        for who in ManagerTraits.all do
            let r = ManagerTraits.read config gs who
            let mark = if ManagerTraits.has gs who then "*" else " "
            fprintfn out "    %s %-18s %d of %d (against %d)" mark (string who) r.Have r.Need r.Against

        fprintfn
            out
            "    standing: %s"
            (gs.Manager.Regard
             |> Map.toList
             |> List.map (fun (c, _) -> $"{c} {ManagerStanding.inCountry config gs c}")
             |> String.concat ", ")

    let private play (resolved: ResolvedDataSet) (seasons: int) (seed: uint64) (manner: Manner) : Outcome =
        match WorldGen.generateNewGame resolved seed (DateTime(2026, 7, 1)) "ARG" "Soak" [ "BRA"; "URU" ] with
        | Error error -> failwithf "could not generate the world: %A" error.Diagnostics
        | Ok generated ->
            let balance = CareerBalance.forSave None

            use out = new StringWriter()

            let mutable gs =
                match ManagerCommands.startCareer (midTableClub generated) None generated with
                | Ok started -> started
                | Error error -> failwithf "could not start the career: %A" error

            let mutable clock = WorldClockOps.init ()
            let mutable failure = None
            let mutable season = 1
            let timeline = ResizeArray<string>()
            let rivals = ResizeArray<float>()
            let real = Dictionary<int, JobOffer>()
            // Every summer, since one summer depends on which boards happen to be in trouble.
            let offers = ResizeArray<string * JobOffer>()
            let mutable known = gs.Manager.Traits

            fprintfn out "  %s" manner.Name

            while failure.IsNone && season <= seasons do
                let nextStart = WorldInvariants.seasonStart engine (gs.Season + 1)
                let mutable days = 0

                while failure.IsNone
                      && not (seasonComplete gs)
                      && days < maxDaysPerSeason
                      && gs.CurrentDate.AddDays 1.0 < nextStart do
                    match playDay manner.Team balance clock gs with
                    | Error message -> failure <- Some message
                    | Ok(played, nextClock) ->
                        let state = study balance played.CurrentDate played
                        clock <- nextClock

                        for offer in state.JobOffers do
                            real[JobOfferId.value offer.Id] <- offer

                        for KeyValue(who, since) in state.Manager.Traits do
                            if not (known.ContainsKey who) then
                                timeline.Add $"{since:``yyyy-MM``} +{who}"

                        for KeyValue(who, _) in known do
                            if not (state.Manager.Traits.ContainsKey who) then
                                timeline.Add $"{state.CurrentDate:``yyyy-MM``} -{who}"

                        known <- state.Manager.Traits
                        let managed = state |> answer manner |> answerBids |> meetCounters

                        gs <-
                            (if managed.CurrentDate.DayOfWeek = DayOfWeek.Monday then
                                 manner.Squad managed
                             else
                                 managed)
                            |> fun s ->
                                if s.CurrentDate.Day = 1 && s.CurrentDate.Month <> 6 then
                                    renew s
                                else
                                    s
                            |> steadyBoard

                    days <- days + 1

                rivals.Add(rivalsPaid gs)
                let club = gs.Clubs[gs.UserClubId]

                let bought =
                    gs.Market.Completed |> List.filter (fun t -> t.To = club.Id && t.Fee > 0m<eur>)

                timeline.Add
                    $"[{gs.Season}: squad {(squadOf gs).Length}, bought {bought.Length} for {Money.toFloat (bought |> List.sumBy _.Fee) / 1e6:F1}M, transfer budget {Money.toFloat club.Finance.TransferBudget / 1e6:F1}M, wages {Money.toFloat club.Finance.WageBudget / 1e6:F1}M, standing {ManagerStanding.at engine.Character gs club}, club {club.Reputation}, place {(ProjectStories.snapshot gs club.Id 0).OverallRank |> Option.defaultValue 0}]"

                if failure.IsNone then
                    let rolled = WorldRunner.advanceToNextSeasonWithBalance balance clock gs
                    gs <- rolled.NextSeasonGs
                    clock <- rolled.NextSeasonClock
                    offers.AddRange(offersToday gs)

                    if manner.Moves then
                        gs <- leave gs

                season <- season + 1

            describe out gs

            fprintfn
                out
                "    paid deals per rival top club, by season: %s"
                (rivals |> Seq.map (fun paid -> $"{paid:F2}") |> String.concat " ")

            spendingScale out gs
            marketScale out gs
            fprintfn out "    traits over time: %s" (String.concat " " timeline)

            fprintfn
                out
                "    goals reached %d: %s"
                gs.Manager.Reached.Length
                (gs.Manager.Reached
                 |> List.rev
                 |> List.map (fun g -> $"%A{g.Kind}".Replace("\n", " "))
                 |> String.concat "; ")

            fprintfn
                out
                "    goals open: %s"
                (gs.Manager.Goals
                 |> List.map (fun g -> $"%A{g.Kind}".Replace("\n", " "))
                 |> String.concat "; ")

            fprintfn
                out
                "    clubs: %s"
                (ManagerTraits.stints gs
                 |> List.map (fun s -> gs.Clubs[s.Club].Name)
                 |> String.concat ", ")

            fprintfn out "    approaches while employed: %d" (real.Values |> Seq.filter _.Approach |> Seq.length)
            let offers = List.ofSeq offers
            let kinds = offers |> List.countBy fst |> Map.ofList

            fprintfn out "    offers if he were free, every summer:"

            for kind, found in offers |> List.groupBy fst do
                let reasons =
                    found
                    |> List.countBy (fun (_, o) -> o.Because |> Option.map string |> Option.defaultValue "his name")
                    |> List.map (fun (reason, n) -> $"{reason} {n}")
                    |> String.concat ", "

                fprintfn out "      %-28s %d (%s)" kind found.Length reasons

            let reasons =
                offers |> List.choose (fun (_, o) -> o.Because) |> List.countBy id |> Map.ofList

            { Manner = manner.Name
              Known = known |> Map.keys |> Set.ofSeq
              Kinds = kinds
              Reasons = reasons
              Failure = failure
              RivalsPaid = List.ofSeq rivals
              Report = out.ToString() }

    /// Fails when a run breaks, when two managers end up known for the same things, or when a trait is held by all.
    let run (seasons: int) (seeds: int) (first: uint64) : int =
        withShippedData (fun resolved ->
            let problems =
                [ for seed in seedsFrom first seeds do
                      printfn "seed 0x%X, %d seasons" seed seasons

                      let outcomes =
                          [| builder; spender; hopper |]
                          |> Array.Parallel.map (play resolved seasons seed)
                          |> List.ofArray

                      for o in outcomes do
                          printf "%s" o.Report

                      for o in outcomes do
                          match o.Failure with
                          | Some message -> yield $"{o.Manner}: {message}"
                          | None -> ()

                          let low, high = rivalsPaidBand

                          for index, paid in List.indexed o.RivalsPaid do
                              if index + 1 >= settledFrom && (paid < low || paid > high) then
                                  yield
                                      $"seed 0x%X{seed}: {o.Manner}, season {index + 1}: {paid:F2} paid deals per rival top club, outside {low}..{high}"

                      let sets = outcomes |> List.map _.Known

                      if (sets |> List.distinct).Length < sets.Length then
                          yield $"seed 0x%X{seed}: two managers are known for the same things"

                      for shared in sets |> List.reduce Set.intersect do
                          yield $"seed 0x%X{seed}: all three are known for {shared}"

                      let most counts =
                          counts
                          |> Map.toList
                          |> List.sortByDescending snd
                          |> List.tryHead
                          |> Option.map fst

                      if
                          (outcomes |> List.map (fun o -> most o.Kinds, most o.Reasons) |> List.distinct).Length < 3
                      then
                          yield $"seed 0x%X{seed}: the same kind of club wants two of them for the same reason" ]

            for problem in problems do
                printfn "FAIL %s" problem

            if problems.IsEmpty then 0 else 1)
