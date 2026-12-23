namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World

/// Decisions the user is asked to make. Each day answers left open expire, what earlier answers set in motion comes back,
/// and now and then something new is put to him. What can arise is in SituationDetectors, what an answer does in
/// SituationAnswers and what comes of it in SituationFollowUps. The manager's milestones are counted here, where the
/// facts of the day are known.
module Situations =

    open SituationTerms

    let private isTopLeague (gs: GameState) (clubId: ClubId) : bool =
        gs.Competitions.Values
        |> Seq.exists (fun comp ->
            match comp.Type with
            | NationalLeague(LeagueLevel 0, _) -> List.contains clubId comp.ClubIds
            | _ -> false)

    let private addMilestones (ability: ManagerAbility) (earned: int) (gs: GameState) : GameState =
        if earned = 0 then
            gs
        else
            let count = gs.ManagerMilestones.TryFind ability |> Option.defaultValue 0

            { gs with
                ManagerMilestones = gs.ManagerMilestones |> Map.add ability (count + earned) }

    let private addMilestone ability = addMilestones ability 1

    // ---- raising -----------------------------------------------------------------------------------------

    let private raiseSituation (config: WorldSituationConfig) (kind: SituationKind) (gs: GameState) : GameState =
        let messageId, withMessage =
            GameState.postInboxMessage
                (Inbox.create gs.CurrentDate InboxContent.Decision InboxMessageCategory.Situation true)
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

    let private raisedLately (config: WorldSituationConfig) (date: DateTime) (gs: GameState) : bool =
        gs.Situations
        |> List.exists (fun s ->
            let days = (date.Date - s.Created.Date).TotalDays
            days >= 0.0 && days < float config.DaysBetween)

    // ---- answering ---------------------------------------------------------------------------------------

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
        (engine: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (situation: Situation)
        (choice: SituationChoice)
        (gs: GameState)
        : Result<GameState, SituationRefusal> =
        SituationAnswers.resolve engine pulse gs situation choice
        |> Result.map (fun outcome ->
            let state = outcome.State

            { state with
                Situations =
                    state.Situations
                    |> List.map (fun s ->
                        if s.Id = situation.Id then
                            { s with
                                Resolved = Some choice
                                ResolvedOn = Some gs.CurrentDate
                                FollowUp = outcome.FollowUp }
                        else
                            s) }
            |> addMilestones ManagerAbility.ManManagement (if outcome.Positive then 1 else 0)
            |> GameState.markMessageActionTaken situation.MessageId)

    /// Promises still to keep, soonest first.
    let activePromises = SituationFollowUps.activePromises

    /// An accepted tip makes the lineup preview of that opponent certain, but only for the fixture the tip was about.
    let tipCovers (gs: GameState) (opponent: ClubId) (fixtureDate: DateTime) : bool =
        gs.Situations
        |> List.exists (fun s ->
            s.Resolved = Some SituationChoice.AcceptTip
            && match s.Kind with
               | SituationKind.JournalistTip(tipped, fixture) -> tipped = opponent && fixture.Date = fixtureDate.Date
               | _ -> false)

    /// The user's answer. An answer that is not an option of the situation, a second answer to it, or one that can no
    /// longer be carried out is refused and changes nothing.
    let answer
        (engine: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (situationId: SituationId)
        (choice: SituationChoice)
        (gs: GameState)
        : Result<GameState, SituationRefusal> =
        match gs.Situations |> List.tryFind (fun s -> s.Id = situationId) with
        | Some situation when SituationRules.isOpen situation && List.contains choice situation.Options ->
            settle engine pulse situation choice gs
        | _ -> Error SituationRefusal.NotOpen

    /// Why an answer would be refused if it were given now, so a page can say so before the user tries.
    let refusalOf
        (engine: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (gs: GameState)
        (situation: Situation)
        (choice: SituationChoice)
        : SituationRefusal option =
        match SituationAnswers.resolve engine pulse gs situation choice with
        | Ok _ -> None
        | Error reason -> Some reason

    /// A decision about somebody who has left the club, or for a manager who has, is no longer one.
    let private withdrawn (gs: GameState) (situation: Situation) : bool =
        let gone =
            match situation.Kind with
            // These two are about people who are not at the club to begin with.
            | SituationKind.TrialRequest pid ->
                gs.Players
                |> Map.tryFind pid
                |> Option.forall (fun p -> p.Affiliation <> FreeAgent)
            | SituationKind.StaffRequest pid -> not (gs.Players.ContainsKey pid)
            | kind -> SituationRules.people kind |> List.exists (atClub gs >> not)

        gone || (GameState.managedClub gs).IsNone

    /// A situation the user never answered takes its default on the day it expires. A default that cannot apply closes
    /// the situation with no consequence, so the inbox never holds a decision that can no longer be made.
    let private lapse
        (engine: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (date: DateTime)
        (gs: GameState)
        : GameState =
        gs.Situations
        |> List.filter SituationRules.isOpen
        |> List.fold
            (fun (acc: GameState) situation ->
                if withdrawn acc situation then
                    closeWithoutEffect date situation acc
                elif date.Date >= situation.Expires.Date then
                    settle engine pulse situation situation.Default acc
                    |> Result.defaultWith (fun _ -> closeWithoutEffect date situation acc)
                else
                    acc)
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

    /// Resolved situations stay a season; the message that carried one goes with it, since it can no longer say what it
    /// was about.
    let private retain (config: WorldSituationConfig) (date: DateTime) (gs: GameState) : GameState =
        let kept, dropped =
            gs.Situations
            |> List.partition (fun s ->
                SituationRules.isOpen s
                || s.FollowUp.IsSome
                || (date.Date - (s.ResolvedOn |> Option.defaultValue s.Created).Date).TotalDays
                   <= float config.KeptDays)

        if dropped.IsEmpty then
            gs
        else
            let messages = dropped |> List.map _.MessageId |> Set.ofList

            { gs with
                Situations = kept
                Inbox = gs.Inbox |> List.filter (fun m -> not (messages.Contains m.Id)) }

    /// The summer of a promised move: the player calls it in when somebody wants him. Nobody at the door means there is
    /// nothing to honour, and he knows it.
    let private callMoves
        (engine: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (calls: PlayerId list)
        (gs: GameState)
        : GameState =
        calls
        |> List.fold
            (fun state pid ->
                let suitor =
                    state.Players
                    |> Map.tryFind pid
                    |> Option.bind (suitorFor engine pulse state)
                    |> Option.map _.Id

                match suitor with
                | Some club -> raiseSituation engine.Situations (SituationKind.MovePromiseCalled(pid, club)) state
                | None -> state)
            gs

    /// The daily pass: lapses and follow-ups first, then the milestones of the day, then at most one new situation on
    /// the weeks' start (or the winter window's opening, whose offer does not wait). The news a debut earns is returned
    /// for the desk to judge.
    let apply
        (engine: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (today: AgendaEvent list)
        (fresh: MatchFacts.PlayedMatch list)
        (date: DateTime)
        (gs: GameState)
        : GameState * NewsCandidate list =
        let config = engine.Situations

        let returned =
            lapse engine pulse date gs |> SituationFollowUps.run engine pulse date

        let gs =
            returned.State
            |> addMilestones ManagerAbility.ManManagement returned.GoodCalls
            |> callMoves engine pulse returned.MovesCalled
            |> upsetMilestones pulse fresh

        let gs, news = debutMilestones gs

        let windowOpen = WorldAgenda.contains (WindowOpens WindowKind.Winter) today

        let weekly =
            WorldAgenda.contains WeekStarts today && not (raisedLately config date gs)

        let gs =
            match GameState.managedClub gs |> Option.bind gs.Clubs.TryFind with
            | Some club when weekly || windowOpen ->
                let facts: SituationDetectors.Facts =
                    { Engine = engine
                      Pulse = pulse
                      Today = today
                      Date = date
                      State = gs
                      Club = club
                      Squad = userSquad gs }

                match SituationDetectors.choose facts with
                | Some kind -> raiseSituation config kind gs
                | None -> gs
            | _ -> gs

        retain config date gs, news
