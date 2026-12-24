namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World

/// What comes back weeks or months after an answer. Each follow-up is read once, on or after its day, from the state
/// the user has left by then, and is told in a message that names the answer it comes from.
module SituationFollowUps =

    open SituationTerms

    type private Verdict =
        /// Nobody is left to judge the answer: he moved on, or the match was never played.
        | Moot
        | Judged of SituationResult

    /// A promise is still being waited on. The board's date is one too; it has no player to answer to.
    type OpenPromise =
        { Situation: Situation
          Player: PlayerId option
          FollowUp: SituationFollowUp
          Due: DateTime }

    /// Promises still to keep, soonest first.
    let activePromises (gs: GameState) : OpenPromise list =
        gs.Situations
        |> List.choose (fun s ->
            let promise player followUp =
                Some
                    { Situation = s
                      Player = player
                      FollowUp = followUp
                      Due = SituationRules.dueOf followUp }

            match s.FollowUp with
            | Some(PromiseDue(pid, _, _) as f)
            | Some(PlayingTimePromiseDue(pid, _, _) as f)
            | Some(MovePromised(pid, _, _) as f)
            | Some(FarewellDue(pid, _, _) as f)
            | Some(CallUpDue(pid, _, _) as f)
            | Some(TrialDue(pid, _) as f) -> promise (Some pid) f
            | Some(BoardSaleDue _ as f) -> promise None f
            | _ -> None)
        |> List.sortBy (fun p -> p.Due, p.Situation.Id)

    let private pointsPerMatch (club: ClubId) (since: DateTime) (date: DateTime) (gs: GameState) : float option =
        let played =
            MatchFacts.playedByClubUntil club date gs
            |> List.filter (fun m -> m.Fixture.ScheduledDate.Date > since.Date)

        if played.IsEmpty then
            None
        else
            played
            |> List.averageBy (fun m ->
                match MatchFacts.outcomeFor m club with
                | MatchOutcomeTag.Won -> 3.0
                | MatchOutcomeTag.Drawn -> 1.0
                | MatchOutcomeTag.Lost -> 0.0)
            |> Some

    let private roll (situation: Situation) (due: DateTime) (name: string) (gs: GameState) : float =
        PulseRandom.seedFor gs.ExecutionSeed due name (SituationId.value situation.Id)
        |> PulseRandom.roll

    /// Raises the points of the mental traits a prospect learns from somebody older.
    let private teach (points: int) (p: Player) : Player =
        let raised value = min 20 (value + points)

        { p with
            Mental =
                { p.Mental with
                    Composure = raised p.Mental.Composure
                    Concentration = raised p.Mental.Concentration } }

    /// Applies one follow-up that has come due. The promised move is not here: it becomes a new situation.
    let private settle
        (engine: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (date: DateTime)
        (situation: Situation)
        (followUp: SituationFollowUp)
        (gs: GameState)
        : GameState * Verdict =
        let config = engine.Situations
        let move = moveMorale engine date

        let remember kind pid =
            ManagerTrust.remember engine.Memory date kind pid

        let judged result state = state, Judged result
        let well = judged SituationResult.WentWell
        let badly = judged SituationResult.WentBadly
        let answered = situation.ResolvedOn |> Option.defaultValue situation.Created

        let keep morale pid state =
            state
            |> move MoraleCause.PromiseKept morale pid
            |> remember ManagerMemoryKind.PromiseKept pid

        let breakIt morale pid state =
            state
            |> move MoraleCause.PromiseBroken morale pid
            |> remember ManagerMemoryKind.PromiseBroken pid

        match followUp with
        | PromiseDue(pid, expiry, _) ->
            match gs.Players |> Map.tryFind pid |> Option.bind Player.contractOf with
            | Some _ when not (atClub gs pid) -> gs, Moot
            | Some contract when contract.ExpiryYear > expiry -> gs |> keep config.WageRaiseMorale pid |> well
            | Some _ ->
                gs
                |> breakIt config.StallMorale pid
                |> changeMood pid (fun mood ->
                    { mood with
                        Unrest = Some UnrestReason.ContractStalled })
                |> badly
            | None -> gs, Moot

        | PlayingTimePromiseDue(pid, before, _) when atClub gs pid ->
            let kept = appearances gs pid - before >= config.PlayingTimeMatches

            // When the stand asked for him, the stand judges the promise too.
            let stand delta state =
                match situation.Kind with
                | SituationKind.SupportersWant _ -> moveFans delta state
                | _ -> state

            if kept then
                gs
                |> keep config.WageRaiseMorale pid
                |> changeMood pid (fun mood ->
                    { mood with
                        Unrest =
                            if mood.Unrest = Some UnrestReason.LackOfMinutes then
                                None
                            else
                                mood.Unrest
                        BenchWeeks = 0 })
                |> stand config.SupportersHeardFans
                |> well
            else
                gs
                |> breakIt config.StallMorale pid
                |> changeMood pid (fun mood ->
                    { mood with
                        Unrest = Some UnrestReason.LackOfMinutes
                        TransferListed = true })
                |> stand config.SupportersIgnoredFans
                |> badly

        | TipLeaks due ->
            if roll situation due "tip-leak" gs < config.TipLeakChance then
                gs |> moveFans config.TipLeakFansMood |> badly
            else
                well gs

        | LeaveEnds(pid, _) ->
            // He may have come back through the week's own suspension already; either way he is available now.
            gs
            |> updatePlayerIn pid (fun p ->
                match p.Status with
                | Suspended 1 -> { p with Status = Available }
                | _ -> p)
            |> fun state -> state, Moot

        | BlockedMoveDue(pid, _) when atClub gs pid ->
            if gs.Players[pid].Mood.Morale >= config.MoveOverMorale then
                gs |> changeMood pid (fun mood -> { mood with Unrest = None }) |> well
            else
                gs
                |> changeMood pid (fun mood ->
                    { mood with
                        Unrest = Some UnrestReason.BiggerClubInterest
                        TransferListed = true })
                |> badly

        | FeudDue(first, second, due) when atClub gs first && atClub gs second ->
            if roll situation due "feud" gs < peaceChance engine [ first; second ] gs then
                gs
                |> moveMoraleOf engine date MoraleCause.DressingRoomTalk config.PeaceMorale [ first; second ]
                |> well
            else
                gs
                |> moveMoraleOf engine date MoraleCause.DressingRoomTalk config.PeaceBrokenMorale [ first; second ]
                |> badly

        | FarewellDue(pid, before, _) when atClub gs pid ->
            if appearances gs pid - before >= config.FarewellMatches then
                gs
                |> move MoraleCause.FarewellSeason config.FarewellMorale pid
                |> remember ManagerMemoryKind.GoodFarewell pid
                |> moveFans config.FarewellFans
                |> well
            else
                gs
                |> move MoraleCause.FarewellDenied config.MoveBlockedMorale pid
                |> remember ManagerMemoryKind.DeniedFarewell pid
                |> moveFans config.DenyFarewellFans
                |> badly

        | SettlingDue(pid, due) when atClub gs pid ->
            let chance =
                match situation.Resolved with
                | Some SituationChoice.PayForSettling -> config.SettlePaidChance
                | _ -> config.SettleTimeChance

            if roll situation due "settling" gs < chance then
                gs
                |> move MoraleCause.SettledIn config.SettledMorale pid
                |> remember ManagerMemoryKind.HelpedSettle pid
                |> well
            else
                gs |> move MoraleCause.StillHomesick config.UnsettledMorale pid |> badly

        | MentoringDue(veteran, prospect, _) when atClub gs prospect ->
            match situation.Resolved with
            | Some SituationChoice.PayACoach -> gs |> updatePlayerIn prospect (teach config.CoachGain) |> well
            | _ when atClub gs veteran ->
                gs
                |> updatePlayerIn prospect (teach config.MentorGain)
                |> remember ManagerMemoryKind.StoodByHim veteran
                |> well
            // The veteran left halfway, and the lessons with him.
            | _ -> badly gs

        | SupportersDue(pid, before, _) ->
            let played = appearances gs pid - before

            let resultsHeld =
                pointsPerMatch gs.UserClubId answered date gs
                |> Option.map (fun points -> points >= pulse.ExpectedPointsBase)

            match situation.Resolved, resultsHeld with
            | Some SituationChoice.TakeHimOut, _ when not (atClub gs pid) ->
                gs |> moveFans config.SupportersHeardFans |> well
            | Some SituationChoice.TakeHimOut, _ ->
                if played < config.PlayingTimeMatches then
                    gs |> moveFans config.SupportersHeardFans |> well
                else
                    gs |> moveFans config.SupportersIgnoredFans |> badly
            | _, Some true -> gs |> moveFans config.SupportersHeardFans |> well
            | _, Some false -> gs |> moveFans config.SupportersIgnoredFans |> badly
            | _, None -> gs, Moot

        | BoardSaleDue(clubId, pid, _) when GameState.managedClub gs = Some clubId ->
            let balanced = gs.Clubs |> Map.tryFind clubId |> Option.exists (booksBalance config)

            if balanced || not (atClub gs pid) then
                gs |> moveConfidence config.BoardSoldConfidence |> well
            else
                gs |> moveConfidence config.BoardFailedConfidence |> badly

        | DerbyDue(opponent, fixture, _) ->
            let result =
                MatchFacts.playedByClubUntil gs.UserClubId date gs
                |> List.tryFind (fun m ->
                    m.Fixture.ScheduledDate.Date = fixture.Date
                    && MatchFixture.involves opponent m.Fixture)
                |> Option.map (fun m -> MatchFacts.outcomeFor m gs.UserClubId)

            let squad =
                userSquad gs
                |> PlayerStories.bySkill
                |> List.truncate config.SplitRank
                |> List.map _.Id

            match situation.Resolved, result with
            | Some SituationChoice.AnswerBack, Some MatchOutcomeTag.Won ->
                gs
                |> moveFans config.TalkWinFans
                |> moveMoraleOf engine date MoraleCause.DerbyTalk config.TalkMorale squad
                |> well
            | Some SituationChoice.AnswerBack, Some MatchOutcomeTag.Lost ->
                gs
                |> moveFans config.TalkLossFans
                |> moveMoraleOf engine date MoraleCause.DerbyTalk config.TalkLossMorale squad
                |> badly
            | Some SituationChoice.PraiseRival, Some MatchOutcomeTag.Lost ->
                gs |> moveFans config.PraiseLossFans |> well
            // A draw proves nobody right.
            | _ -> gs, Moot

        | TrialDue(pid, _) when atClub gs pid ->
            if appearances gs pid >= config.TrialMatches then
                gs
                |> move MoraleCause.PromiseKept config.TrialMorale pid
                |> remember ManagerMemoryKind.SecondChance pid
                |> well
            else
                gs
                |> move MoraleCause.PromiseBroken -config.TrialMorale pid
                |> remember ManagerMemoryKind.PromiseBroken pid
                |> badly

        | SplitDue(voices, due) ->
            let still = voices |> List.filter (atClub gs)

            let group =
                userSquad gs
                |> PlayerStories.bySkill
                |> List.truncate config.SplitRank
                |> List.map _.Id

            let healed =
                match situation.Resolved with
                // Showing him the door settles it only once he has gone through it.
                | Some SituationChoice.ShowTheDoor -> voices |> List.tryHead |> Option.forall (atClub gs >> not)
                | _ -> roll situation due "split" gs < peaceChance engine voices gs

            if healed then
                gs
                |> moveMoraleOf engine date MoraleCause.DressingRoomTalk config.SplitHealedMorale group
                |> fun state ->
                    match situation.Resolved with
                    | Some SituationChoice.HoldMeeting ->
                        ManagerTrust.rememberAll engine.Memory date ManagerMemoryKind.StoodByHim still state
                    | _ -> state
                |> well
            else
                gs
                |> moveMoraleOf engine date MoraleCause.DressingRoomTalk config.SplitBrokenMorale group
                |> badly

        | RestDue(pid, _) ->
            let state = withoutWord pid gs

            let hurt =
                gs.Players
                |> Map.tryFind pid
                |> Option.exists (fun p ->
                    match p.Status with
                    | Injured _ -> true
                    | _ -> false)

            let results = pointsPerMatch gs.UserClubId answered date gs

            match situation.Resolved, results with
            | Some SituationChoice.CallHimAnyway, _ when hurt -> state |> moveFans config.SupportersIgnoredFans |> badly
            | Some SituationChoice.CallHimAnyway, Some _ -> well state
            // Without him, the results say whether he was missed.
            | _, Some points when points >= pulse.ExpectedPointsBase -> well state
            | _, Some _ -> badly state
            | _, None -> state, Moot

        | CallUpDue(pid, before, _) ->
            let state = withoutWord pid gs
            let played = caps gs pid > before

            match situation.Kind, played with
            | _ when pointsPerMatch gs.UserClubId answered date gs = None -> state, Moot
            | SituationKind.CountryWants _, true ->
                state
                |> remember ManagerMemoryKind.StoodByHim pid
                |> moveFans config.SupportersHeardFans
                |> well
            | SituationKind.CountryWants _, false -> state |> moveFans config.SupportersIgnoredFans |> badly
            | _, true -> state |> keep config.WageRaiseMorale pid |> well
            | _, false -> state |> breakIt config.StallMorale pid |> badly

        | MovePromised _
        | PlayingTimePromiseDue _
        | BlockedMoveDue _
        | FeudDue _
        | FarewellDue _
        | SettlingDue _
        | MentoringDue _
        | BoardSaleDue _
        | TrialDue _ -> gs, Moot

    let private finish (id: SituationId) (gs: GameState) : GameState =
        { gs with
            Situations =
                gs.Situations
                |> List.map (fun s -> if s.Id = id then { s with FollowUp = None } else s) }

    let private isPromise (followUp: SituationFollowUp) =
        match followUp with
        | PromiseDue _
        | PlayingTimePromiseDue _
        | FarewellDue _
        | TrialDue _
        | FeudDue _
        | CallUpDue _
        | SplitDue _ -> true
        | _ -> false

    /// What came back today: the state after it, the good outcomes that train the manager, and the promised moves whose
    /// summer has come, for the caller to put to the user.
    type Returned =
        { State: GameState
          GoodCalls: SituationKind list
          MovesCalled: PlayerId list }

    /// Runs every follow-up that is due. A manager who has lost his job is not asked about promises he can no longer keep.
    let run (engine: WorldEngineConfig) (pulse: WorldPulseConfig) (date: DateTime) (gs: GameState) : Returned =
        let managing = (GameState.managedClub gs).IsSome

        gs.Situations
        |> List.choose (fun s ->
            s.FollowUp
            |> Option.filter (fun f -> date.Date >= (SituationRules.dueOf f).Date)
            |> Option.map (fun f -> s, f))
        |> List.rev
        |> List.fold
            (fun returned (situation, followUp) ->
                match followUp with
                | MovePromised(pid, _, _) ->
                    { returned with
                        State = finish situation.Id returned.State
                        MovesCalled =
                            if managing && atClub returned.State pid then
                                returned.MovesCalled @ [ pid ]
                            else
                                returned.MovesCalled }
                | _ ->
                    let state, verdict =
                        match followUp with
                        | LeaveEnds _ -> settle engine pulse date situation followUp returned.State
                        | _ when not managing -> returned.State, Moot
                        | _ -> settle engine pulse date situation followUp returned.State

                    let told =
                        match verdict, situation.Resolved with
                        | Judged result, Some choice ->
                            state
                            |> GameState.addInboxMessage (
                                Inbox.create
                                    date
                                    (InboxContent.SituationOutcome(
                                        situation.Kind,
                                        choice,
                                        situation.ResolvedOn |> Option.defaultValue situation.Created,
                                        result
                                    ))
                                    InboxMessageCategory.Situation
                                    false
                            )
                        | _ -> state

                    { returned with
                        State = finish situation.Id told
                        GoodCalls =
                            match verdict with
                            | Judged SituationResult.WentWell when isPromise followUp ->
                                returned.GoodCalls @ [ situation.Kind ]
                            | _ -> returned.GoodCalls })
            { State = gs
              GoodCalls = []
              MovesCalled = [] }
