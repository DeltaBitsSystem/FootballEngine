namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.World

/// Decisions the user is asked to make. Each day answers left open expire, what earlier answers set in motion comes back,
/// and now and then something new is put to him. What can arise is in SituationDetectors, what an answer does in
/// SituationAnswers and what comes of it in SituationFollowUps.
module Situations =

    open SituationTerms

    let private isTopLeague (gs: GameState) (clubId: ClubId) : bool =
        gs.Competitions.Values
        |> Seq.exists (fun comp ->
            match comp.Type with
            | NationalLeague(LeagueLevel 0, _) -> List.contains clubId comp.ClubIds
            | _ -> false)

    // ---- raising -----------------------------------------------------------------------------------------

    let private raiseUntil (expires: DateTime) (kind: SituationKind) (gs: GameState) : GameState =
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
              Expires = expires
              MessageId = messageId
              Options = SituationRules.optionsFor kind
              Default = SituationRules.defaultFor kind
              Resolved = None
              ResolvedOn = None
              FollowUp = None }

        { withMessage with
            Situations = situation :: withMessage.Situations }

    let private raiseSituation (config: WorldSituationConfig) (kind: SituationKind) (gs: GameState) : GameState =
        raiseUntil (gs.CurrentDate.AddDays(float config.ExpiryDays)) kind gs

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
            |> fun state ->
                if outcome.Positive then
                    ManagerAbilities.learn
                        engine.Character
                        gs.CurrentDate
                        (ManagerDeedKind.HandledPeople situation.Kind)
                        state
                else
                    state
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
            // A national coach's players belong to other clubs.
            | SituationKind.ClubWantsRest(pid, _)
            | SituationKind.AsksForCallUp pid
            | SituationKind.CountryWants pid ->
                (NationalSquad.managed gs).IsNone
                || gs.Players
                   |> Map.tryFind pid
                   |> Option.forall (fun p -> p.Affiliation = Retired)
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

    // ---- news --------------------------------------------------------------------------------------------

    /// A debut from a revealed hidden academy in a top league is news. It reads the appearance queue before
    /// PlayerStories drains it.
    let private hiddenGems (gs: GameState) : NewsCandidate list =
        gs.PulseQueues.Appearances
        |> List.rev
        |> List.filter (fun a -> a.Matches = 1)
        |> List.choose (fun appearance ->
            gs.Players.TryFind appearance.Player
            |> Option.bind (fun p ->
                match p.History |> List.tryFind _.Youth |> Option.map _.Club, Player.clubOf p with
                | Some academy, Some current when
                    gs.Clubs.TryFind academy
                    |> Option.exists (fun club -> club.AcademyRevealed && club.AcademyQuality > 1.0)
                    && isTopLeague gs current
                    ->
                    Some(
                        NewsKind.HiddenGem(p.Id, academy),
                        NewsImportance.Major,
                        NewsDesk.classifyScope gs [ current ],
                        [ current ],
                        [ p.Id ]
                    )
                | _ -> None))

    /// The first match of a boy whose surname the club already knew.
    let private familyDebuts (gs: GameState) : NewsCandidate list =
        gs.PulseQueues.Appearances
        |> List.rev
        |> List.filter (fun a -> a.Matches = 1)
        |> List.choose (fun appearance ->
            gs.Players.TryFind appearance.Player
            |> Option.bind (fun p ->
                match p.Kin, Player.clubOf p with
                | Some kin, Some club when p.History |> List.exists (fun s -> s.Youth && s.Club = club) ->
                    Some(
                        NewsKind.FamilyDebut(p.Id, kin, club),
                        NewsImportance.Major,
                        NewsDesk.classifyScope gs [ club ],
                        [ club ],
                        [ p.Id ]
                    )
                | _ -> None))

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

    /// The daily pass: lapses and follow-ups first, then at most one new situation on
    /// the weeks' start (or the winter window's opening, whose offer does not wait). The news a debut earns is returned
    /// for the desk to judge.
    let apply
        (engine: WorldEngineConfig)
        (pulse: WorldPulseConfig)
        (today: AgendaEvent list)
        (date: DateTime)
        (gs: GameState)
        : GameState * NewsCandidate list =
        let config = engine.Situations

        let returned =
            lapse engine pulse date gs |> SituationFollowUps.run engine pulse date

        let gs =
            returned.GoodCalls
            |> List.fold
                (fun state kind ->
                    ManagerAbilities.learn engine.Character date (ManagerDeedKind.HandledPeople kind) state)
                returned.State
            |> callMoves engine pulse returned.MovesCalled

        let news = hiddenGems gs @ familyDebuts gs

        let windowOpen = WorldAgenda.contains (WindowOpens WindowKind.Winter) today

        let weekly =
            WorldAgenda.contains WeekStarts today && not (raisedLately config date gs)

        let gs =
            match GameState.managedClub gs |> Option.bind gs.Clubs.TryFind with
            | Some club ->
                let facts: SituationDetectors.Facts =
                    { Engine = engine
                      Pulse = pulse
                      Today = today
                      Date = date
                      State = gs
                      Club = club
                      Squad = userSquad gs }

                match SituationDetectors.dated facts with
                | Some(kind, expires) -> raiseUntil expires kind gs
                | None when weekly || windowOpen ->
                    match SituationDetectors.choose facts with
                    | Some kind -> raiseSituation config kind gs
                    | None -> gs
                | None -> gs
            | None -> gs

        retain config date gs, news
