namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World

/// What each answer does on the day it is given: the state it leaves, whether the group took it well, and what is still
/// to come of it.
module SituationAnswers =

    open SituationTerms

    type Outcome =
        { State: GameState
          Positive: bool
          FollowUp: SituationFollowUp option }

    let private stepUp (objective: BoardObjective) : BoardObjective =
        match objective with
        | LeagueObjective Survival -> LeagueObjective MidTable
        | LeagueObjective MidTable -> LeagueObjective TopHalf
        | LeagueObjective TopHalf -> LeagueObjective TopFour
        | LeagueObjective TopFour -> LeagueObjective WinLeague
        | other -> other

    let private updateUserClub (update: Club -> Club) (gs: GameState) : GameState =
        { gs with
            Clubs = gs.Clubs |> Map.change gs.UserClubId (Option.map update) }

    let private hireStaff
        (pulse: WorldPulseConfig)
        (pid: PlayerId)
        (gs: GameState)
        : Result<GameState, SituationRefusal> =
        match staffHire pulse gs pid with
        | None -> Error SituationRefusal.NoLongerPossible
        | Some coach ->
            { gs with
                Staff = GameState.addStaff coach gs.Staff }
            |> updateUserClub (fun club ->
                { club with
                    StaffIds = club.StaffIds @ [ coach.Id ] })
            |> Ok

    let private startTrial
        (engine: WorldEngineConfig)
        (pid: PlayerId)
        (gs: GameState)
        : Result<GameState, SituationRefusal> =
        match gs.Players |> Map.tryFind pid, gs.Clubs |> Map.tryFind gs.UserClubId with
        | Some p, Some club when p.Affiliation = FreeAgent ->
            Ok(
                Transfer.signFreeAgent
                    gs.UserClubId
                    (trialSalary engine.Situations club p)
                    // His contract ends with this season: a trial, not a bet.
                    0
                    ContractClauses.none
                    pid
                    gs
            )
        | _ -> Error SituationRefusal.NoLongerPossible

    /// Applies one answer. An answer the situation does not offer, or one that can no longer be carried out, is an error
    /// and changes nothing.
    let resolve
        (engine: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (gs: GameState)
        (situation: Situation)
        (choice: SituationChoice)
        : Result<Outcome, SituationRefusal> =
        let config = engine.Situations
        let date = gs.CurrentDate
        let after (days: int) = date.AddDays(float days)
        let move = moveMorale engine date

        let remember kind pid =
            ManagerTrust.remember engine.Memory date kind pid

        let regulars =
            userSquad gs |> PlayerStories.bySkill |> List.truncate config.SplitRank

        let outcome positive followUp state =
            Ok
                { State = state
                  Positive = positive
                  FollowUp = followUp }

        let well = outcome true
        let badly = outcome false

        let paid state =
            match cost engine pulse gs situation.Kind choice with
            | Some amount -> charge $"situation:{SituationId.value situation.Id}" amount state
            | None -> Ok state

        match situation.Kind, choice with
        | SituationKind.WageDemand pid, SituationChoice.RaiseSalary ->
            gs
            |> updatePlayerIn pid (fun p ->
                match p.Affiliation with
                | Contracted(clubId, contract) ->
                    { p with
                        Affiliation =
                            Contracted(
                                clubId,
                                { contract with
                                    Salary = max contract.Salary (Wages.at gs.Clubs[clubId] p.CurrentSkill) }
                            ) }
                | _ -> p)
            |> move MoraleCause.WageRaised config.WageRaiseMorale pid
            |> Economy.refreshWageCommitments
            |> well None

        | SituationKind.WageDemand pid, SituationChoice.PromiseNextSummer ->
            let expiry =
                gs.Players.TryFind pid
                |> Option.bind Player.contractOf
                |> Option.map _.ExpiryYear
                |> Option.defaultValue gs.Season

            gs
            |> promise engine date MoraleCause.ContractPromised config.WagePromiseMorale pid
            |> well (Some(PromiseDue(pid, expiry, DateTime(gs.Season + 1, 7, 1))))

        | SituationKind.WageDemand pid, SituationChoice.RefuseDemand ->
            gs
            |> move MoraleCause.WageRefused config.WageRefuseMorale pid
            |> changeMood pid (fun mood ->
                { mood with
                    Unrest = Some UnrestReason.ContractStalled })
            |> badly None

        | SituationKind.FamilyLeave pid, SituationChoice.GrantLeave ->
            gs
            |> move MoraleCause.LeaveGranted config.LeaveRecoveryMorale pid
            |> updatePlayerIn pid (fun p -> { p with Status = Suspended 1 })
            |> remember ManagerMemoryKind.GrantedLeave pid
            |> well (Some(LeaveEnds(pid, after config.LeaveDays)))

        | SituationKind.FamilyLeave pid, SituationChoice.RefuseLeave ->
            let seniors =
                userSquad gs
                |> List.filter (fun p -> p.Id <> pid)
                |> List.sortBy _.Birthday
                |> List.truncate config.SeniorTeamCount
                |> List.map _.Id

            gs
            |> move MoraleCause.LeaveRefused config.LeaveRefuseMorale pid
            |> moveMoraleOf engine date MoraleCause.LeaveRefused config.SeniorTeamMorale seniors
            |> remember ManagerMemoryKind.RefusedLeave pid
            |> badly None

        | SituationKind.JournalistTip(_, fixture), SituationChoice.AcceptTip -> well (Some(TipLeaks fixture)) gs
        | SituationKind.JournalistTip _, SituationChoice.DeclineTip -> badly None gs

        | SituationKind.BoardOffer _, SituationChoice.AcceptBoardTerms ->
            // Board money is a share of what the club can expect to earn, and the objective moves one step up with it.
            let share = income engine gs situation.Kind choice |> Option.defaultValue Money.zero

            gs
            |> updateUserClub (fun club ->
                { club with
                    Finance =
                        { club.Finance with
                            TransferBudget = club.Finance.TransferBudget + share }
                    BoardObjective = stepUp club.BoardObjective })
            |> well None

        | SituationKind.BoardOffer _, SituationChoice.KeepObjective -> badly None gs

        | SituationKind.YouthPlea pid, SituationChoice.PromoteNow ->
            Prospects.promoteByManager engine pid gs
            |> Result.mapError (fun _ -> SituationRefusal.NoLongerPossible)
            |> Result.bind (well None)

        | SituationKind.YouthPlea _, SituationChoice.KeepInAcademy -> badly None gs

        | SituationKind.YouthPlea pid, SituationChoice.LetGo -> Prospects.letGo engine pid gs |> badly None

        | SituationKind.PlayingTimeDemand pid, SituationChoice.PromisePlayingTime ->
            gs
            |> promise engine date MoraleCause.PlayingTimePromised config.WagePromiseMorale pid
            |> well (Some(PlayingTimePromiseDue(pid, appearances gs pid, after config.PlayingTimeDays)))

        | SituationKind.PlayingTimeDemand pid, SituationChoice.ExplainSquadRole ->
            gs
            |> move MoraleCause.SquadRoleExplained config.SeniorTeamMorale pid
            |> badly None

        | SituationKind.PlayingTimeDemand pid, SituationChoice.OfferLoanOrSale ->
            gs |> list pid |> remember ManagerMemoryKind.AllowedMove pid |> badly None

        | SituationKind.StarWantsMove(pid, suitor), SituationChoice.AcceptMove ->
            openMove engine pid suitor gs
            |> Result.map (moveFans config.StarMoveFans)
            |> Result.map (remember ManagerMemoryKind.AllowedMove pid)
            |> Result.bind (badly None)

        | SituationKind.StarWantsMove(pid, suitor), SituationChoice.PromiseMoveNextSummer ->
            let market = engine.Market

            let due =
                DateTime(gs.Season + 1, market.SummerOpenMonth, market.SummerOpenDay)
                    .AddDays(float config.MoveCalledDays)

            gs
            |> promise engine date MoraleCause.MovePromised config.MovePromiseMorale pid
            |> well (Some(MovePromised(pid, suitor, due)))

        | SituationKind.StarWantsMove(pid, _), SituationChoice.BlockMove ->
            gs
            |> move MoraleCause.TransferBlocked config.MoveBlockedMorale pid
            |> remember ManagerMemoryKind.BlockedMove pid
            |> badly (Some(BlockedMoveDue(pid, after config.MoveReviewDays)))

        | SituationKind.MovePromiseCalled(pid, suitor), SituationChoice.HonourMovePromise ->
            openMove engine pid suitor gs
            |> Result.map (moveFans config.StarMoveFans)
            |> Result.map (remember ManagerMemoryKind.PromiseKept pid)
            |> Result.map (remember ManagerMemoryKind.AllowedMove pid)
            |> Result.bind (well None)

        | SituationKind.MovePromiseCalled(pid, _), SituationChoice.GoBackOnMove ->
            gs
            |> move MoraleCause.PromiseBroken config.MoveBlockedMorale pid
            |> remember ManagerMemoryKind.PromiseBroken pid
            |> badly (Some(BlockedMoveDue(pid, after config.MoveReviewDays)))

        | SituationKind.TeammatesFallOut(first, second), (SituationChoice.BackFirst | SituationChoice.BackSecond) ->
            let backed, other =
                if choice = SituationChoice.BackFirst then
                    first, second
                else
                    second, first

            gs
            |> move MoraleCause.TookHisSide config.FeudBackedMorale backed
            |> move MoraleCause.TookAnotherSide config.FeudLoserMorale other
            |> remember ManagerMemoryKind.StoodByHim backed
            |> remember ManagerMemoryKind.TurnedOnHim other
            |> badly None

        | SituationKind.TeammatesFallOut(first, second), SituationChoice.SitThemDown ->
            well (Some(FeudDue(first, second, after config.FeudReviewDays))) gs

        | SituationKind.IdolFarewell pid, SituationChoice.GiveLastYear ->
            extendOneYear engine pid gs
            |> Result.map (move MoraleCause.ContractRenewed config.FarewellMorale pid)
            |> Result.map (remember ManagerMemoryKind.RenewedInDoubt pid)
            |> Result.map Economy.refreshWageCommitments
            |> Result.bind (well None)

        | SituationKind.IdolFarewell pid, SituationChoice.PrepareFarewell ->
            let lastMatch =
                userFixtures date 365 gs
                |> List.tryLast
                |> Option.map (fun (_, f) -> f.ScheduledDate.Date)
                |> Option.defaultValue (after config.PlayingTimeDays)

            gs
            |> promise engine date MoraleCause.FarewellSeason config.FarewellMorale pid
            |> well (Some(FarewellDue(pid, appearances gs pid, lastMatch)))

        | SituationKind.IdolFarewell pid, SituationChoice.DenyFarewell ->
            gs
            |> move MoraleCause.FarewellDenied config.MoveBlockedMorale pid
            |> moveFans config.DenyFarewellFans
            |> remember ManagerMemoryKind.DeniedFarewell pid
            |> badly None

        | SituationKind.HomesickForeigner pid, SituationChoice.PayForSettling ->
            paid gs
            |> Result.bind (well (Some(SettlingDue(pid, after config.SettleReviewDays))))

        | SituationKind.HomesickForeigner pid, SituationChoice.GiveTimeAtHome ->
            gs
            |> updatePlayerIn pid (fun p ->
                { p with
                    Status = Suspended config.TimeAtHomeMatches })
            |> well (Some(SettlingDue(pid, after config.SettleReviewDays)))

        | SituationKind.HomesickForeigner pid, SituationChoice.SendHome ->
            gs |> list pid |> remember ManagerMemoryKind.AllowedMove pid |> badly None

        | SituationKind.VeteranMentor(veteran, prospect), SituationChoice.PairWithVeteran ->
            extendOneYear engine veteran gs
            |> Result.map Economy.refreshWageCommitments
            |> Result.bind (well (Some(MentoringDue(veteran, prospect, after config.MentorDays))))

        | SituationKind.VeteranMentor(veteran, prospect), SituationChoice.PayACoach ->
            paid gs
            |> Result.map (move MoraleCause.OfferDeclined config.SnubbedVeteranMorale veteran)
            |> Result.bind (well (Some(MentoringDue(veteran, prospect, after config.MentorDays))))

        | SituationKind.VeteranMentor(veteran, _), SituationChoice.DeclineMentor ->
            gs
            |> move MoraleCause.OfferDeclined config.SnubbedVeteranMorale veteran
            |> badly None

        | SituationKind.SupportersWant pid, SituationChoice.GiveHimARun ->
            gs
            |> promise engine date MoraleCause.PlayingTimePromised config.WagePromiseMorale pid
            |> well (Some(PlayingTimePromiseDue(pid, appearances gs pid, after config.PlayingTimeDays)))

        | SituationKind.SupportersWant pid, SituationChoice.KeepTheEleven ->
            gs
            |> move MoraleCause.SquadRoleExplained config.OverlookedMorale pid
            |> badly (Some(SupportersDue(pid, appearances gs pid, after config.SupportersDays)))

        | SituationKind.SupportersAgainst pid, SituationChoice.TakeHimOut ->
            gs
            |> move MoraleCause.TookAnotherSide config.DroppedMorale pid
            |> remember ManagerMemoryKind.TurnedOnHim pid
            |> badly (Some(SupportersDue(pid, appearances gs pid, after config.SupportersDays)))

        | SituationKind.SupportersAgainst pid, SituationChoice.StandByHim ->
            gs
            |> move MoraleCause.TookHisSide config.StoodByMorale pid
            |> remember ManagerMemoryKind.StoodByHim pid
            |> well (Some(SupportersDue(pid, appearances gs pid, after config.SupportersDays)))

        | SituationKind.BoardNeedsSale(clubId, pid), SituationChoice.AgreeToSell ->
            gs
            |> list pid
            |> badly (Some(BoardSaleDue(clubId, pid, after config.BoardSaleDays)))

        | SituationKind.BoardNeedsSale(clubId, pid), SituationChoice.AskForTime ->
            gs
            |> moveConfidence config.BoardTimeConfidence
            |> badly (Some(BoardSaleDue(clubId, pid, after config.BoardSaleDays)))

        | SituationKind.BoardNeedsSale _, SituationChoice.RefuseToSell ->
            // The board saves where it still can: nothing is left to spend on players.
            gs
            |> moveConfidence config.BoardRefusedConfidence
            |> updateUserClub (fun club ->
                { club with
                    Finance =
                        { club.Finance with
                            TransferBudget = Money.zero } })
            |> badly None

        | SituationKind.RivalTalks(opponent, fixture), SituationChoice.AnswerBack ->
            gs
            |> moveMoraleOf engine date MoraleCause.DerbyTalk config.TalkMorale (regulars |> List.map _.Id)
            |> well (Some(DerbyDue(opponent, fixture, fixture.Date)))

        | SituationKind.RivalTalks _, SituationChoice.StayQuiet -> gs |> moveFans config.QuietFans |> badly None

        | SituationKind.RivalTalks(opponent, fixture), SituationChoice.PraiseRival ->
            gs
            |> moveFans config.PraiseFans
            |> badly (Some(DerbyDue(opponent, fixture, fixture.Date)))

        | SituationKind.TrialRequest pid, SituationChoice.GiveTrial ->
            startTrial engine pid gs
            |> Result.map Economy.refreshWageCommitments
            |> Result.bind (well (Some(TrialDue(pid, after config.TrialDays))))

        | SituationKind.TrialRequest pid, SituationChoice.TurnAway ->
            gs |> remember ManagerMemoryKind.TurnedOnHim pid |> badly None

        | SituationKind.StaffRequest pid, SituationChoice.OfferStaffJob ->
            hireStaff pulse pid gs |> Result.bind (well None)

        | SituationKind.StaffRequest _, SituationChoice.DeclineStaffJob ->
            gs |> moveFans config.DeclineStaffFans |> badly None

        | SituationKind.DressingRoomSplit voices, SituationChoice.HoldMeeting ->
            well (Some(SplitDue(voices, after config.SplitReviewDays))) gs

        | SituationKind.DressingRoomSplit(voice :: others), SituationChoice.BackTheVoice ->
            gs
            |> move MoraleCause.TookHisSide config.FeudBackedMorale voice
            |> remember ManagerMemoryKind.StoodByHim voice
            |> moveMoraleOf engine date MoraleCause.TookAnotherSide config.SplitBrokenMorale others
            |> badly None

        | SituationKind.DressingRoomSplit(voice :: others), SituationChoice.ShowTheDoor ->
            gs
            |> list voice
            |> move MoraleCause.TookAnotherSide config.FeudLoserMorale voice
            |> remember ManagerMemoryKind.TurnedOnHim voice
            |> badly (Some(SplitDue(voice :: others, after config.SplitReviewDays)))

        | SituationKind.ContractTalks _, SituationChoice.ExtendStay ->
            gs |> ManagerContract.extend config.ContractTalksYears |> well None

        | SituationKind.ContractTalks _, SituationChoice.SeeItOut -> badly None gs

        | SituationKind.ClubWantsRest(pid, _), (SituationChoice.SpareHim | SituationChoice.CallHimAnyway) ->
            let called = choice = SituationChoice.CallHimAnyway

            gs
            |> withWord pid called
            |> badly (Some(RestDue(pid, afterWindow engine date gs)))

        | SituationKind.AsksForCallUp pid, SituationChoice.PromiseCallUp ->
            gs
            |> withWord pid true
            |> promise engine date MoraleCause.PlayingTimePromised config.WagePromiseMorale pid
            |> well (Some(CallUpDue(pid, caps gs pid, afterWindow engine date gs)))

        | SituationKind.AsksForCallUp pid, SituationChoice.LeaveHimOut ->
            gs
            |> move MoraleCause.SquadRoleExplained config.OverlookedMorale pid
            |> badly None

        | SituationKind.CountryWants pid, SituationChoice.CallHimUp ->
            gs
            |> withWord pid true
            |> well (Some(CallUpDue(pid, caps gs pid, afterWindow engine date gs)))

        | SituationKind.CountryWants _, SituationChoice.NotYet -> gs |> moveFans config.QuietFans |> badly None

        | _ -> Error SituationRefusal.NotOpen
