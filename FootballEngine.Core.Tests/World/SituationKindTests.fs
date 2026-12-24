namespace FootballEngine.Core.Tests.World

open FootballEngine

open System
open Expecto
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Pulse

/// Each kind of decision from its birth to what comes of it: the state that raises it and the near miss that does not,
/// what each option costs, both ways its follow-up can end, and what silence means.
module SituationKindTests =

    let private engine = WorldEngineConfig.defaults
    let private pulse = WorldPulseConfig.defaults
    let private config = engine.Situations
    let private memory = engine.Memory

    /// Early in the summer window of the generated world's season.
    let private summer = DateTime(WorldGenerationTests.startDate.Year, 7, 5)

    let private withPlayer (pid: PlayerId) (update: Player -> Player) (gs: GameState) : GameState =
        GameState.updatePlayer (update gs.Players[pid]) gs

    let private withUserClub (update: Club -> Club) (gs: GameState) : GameState =
        { gs with
            Clubs = gs.Clubs |> Map.change gs.UserClubId (Option.map update) }

    let private squad (gs: GameState) =
        SituationTerms.userSquad gs |> PlayerStories.bySkill

    let private withContract (update: ContractInfo -> ContractInfo) (p: Player) : Player =
        match p.Affiliation with
        | Contracted(club, contract) ->
            { p with
                Affiliation = Contracted(club, update contract) }
        | _ -> p

    let private spell (club: ClubId) (from: DateTime) (appearances: int) : PlayerSpell =
        { Club = club
          From = from
          Until = None
          Appearances = appearances
          Goals = 0
          Youth = false
          SkillAtJoin = 100 }

    let private withApps (appearances: int) (gs: GameState) (p: Player) : Player =
        { p with
            History = [ spell gs.UserClubId (gs.CurrentDate.AddYears -4) appearances ] }

    let private morale (pid: PlayerId) (gs: GameState) = gs.Players[pid].Mood.Morale

    let private remembers (pid: PlayerId) (gs: GameState) =
        ManagerTrust.memoriesOf gs pid |> List.map _.Kind

    let private fans (gs: GameState) = gs.Clubs[gs.UserClubId].FansMood
    let private confidence (gs: GameState) = gs.Clubs[gs.UserClubId].BoardConfidence

    /// A club with nothing to decide: a content squad of its own country with even tempers and long contracts, money in
    /// the bank and no fixtures. Every test opens exactly the condition it is about.
    let private calm (date: DateTime) : GameState =
        let gs = WorldGenerationTests.generate 0x51D5UL []
        let user = gs.UserClubId
        let country = gs.Clubs[user].Nationality

        { gs with
            CurrentDate = date
            Competitions = gs.Competitions |> Map.map (fun _ c -> { c with Fixtures = Map.empty })
            Clubs =
                gs.Clubs
                |> Map.map (fun id c ->
                    { c with
                        ManagerSince = None
                        BoardConfidence = 60
                        FansMood = 50
                        RecentResults = []
                        Finance =
                            if id = user then
                                { c.Finance with
                                    Cash = 900_000_000m<eur>
                                    WageBudget = 900_000_000m<eur>
                                    Control = FinancialControl.Clear }
                            else
                                c.Finance })
            Players =
                gs.Players
                |> Map.map (fun _ p ->
                    match Player.clubOf p with
                    | Some club when club = user ->
                        { p with
                            Mood = PlayerMood.create 80
                            Status = Available
                            Nationality = country
                            Birthday =
                                match p.Affiliation with
                                | YouthProspect _ -> date.AddYears -16
                                | _ -> DateTime(date.Year - 26, 1, 1)
                            History =
                                [ { spell user (date.AddYears -4) 20 with
                                      SkillAtJoin = p.CurrentSkill } ]
                            Mental =
                                { p.Mental with
                                    Aggression = 8
                                    Leadership = 8 } }
                        |> withContract (fun c ->
                            { c with
                                ExpiryYear = gs.Season + 3
                                Salary = Player.playerSalary p.CurrentSkill })
                    | _ -> p) }

    let private facts (today: AgendaEvent list) (gs: GameState) : SituationDetectors.Facts =
        { Engine = engine
          Pulse = pulse
          Today = today
          Date = gs.CurrentDate
          State = gs
          Club = gs.Clubs[gs.UserClubId]
          Squad = SituationTerms.userSquad gs }

    let private found (gs: GameState) : SituationKind list =
        SituationDetectors.weighted (facts [ WeekStarts ] gs) |> List.map fst

    /// Puts one situation in front of the user, whatever the draw would have picked.
    let private asked (kind: SituationKind) (gs: GameState) : Situation * GameState =
        let id, gs = GameState.nextSituationId gs

        let messageId, gs =
            GameState.postInboxMessage
                (Inbox.create gs.CurrentDate InboxContent.Decision InboxMessageCategory.Situation true)
                gs

        let situation =
            { Id = id
              Kind = kind
              Season = gs.Season
              Created = gs.CurrentDate
              Expires = gs.CurrentDate.AddDays(float config.ExpiryDays)
              MessageId = messageId
              Options = SituationRules.optionsFor kind
              Default = SituationRules.defaultFor kind
              Resolved = None
              ResolvedOn = None
              FollowUp = None }

        situation,
        { gs with
            Situations = situation :: gs.Situations }

    let private answer (choice: SituationChoice) (kind: SituationKind) (gs: GameState) : GameState =
        let situation, gs = asked kind gs

        match Situations.answer engine pulse situation.Id choice gs with
        | Ok next -> next
        | Error reason -> failtest $"{choice} was refused: {reason}"

    let private on (date: DateTime) (gs: GameState) : GameState =
        Situations.apply engine pulse [] date { gs with CurrentDate = date } |> fst

    /// The day the only pending follow-up comes due.
    let private due (gs: GameState) : GameState =
        match gs.Situations |> List.tryPick _.FollowUp with
        | Some followUp -> on (SituationRules.dueOf followUp) gs
        | None -> failtest "nothing is pending"

    let private outcomes (gs: GameState) =
        gs.Inbox
        |> List.choose (fun m ->
            match m.Content with
            | InboxContent.SituationOutcome(_, choice, _, result) -> Some(choice, result)
            | _ -> None)

    let private told (choice: SituationChoice) (result: SituationResult) (gs: GameState) =
        Expect.equal (outcomes gs) [ choice, result ] "one message names the answer and how it went"

    /// How often a talk with the group holds over careers that differ only in their luck.
    let private heldShare (talk: GameState -> GameState) (gs: GameState) : float =
        let held =
            [ 1UL .. 60UL ]
            |> List.filter (fun seed ->
                { gs with ExecutionSeed = seed }
                |> talk
                |> outcomes
                |> List.exists (fun (_, result) -> result = SituationResult.WentWell))

        float held.Length / 60.0

    let private lapse (gs: GameState) : GameState =
        let situation = gs.Situations.Head
        on situation.Expires gs

    /// Sets how well the manager handles people and the squad's best leader, which decide how a talk with the group
    /// ends: all he can have, or none of it.
    let private authority (has: bool) (gs: GameState) : GameState =
        let leadership = if has then 20 else 1

        { gs with
            Manager =
                { gs.Manager with
                    Points =
                        if has then
                            Map.ofList [ ManagerAbility.ManManagement, 1000 ]
                        else
                            Map.empty }
            Players =
                gs.Players
                |> Map.map (fun _ p ->
                    if Player.clubOf p = Some gs.UserClubId then
                        { p with
                            Mental =
                                { p.Mental with
                                    Leadership = leadership } }
                    else
                        p) }

    let private withFixture (id: int) (opponent: ClubId) (date: DateTime) (score: (int * int) option) (gs: GameState) =
        let league =
            gs.Competitions.Values
            |> Seq.find (fun c ->
                match c.Type with
                | NationalLeague _ -> List.contains gs.UserClubId c.ClubIds
                | _ -> false)

        let fixture =
            { Id = MatchId id
              CompetitionId = league.Id
              Round = None
              HomeClubId = gs.UserClubId
              AwayClubId = opponent
              ScheduledDate = date
              Played = score.IsSome
              HomeScore = score |> Option.map fst
              AwayScore = score |> Option.map snd
              Events = []
              Review = None
              Plans = None }

        { gs with
            Competitions =
                gs.Competitions
                |> Map.add
                    league.Id
                    { league with
                        Fixtures = league.Fixtures |> Map.add fixture.Id fixture } }

    let private leagueRival (gs: GameState) : ClubId =
        gs.Competitions.Values
        |> Seq.find (fun c ->
            match c.Type with
            | NationalLeague _ -> List.contains gs.UserClubId c.ClubIds
            | _ -> false)
        |> _.ClubIds
        |> List.find ((<>) gs.UserClubId)

    // ---- the star and the bigger club ------------------------------------------------------------------------

    let private withSuitor (gs: GameState) : ClubId * GameState =
        let suitor =
            gs.Clubs.Values
            |> Seq.filter (fun c -> c.Kind = ClubKind.Professional && c.Id <> gs.UserClubId)
            |> Seq.sortBy _.Id
            |> Seq.head

        suitor.Id,
        { gs with
            Clubs =
                gs.Clubs
                |> Map.map (fun id c ->
                    if id = suitor.Id then
                        { c with
                            Reputation = 9000
                            Squad = c.Squad |> List.truncate 24
                            Finance =
                                { c.Finance with
                                    Cash = 900_000_000m<eur>
                                    TransferBudget = 900_000_000m<eur>
                                    WageBudget = 900_000_000m<eur>
                                    // A club with that money pays what a big one pays.
                                    WageScale = engine.Economy.WageScaleMax
                                    Control = FinancialControl.Clear } }
                    else
                        { c with Reputation = 5000 }) }

    let private star (gs: GameState) =
        let pid = (squad gs).Head.Id
        pid, gs |> withPlayer pid (fun p -> { p with Mood = PlayerMood.create 60 })

    let private starTests =
        testList
            "A bigger club wants the star"
            [ testCase "it takes an unsettled star, a club clearly above that can pay, and an open window"
              <| fun _ ->
                  let suitor, gs = calm summer |> withSuitor
                  let pid, unsettled = star gs
                  let wanted = SituationKind.StarWantsMove(pid, suitor)

                  Expect.contains (found unsettled) wanted "the big club calls"
                  Expect.isFalse (found gs |> List.contains wanted) "a happy star does not listen"

                  let crowded =
                      { unsettled with
                          Clubs =
                              unsettled.Clubs
                              |> Map.change
                                  suitor
                                  (Option.map (fun c ->
                                      { c with
                                          Squad = List.replicate (engine.Market.TargetSquadMax + 1) c.Squad.Head })) }

                  Expect.contains (found crowded) wanted "a full squad makes room for a star"

                  let poor =
                      { unsettled with
                          Clubs =
                              unsettled.Clubs
                              |> Map.change
                                  suitor
                                  (Option.map (fun c ->
                                      { c with
                                          Finance =
                                              { c.Finance with
                                                  TransferBudget = Money.zero } })) }

                  Expect.isFalse (found poor |> List.contains wanted) "a club that cannot pay does not call"

                  let closed =
                      { unsettled with
                          CurrentDate = DateTime(summer.Year, 10, 12) }

                  Expect.isFalse (found closed |> List.contains wanted) "nor does anyone with the window shut"

              testCase "letting him go sells him for the fee that was shown, and the stand does not like it"
              <| fun _ ->
                  let suitor, gs = calm summer |> withSuitor
                  let pid, gs = star gs
                  let kind = SituationKind.StarWantsMove(pid, suitor)

                  let fee =
                      SituationTerms.income engine gs kind SituationChoice.AcceptMove |> Option.get

                  let agreed = answer SituationChoice.AcceptMove kind gs
                  Expect.equal (fans agreed - fans gs) config.StarMoveFans "the stand"
                  Expect.contains (remembers pid agreed) ManagerMemoryKind.AllowedMove "he was let go when he asked"

                  let sold =
                      FootballEngine.World.Supervisors.TransferSupervisor.advance
                          (FootballEngine.Core.Tests.Infrastructure.WorldTestContext.at agreed)
                          agreed

                  Expect.equal (Player.clubOf sold.Players[pid]) (Some suitor) "the move completes"
                  Expect.equal sold.Market.Completed.Head.Fee fee "for the fee the option showed"

              testCase "a promised move comes back next summer, and can be honoured or broken"
              <| fun _ ->
                  let suitor, gs = calm summer |> withSuitor
                  let pid, gs = star gs

                  let promised =
                      answer SituationChoice.PromiseMoveNextSummer (SituationKind.StarWantsMove(pid, suitor)) gs

                  Expect.isGreaterThan (morale pid promised) (morale pid gs) "he has a date"

                  Expect.equal
                      (Situations.activePromises promised |> List.map _.Player)
                      [ Some pid ]
                      "it is one of the open promises"

                  let called = due { promised with Season = gs.Season + 1 }

                  let kind = called.Situations |> List.filter SituationRules.isOpen |> List.map _.Kind

                  Expect.equal kind [ SituationKind.MovePromiseCalled(pid, suitor) ] "he calls it in"
                  let situation = called.Situations |> List.find SituationRules.isOpen

                  let honoured =
                      Situations.answer engine pulse situation.Id SituationChoice.HonourMovePromise called
                      |> Result.defaultWith (fun reason -> failtest $"refused: {reason}")

                  Expect.contains (remembers pid honoured) ManagerMemoryKind.PromiseKept "a man of his word"
                  Expect.isNonEmpty honoured.PendingNegotiations "the talks are open"

                  let broken = lapse called

                  Expect.contains (remembers pid broken) ManagerMemoryKind.PromiseBroken "saying nothing is breaking it"

              testCase "a refused star gets over it when he is happy, and asks to leave when he is not"
              <| fun _ ->
                  let suitor, gs = calm summer |> withSuitor
                  let pid, gs = star gs

                  let blocked =
                      answer SituationChoice.BlockMove (SituationKind.StarWantsMove(pid, suitor)) gs

                  Expect.isLessThan (morale pid blocked) (morale pid gs) "the no hurts"
                  Expect.contains (remembers pid blocked) ManagerMemoryKind.BlockedMove "and is remembered"

                  let at level =
                      blocked
                      |> withPlayer pid (fun p ->
                          { p with
                              Mood = { p.Mood with Morale = level } })
                      |> due

                  let over = at config.MoveOverMorale
                  Expect.isFalse over.Players[pid].Mood.TransferListed "he stays"
                  told SituationChoice.BlockMove SituationResult.WentWell over

                  let hurt = at (config.MoveOverMorale - 1)
                  Expect.isTrue hurt.Players[pid].Mood.TransferListed "he asks to leave"
                  told SituationChoice.BlockMove SituationResult.WentBadly hurt ]

    // ---- the dressing room -----------------------------------------------------------------------------------

    let private quarrel (gs: GameState) =
        let players = squad gs |> List.filter (fun p -> p.Position <> GK)
        let hothead, other = players[0].Id, players[1].Id

        hothead,
        other,
        gs
        |> withPlayer hothead (fun p ->
            { p with
                Mood = PlayerMood.create 45
                Mental = { p.Mental with Aggression = 16 } })
        |> withPlayer other (fun p ->
            { p with
                Mental = { p.Mental with Aggression = 12 } })

    let private quarrelTests =
        testList
            "Two regulars fall out"
            [ testCase "it takes a hothead in a bad mood"
              <| fun _ ->
                  let hothead, other, gs = quarrel (calm summer)

                  Expect.contains
                      (found gs)
                      (SituationKind.TeammatesFallOut(hothead, other))
                      "he picks a fight with the next strongest character"

                  let content =
                      gs |> withPlayer hothead (fun p -> { p with Mood = PlayerMood.create 80 })

                  Expect.isFalse
                      (found content
                       |> List.exists (function
                           | SituationKind.TeammatesFallOut _ -> true
                           | _ -> false))
                      "a content one does not"

              testCase "backing one wins him and loses the other, whichever it is"
              <| fun _ ->
                  let hothead, other, gs = quarrel (calm summer)
                  let kind = SituationKind.TeammatesFallOut(hothead, other)

                  for choice, backed, against in
                      [ SituationChoice.BackFirst, hothead, other
                        SituationChoice.BackSecond, other, hothead ] do
                      let after = answer choice kind gs
                      Expect.isGreaterThan (morale backed after) (morale backed gs) "the one he backed"
                      Expect.isLessThan (morale against after) (morale against gs) "the one he did not"
                      Expect.contains (remembers backed after) ManagerMemoryKind.StoodByHim "one friend"
                      Expect.contains (remembers against after) ManagerMemoryKind.TurnedOnHim "one enemy"

              testCase "a peace holds under a manager with authority and breaks under one without"
              <| fun _ ->
                  let hothead, other, gs = quarrel (calm summer)

                  let ending has seed =
                      { gs with ExecutionSeed = seed }
                      |> authority has
                      |> answer SituationChoice.SitThemDown (SituationKind.TeammatesFallOut(hothead, other))
                      |> due

                  let share has =
                      gs |> heldShare (fun state -> ending has state.ExecutionSeed)

                  Expect.isGreaterThan (share true) (share false + 0.2) "authority holds more of them"
                  Expect.isGreaterThan (share false) 0.1 "without it some hold still"

                  let withResult result =
                      [ 1UL .. 60UL ]
                      |> List.map (ending false)
                      |> List.find (fun state -> outcomes state |> List.exists (fun (_, ended) -> ended = result))

                  let held = withResult SituationResult.WentWell
                  told SituationChoice.SitThemDown SituationResult.WentWell held
                  Expect.isGreaterThan (morale other held) (morale other gs) "both come out of it better"

                  let broken = withResult SituationResult.WentBadly
                  told SituationChoice.SitThemDown SituationResult.WentBadly broken
                  Expect.isLessThan (morale hothead broken) (morale hothead gs) "both come out of it worse"
                  Expect.isLessThan (morale other broken) (morale other gs) "both"

              testCase "silence lets the one who shouts have it"
              <| fun _ ->
                  let hothead, other, gs = quarrel (calm summer)
                  let _, open' = asked (SituationKind.TeammatesFallOut(hothead, other)) gs
                  Expect.contains (remembers other (lapse open')) ManagerMemoryKind.TurnedOnHim "the other pays" ]

    let private splitTests =
        let against count (gs: GameState) =
            let players = squad gs |> List.truncate count |> List.map _.Id

            players,
            gs
            |> ManagerTrust.rememberAll memory gs.CurrentDate ManagerMemoryKind.PromiseBroken players

        let isSplit =
            function
            | SituationKind.DressingRoomSplit _ -> true
            | _ -> false

        testList
            "A split dressing room"
            [ testCase "it takes three key players who no longer trust him"
              <| fun _ ->
                  let _, two = against (config.SplitVoices - 1) (calm summer)
                  let voices, three = against config.SplitVoices (calm summer)
                  Expect.isFalse (found two |> List.exists isSplit) "two are a complaint"

                  match found three |> List.tryFind isSplit with
                  | Some(SituationKind.DressingRoomSplit heard) ->
                      Expect.equal (Set.ofList heard) (Set.ofList voices) "the three who were lied to"
                  | _ -> failtest "three are a split"

              testCase "a meeting mends it or does not, and showing one the door works only if he leaves"
              <| fun _ ->
                  let voices, gs = against config.SplitVoices (calm summer)
                  let kind = SituationKind.DressingRoomSplit voices

                  let meeting has state =
                      state |> authority has |> answer SituationChoice.HoldMeeting kind |> due

                  let mended has = heldShare (meeting has) gs
                  Expect.isGreaterThan (mended true) (mended false + 0.2) "authority mends more of them"
                  Expect.isLessThan (mended false) 0.9 "and without it many stay broken"

                  let shown = answer SituationChoice.ShowTheDoor kind gs
                  Expect.isTrue shown.Players[voices.Head].Mood.ClubListed "he is on the market"
                  told SituationChoice.ShowTheDoor SituationResult.WentBadly (due shown)
                  let gone = shown |> Transfer.release voices.Head
                  told SituationChoice.ShowTheDoor SituationResult.WentWell (due gone)

              testCase "backing the loudest voice keeps him and costs the others"
              <| fun _ ->
                  let voices, gs = against config.SplitVoices (calm summer)

                  let after =
                      answer SituationChoice.BackTheVoice (SituationKind.DressingRoomSplit voices) gs

                  Expect.isGreaterThan (morale voices.Head after) (morale voices.Head gs) "he is heard"
                  Expect.isLessThan (morale voices[1] after) (morale voices[1] gs) "they are not" ]

    // ---- people at a turning point --------------------------------------------------------------------------

    let private farewellTests =
        let spring = DateTime(summer.Year + 1, 2, 2)

        let idol () =
            let gs = calm spring
            let pid = (squad gs |> List.item 5).Id

            let gs =
                [ 0..9 ]
                |> List.fold
                    (fun state i ->
                        withFixture (880_000 + i) (leagueRival gs) (spring.AddDays(float (7 * i + 3))) None state)
                    { gs with Season = summer.Year }

            pid,
            gs
            |> withPlayer pid (fun p ->
                { withApps 150 gs p with
                    Birthday = spring.AddYears -34 }
                |> withContract (fun c -> { c with ExpiryYear = summer.Year }))

        testList
            "An idol near the end"
            [ testCase "a veteran of a hundred matches whose contract ends asks, and a newcomer of his age does not"
              <| fun _ ->
                  let pid, gs = idol ()
                  Expect.contains (found gs) (SituationKind.IdolFarewell pid) "he asks how it ends"
                  let newcomer = gs |> withPlayer pid (withApps 10 gs)

                  Expect.isFalse (found newcomer |> List.contains (SituationKind.IdolFarewell pid)) "nobody's idol"

              testCase "one more year is a contract at the wage that was shown"
              <| fun _ ->
                  let pid, gs = idol ()
                  let after = answer SituationChoice.GiveLastYear (SituationKind.IdolFarewell pid) gs
                  Expect.equal (Player.contractOf after.Players[pid]).Value.ExpiryYear (summer.Year + 1) "one more year"

                  Expect.equal
                      (SituationTerms.cost engine pulse gs (SituationKind.IdolFarewell pid) SituationChoice.GiveLastYear)
                      (Player.contractOf after.Players[pid]
                       |> Option.map (fun c -> Finance.annualWage c.Salary))
                      "the cost shown is the contract signed"

              testCase "a farewell season has to be played, and turning him down is remembered by everyone"
              <| fun _ ->
                  let pid, gs = idol ()
                  let kind = SituationKind.IdolFarewell pid
                  let promised = answer SituationChoice.PrepareFarewell kind gs

                  let played matches =
                      promised |> withPlayer pid (withApps (150 + matches) gs) |> due

                  let good = played config.FarewellMatches
                  told SituationChoice.PrepareFarewell SituationResult.WentWell good
                  Expect.contains (remembers pid good) ManagerMemoryKind.GoodFarewell "a proper goodbye"
                  Expect.isGreaterThan (fans good) (fans gs) "a full ground"

                  let bad = played (config.FarewellMatches - 1)
                  told SituationChoice.PrepareFarewell SituationResult.WentBadly bad
                  Expect.contains (remembers pid bad) ManagerMemoryKind.DeniedFarewell "he said goodbye from the bench"

                  let denied = answer SituationChoice.DenyFarewell kind gs
                  Expect.equal (fans denied - fans gs) config.DenyFarewellFans "the stand does not forgive it"
                  let _, open' = asked kind gs

                  Expect.contains
                      (remembers pid (lapse open'))
                      ManagerMemoryKind.DeniedFarewell
                      "no answer is an answer" ]

    let private homesickTests =
        let foreigner () =
            let gs = calm summer
            let pid = (squad gs |> List.item 6).Id

            pid,
            gs
            |> withPlayer pid (fun p ->
                { p with
                    Nationality = "XX"
                    Mood = PlayerMood.create 50
                    History = [ spell gs.UserClubId (summer.AddDays -100.0) 5 ] })

        testList
            "A foreigner who does not settle"
            [ testCase "only in his first year, and only while he is low"
              <| fun _ ->
                  let pid, gs = foreigner ()
                  let kind = SituationKind.HomesickForeigner pid
                  Expect.contains (found gs) kind "three months in and low"

                  let settled =
                      gs
                      |> withPlayer pid (fun p ->
                          { p with
                              History = [ spell gs.UserClubId (summer.AddYears -2) 5 ] })

                  Expect.isFalse (found settled |> List.contains kind) "two years in it is something else"

              testCase "bringing his family over costs what was shown, and more often than not it works"
              <| fun _ ->
                  let pid, gs = foreigner ()
                  let kind = SituationKind.HomesickForeigner pid

                  let cost =
                      SituationTerms.cost engine pulse gs kind SituationChoice.PayForSettling
                      |> Option.get

                  let paid = answer SituationChoice.PayForSettling kind gs

                  Expect.equal
                      (gs.Clubs[gs.UserClubId].Finance.Cash - paid.Clubs[gs.UserClubId].Finance.Cash)
                      cost
                      "the money leaves the club"

                  // The roll depends on the career's seed, so both endings are read over many careers.
                  let endings choice =
                      [ 1UL .. 60UL ]
                      |> List.map (fun seed ->
                          { gs with ExecutionSeed = seed }
                          |> answer choice kind
                          |> due
                          |> fun state -> state, outcomes state |> List.head |> snd)

                  let share choice =
                      endings choice
                      |> List.averageBy (fun (_, r) -> if r = SituationResult.WentWell then 1.0 else 0.0)

                  Expect.isGreaterThan
                      (share SituationChoice.PayForSettling)
                      (share SituationChoice.GiveTimeAtHome)
                      "money buys a better chance"

                  for state, result in endings SituationChoice.PayForSettling do
                      if result = SituationResult.WentWell then
                          Expect.contains (remembers pid state) ManagerMemoryKind.HelpedSettle "he remembers who helped"
                          Expect.isGreaterThan (morale pid state) (morale pid gs) "and plays with a smile"
                      else
                          Expect.isLessThan (morale pid state) (morale pid gs) "a second disappointment"

              testCase "time at home costs him matches, and sending him home puts him on the market"
              <| fun _ ->
                  let pid, gs = foreigner ()
                  let kind = SituationKind.HomesickForeigner pid

                  Expect.equal
                      (answer SituationChoice.GiveTimeAtHome kind gs).Players[pid].Status
                      (Suspended config.TimeAtHomeMatches)
                      "he misses matches"

                  let sent = answer SituationChoice.SendHome kind gs
                  Expect.isTrue sent.Players[pid].Mood.ClubListed "he is for sale"
                  Expect.contains (remembers pid sent) ManagerMemoryKind.AllowedMove "and grateful"

              testCase "a club that cannot pay is told so and the decision stays open"
              <| fun _ ->
                  let pid, gs = foreigner ()

                  let broke =
                      gs
                      |> withUserClub (fun c ->
                          { c with
                              Finance = { c.Finance with Cash = Money.zero } })

                  let situation, state = asked (SituationKind.HomesickForeigner pid) broke

                  Expect.equal
                      (Situations.answer engine pulse situation.Id SituationChoice.PayForSettling state)
                      (Error SituationRefusal.NotEnoughMoney)
                      "there is no money" ]

    let private mentorTests =
        let pair () =
            let gs = calm summer
            let veteran = (squad gs |> List.item 4).Id

            let prospect =
                gs.Players.Values
                |> Seq.find (fun p -> Player.clubOf p <> Some gs.UserClubId && (Player.contractOf p).IsSome)
                |> _.Id

            veteran,
            prospect,
            gs
            |> withPlayer veteran (fun p ->
                { p with
                    Birthday = summer.AddYears -32
                    Mental = { p.Mental with Leadership = 17 } })
            |> withPlayer prospect (fun p ->
                { p with
                    Affiliation = YouthProspect gs.UserClubId
                    Birthday = summer.AddYears(-17).AddDays 200.0
                    PotentialSkill = 190
                    Mental =
                        { p.Mental with
                            Composure = 8
                            Concentration = 8 } })

        testList
            "A veteran offers to help a prospect"
            [ testCase "it takes a leader over thirty and a prospect worth the time"
              <| fun _ ->
                  let veteran, prospect, gs = pair ()
                  Expect.contains (found gs) (SituationKind.VeteranMentor(veteran, prospect)) "he offers"

                  let quiet =
                      gs
                      |> withPlayer veteran (fun p ->
                          { p with
                              Mental = { p.Mental with Leadership = 9 } })

                  Expect.isFalse
                      (found quiet |> List.contains (SituationKind.VeteranMentor(veteran, prospect)))
                      "a quiet one does not"

              testCase "the veteran teaches more than a paid coach, and costs him another year of contract"
              <| fun _ ->
                  let veteran, prospect, gs = pair ()
                  let kind = SituationKind.VeteranMentor(veteran, prospect)

                  let composure (state: GameState) =
                      state.Players[prospect].Mental.Composure

                  let paired = answer SituationChoice.PairWithVeteran kind gs

                  Expect.equal
                      (Player.contractOf paired.Players[veteran]).Value.ExpiryYear
                      ((Player.contractOf gs.Players[veteran]).Value.ExpiryYear + 1)
                      "one more year for the veteran"

                  Expect.equal (composure (due paired)) (8 + config.MentorGain) "four months later it shows"
                  let hired = answer SituationChoice.PayACoach kind gs
                  Expect.isLessThan (morale veteran hired) (morale veteran gs) "he had offered"
                  Expect.equal (composure (due hired)) (8 + config.CoachGain) "it shows less"

                  let left = paired |> Transfer.release veteran |> due
                  Expect.equal (composure left) 8 "a mentor who leaves teaches nothing"
                  told SituationChoice.PairWithVeteran SituationResult.WentBadly left

                  let declined = answer SituationChoice.DeclineMentor kind gs
                  Expect.isLessThan (morale veteran declined) (morale veteran gs) "a no is a no" ]

    // ---- around the club --------------------------------------------------------------------------------------

    let private supporterTests =
        let poorRun () =
            let gs = calm summer

            let gs =
                gs
                |> withUserClub (fun c ->
                    { c with
                        RecentResults = List.replicate config.SupportersRun MatchOutcomeTag.Lost })
                |> LineupOps.ensureForClub gs.UserClubId

            gs

        let pick (gs: GameState) =
            let kinds = found gs

            kinds
            |> List.pick (function
                | SituationKind.SupportersWant p -> Some p
                | _ -> None),
            kinds
            |> List.pick (function
                | SituationKind.SupportersAgainst p -> Some p
                | _ -> None)

        let plays (matches: int) (pid: PlayerId) (gs: GameState) =
            gs |> withPlayer pid (withApps (20 + matches) gs)

        testList
            "The supporters speak"
            [ testCase "after a poor run they want somebody in and somebody out, and a win keeps them quiet"
              <| fun _ ->
                  let gs = poorRun ()
                  let wanted, unwanted = pick gs

                  let eleven =
                      (GameState.getLineup gs.UserClubId gs).Value.Slots |> List.choose _.PlayerId

                  Expect.isFalse (List.contains wanted eleven) "they ask for somebody who is not playing"
                  Expect.contains eleven unwanted "and against somebody who is"

                  let won =
                      gs
                      |> withUserClub (fun c ->
                          { c with
                              RecentResults =
                                  MatchOutcomeTag.Won
                                  :: List.replicate (config.SupportersRun - 1) MatchOutcomeTag.Lost })

                  Expect.isFalse
                      (found won
                       |> List.exists (function
                           | SituationKind.SupportersWant _
                           | SituationKind.SupportersAgainst _ -> true
                           | _ -> false))
                      "they won the last one"

              testCase "a run promised to the one they ask for is judged by him and by the stand"
              <| fun _ ->
                  let gs = poorRun ()
                  let pid, _ = pick gs

                  let promised =
                      answer SituationChoice.GiveHimARun (SituationKind.SupportersWant pid) gs

                  let kept = promised |> plays config.PlayingTimeMatches pid |> due
                  Expect.contains (remembers pid kept) ManagerMemoryKind.PromiseKept "he played"
                  Expect.isGreaterThan (fans kept) (fans gs) "the stand was heard"
                  let broken = promised |> due
                  Expect.contains (remembers pid broken) ManagerMemoryKind.PromiseBroken "he did not"
                  Expect.isLessThan (fans broken) (fans gs) "and the stand noticed"

              testCase "dropping the one they whistle holds only while he stays out"
              <| fun _ ->
                  let gs = poorRun ()
                  let _, pid = pick gs

                  let dropped =
                      answer SituationChoice.TakeHimOut (SituationKind.SupportersAgainst pid) gs

                  Expect.contains (remembers pid dropped) ManagerMemoryKind.TurnedOnHim "he knows who asked"
                  told SituationChoice.TakeHimOut SituationResult.WentWell (due dropped)

                  told
                      SituationChoice.TakeHimOut
                      SituationResult.WentBadly
                      (dropped |> plays config.PlayingTimeMatches pid |> due)

              testCase "standing by him, or by the eleven, is settled by the results"
              <| fun _ ->
                  let gs = poorRun ()
                  let wanted, unwanted = pick gs

                  for choice, kind in
                      [ SituationChoice.StandByHim, SituationKind.SupportersAgainst unwanted
                        SituationChoice.KeepTheEleven, SituationKind.SupportersWant wanted ] do
                      let stood = answer choice kind gs

                      let after score =
                          stood
                          |> withFixture 881_000 (leagueRival gs) (summer.AddDays 10.0) (Some score)
                          |> due

                      told choice SituationResult.WentWell (after (2, 0))
                      told choice SituationResult.WentBadly (after (0, 2))
                      Expect.isGreaterThan (fans (after (2, 0))) (fans (after (0, 2))) "a win is an argument" ]

    let private boardTests =
        let short () =
            calm summer
            |> withUserClub (fun c ->
                { c with
                    Finance = { c.Finance with Cash = 1_000m<eur> } })

        let sale (gs: GameState) =
            found gs
            |> List.pick (function
                | SituationKind.BoardNeedsSale(_, p) -> Some p
                | _ -> None)

        testList
            "The board asks for a sale"
            [ testCase "it asks when the cash runs short, and not for one of the three stars"
              <| fun _ ->
                  let gs = short ()

                  Expect.isFalse
                      (squad gs
                       |> List.truncate config.StarRank
                       |> List.exists (fun p -> p.Id = sale gs))
                      "the stars are the last to go"

                  Expect.isFalse
                      (found (calm summer)
                       |> List.exists (function
                           | SituationKind.BoardNeedsSale _ -> true
                           | _ -> false))
                      "a club with money is left alone"

              testCase "each answer costs something with the board, and time is only worth what is done with it"
              <| fun _ ->
                  let gs = short ()
                  let pid = sale gs
                  let kind = SituationKind.BoardNeedsSale(gs.UserClubId, pid)

                  let agreed = answer SituationChoice.AgreeToSell kind gs
                  Expect.isTrue agreed.Players[pid].Mood.ClubListed "he is on the market"
                  Expect.equal (Situations.activePromises agreed).Length 1 "the board is waiting"
                  told SituationChoice.AgreeToSell SituationResult.WentBadly (due agreed)
                  let sold = agreed |> Transfer.release pid |> due
                  told SituationChoice.AgreeToSell SituationResult.WentWell sold
                  Expect.isGreaterThan (confidence sold) (confidence gs) "he balanced the books"

                  let waited = answer SituationChoice.AskForTime kind gs
                  Expect.equal (confidence waited - confidence gs) config.BoardTimeConfidence "patience is spent"
                  Expect.isLessThan (confidence (due waited)) (confidence waited) "and lost if nothing changes"

                  let refused = answer SituationChoice.RefuseToSell kind gs
                  Expect.equal (confidence refused - confidence gs) config.BoardRefusedConfidence "a no to the board"
                  Expect.equal refused.Clubs[gs.UserClubId].Finance.TransferBudget Money.zero "and no money to spend" ]

    let private derbyTests =
        let derbyDay = summer.AddDays 5.0

        let derby () =
            let gs = calm summer
            let rival = leagueRival gs
            let key = GameState.rivalryKey gs.UserClubId rival

            let heated =
                { gs with
                    Rivalries =
                        Map.ofList
                            [ key,
                              { Clubs = min gs.UserClubId rival, max gs.UserClubId rival
                                Heat = engine.Rivalry.ClasicoHeat
                                LastFlare = summer } ] }

            rival, SituationKind.RivalTalks(rival, derbyDay), heated |> withFixture 882_000 rival derbyDay None

        testList
            "The rival coach talks"
            [ testCase "only in the week of a match with some history between the clubs"
              <| fun _ ->
                  let _, kind, gs = derby ()
                  Expect.contains (found gs) kind "the week of the match"

                  Expect.isFalse
                      (found { gs with Rivalries = Map.empty } |> List.contains kind)
                      "nobody talks before an ordinary match"

                  let withHeat heat =
                      { gs with
                          Rivalries = gs.Rivalries |> Map.map (fun _ r -> { r with Heat = heat }) }

                  Expect.contains (found (withHeat config.RivalTalkHeat)) kind "a grudge short of a derby is enough"

                  Expect.isFalse
                      (found (withHeat (0.5 * config.RivalTalkHeat)) |> List.contains kind)
                      "an old one that has cooled is not"

              testCase "an answer is worth the result, a compliment softens a defeat, and silence costs a little"
              <| fun _ ->
                  let rival, kind, gs = derby ()

                  let played choice score =
                      gs
                      |> answer choice kind
                      |> withFixture 882_000 rival derbyDay (Some score)
                      |> due

                  let won = played SituationChoice.AnswerBack (1, 0)
                  let lost = played SituationChoice.AnswerBack (0, 1)
                  told SituationChoice.AnswerBack SituationResult.WentWell won
                  told SituationChoice.AnswerBack SituationResult.WentBadly lost
                  Expect.equal (fans won - fans gs) config.TalkWinFans "he said it and did it"
                  Expect.equal (fans lost - fans gs) config.TalkLossFans "he said it"
                  Expect.isEmpty (outcomes (played SituationChoice.AnswerBack (1, 1))) "a draw proves nobody right"

                  let praised = played SituationChoice.PraiseRival (0, 1)

                  Expect.isGreaterThan (fans praised) (fans lost) "a defeat hurts less when nobody promised anything"

                  Expect.equal
                      (fans (answer SituationChoice.StayQuiet kind gs) - fans gs)
                      config.QuietFans
                      "they wanted a word" ]

    let private returnTests =
        let former () =
            let gs = calm summer

            let pid =
                gs.Players.Values
                |> Seq.filter (fun p -> Player.clubOf p <> Some gs.UserClubId && (Player.contractOf p).IsSome)
                |> Seq.head
                |> _.Id

            pid,
            gs
            |> Transfer.release pid
            |> withPlayer pid (fun p ->
                { p with
                    CurrentSkill = 150
                    History =
                        [ { spell gs.UserClubId (summer.AddYears -6) 70 with
                              Until = Some(summer.AddYears -2) } ] })

        testList
            "Somebody from before comes back"
            [ testCase "a free agent who played here asks for a trial, and a stranger does not"
              <| fun _ ->
                  let pid, gs = former ()
                  let kind = SituationKind.TrialRequest pid
                  Expect.contains (found gs) kind "he knocks on the door"
                  let stranger = gs |> withPlayer pid (fun p -> { p with History = [] })
                  Expect.isFalse (found stranger |> List.contains kind) "a stranger does not"

              testCase "a trial is a short contract, and only playing makes it a chance"
              <| fun _ ->
                  let pid, gs = former ()
                  let kind = SituationKind.TrialRequest pid
                  let signed = answer SituationChoice.GiveTrial kind gs
                  let contract = (Player.contractOf signed.Players[pid]).Value
                  Expect.equal (Player.clubOf signed.Players[pid]) (Some gs.UserClubId) "he is back"
                  Expect.equal contract.ExpiryYear gs.Season "until the season ends"

                  Expect.equal
                      (SituationTerms.cost engine pulse gs kind SituationChoice.GiveTrial)
                      (Some(Finance.annualWage contract.Salary))
                      "at the cost that was shown"

                  let played =
                      signed
                      |> withPlayer pid (fun p ->
                          { p with
                              History = spell gs.UserClubId summer config.TrialMatches :: p.History.Tail })

                  Expect.contains (remembers pid (due played)) ManagerMemoryKind.SecondChance "he will not forget it"
                  told SituationChoice.GiveTrial SituationResult.WentBadly (due signed)

                  Expect.contains
                      (remembers pid (answer SituationChoice.TurnAway kind gs))
                      ManagerMemoryKind.TurnedOnHim
                      "nor this"

              testCase "a retired favourite becomes the coach that was shown, or the stand asks why not"
              <| fun _ ->
                  let pid, gs = former ()

                  let retired =
                      gs
                      |> withPlayer pid (fun p ->
                          { p with
                              Affiliation = Retired
                              Mental = { p.Mental with Leadership = 19 } })

                  let kind = SituationKind.StaffRequest pid
                  Expect.contains (found retired) kind "he asks for a job"
                  let hired = answer SituationChoice.OfferStaffJob kind retired

                  let coach =
                      GameState.getStaff gs.UserClubId hired
                      |> List.find (fun s -> not (retired.Staff.ContainsKey s.Id))

                  Expect.isGreaterThanOrEqual
                      coach.Attributes.Coaching.WorkingWithYoungsters
                      19
                      "the leader he was is the teacher he is"

                  Expect.equal
                      (SituationTerms.cost engine pulse retired kind SituationChoice.OfferStaffJob)
                      (coach.Contract |> Option.map (fun c -> Finance.annualWage c.Salary))
                      "at the wage that was shown"

                  Expect.contains hired.Clubs[gs.UserClubId].StaffIds coach.Id "on the club's list"
                  let declined = answer SituationChoice.DeclineStaffJob kind retired
                  Expect.equal (fans declined - fans retired) config.DeclineStaffFans "the stand would have liked it" ]

    // ---- the draw ---------------------------------------------------------------------------------------------

    let private drawTests =
        testList
            "What is raised, and when"
            [ testCase "a calm club has nothing to decide"
              <| fun _ -> Expect.isEmpty (found (calm summer)) "no condition, no situation"

              testCase "a kind rests before it comes back, and weighs less than one not seen lately"
              <| fun _ ->
                  let hothead, _, gs = quarrel (calm summer)
                  let pid = (squad gs |> List.item 6).Id

                  let both =
                      gs
                      |> withPlayer pid (fun p ->
                          { p with
                              Nationality = "XX"
                              Mood = PlayerMood.create 50
                              History = [ spell gs.UserClubId (summer.AddDays -30.0) 1 ] })

                  let past (days: int) (kind: SituationKind) (state: GameState) =
                      let _, state = asked kind state

                      { state with
                          Situations =
                              state.Situations
                              |> List.map (fun s ->
                                  { s with
                                      Created = summer.AddDays(float -days)
                                      Resolved = Some s.Default
                                      ResolvedOn = Some(summer.AddDays(float -days)) }) }

                  let weights state =
                      SituationDetectors.weighted (facts [ WeekStarts ] state)

                  let weightOf predicate state =
                      weights state |> List.tryFind (fst >> predicate) |> Option.map snd

                  let isQuarrel =
                      function
                      | SituationKind.TeammatesFallOut _ -> true
                      | _ -> false

                  let isHome =
                      function
                      | SituationKind.HomesickForeigner _ -> true
                      | _ -> false

                  let strangers = SituationKind.TeammatesFallOut(PlayerId 1, PlayerId 2)
                  let rested = config.KindRestDays + 1
                  Expect.isNone (weightOf isQuarrel (past 30 strangers both)) "a month later it is still resting"

                  let quarrelWeight = weightOf isQuarrel (past rested strangers both) |> Option.get
                  let homeWeight = weightOf isHome (past rested strangers both) |> Option.get
                  Expect.isLessThan quarrelWeight homeWeight "the fresh matter weighs more"

                  let samePerson = past rested (SituationKind.WageDemand hothead) both

                  Expect.isLessThan
                      (weightOf isQuarrel samePerson |> Option.get)
                      (weightOf isQuarrel both |> Option.get)
                      "a man who came up lately waits his turn"

              testCase "two situations are never closer than the pause between them"
              <| fun _ ->
                  let _, _, gs = quarrel (calm summer)

                  let raise date state =
                      Situations.apply engine pulse [ WeekStarts ] date { state with CurrentDate = date }
                      |> fst

                  let first = raise summer gs
                  Expect.equal first.Situations.Length 1 "one is raised"

                  let low =
                      squad first
                      |> List.skip 5
                      |> List.fold
                          (fun state p -> state |> withPlayer p.Id (fun p -> { p with Mood = PlayerMood.create 20 }))
                          first

                  let days = config.DaysBetween
                  Expect.equal (raise (summer.AddDays(float (days - 1))) low).Situations.Length 1 "not yet"
                  Expect.equal (raise (summer.AddDays(float days)) low).Situations.Length 2 "now"

              testCase "a decision about somebody who has left closes without a consequence"
              <| fun _ ->
                  let hothead, other, gs = quarrel (calm summer)
                  let _, open' = asked (SituationKind.TeammatesFallOut(hothead, other)) gs
                  let after = open' |> Transfer.release hothead |> on (summer.AddDays 1.0)
                  Expect.isFalse (after.Situations |> List.exists SituationRules.isOpen) "it closes"
                  Expect.isEmpty (remembers other after) "and nobody is blamed"

              testCase "a manager who lost his job is asked nothing and judged for nothing"
              <| fun _ ->
                  let hothead, other, gs = quarrel (calm summer)

                  let sacked (state: GameState) =
                      { state with
                          Staff =
                              state.Staff
                              |> Map.change
                                  state.UserStaffId
                                  (Option.map (fun s ->
                                      { s with
                                          Contract = None
                                          Status = Unemployed })) }

                  let raised = Situations.apply engine pulse [ WeekStarts ] summer (sacked gs) |> fst

                  Expect.isEmpty raised.Situations "nothing is raised"

                  let pending =
                      gs
                      |> answer SituationChoice.SitThemDown (SituationKind.TeammatesFallOut(hothead, other))
                      |> sacked
                      |> due

                  Expect.isEmpty (outcomes pending) "the quarrel is somebody else's now"
                  Expect.isTrue (pending.Situations |> List.forall _.FollowUp.IsNone) "and nothing stays pending"

              testCase "every option of every kind can be applied, and silence is one of them"
              <| fun _ ->
                  let everyKind: SituationKind list =
                      let a, b, c = PlayerId 1, PlayerId 2, ClubId 1

                      [ SituationKind.WageDemand a
                        SituationKind.FamilyLeave a
                        SituationKind.JournalistTip(c, summer)
                        SituationKind.BoardOffer c
                        SituationKind.YouthPlea a
                        SituationKind.PlayingTimeDemand a
                        SituationKind.StarWantsMove(a, c)
                        SituationKind.MovePromiseCalled(a, c)
                        SituationKind.TeammatesFallOut(a, b)
                        SituationKind.IdolFarewell a
                        SituationKind.HomesickForeigner a
                        SituationKind.VeteranMentor(a, b)
                        SituationKind.SupportersWant a
                        SituationKind.SupportersAgainst a
                        SituationKind.BoardNeedsSale(c, a)
                        SituationKind.RivalTalks(c, summer)
                        SituationKind.TrialRequest a
                        SituationKind.StaffRequest a
                        SituationKind.DressingRoomSplit [ a; b ]
                        SituationKind.ContractTalks c
                        SituationKind.ClubWantsRest(a, c)
                        SituationKind.AsksForCallUp a
                        SituationKind.CountryWants a ]

                  let cases =
                      FSharp.Reflection.FSharpType.GetUnionCases typeof<SituationKind> |> Array.length

                  Expect.equal everyKind.Length cases "the list names every kind"

                  for kind in everyKind do
                      let options = SituationRules.optionsFor kind
                      Expect.isTrue (options.Length = 2 || options.Length = 3) $"{kind} has two or three options"
                      Expect.contains options (SituationRules.defaultFor kind) $"{kind} lapses into one of them" ]

    // ---- the manager's own contract ------------------------------------------------------------------------

    let private contractTests =
        let ending (gs: GameState) =
            let manager = (GameState.userManager gs).Value

            GameState.updateStaff
                { manager with
                    Contract =
                        manager.Contract
                        |> Option.map (fun c ->
                            { c with
                                ClubId = gs.UserClubId
                                ExpiryYear = gs.Season }) }
                gs

        let opens (gs: GameState) =
            DateTime(gs.Season + 1, config.ContractTalksMonth, 1)

        let trusted value =
            withUserClub (fun c -> { c with BoardConfidence = value })

        let talks (gs: GameState) =
            gs.Situations
            |> List.filter (fun s -> s.Kind = SituationKind.ContractTalks gs.UserClubId)

        let messages (gs: GameState) = gs.Inbox |> List.map _.Content

        testList
            "The manager's contract"
            [ testCase "in its last spring the board offers more time, once, and signing adds it"
              <| fun _ ->
                  let gs = calm summer |> ending
                  let day = opens gs
                  Expect.isEmpty (talks (on (day.AddDays -1.0) gs)) "not before March"

                  let offered = on day gs
                  let situation = Expect.wantSome (List.tryHead (talks offered)) "the board asks him"
                  Expect.hasLength (talks (on (day.AddDays 1.0) offered)) 1 "and asks once"

                  match Situations.answer engine pulse situation.Id SituationChoice.ExtendStay offered with
                  | Error reason -> failtest $"refused: {reason}"
                  | Ok signed ->
                      Expect.equal
                          (ManagerContract.current signed |> Option.map _.ExpiryYear)
                          (Some(gs.Season + config.ContractTalksYears))
                          "two more seasons"

              testCase "a manager with seasons left is not asked"
              <| fun _ ->
                  let gs = calm summer
                  let left = ManagerContract.extend 1 (ending gs)
                  Expect.isEmpty (talks (on (opens gs) left)) "there is nothing to discuss"

              testCase "a board in doubt says so, and offers once he wins it back"
              <| fun _ ->
                  let gs = calm summer |> ending |> trusted (pulse.BoardWarningThreshold - 1)
                  let day = opens gs
                  Expect.isEmpty (talks (on day gs)) "no offer"

                  let warned = Pressure.contractDoubt engine pulse day { gs with CurrentDate = day }
                  Expect.contains (messages warned) (InboxContent.ContractInDoubt gs.UserClubId) "he is told"

                  let quiet =
                      Pressure.contractDoubt engine pulse day (trusted pulse.BoardWarningThreshold gs)

                  Expect.isFalse
                      (messages quiet |> List.contains (InboxContent.ContractInDoubt gs.UserClubId))
                      "a trusted one is not"

                  let later = day.AddDays 30.0
                  Expect.hasLength (talks (on later (trusted pulse.BoardWarningThreshold warned))) 1 "won back"

              testCase "a contract that ran out ends the job without a dismissal, and the club gets a coach"
              <| fun _ ->
                  let gs = calm summer |> ending
                  let date = DateTime(gs.Season + 1, 7, 2)

                  let end' season =
                      Pressure.endContract
                          engine
                          pulse
                          date
                          { gs with
                              Season = season
                              CurrentDate = date }
                      |> fst

                  Expect.equal (GameState.managedClub (end' gs.Season)) (Some gs.UserClubId) "it covers its last season"

                  let free = end' (gs.Season + 1)
                  Expect.isNone (GameState.managedClub free) "he is out"
                  Expect.contains (messages free) (InboxContent.ContractEnded gs.UserClubId) "he is told"
                  Expect.isSome (GameState.headCoach gs.UserClubId free) "somebody took his place"

                  Expect.equal
                      (List.tryHead free.CareerHistory)
                      (Some(ManagerCareerEvent.ManagerContractEnded(date, gs.UserClubId)))
                      "his record says the contract ended"

                  Expect.equal free.Manager.Regard gs.Manager.Regard "and his name is not hurt" ]

    let tests =
        testList
            "Situation kinds"
            [ contractTests
              starTests
              quarrelTests
              splitTests
              farewellTests
              homesickTests
              mentorTests
              supporterTests
              boardTests
              derbyTests
              returnTests
              drawTests ]
