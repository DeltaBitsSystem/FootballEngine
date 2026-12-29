namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Core.Match.DetMath
open FootballEngine.Domain
open FootballEngine.Domain.LineupOps
open FootballEngine.Generation

/// Board confidence and fan mood: what the results mean relative to what the club's standing promised.
module Pressure =

    let expectedPoints (config: WorldPulseConfig) (ownReputation: int) (rivalReputation: int) (isHome: bool) : float =
        let edge =
            config.ExpectedPointsSpread
            * tanh (float (ownReputation - rivalReputation) / config.ReputationScale)

        let venue =
            if isHome then
                config.HomeAdvantagePoints
            else
                -config.HomeAdvantagePoints

        Math.Clamp(config.ExpectedPointsBase + edge + venue, config.ExpectedPointsMin, config.ExpectedPointsMax)

    let pointsOf (outcome: MatchOutcomeTag) : int =
        match outcome with
        | MatchOutcomeTag.Won -> 3
        | MatchOutcomeTag.Drawn -> 1
        | MatchOutcomeTag.Lost -> 0

    /// Reversion and the result delta are summed before rounding so a small pull is not lost to rounding twice.
    let adjust (config: WorldPulseConfig) (initial: int) (current: int) (gain: float) (surplus: float) : int =
        let reverted = float current + float (initial - current) * config.MeanReversionRate

        Math.Clamp(int (Math.Round(reverted + gain * surplus, MidpointRounding.AwayFromZero)), 0, 100)

    let fansBand (config: WorldPulseConfig) (mood: int) : FansMoodBand =
        if mood < config.FansFuriousBelow then
            FansMoodBand.Furious
        elif mood < config.FansRestlessBelow then
            FansMoodBand.Restless
        elif mood < config.FansEuphoricFrom then
            FansMoodBand.Content
        else
            FansMoodBand.Euphoric

    let private applyFixture
        (engine: WorldEngineConfig)
        (config: WorldPulseConfig)
        (before: GameState)
        (m: MatchFacts.PlayedMatch)
        (clubs: Map<ClubId, Club>)
        =
        // A result against a rival is felt more: the fans of both sides remember the derby, not just the points.
        let moodScale =
            if GameState.isRivalry engine.Rivalry m.Fixture.HomeClubId m.Fixture.AwayClubId before then
                engine.Rivalry.RivalryMoodMultiplier
            else
                1.0

        let managed = GameState.managedClub before

        // What the manager is known for changes how a bad result is taken, never what a good one is worth.
        let felt (channel: TraitChannel) (club: ClubId) (surplus: float) =
            if surplus < 0.0 && managed = Some club then
                ManagerTraits.scaled engine.Character channel before surplus
            else
                surplus

        let side (club: ClubId) (rival: ClubId) (isHome: bool) (clubs: Map<ClubId, Club>) =
            match Map.tryFind club clubs, Map.tryFind rival clubs with
            | Some own, Some other ->
                let surplus =
                    float (pointsOf (MatchFacts.outcomeFor m club))
                    - expectedPoints config own.Reputation other.Reputation isHome

                Map.add
                    club
                    { own with
                        BoardConfidence =
                            adjust
                                config
                                config.InitialBoardConfidence
                                own.BoardConfidence
                                config.ConfidenceGain
                                (felt TraitChannel.BoardImpatience club surplus)
                        FansMood =
                            adjust
                                config
                                config.InitialFansMood
                                own.FansMood
                                config.FansMoodGain
                                (felt TraitChannel.FansImpatience club surplus * moodScale) }
                    clubs
            | _ -> clubs

        clubs
        |> side m.Fixture.HomeClubId m.Fixture.AwayClubId true
        |> side m.Fixture.AwayClubId m.Fixture.HomeClubId false

    /// Fixtures of the club under the current manager. Strictly after `ManagerSince`: the day a coach is replaced
    /// the match already belongs to his predecessor.
    let matchesInCharge (date: DateTime) (club: Club) (gs: GameState) : int =
        MatchFacts.playedByClubUntil club.Id date gs
        |> List.filter (fun m ->
            club.ManagerSince
            |> Option.forall (fun since -> m.Fixture.ScheduledDate.Date > since.Date))
        |> List.length

    // ---- replacement coach -------------------------------------------------------------------------------

    /// The free coach who fits `vacancy` best, judged as a head coach whatever his current role.
    let private bestUnemployed
        (engine: WorldEngineConfig)
        (vacancy: Club)
        (excluded: Set<StaffId>)
        (gs: GameState)
        : Staff option =
        gs.Staff.Values
        |> Seq.filter (fun s ->
            s.Status = StaffStatus.Unemployed
            && s.Id <> gs.UserStaffId
            && not (excluded.Contains s.Id)
            && (s.Role = HeadCoach || Staff.canBecomeHeadCoach s))
        // Reputation and id make the order total.
        |> Seq.sortBy (fun s ->
            -(FootballEngine.World.ClubPolicy.coachFit engine.Identity engine.People vacancy s), -s.Reputation, s.Id)
        |> Seq.tryHead

    /// Contracts `coach` at `clubId` and rebuilds the lineup for the squad he now manages. Pure: the caller has checked
    /// that the club exists.
    let private hire
        (config: WorldPulseConfig)
        (date: DateTime)
        (clubId: ClubId)
        (coach: Staff)
        (salary: Money)
        (gs: GameState)
        : (GameState * Staff) option =
        match gs.Clubs |> Map.tryFind clubId with
        | None -> None
        | Some club ->
            let squad = club.Squad |> List.choose gs.Players.TryFind

            let formation =
                coach.Attributes.Coaching.PreferredFormation
                |> Option.defaultValue (bestFormation squad)

            let hired =
                { coach with
                    Role = HeadCoach
                    Status = Active
                    Contract =
                        Some
                            { ClubId = clubId
                              Salary = salary
                              ExpiryYear = date.Year + config.ReplacementContractYears } }

            let club =
                { club with
                    // The previous coach's sheet names his players; the new coach picks his own for this squad.
                    TeamSheet = Some(autoLineup hired.Mind.Philosophy None squad formation)
                    ManagerSince = Some date
                    BoardConfidence = config.HoneymoonConfidence
                    StaffIds =
                        if List.contains hired.Id club.StaffIds then
                            club.StaffIds
                        else
                            club.StaffIds @ [ hired.Id ] }

            Some(
                { gs with
                    Staff = GameState.addStaff hired gs.Staff
                    Clubs = gs.Clubs |> Map.add clubId club },
                hired
            )

    /// A coach who leaves his club for another: he drops off the club's list and his contract there ends.
    let private releaseCoach (clubId: ClubId) (coach: Staff) (gs: GameState) : GameState =
        { gs with
            Staff = GameState.addStaff { coach with Contract = None } gs.Staff
            Clubs =
                gs.Clubs
                |> Map.change
                    clubId
                    (Option.map (fun club ->
                        { club with
                            TeamSheet = None
                            StaffIds = club.StaffIds |> List.filter ((<>) coach.Id) })) }

    /// A club that was given a head coach, and whether the coach came from another club (a step up in his career).
    type private Appointment = { Seat: ClubId; Hired: Staff }

    /// A coach who moved from `OldClub` to `NewClub` when `NewClub` sacked its own coach.
    type private Departure =
        { OldClub: ClubId
          NewClub: ClubId
          Mover: StaffId }

    /// Pure: finds the head coach of `clubId`. The vacancy first tries to poach an employed coach of a smaller club
    /// (CoachCareers); that club then has a vacancy of its own, filled by the same search one link down, until
    /// CoachChainDepth moves have been made. Without a taker, the best unemployed coach is hired, or one is generated.
    let rec private appoint
        (engine: WorldEngineConfig)
        (config: WorldPulseConfig)
        (date: DateTime)
        (depth: int)
        (clubId: ClubId)
        (excluded: Set<StaffId>)
        (previousSalary: Money option)
        (gs: GameState)
        : (GameState * Appointment list * Departure list) option =
        match Map.tryFind clubId gs.Clubs with
        | None -> None
        | Some vacancy ->
            let poached =
                if depth < engine.People.CoachChainDepth then
                    CoachCareers.poachFor engine.People engine gs date vacancy excluded
                else
                    None

            let viaPoach =
                poached
                |> Option.bind (fun (coach, origin) ->
                    let released = releaseCoach origin.Id coach gs

                    appoint
                        engine
                        config
                        date
                        (depth + 1)
                        origin.Id
                        (Set.add coach.Id excluded)
                        (coach.Contract |> Option.map _.Salary)
                        released
                    |> Option.bind (fun (state, appointments, departures) ->
                        let salary =
                            coach.Contract
                            |> Option.map _.Salary
                            |> Option.orElse previousSalary
                            |> Option.defaultValue Money.zero

                        hire config date clubId coach salary state
                        |> Option.map (fun (next, hired) ->
                            next,
                            { Seat = clubId; Hired = hired } :: appointments,
                            { OldClub = origin.Id
                              NewClub = clubId
                              Mover = coach.Id }
                            :: departures)))

            match viaPoach with
            | Some result -> Some result
            | None ->
                bestUnemployed engine vacancy excluded gs
                |> Option.orElse (
                    FootballEngine.World.Phases.Population.generateHeadCoach
                        "replacement-coach"
                        (int clubId)
                        date
                        clubId
                        gs
                )
                |> Option.bind (fun coach ->
                    let salary =
                        previousSalary
                        |> Option.orElse (coach.Contract |> Option.map _.Salary)
                        |> Option.defaultValue Money.zero

                    hire config date clubId coach salary gs
                    |> Option.map (fun (next, hired) -> next, [ { Seat = clubId; Hired = hired } ], []))

    let private candidate gs kind baseline (clubId: ClubId) : NewsCandidate =
        let importance =
            if clubId = gs.UserClubId then
                NewsImportance.Headline
            else
                baseline

        kind, importance, NewsDesk.classifyScope gs [ clubId ], [ clubId ], []

    /// Clubs that entered administration on this day, with the news of the sanction and the takeover that came with it.
    let private administrationNews (date: DateTime) (gs: GameState) : NewsCandidate list =
        gs.Clubs
        |> Map.toList
        |> List.filter (fun (_, club) -> club.LastAdministration |> Option.exists (fun d -> d.Date = date.Date))
        |> List.collect (fun (clubId, _) ->
            [ candidate gs (NewsKind.Administration clubId) NewsImportance.Major clubId
              candidate gs (NewsKind.Takeover clubId) NewsImportance.Major clubId ])

    /// A stage of financial control is news on the day the monthly review moves a club into it, or lifts the last one.
    let private controlNews (date: DateTime) (gs: GameState) : NewsCandidate list =
        gs.Clubs
        |> Map.toList
        |> List.choose (fun (clubId, club) ->
            match FootballEngine.World.FinanceControl.changedOn date club with
            | Some FinancialControl.Alert -> Some(NewsKind.FinanceAlert clubId, NewsImportance.Notable, clubId)
            | Some FinancialControl.WageCap -> Some(NewsKind.WageCapImposed clubId, NewsImportance.Major, clubId)
            | Some FinancialControl.Embargo ->
                Some(NewsKind.RegistrationEmbargoed clubId, NewsImportance.Major, clubId)
            | Some FinancialControl.Clear -> Some(NewsKind.ControlsLifted clubId, NewsImportance.Notable, clubId)
            | None -> None)
        |> List.map (fun (kind, importance, clubId) -> candidate gs kind importance clubId)

    /// A club is in crisis only on the Monday its debt first passes the board's limit, so the news is not repeated weekly.
    /// Administration news is not weekly: it is raised on the day a club enters administration.
    let financialCrisis (economy: EconomyConfig) (date: DateTime) (gs: GameState) : GameState * NewsCandidate list =
        let administered = administrationNews date gs @ controlNews date gs

        if date.DayOfWeek <> DayOfWeek.Monday then
            gs, administered
        else
            let state, crisis =
                gs.Clubs
                |> Map.toList
                |> List.fold
                    (fun (state: GameState, news: NewsCandidate list) (clubId, club: Club) ->
                        let limit = -club.Finance.BoardPolicy.MaximumDebt

                        let wasInCrisis =
                            FootballEngine.World.Economy.cashBeforeToday date club.Finance < limit

                        if not wasInCrisis && Finance.inCrisis club.Finance then
                            let penalised =
                                { club with
                                    BoardConfidence =
                                        Scale.clamp100 (club.BoardConfidence - economy.CrisisConfidencePenalty) }

                            { state with
                                Clubs = state.Clubs |> Map.add clubId penalised },
                            news
                            @ [ candidate state (NewsKind.FinancialCrisis clubId) NewsImportance.Major clubId ]
                        else
                            state, news)
                    (gs, [])

            state, crisis @ administered

    /// Replaces the head coach of `clubId`. The old coach is removed first so he cannot be re-hired by the club. Returns
    /// the coaches that took a club in this change, the sacked club's first.
    let replaceCoach
        (engine: WorldEngineConfig)
        (config: WorldPulseConfig)
        (date: DateTime)
        (clubId: ClubId)
        (coach: Staff)
        (excluded: Set<StaffId>)
        (gs: GameState)
        : (GameState * NewsCandidate list * Staff list) option =
        let matches =
            gs.Clubs
            |> Map.tryFind clubId
            |> Option.map (fun c -> matchesInCharge date c gs)

        let fired =
            { gs with
                Staff =
                    GameState.addStaff
                        { coach with
                            Contract = None
                            Status = StaffStatus.Unemployed }
                        gs.Staff
                Clubs =
                    gs.Clubs
                    |> Map.change
                        clubId
                        (Option.map (fun c ->
                            { c with
                                TeamSheet = None
                                StaffIds = c.StaffIds |> List.filter ((<>) coach.Id) })) }

        // A world generated for a user but never started as a career, as tools do, still has the club's own coach beside
        // him; that coach already runs the team and a third one must not be created.
        let successor =
            match GameState.headCoach clubId fired with
            | Some existing ->
                fired.Clubs
                |> Map.tryFind clubId
                |> Option.map (fun club ->
                    let squad = club.Squad |> List.choose fired.Players.TryFind

                    let formation =
                        existing.Attributes.Coaching.PreferredFormation
                        |> Option.defaultValue (bestFormation squad)

                    { fired with
                        Clubs =
                            fired.Clubs
                            |> Map.add
                                clubId
                                { club with
                                    // The sacked coach's sheet went with him; the coach who stays picks one for this squad.
                                    TeamSheet = Some(autoLineup existing.Mind.Philosophy None squad formation)
                                    ManagerSince = Some date
                                    BoardConfidence = config.HoneymoonConfidence } },
                    [ { Seat = clubId; Hired = existing } ],
                    [])
            | None ->
                appoint
                    engine
                    config
                    date
                    0
                    clubId
                    (Set.add coach.Id excluded)
                    (coach.Contract |> Option.map _.Salary)
                    fired

        match matches, successor with
        | Some played, Some(next, appointments, departures) ->
            let sacked =
                candidate next (NewsKind.ManagerSacked(clubId, coach.Id, played)) NewsImportance.Headline clubId

            let poachedMovers = departures |> List.map _.Mover |> Set.ofList

            let appointed =
                appointments
                |> List.filter (fun a -> not (poachedMovers.Contains a.Hired.Id))
                |> List.map (fun a ->
                    candidate next (NewsKind.ManagerAppointed(a.Seat, a.Hired.Id)) NewsImportance.Notable a.Seat)

            let moved =
                departures
                |> List.map (fun d ->
                    let clubs = [ d.OldClub; d.NewClub ]

                    // A poach is the consequence of a sacking, and Notable appointments would crowd it out of the daily
                    // World budget; Major keeps it under the sackings themselves.
                    let importance =
                        if clubs |> List.contains next.UserClubId then
                            NewsImportance.Headline
                        else
                            NewsImportance.Major

                    NewsKind.CoachPoached(d.OldClub, d.NewClub, d.Mover),
                    importance,
                    NewsDesk.classifyScope next clubs,
                    clubs,
                    [])

            Some(next, (sacked :: appointed) @ moved, appointments |> List.map _.Hired)
        | _ -> None

    // ---- daily pressure ------------------------------------------------------------------------------------

    let private crossedDown threshold (before: int) (after: int) =
        before >= threshold && after < threshold

    /// Patience swings the board's lines around the middle of its scale: above 50 the board tolerates more, below 50 less.
    let private patienceSwing (patience: int) : float = float (patience - 50) / 50.0

    /// The confidence below which an AI club's coach is sacked, moved by the board's patience.
    let sackLine (board: BoardConfig) (pulse: WorldPulseConfig) (club: Club) : int =

        max
            0
            (int (
                Math.Round(
                    float pulse.SackThreshold
                    - float board.PatienceSackShift * patienceSwing club.Board.Patience,
                    MidpointRounding.AwayFromZero
                )
            ))

    /// The confidence at which the user's board issues its ultimatum, moved by the same patience as the sacking line.
    let ultimatumLine (board: BoardConfig) (pulse: WorldPulseConfig) (club: Club) : int =

        max
            0
            (int (
                Math.Round(
                    float pulse.UltimatumThreshold
                    - float board.PatienceSackShift * patienceSwing club.Board.Patience,
                    MidpointRounding.AwayFromZero
                )
             )
             - board.UserLeniency)

    /// The confidence below which the user is dismissed: the same line as any coach, moved by the career's difficulty.
    let userSackLine (board: BoardConfig) (pulse: WorldPulseConfig) (club: Club) : int =
        // Never zero: confidence stops there, and a line it cannot fall below would make the user undismissable.
        max 1 (sackLine board pulse club - board.UserLeniency)

    /// The games a board waits before it may sack, moved by patience: a patient board waits longer.
    let matchesBeforeSack (board: BoardConfig) (pulse: WorldPulseConfig) (club: Club) : int =

        max
            1
            (pulse.MinMatchesBeforeSack
             + int (
                 Math.Round(
                     float board.PatienceMatchesShift * patienceSwing club.Board.Patience,
                     MidpointRounding.AwayFromZero
                 )
             ))

    /// A title is worth more than the match that won it: the day a competition ends, the board and the fans of its
    /// champion forgive a good part of the season.
    let private crown
        (config: WorldPulseConfig)
        (fresh: MatchFacts.PlayedMatch list)
        (gs: GameState)
        (clubs: Map<ClubId, Club>)
        : Map<ClubId, Club> =
        if fresh.IsEmpty then
            clubs
        else
            let played = fresh |> List.map _.Fixture.Id |> Set.ofList

            gs.Competitions.Values
            |> Seq.filter (fun comp -> Competition.isComplete comp && comp.Fixtures.Keys |> Seq.exists played.Contains)
            |> Seq.choose FootballEngine.World.Phases.Reputation.championOf
            |> Seq.fold
                (fun clubs champion ->
                    clubs
                    |> Map.change
                        champion
                        (Option.map (fun club ->
                            { club with
                                BoardConfidence = Scale.clamp100 (club.BoardConfidence + config.TitleConfidence)
                                FansMood = Scale.clamp100 (club.FansMood + config.TitleFansMood) })))
                clubs

    let private userEmployed (gs: GameState) =
        GameState.userManager gs
        |> Option.exists (fun s -> Staff.isEmployed s && Staff.clubId s = Some gs.UserClubId)

    let private boardMessage date content (gs: GameState) =
        GameState.addInboxMessage (Inbox.create date content InboxMessageCategory.BoardUpdate false) gs

    /// The club keeps playing under a successor; `UserClubId` stays on it as the user's last club until a new job.
    let private dismissUser
        (engine: WorldEngineConfig)
        (config: WorldPulseConfig)
        (date: DateTime)
        (taken: Set<StaffId>)
        (gs: GameState)
        =
        let clubId = gs.UserClubId

        match GameState.userManager gs with
        | Some manager ->
            match replaceCoach engine config date clubId manager taken gs with
            | Some(next, news, _) ->
                // The country that saw it happen thinks the least of him; elsewhere it is only news.
                let disgraced =
                    match ManagerStanding.home gs with
                    | Some country ->
                        let standing = ManagerStanding.inCountry engine.Character gs country

                        ManagerStanding.move
                            engine.Character
                            country
                            (int (float standing * config.SackReputationFactor) - standing)
                            next
                    | None -> next

                { disgraced with
                    CareerHistory =
                        ManagerCareerEvent.ManagerDismissed(date, clubId, "Board confidence collapsed")
                        :: disgraced.CareerHistory }
                |> boardMessage date InboxContent.Dismissed,
                news
            | None -> gs, []
        | None -> gs, []

    /// The season the user's contract named is over and nobody signed another: he leaves as a free man, with no mark on
    /// his name, and the club goes on under a successor.
    let endContract
        (engine: WorldEngineConfig)
        (config: WorldPulseConfig)
        (date: DateTime)
        (gs: GameState)
        : GameState * NewsCandidate list =
        match GameState.userManager gs with
        | Some manager when
            userEmployed gs
            && manager.Contract
               |> Option.exists (fun contract -> contract.ExpiryYear < gs.Season)
            ->
            let clubId = gs.UserClubId

            match replaceCoach engine config date clubId manager Set.empty gs with
            | Some(next, news, _) ->
                { next with
                    CareerHistory = ManagerCareerEvent.ManagerContractEnded(date, clubId) :: next.CareerHistory }
                |> boardMessage date (InboxContent.ContractEnded clubId),
                news
                |> List.filter (fun (kind, _, _, _, _) ->
                    match kind with
                    | NewsKind.ManagerSacked _ -> false
                    | _ -> true)
            | None -> gs, []
        | _ -> gs, []

    /// Tells the user once a season that his contract is running out and the board has not made up its mind.
    let contractDoubt
        (engine: WorldEngineConfig)
        (config: WorldPulseConfig)
        (date: DateTime)
        (gs: GameState)
        : GameState =
        let clubId = gs.UserClubId
        let opens = DateTime(gs.Season + 1, engine.Situations.ContractTalksMonth, 1)

        let lastSeason =
            GameState.userManager gs
            |> Option.bind _.Contract
            |> Option.exists (fun contract -> contract.ClubId = clubId && contract.ExpiryYear <= gs.Season)

        if
            date.Date = opens
            && lastSeason
            && gs.Clubs
               |> Map.tryFind clubId
               |> Option.exists (fun club -> club.BoardConfidence < config.BoardWarningThreshold)
        then
            boardMessage date (InboxContent.ContractInDoubt clubId) gs
        else
            gs

    let apply
        (engine: WorldEngineConfig)
        (config: WorldPulseConfig)
        (date: DateTime)
        (fresh: MatchFacts.PlayedMatch list)
        (gs: GameState)
        : GameState * NewsCandidate list =
        let before = gs.Clubs

        let updated =
            fresh
            |> List.fold (fun clubs m -> applyFixture engine config gs m clubs) before
            |> crown config fresh gs

        let gs = { gs with Clubs = updated }

        // applyFixture rebuilds only the two clubs of each fixture and keeps every other instance, so reference
        // identity finds the changed clubs without comparing their ledgers field by field.
        let touched =
            updated
            |> Map.toList
            |> List.filter (fun (id, club) -> not (obj.ReferenceEquals(before[id], club)))
            |> List.map fst

        // Sacking comes first so a club that just changed coach does not also announce unrest it no longer has.
        let userClub = before |> Map.tryFind gs.UserClubId
        let userWasEmployed = userEmployed gs

        let (sackedAi, taken), gs, sackNews =
            gs.Clubs
            |> Map.toList
            |> List.filter (fun (id, club) ->
                id <> gs.UserClubId
                && club.BoardConfidence < sackLine engine.Board config club
                && matchesInCharge date club gs >= matchesBeforeSack engine.Board config club)
            |> List.fold
                (fun ((clubs, taken), state, news) (id, _) ->
                    // Coaches hired or fired earlier in this loop are excluded so one man is not hired twice.
                    match GameState.headCoach id state with
                    // A coach already moved today (a poach in this same loop) is not sacked a second time.
                    | Some coach when not (Set.contains coach.Id taken) ->
                        match replaceCoach engine config date id coach taken state with
                        | Some(next, items, hired) ->
                            let taken =
                                hired
                                |> List.fold (fun (acc: Set<StaffId>) (h: Staff) -> Set.add h.Id acc) taken

                            (Set.add id clubs, Set.add coach.Id taken), next, news @ items
                        | None -> (clubs, taken), state, news
                    | _ -> (clubs, taken), state, news)
                ((Set.empty, Set.empty), gs, [])

        // User: dismissal supersedes the ultimatum, which supersedes a same-day warning.
        let gs, userNews =
            match userClub, userWasEmployed, gs.Clubs |> Map.tryFind gs.UserClubId with
            | Some previous, true, Some now ->

                // Confidence already below the ultimatum line before today's matches means the ultimatum was
                // delivered on an earlier matchday: the user is never fired without having been warned.
                // Boards decide after a match, never on a quiet Tuesday.
                let playedToday =
                    fresh |> List.exists (fun m -> MatchFixture.involves gs.UserClubId m.Fixture)

                if
                    playedToday
                    && previous.BoardConfidence < ultimatumLine engine.Board config previous
                    && now.BoardConfidence < userSackLine engine.Board config now
                    && matchesInCharge date now gs >= matchesBeforeSack engine.Board config now
                then
                    dismissUser engine config date taken gs
                elif
                    crossedDown (ultimatumLine engine.Board config now) previous.BoardConfidence now.BoardConfidence
                then
                    boardMessage date InboxContent.BoardUltimatum gs, []
                elif crossedDown config.BoardWarningThreshold previous.BoardConfidence now.BoardConfidence then
                    boardMessage date InboxContent.BoardConcern gs, []
                else
                    gs, []
            | _ -> gs, []

        let unrest =
            touched
            |> List.choose (fun id ->
                Option.map2 (fun was now -> id, was, now) (Map.tryFind id before) (Map.tryFind id gs.Clubs))
            |> List.collect (fun (id, was, now) ->
                let sackedHere = sackedAi.Contains id

                [ if
                      not sackedHere
                      && crossedDown config.BoardWarningThreshold was.BoardConfidence now.BoardConfidence
                  then
                      yield candidate gs (NewsKind.BoardUnrest(id, now.BoardConfidence)) NewsImportance.Notable id
                  let bandBefore, bandNow = fansBand config was.FansMood, fansBand config now.FansMood

                  // A mood that hovers on a band's edge crosses it after every result; the story runs once a month.
                  let toldRecently =
                      gs.News
                      |> List.exists (fun n ->
                          n.Kind = NewsKind.FansMood(id, bandNow) && (date - n.Date).TotalDays < 30.0)

                  if bandBefore <> bandNow && not toldRecently then
                      yield candidate gs (NewsKind.FansMood(id, bandNow)) NewsImportance.Minor id ])

        gs, sackNews @ userNews @ unrest
