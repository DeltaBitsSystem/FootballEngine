namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World
open FootballEngine.World.Phases

/// Decisions the user is asked to make. Detectors read state and propose situations; the seeded roll only chooses among
/// the situations already eligible; answers and expiries apply one consequence each, and follow-ups run on the dates
/// the answers fixed. The manager's milestones are counted here, where the facts of the day are known.
module Situations =

    /// The pass reads each player's appearance before PlayerStories drains the queue, so a debut is seen once.
    type private Outcome =
        { State: GameState
          Positive: bool
          FollowUp: SituationFollowUp option }

    let private userSquad (gs: GameState) : Player list =
        GameState.getSquad gs.UserClubId gs |> List.sortBy _.Id

    let private contracted (players: Player list) : Player list =
        players |> List.filter (fun p -> (Player.contractOf p).IsSome)

    let private openFor (pid: PlayerId) (gs: GameState) : bool =
        gs.Situations
        |> List.exists (fun s -> SituationRules.isOpen s && SituationRules.kindPlayer s.Kind = Some pid)

    let private isKnockout (comp: Competition) : bool =
        match comp.Type with
        | NationalCup _
        | InternationalCup _ -> true
        | _ -> false

    /// The user's unplayed fixtures from `date` on, within `days`, with the competition each belongs to.
    let private userFixtures (date: DateTime) (days: int) (gs: GameState) : (Competition * MatchFixture) list =
        gs.Competitions.Values
        |> Seq.collect (fun comp -> comp.Fixtures.Values |> Seq.map (fun f -> comp, f))
        |> Seq.filter (fun (_, f) ->
            MatchFixture.isPending f
            && GameState.isUserFixture gs f
            && f.ScheduledDate.Date >= date.Date
            && f.ScheduledDate.Date < date.Date.AddDays(float days))
        |> Seq.sortBy (fun (_, f) -> f.ScheduledDate, f.Id)
        |> List.ofSeq

    let private isTopLeague (gs: GameState) (clubId: ClubId) : bool =
        gs.Competitions.Values
        |> Seq.exists (fun comp ->
            match comp.Type with
            | NationalLeague(LeagueLevel 0, _) -> List.contains clubId comp.ClubIds
            | _ -> false)

    let private shieldOf (config: WorldSituationConfig) (gs: GameState) : float =
        match GameState.userManager gs with
        | Some manager -> max 0.0 (1.0 - config.ShieldPerPoint * float (manager.Mental.PeopleManagement - 10))
        | None -> 1.0

    /// Losses are softened by the manager's people management; gains are never reduced.
    let private shifted (date: DateTime) (cause: MoraleCause) (shield: float) (delta: int) (p: Player) : Player =
        let amount =
            if delta < 0 then
                int (Math.Round(float delta * shield, MidpointRounding.AwayFromZero))
            else
                delta

        { p with
            Mood = PlayerMood.shift date cause amount p.Mood }

    let private updatePlayerIn (pid: PlayerId) (update: Player -> Player) (gs: GameState) : GameState =
        match gs.Players.TryFind pid with
        | Some p -> GameState.updatePlayer (update p) gs
        | None -> gs

    let private withContract (update: ContractInfo -> ContractInfo) (p: Player) : Player =
        match p.Affiliation with
        | Contracted(clubId, contract) ->
            { p with
                Affiliation = Contracted(clubId, update contract) }
        | _ -> p

    let private stepUp (objective: BoardObjective) : BoardObjective =
        match objective with
        | LeagueObjective Survival -> LeagueObjective MidTable
        | LeagueObjective MidTable -> LeagueObjective TopHalf
        | LeagueObjective TopHalf -> LeagueObjective TopFour
        | LeagueObjective TopFour -> LeagueObjective WinLeague
        | other -> other

    let private addMilestone (ability: ManagerAbility) (gs: GameState) : GameState =
        let count = gs.ManagerMilestones.TryFind ability |> Option.defaultValue 0

        { gs with
            ManagerMilestones = gs.ManagerMilestones |> Map.add ability (count + 1) }

    // ---- detectors ---------------------------------------------------------------------------------------

    let private wageDemands
        (config: WorldSituationConfig)
        (pulse: WorldPulseConfig)
        (gs: GameState)
        : SituationKind list =
        userSquad gs
        |> contracted
        |> List.choose (fun p ->
            // The rule an AI club answers at its contract desk; in the user's squad it is a situation to decide.
            if
                ContractRules.outgrown config p
                && PlayerStories.isRegular pulse gs p
                && not (openFor p.Id gs)
            then
                Some(SituationKind.WageDemand p.Id)
            else
                None)

    let private familyLeaves (config: WorldSituationConfig) (date: DateTime) (gs: GameState) : SituationKind list =
        // A week with a cup tie is not a week a player can be spared; the leave waits for the next one.
        let knockoutSoon =
            userFixtures date 7 gs |> List.exists (fun (comp, _) -> isKnockout comp)

        if knockoutSoon then
            []
        else
            userSquad gs
            |> List.filter (fun p ->
                p.Mood.Morale < config.LeaveMoraleBelow
                && p.Status = Available
                && not (openFor p.Id gs))
            |> List.map (fun p -> SituationKind.FamilyLeave p.Id)

    let private tips (config: WorldSituationConfig) (date: DateTime) (gs: GameState) : SituationKind list =
        let alreadyThisSeason =
            gs.Situations
            |> List.exists (fun s ->
                s.Season = gs.Season
                && match s.Kind with
                   | SituationKind.JournalistTip _ -> true
                   | _ -> false)

        if alreadyThisSeason then
            []
        else
            userFixtures date config.TipWindowDays gs
            |> List.choose (fun (_, f) ->
                let opponent =
                    if f.HomeClubId = gs.UserClubId then
                        f.AwayClubId
                    else
                        f.HomeClubId

                gs.Clubs.TryFind opponent
                |> Option.bind (fun club ->
                    club.ManagerSince
                    |> Option.filter (fun since ->
                        let days = (date.Date - since.Date).TotalDays
                        days >= 0.0 && days <= float config.TipCoachRecentDays)
                    |> Option.map (fun _ -> SituationKind.JournalistTip(opponent, f.ScheduledDate))))
            |> List.truncate 1

    let private boardOffers
        (config: WorldSituationConfig)
        (today: AgendaEvent list)
        (gs: GameState)
        : SituationKind list =
        let alreadyThisSeason =
            gs.Situations
            |> List.exists (fun s ->
                s.Season = gs.Season
                && match s.Kind with
                   | SituationKind.BoardOffer _ -> true
                   | _ -> false)

        let windowOpen = WorldAgenda.contains (WindowOpens WindowKind.Winter) today

        match gs.Clubs.TryFind gs.UserClubId with
        | Some club when
            windowOpen
            && not alreadyThisSeason
            && club.BoardConfidence >= config.BoardConfidenceMin
            && GameState.managedClub gs = Some club.Id
            ->
            [ SituationKind.BoardOffer club.Id ]
        | _ -> []

    let private youthPleas (config: WorldSituationConfig) (date: DateTime) (gs: GameState) : SituationKind list =
        let bar = Club.medianSkill (contracted (userSquad gs))

        gs.Players.Values
        |> Seq.filter (fun p -> p.Affiliation = YouthProspect gs.UserClubId)
        |> Seq.sortBy _.Id
        |> Seq.filter (fun p ->
            let turns = p.Birthday.AddYears(config.YouthPleaAge)
            let days = (turns.Date - date.Date).TotalDays

            days >= 0.0
            && days < float config.YouthPleaWindowDays
            && p.PotentialSkill >= bar
            && not (openFor p.Id gs))
        |> Seq.map (fun p -> SituationKind.YouthPlea p.Id)
        |> List.ofSeq

    let private playingTimeDemands (gs: GameState) : SituationKind list =
        userSquad gs
        |> contracted
        |> List.filter (fun p ->
            p.Status = Available
            && (p.Mood.Unrest = Some UnrestReason.LackOfMinutes || p.Mood.BenchWeeks >= 2)
            && not (openFor p.Id gs))
        |> List.map (fun p -> SituationKind.PlayingTimeDemand p.Id)

    let private eligible
        (config: WorldSituationConfig)
        (pulse: WorldPulseConfig)
        (today: AgendaEvent list)
        (date: DateTime)
        (gs: GameState)
        =
        [ yield! wageDemands config pulse gs
          yield! playingTimeDemands gs
          yield! familyLeaves config date gs
          yield! tips config date gs
          yield! boardOffers config today gs
          yield! youthPleas config date gs ]

    // ---- raising -----------------------------------------------------------------------------------------

    let private messageFor (kind: SituationKind) (gs: GameState) : string * string * string =
        let nameOf pid =
            GameState.playerName gs pid |> Option.defaultValue ""

        match kind with
        | SituationKind.WageDemand pid ->
            "Squad management", $"Wage demand: {nameOf pid}", $"{nameOf pid} believes he has outgrown his contract."
        | SituationKind.FamilyLeave pid ->
            "Squad management", $"Family leave: {nameOf pid}", $"{nameOf pid} asks for a week away for family reasons."
        | SituationKind.JournalistTip(opponent, _) ->
            let name = gs.Clubs.TryFind opponent |> Option.map _.Name |> Option.defaultValue ""
            "Press desk", "Journalist tip", $"A journalist has information about {name} before the next meeting."
        | SituationKind.BoardOffer _ ->
            "Board", "Board offer", "The board will fund a higher target if you accept a higher objective."
        | SituationKind.YouthPlea pid ->
            "Academy",
            $"Academy decision: {nameOf pid}",
            $"{nameOf pid} turns eighteen this week; the academy needs your decision."
        | SituationKind.PlayingTimeDemand pid ->
            "Squad management",
            $"Playing time: {nameOf pid}",
            $"{nameOf pid} wants to know whether he has a place in the starting eleven."

    let private raiseSituation (config: WorldSituationConfig) (kind: SituationKind) (gs: GameState) : GameState =
        let from, subject, body = messageFor kind gs

        let messageId, withMessage =
            GameState.postInboxMessage
                (Inbox.create gs.CurrentDate from subject body InboxMessageCategory.Situation true)
                gs

        let situationId, withMessage = GameState.nextSituationId withMessage

        let situation =
            { Id = situationId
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

        { withMessage with
            Situations = situation :: withMessage.Situations }

    /// A week's cap counts situations raised in the last seven days, so a burst of detectors cannot flood the inbox.
    let private raisedThisWeek (config: WorldSituationConfig) (date: DateTime) (gs: GameState) : bool =
        let recent =
            gs.Situations
            |> List.filter (fun s ->
                let days = (date.Date - s.Created.Date).TotalDays
                days >= 0.0 && days < 7.0)
            |> List.length

        recent >= config.SituationsPerWeek

    let private chooseAndRaise
        (config: WorldSituationConfig)
        (pulse: WorldPulseConfig)
        (today: AgendaEvent list)
        (date: DateTime)
        (gs: GameState)
        =
        let candidates = eligible config pulse today date gs

        match candidates with
        | [] -> gs
        | _ ->
            let seed = PulseRandom.seedFor gs.ExecutionSeed date "situation" 0

            let index =
                min (candidates.Length - 1) (int (PulseRandom.roll seed * float candidates.Length))

            raiseSituation config candidates[index] gs

    // ---- resolution --------------------------------------------------------------------------------------

    /// Board money is a share of what the club can expect to earn, and the objective moves one step up with it.
    let private acceptBoardTerms
        (economy: EconomyConfig)
        (config: WorldSituationConfig)
        (clubId: ClubId)
        (gs: GameState)
        : Result<GameState, string> =
        match gs.Clubs.TryFind clubId with
        | None -> Error "The club is not in the world."
        | Some club ->
            let share =
                config.BoardBudgetShare
                * Money.toFloat (Economy.expectedAnnualRevenue economy gs clubId)

            let updated =
                { club with
                    Finance =
                        { club.Finance with
                            TransferBudget = club.Finance.TransferBudget + Money.ofDecimal (decimal share) }
                    BoardObjective = stepUp club.BoardObjective }

            Ok
                { gs with
                    Clubs = gs.Clubs |> Map.add clubId updated }

    /// A prospect's first professional contract is at his market salary for three years.
    let private promoteProspect
        (config: WorldSituationConfig)
        (pid: PlayerId)
        (gs: GameState)
        : Result<GameState, string> =
        match gs.Players.TryFind pid with
        | None -> Error "The prospect is not in the world."
        | Some prospect ->
            TransferMarket.promoteYouth
                gs.CurrentDate
                gs.UserClubId
                pid
                (Player.playerSalary prospect.CurrentSkill)
                3
                ContractRole.Prospect
                0
                gs
            |> Result.mapError (fun _ -> "The prospect cannot be promoted now.")
            |> Result.map (
                updatePlayerIn pid (shifted gs.CurrentDate MoraleCause.PromotedToFirstTeam 1.0 config.PromoteMorale)
            )


    let private resolve
        (economy: EconomyConfig)
        (config: WorldSituationConfig)
        (gs: GameState)
        (situation: Situation)
        (choice: SituationChoice)
        : Result<Outcome, string> =
        let shield = shieldOf config gs
        let date = gs.CurrentDate

        let outcome state positive followUp =
            Ok
                { State = state
                  Positive = positive
                  FollowUp = followUp }

        match situation.Kind, choice with
        | SituationKind.WageDemand pid, SituationChoice.RaiseSalary ->
            let state =
                gs
                |> updatePlayerIn pid (fun p ->
                    let raised =
                        p
                        |> withContract (fun c ->
                            { c with
                                Salary = max c.Salary (Player.playerSalary p.CurrentSkill) })

                    shifted date MoraleCause.WageRaised 1.0 config.WageRaiseMorale raised)
                |> Economy.refreshWageCommitments

            outcome state true None

        | SituationKind.WageDemand pid, SituationChoice.PromiseNextSummer ->
            let expiry =
                gs.Players.TryFind pid
                |> Option.bind Player.contractOf
                |> Option.map _.ExpiryYear
                |> Option.defaultValue gs.Season

            let due = DateTime(gs.Season + 1, 7, 1)

            let state =
                updatePlayerIn pid (shifted date MoraleCause.PromiseKept 1.0 config.WagePromiseMorale) gs

            outcome state true (Some(PromiseDue(pid, expiry, due)))

        | SituationKind.WageDemand pid, SituationChoice.RefuseDemand ->
            let state =
                gs
                |> updatePlayerIn pid (fun p ->
                    let shiftedP = shifted date MoraleCause.WageRefused shield config.WageRefuseMorale p

                    { shiftedP with
                        Mood =
                            { shiftedP.Mood with
                                Unrest = Some UnrestReason.ContractStalled } })

            outcome state false None

        | SituationKind.FamilyLeave pid, SituationChoice.GrantLeave ->
            let state =
                gs
                |> updatePlayerIn pid (fun p ->
                    { shifted date MoraleCause.LeaveGranted 1.0 config.LeaveRecoveryMorale p with
                        Status = Suspended 1 })

            outcome state true (Some(LeaveEnds(pid, date.AddDays(float config.LeaveDays))))

        | SituationKind.FamilyLeave pid, SituationChoice.RefuseLeave ->
            let seniors =
                userSquad gs
                |> contracted
                |> List.filter (fun p -> p.Id <> pid)
                |> List.sortBy _.Birthday
                |> List.truncate config.SeniorTeamCount
                |> List.map _.Id
                |> Set.ofList

            let state =
                gs
                |> updatePlayerIn pid (shifted date MoraleCause.LeaveRefused shield config.LeaveRefuseMorale)
                |> fun g ->
                    seniors
                    |> Set.fold
                        (fun acc id ->
                            updatePlayerIn
                                id
                                (shifted date MoraleCause.LeaveRefused shield config.SeniorTeamMorale)
                                acc)
                        g

            outcome state false None

        | SituationKind.JournalistTip(_, fixture), SituationChoice.AcceptTip -> outcome gs true (Some(TipLeaks fixture))

        | SituationKind.JournalistTip _, SituationChoice.DeclineTip -> outcome gs false None

        | SituationKind.BoardOffer clubId, SituationChoice.AcceptBoardTerms ->
            acceptBoardTerms economy config clubId gs
            |> Result.bind (fun state -> outcome state true None)

        | SituationKind.BoardOffer _, SituationChoice.KeepObjective -> outcome gs false None

        | SituationKind.YouthPlea pid, SituationChoice.PromoteNow ->
            promoteProspect config pid gs
            |> Result.bind (fun state -> outcome state true None)

        | SituationKind.YouthPlea _, SituationChoice.KeepInAcademy -> outcome gs false None

        | SituationKind.YouthPlea pid, SituationChoice.LetGo -> outcome (Transfer.release pid gs) false None

        | SituationKind.PlayingTimeDemand pid, SituationChoice.PromisePlayingTime ->
            let appsNow =
                gs.Players.TryFind pid
                |> Option.bind PlayerSpells.current
                |> Option.map _.Appearances
                |> Option.defaultValue 0

            let due = date.AddDays 30.0

            let state =
                updatePlayerIn pid (shifted date MoraleCause.PlayingTimePromised 1.0 config.WagePromiseMorale) gs

            outcome state true (Some(PlayingTimePromiseDue(pid, appsNow, due)))

        | SituationKind.PlayingTimeDemand pid, SituationChoice.ExplainSquadRole ->
            let state =
                updatePlayerIn pid (shifted date MoraleCause.SquadRoleExplained shield config.SeniorTeamMorale) gs

            outcome state false None

        | SituationKind.PlayingTimeDemand pid, SituationChoice.OfferLoanOrSale ->
            let state =
                gs
                |> updatePlayerIn pid (fun p ->
                    { p with
                        Mood = { p.Mood with TransferListed = true } })

            outcome state false None

        | _ -> Error "That answer does not belong to this situation."

    /// Closes a situation whose default could not apply, so it never stays a decision that cannot be made.
    let private closeWithoutEffect (date: DateTime) (situation: Situation) (gs: GameState) : GameState =
        { gs with
            Situations =
                gs.Situations
                |> List.map (fun s ->
                    if s.Id = situation.Id then
                        { s with
                            Resolved = Some situation.Default
                            ResolvedOn = Some date }
                    else
                        s) }
        |> GameState.markMessageActionTaken situation.MessageId

    /// Applies one answer to a situation that is still open, and marks its message as acted on.
    let private settle
        (economy: EconomyConfig)
        (config: WorldSituationConfig)
        (situation: Situation)
        (choice: SituationChoice)
        (gs: GameState)
        =
        match resolve economy config gs situation choice with
        | Error _ -> gs
        | Ok outcome ->
            let closed =
                outcome.State.Situations
                |> List.map (fun s ->
                    if s.Id = situation.Id then
                        { s with
                            Resolved = Some choice
                            ResolvedOn = Some gs.CurrentDate
                            FollowUp = outcome.FollowUp }
                    else
                        s)

            let withMilestone =
                if outcome.Positive then
                    addMilestone ManagerAbility.ManManagement outcome.State
                else
                    outcome.State

            withMilestone
            |> fun g -> { g with Situations = closed }
            |> GameState.markMessageActionTaken situation.MessageId

    /// Active promises still awaiting fulfilment, ordered by soonest deadline.
    let activePromises (gs: GameState) : (Situation * PlayerId * DateTime) list =
        gs.Situations
        |> List.choose (fun s ->
            match s.FollowUp with
            | Some(PromiseDue(pid, _, due)) -> Some(s, pid, due)
            | Some(PlayingTimePromiseDue(pid, _, due)) -> Some(s, pid, due)
            | _ -> None)
        |> List.sortBy (fun (_, _, due) -> due)

    /// An accepted tip makes the lineup preview of that opponent certain, but only for the fixture the tip was about.
    let tipCovers (gs: GameState) (opponent: ClubId) (fixtureDate: DateTime) : bool =
        gs.Situations
        |> List.exists (fun s ->
            s.Resolved = Some SituationChoice.AcceptTip
            && match s.Kind with
               | SituationKind.JournalistTip(tipped, fixture) -> tipped = opponent && fixture.Date = fixtureDate.Date
               | _ -> false)

    /// The user's answer. An answer that is not an option of the situation, or a second answer to it, changes nothing.
    let answer
        (engine: WorldEngineConfig)
        (situationId: SituationId)
        (choice: SituationChoice)
        (gs: GameState)
        : GameState =
        match gs.Situations |> List.tryFind (fun s -> s.Id = situationId) with
        | Some situation when SituationRules.isOpen situation && List.contains choice situation.Options ->
            settle engine.Economy engine.Situations situation choice gs
        | _ -> gs

    /// A situation the user never answered takes its default on the day it expires. A default that cannot apply closes
    /// the situation with no consequence, so the inbox never holds a decision that can no longer be made.
    let private lapse
        (economy: EconomyConfig)
        (config: WorldSituationConfig)
        (date: DateTime)
        (gs: GameState)
        : GameState =
        gs.Situations
        |> List.filter (fun s -> SituationRules.isOpen s && date.Date >= s.Expires.Date)
        |> List.fold
            (fun (acc: GameState) situation ->
                let applied = settle economy config situation situation.Default acc

                if
                    applied.Situations
                    |> List.exists (fun s -> s.Id = situation.Id && SituationRules.isOpen s)
                then
                    closeWithoutEffect date situation acc
                else
                    applied)
            gs

    // ---- follow-ups --------------------------------------------------------------------------------------

    let private setFollowUpDone (id: SituationId) (gs: GameState) : GameState =
        { gs with
            Situations =
                gs.Situations
                |> List.map (fun s -> if s.Id = id then { s with FollowUp = None } else s) }

    let private followUps (config: WorldSituationConfig) (date: DateTime) (gs: GameState) : GameState =
        gs.Situations
        |> List.filter (fun s -> s.FollowUp.IsSome)
        |> List.fold
            (fun (acc: GameState) situation ->
                match situation.FollowUp with
                | Some(PromiseDue(pid, expiry, due)) when date.Date >= due.Date ->
                    let renewed =
                        acc.Players.TryFind pid
                        |> Option.bind Player.contractOf
                        |> Option.exists (fun c -> c.ExpiryYear > expiry)

                    let settled =
                        match acc.Players.TryFind pid with
                        | Some p when (Player.contractOf p).IsSome && renewed ->
                            acc
                            |> updatePlayerIn pid (shifted date MoraleCause.PromiseKept 1.0 config.WageRaiseMorale)
                            |> addMilestone ManagerAbility.ManManagement
                        | Some p when (Player.contractOf p).IsSome && not renewed ->
                            updatePlayerIn
                                pid
                                (fun p ->
                                    let shiftedP =
                                        shifted
                                            date
                                            MoraleCause.PromiseBroken
                                            (shieldOf config acc)
                                            config.StallMorale
                                            p

                                    { shiftedP with
                                        Mood =
                                            { shiftedP.Mood with
                                                Unrest = Some UnrestReason.ContractStalled } })
                                acc
                        | _ -> acc

                    setFollowUpDone situation.Id settled
                | Some(PlayingTimePromiseDue(pid, appsAtPromise, due)) when date.Date >= due.Date ->
                    let settled =
                        match acc.Players.TryFind pid with
                        | Some p when Player.clubOf p = Some acc.UserClubId ->
                            let appsNow =
                                PlayerSpells.current p
                                |> Option.map _.Appearances
                                |> Option.defaultValue appsAtPromise

                            let kept = appsNow - appsAtPromise >= 2

                            if kept then
                                acc
                                |> updatePlayerIn pid (fun player ->
                                    let lifted =
                                        shifted date MoraleCause.PromiseKept 1.0 config.WageRaiseMorale player

                                    { lifted with
                                        Mood =
                                            { lifted.Mood with
                                                Unrest =
                                                    if lifted.Mood.Unrest = Some UnrestReason.LackOfMinutes then
                                                        None
                                                    else
                                                        lifted.Mood.Unrest
                                                BenchWeeks = 0 } })
                                |> addMilestone ManagerAbility.ManManagement
                            else
                                acc
                                |> updatePlayerIn pid (fun player ->
                                    let dropped =
                                        shifted
                                            date
                                            MoraleCause.PromiseBroken
                                            (shieldOf config acc)
                                            config.StallMorale
                                            player

                                    { dropped with
                                        Mood =
                                            { dropped.Mood with
                                                Unrest = Some UnrestReason.LackOfMinutes
                                                TransferListed = true } })
                        | _ -> acc

                    setFollowUpDone situation.Id settled
                | Some(TipLeaks due) when date.Date >= due.Date ->
                    let roll =
                        PulseRandom.roll (
                            PulseRandom.seedFor acc.ExecutionSeed due "tip-leak" (SituationId.value situation.Id)
                        )

                    let leaked =
                        if roll < config.TipLeakChance then
                            match acc.Clubs.TryFind acc.UserClubId with
                            | Some club ->
                                { acc with
                                    Clubs =
                                        acc.Clubs
                                        |> Map.add
                                            club.Id
                                            { club with
                                                FansMood = Scale.clamp100 (club.FansMood + config.TipLeakFansMood) } }
                            | None -> acc
                        else
                            acc

                    setFollowUpDone situation.Id leaked
                | Some(LeaveEnds(pid, due)) when date.Date >= due.Date ->
                    let restored =
                        updatePlayerIn
                            pid
                            (fun p ->
                                match p.Status with
                                | Suspended 1 -> { p with Status = Available }
                                | _ -> p)
                            acc

                    setFollowUpDone situation.Id restored
                | _ -> acc)
            gs

    // ---- milestones and news -----------------------------------------------------------------------------

    /// Each youth debut at the user's club trains the youth ability; a debut from a revealed hidden academy in a top
    /// league is news. Both read the appearance queue before PlayerStories drains it.
    let private debutMilestones (gs: GameState) : GameState * NewsCandidate list =
        gs.PulseQueues.Appearances
        |> List.rev
        |> List.filter (fun a -> a.Matches = 1)
        |> List.fold
            (fun (acc: GameState, news: NewsCandidate list) appearance ->
                match acc.Players.TryFind appearance.Player with
                | None -> acc, news
                | Some p ->
                    let youthClub = p.History |> List.tryFind _.Youth |> Option.map _.Club

                    match youthClub, Player.clubOf p with
                    | Some academy, Some current ->
                        let withYouth =
                            if current = acc.UserClubId && academy = acc.UserClubId then
                                addMilestone ManagerAbility.YouthDevelopment acc
                            else
                                acc

                        let revealed =
                            match acc.Clubs.TryFind academy with
                            | Some club -> club.AcademyRevealed && club.AcademyQuality > 1.0
                            | None -> false

                        let gem =
                            if revealed && isTopLeague acc current then
                                [ NewsKind.HiddenGem(p.Id, academy),
                                  NewsImportance.Major,
                                  NewsDesk.classifyScope acc [ current ],
                                  [ current ],
                                  [ p.Id ] ]
                            else
                                []

                        withYouth, news @ gem
                    | _ -> acc, news)
            (gs, [])

    /// The user's upsets: a win over a club whose reputation beat his by the pulse's upset gap.
    let private upsetMilestones
        (pulse: WorldPulseConfig)
        (fresh: MatchFacts.PlayedMatch list)
        (gs: GameState)
        : GameState =
        fresh
        |> List.fold
            (fun (acc: GameState) (m: MatchFacts.PlayedMatch) ->
                let user = acc.UserClubId
                let home = m.Fixture.HomeClubId = user
                let away = m.Fixture.AwayClubId = user

                if not home && not away then
                    acc
                else
                    let ownGoals, theirGoals, opponent =
                        if home then
                            m.HomeGoals, m.AwayGoals, m.Fixture.AwayClubId
                        else
                            m.AwayGoals, m.HomeGoals, m.Fixture.HomeClubId

                    let reputation id =
                        acc.Clubs.TryFind id |> Option.map _.Reputation |> Option.defaultValue 0

                    if
                        ownGoals > theirGoals
                        && reputation opponent > reputation user + pulse.UpsetReputationGap
                    then
                        addMilestone ManagerAbility.ReadingTheGame acc
                    else
                        acc)
            gs

    let private retain (config: WorldSituationConfig) (date: DateTime) (gs: GameState) : GameState =
        { gs with
            Situations =
                gs.Situations
                |> List.filter (fun s ->
                    SituationRules.isOpen s
                    || s.FollowUp.IsSome
                    || (date.Date - (s.ResolvedOn |> Option.defaultValue s.Created).Date).TotalDays
                       <= float config.KeptDays) }

    /// The daily pass: lapses and follow-ups first, then the milestones of the day, then at most one new situation on
    /// the weeks' start (or the winter window's opening). The news a debut earns is returned for the desk to judge.
    let apply
        (engine: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (today: AgendaEvent list)
        (fresh: MatchFacts.PlayedMatch list)
        (date: DateTime)
        (gs: GameState)
        : GameState * NewsCandidate list =
        let config = engine.Situations
        let gs = lapse engine.Economy config date gs |> followUps config date
        let gs = upsetMilestones pulse fresh gs
        let gs, news = debutMilestones gs

        let windowOpen = WorldAgenda.contains (WindowOpens WindowKind.Winter) today
        let weekly = WorldAgenda.contains WeekStarts today

        let gs =
            if (weekly || windowOpen) && not (raisedThisWeek config date gs) then
                chooseAndRaise config pulse today date gs
            else
                gs

        retain config date gs, news
