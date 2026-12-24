namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.World

/// Which decisions the state of the club could put in front of the user today, and which of them he sees. Detectors only
/// read; the choice among what they find is weighted by how pressing a matter is and by how long since that kind of
/// matter and that person last came up.
module SituationDetectors =

    open SituationTerms

    type Facts =
        { Engine: WorldEngineConfig
          Pulse: WorldPulseConfig
          Today: AgendaEvent list
          Date: DateTime
          State: GameState
          Club: Club
          Squad: Player list }

    let private openFor (pid: PlayerId) (gs: GameState) : bool =
        gs.Situations
        |> List.exists (fun s -> SituationRules.isOpen s && SituationRules.people s.Kind |> List.contains pid)

    /// He is waiting for an answer, or for what came of one: nothing new is asked about him meanwhile.
    let private busy (gs: GameState) (pid: PlayerId) : bool =
        gs.Situations
        |> List.exists (fun s ->
            (SituationRules.isOpen s || s.FollowUp.IsSome)
            && SituationRules.people s.Kind |> List.contains pid)

    let private askedThisSeason (facts: Facts) (kind: SituationKind) : bool =
        facts.State.Situations
        |> List.exists (fun s -> s.Season = facts.State.Season && SituationRules.sameKind s.Kind kind)

    let private isKnockout (comp: Competition) : bool =
        match comp.Type with
        | NationalCup _
        | InternationalCup _ -> true
        | _ -> false

    let private isRegular (facts: Facts) (p: Player) =
        PlayerStories.isRegular facts.Pulse facts.State p

    let private best (count: int) (squad: Player list) =
        squad |> PlayerStories.bySkill |> List.truncate count

    let private wageDemands (facts: Facts) : SituationKind list =
        facts.Squad
        |> List.filter (fun p ->
            // The rule an AI club answers at its contract desk; in the user's squad it is a situation to decide.
            ContractRules.outgrown facts.Engine.Situations facts.Club p
            && isRegular facts p
            && not (openFor p.Id facts.State))
        |> List.map (fun p -> SituationKind.WageDemand p.Id)

    let private familyLeaves (facts: Facts) : SituationKind list =
        // A week with a cup tie is not a week a player can be spared; the leave waits for the next one.
        let knockoutSoon =
            userFixtures facts.Date 7 facts.State
            |> List.exists (fun (comp, _) -> isKnockout comp)

        if knockoutSoon then
            []
        else
            facts.Squad
            |> List.filter (fun p ->
                p.Mood.Morale < facts.Engine.Situations.LeaveMoraleBelow
                && p.Status = Available
                && not (openFor p.Id facts.State))
            |> List.map (fun p -> SituationKind.FamilyLeave p.Id)

    let private opponentIn (gs: GameState) (f: MatchFixture) =
        if f.HomeClubId = gs.UserClubId then
            f.AwayClubId
        else
            f.HomeClubId

    let private tips (facts: Facts) : SituationKind list =
        let config = facts.Engine.Situations

        userFixtures facts.Date config.TipWindowDays facts.State
        |> List.choose (fun (_, f) ->
            let opponent = opponentIn facts.State f

            facts.State.Clubs.TryFind opponent
            |> Option.bind _.ManagerSince
            |> Option.filter (fun since ->
                let days = (facts.Date.Date - since.Date).TotalDays
                days >= 0.0 && days <= float config.TipCoachRecentDays)
            |> Option.map (fun _ -> SituationKind.JournalistTip(opponent, f.ScheduledDate)))
        |> List.filter (askedThisSeason facts >> not)
        |> List.truncate 1

    let private boardOffers (facts: Facts) : SituationKind list =
        let offer = SituationKind.BoardOffer facts.Club.Id

        if
            WorldAgenda.contains (WindowOpens WindowKind.Winter) facts.Today
            && facts.Club.BoardConfidence >= facts.Engine.Situations.BoardConfidenceMin
            && not (askedThisSeason facts offer)
        then
            [ offer ]
        else
            []

    let private prospects (facts: Facts) : Player list =
        let bar = Club.medianSkill facts.Squad

        GameState.affiliatedPlayers facts.Club.Id facts.State
        |> List.filter (fun p -> p.Affiliation = YouthProspect facts.Club.Id && p.PotentialSkill >= bar)

    /// Old enough to sign, or about to be. Every intake is born on the day the season rolls, so asking only in the week
    /// of the birthday would miss whole intakes.
    let private oldEnoughToSign (facts: Facts) (p: Player) : bool =
        let config = facts.Engine.Situations

        p.Birthday.AddYears(config.YouthPleaAge).Date < facts.Date.Date.AddDays(float config.YouthPleaWindowDays)

    let private youthPleas (facts: Facts) : SituationKind list =
        // One more year in the academy is an answer for the season: he is asked about again in the next one.
        let decided (p: Player) =
            facts.State.Situations
            |> List.exists (fun s -> s.Kind = SituationKind.YouthPlea p.Id && s.Season = facts.State.Season)

        prospects facts
        |> List.filter (fun p -> oldEnoughToSign facts p && not (decided p) && not (busy facts.State p.Id))
        |> List.sortBy (fun p -> -p.PotentialSkill, p.Id)
        |> List.truncate 1
        |> List.map (fun p -> SituationKind.YouthPlea p.Id)

    /// Only a regular expects minutes: a squad player out of the side is where the coach meant him to be.
    let private playingTimeDemands (facts: Facts) : SituationKind list =
        let config = facts.Engine.Situations

        facts.Squad
        |> List.filter (fun p ->
            p.Status = Available
            && (p.Mood.Unrest = Some UnrestReason.LackOfMinutes
                || (p.Mood.BenchWeeks >= config.BenchWeeksAsk && isRegular facts p))
            && not (openFor p.Id facts.State))
        |> List.map (fun p -> SituationKind.PlayingTimeDemand p.Id)

    let private starsWanted (facts: Facts) : SituationKind list =
        let config = facts.Engine.Situations
        let market = facts.Engine.Market

        // The window has to stay open long enough for the user to think it over and the clubs to sign.
        let time =
            MarketConfig.windowOpen market facts.Date
            && (snd (MarketConfig.windowAround market facts.Date) - facts.Date).TotalDays
               >= float config.ExpiryDays

        if not time then
            []
        else
            facts.Squad
            |> best config.StarRank
            |> List.filter (fun p ->
                p.Mood.Morale < config.StarSettledMorale
                && not (busy facts.State p.Id)
                && not (facts.State.Market.PreContracts.ContainsKey p.Id)
                && not (facts.State.Market.Loans.ContainsKey p.Id)
                && not (TransferNegotiation.sellWouldBreakSquad market facts.Squad p.Id))
            |> List.tryPick (fun p ->
                suitorFor facts.Engine facts.Pulse facts.State p
                |> Option.map (fun club -> SituationKind.StarWantsMove(p.Id, club.Id)))
            |> Option.toList

    let private quarrels (facts: Facts) : SituationKind list =
        let config = facts.Engine.Situations
        let regulars = facts.Squad |> List.filter (isRegular facts)

        let free (p: Player) = not (busy facts.State p.Id)

        // It takes a hothead in a bad mood, and somebody who does not let things pass: the next strongest character.
        let hothead =
            regulars
            |> List.filter (fun p ->
                free p
                && p.Mood.Morale < config.FeudMoraleBelow
                && p.Mental.Aggression >= config.FeudAggression)
            |> List.sortBy (fun p -> p.Mood.Morale, p.Id)
            |> List.tryHead

        match hothead with
        | None -> []
        | Some first ->
            regulars
            |> List.filter (fun p -> free p && p.Id <> first.Id)
            |> List.sortBy (fun p -> -(p.Mental.Aggression + p.Mental.Leadership), p.Id)
            |> List.tryHead
            |> Option.map (fun other -> SituationKind.TeammatesFallOut(first.Id, other.Id))
            |> Option.toList

    let private farewells (facts: Facts) : SituationKind list =
        let config = facts.Engine.Situations
        let gs = facts.State

        // The second half of the season, with enough matches left to say goodbye in.
        let left =
            if facts.Date.Year > gs.Season then
                userFixtures facts.Date 365 gs |> List.length
            else
                0

        if left < 2 * config.FarewellMatches then
            []
        else
            facts.Squad
            |> List.filter (fun p ->
                Player.age facts.Date p >= config.IdolAge
                && appearancesFor facts.Club.Id p >= config.IdolAppearances
                && Player.contractOf p |> Option.exists (fun c -> c.ExpiryYear <= gs.Season)
                && not (gs.Market.PreContracts.ContainsKey p.Id)
                && not (busy gs p.Id))
            |> List.map (fun p -> SituationKind.IdolFarewell p.Id)

    let private homesick (facts: Facts) : SituationKind list =
        let config = facts.Engine.Situations

        facts.Squad
        |> List.filter (fun p ->
            p.Nationality <> facts.Club.Nationality
            && p.Mood.Morale < config.HomesickMorale
            && p.Status = Available
            && PlayerSpells.current p
               |> Option.exists (fun spell ->
                   not spell.Youth
                   && (facts.Date - spell.From).TotalDays <= float config.SettleDays)
            && not (busy facts.State p.Id))
        |> List.map (fun p -> SituationKind.HomesickForeigner p.Id)

    let private mentors (facts: Facts) : SituationKind list =
        let config = facts.Engine.Situations

        let veteran =
            facts.Squad
            |> List.filter (fun p ->
                Player.age facts.Date p >= config.MentorAge
                && p.Mental.Leadership >= config.MentorLeadership
                && not (busy facts.State p.Id))
            |> List.sortBy (fun p -> -p.Mental.Leadership, p.Id)
            |> List.tryHead

        let prospect =
            prospects facts
            |> List.filter (fun p ->
                Player.age facts.Date p <= config.MentorProspectAge
                && not (oldEnoughToSign facts p)
                && not (busy facts.State p.Id))
            |> List.sortBy (fun p -> -p.PotentialSkill, p.Id)
            |> List.tryHead

        match veteran, prospect with
        | Some v, Some p -> [ SituationKind.VeteranMentor(v.Id, p.Id) ]
        | _ -> []

    let private supporters (facts: Facts) : SituationKind list =
        let config = facts.Engine.Situations
        let recent = facts.Club.RecentResults |> List.truncate config.SupportersRun

        let poorRun =
            recent.Length = config.SupportersRun
            && recent |> List.forall (fun r -> r <> MatchOutcomeTag.Won)

        match GameState.getLineup facts.Club.Id facts.State with
        | Some lineup when poorRun ->
            let eleven = lineup.Slots |> List.choose _.PlayerId |> Set.ofList

            let starters, others =
                facts.Squad
                |> List.filter (fun p -> p.Status = Available && p.Position <> GK && not (busy facts.State p.Id))
                |> List.partition (fun p -> eleven.Contains p.Id)

            [ yield! others |> best 1 |> List.map (fun p -> SituationKind.SupportersWant p.Id)
              yield!
                  starters
                  |> List.sortBy (fun p -> p.CurrentSkill, p.Id)
                  |> List.truncate 1
                  |> List.map (fun p -> SituationKind.SupportersAgainst p.Id) ]
        | _ -> []

    let private boardSales (facts: Facts) : SituationKind list =
        let config = facts.Engine.Situations

        if booksBalance config facts.Club then
            []
        else
            // The board does not ask for the stars first, nor for somebody nobody would pay for.
            facts.Squad
            |> best config.SplitRank
            |> List.skip (min config.StarRank facts.Squad.Length)
            |> List.filter (fun p ->
                not (busy facts.State p.Id)
                && not p.Mood.ClubListed
                && not (TransferNegotiation.sellWouldBreakSquad facts.Engine.Market facts.Squad p.Id))
            |> List.truncate 1
            |> List.map (fun p -> SituationKind.BoardNeedsSale(facts.Club.Id, p.Id))

    let private rivalTalks (facts: Facts) : SituationKind list =
        userFixtures facts.Date facts.Engine.Situations.RivalTalkDays facts.State
        |> List.map (fun (_, f) -> opponentIn facts.State f, f.ScheduledDate)
        |> List.filter (fun (opponent, _) ->
            GameState.rivalryHeat facts.Club.Id opponent facts.State
            >= facts.Engine.Situations.RivalTalkHeat)
        |> List.truncate 1
        |> List.map SituationKind.RivalTalks

    let private askedBefore (facts: Facts) (kind: SituationKind) : bool =
        facts.State.Situations |> List.exists (fun s -> s.Kind = kind)

    let private trials (facts: Facts) : SituationKind list =
        let config = facts.Engine.Situations
        let bar = config.TrialSkillShare * float (Club.medianSkill facts.Squad)
        let room = facts.Club.Finance.WageBudget - facts.Club.Finance.WageCommitment

        if facts.Squad.Length >= facts.Engine.Market.TargetSquadMax then
            []
        else
            GameState.freeAgents facts.State
            |> Seq.filter (fun p ->
                float p.CurrentSkill >= bar
                && Finance.annualWage (trialSalary config facts.Club p) <= room
                && p.History
                   |> List.exists (fun spell ->
                       spell.Club = facts.Club.Id
                       && (spell.Youth || spell.Appearances >= facts.Engine.Memory.PartingAppearances)))
            |> Seq.sortBy (fun p -> -p.CurrentSkill, p.Id)
            |> Seq.map (fun p -> SituationKind.TrialRequest p.Id)
            |> Seq.filter (askedBefore facts >> not)
            |> Seq.truncate 1
            |> List.ofSeq

    let private staffRequests (facts: Facts) : SituationKind list =
        facts.State.Players.Values
        |> Seq.filter (fun p ->
            p.Affiliation = Retired
            && appearancesFor facts.Club.Id p >= facts.Engine.Situations.StaffAppearances)
        |> Seq.sortBy (fun p -> -(appearancesFor facts.Club.Id p), p.Id)
        |> Seq.map (fun p -> SituationKind.StaffRequest p.Id)
        |> Seq.filter (askedBefore facts >> not)
        |> Seq.truncate 1
        |> List.ofSeq

    let private splits (facts: Facts) : SituationKind list =
        let config = facts.Engine.Situations

        let against =
            facts.Squad
            |> best config.SplitRank
            |> List.filter (fun p ->
                ManagerTrust.trustOf facts.Engine.Memory facts.State p.Id <= config.SplitTrust
                && not (busy facts.State p.Id))
            |> List.sortBy (fun p -> -p.Mental.Leadership, p.Id)

        if against.Length >= config.SplitVoices then
            [ against
              |> List.truncate config.SplitVoices
              |> List.map _.Id
              |> SituationKind.DressingRoomSplit ]
        else
            []

    // ---- the national coach --------------------------------------------------------------------------------

    /// The players who could still win a place: the best fit of the nationality, and which of them the list would take.
    let private hopefuls (facts: Facts) : (Player * bool) list =
        match NationalSquad.managed facts.State with
        | None -> []
        | Some(_, code) ->
            let config = facts.Engine.NationalTeams

            let named =
                NationalSquad.select config facts.State.CallUpWord code facts.State
                |> Set.ofList

            NationalSquad.candidates code facts.State
            |> List.truncate (config.SquadSize * facts.Engine.Situations.CallUpReach)
            |> List.map (fun p -> p, named.Contains p.Id)

    /// Those who have worn the shirt ask first: a man who has never been called does not feel left out.
    let private callUpPleas (facts: Facts) : SituationKind list =
        hopefuls facts
        |> List.filter (fun (p, named) ->
            not named
            && not (busy facts.State p.Id)
            && facts.State.InternationalRecords.ContainsKey p.Id)
        |> List.truncate facts.Engine.NationalTeams.ReportNames
        |> List.map (fun (p, _) -> SituationKind.AsksForCallUp p.Id)

    let private countryWants (facts: Facts) : SituationKind list =
        hopefuls facts
        |> List.filter (fun (p, named) ->
            not named
            && not (busy facts.State p.Id)
            && Player.age facts.Date p <= facts.Engine.Situations.CountryWantsAge)
        |> List.truncate 1
        |> List.map (fun (p, _) -> SituationKind.CountryWants p.Id)

    let private detectors: (Facts -> SituationKind list) list =
        [ wageDemands
          playingTimeDemands
          familyLeaves
          tips
          boardOffers
          youthPleas
          starsWanted
          quarrels
          farewells
          homesick
          mentors
          supporters
          boardSales
          rivalTalks
          trials
          staffRequests
          splits
          callUpPleas
          countryWants ]

    /// Matters with a day of their own, which no draw can put off, and the day each must be answered by.
    let dated (facts: Facts) : (SituationKind * DateTime) option =
        let config = facts.Engine.Situations
        let gs = facts.State

        // Some star is always tired; asked before every window, it would stop being a question.
        let askedLately =
            gs.Situations
            |> List.exists (fun s ->
                match s.Kind with
                | SituationKind.ClubWantsRest _ ->
                    (facts.Date.Date - s.Created.Date).TotalDays < float config.KindRestDays
                | _ -> false)

        let rest =
            match NationalSquad.managed gs with
            | None -> None
            | Some(team, code) ->
                SeasonCalendar.internationalWindows facts.Engine gs.Season
                |> List.tryFind (fun (first, _) -> first.Date = facts.Date.Date.AddDays(float config.RestAskDays))
                |> Option.filter (fun _ -> NationalSquad.plays gs team && not askedLately)
                |> Option.bind (fun (first, _) ->
                    // The list by itself leaves tired men at home, so the question is about the ones he would miss: the
                    // best of the country, whatever shape they are in.
                    NationalSquad.candidates code gs
                    |> PlayerStories.bySkill
                    |> List.truncate config.RestStars
                    |> List.filter (fun p ->
                        p.Fitness.Condition < config.RestCondition
                        && not (busy gs p.Id)
                        && not (gs.CallUpWord.ContainsKey p.Id))
                    |> List.tryPick (fun p -> Player.clubOf p |> Option.map (fun club -> p.Id, club))
                    |> Option.map (fun (pid, club) -> SituationKind.ClubWantsRest(pid, club), first.AddDays -1.0))

        let talks = SituationKind.ContractTalks facts.Club.Id

        let contract =
            if
                ManagerContract.inTalks config facts.Date gs
                && facts.Club.BoardConfidence >= facts.Pulse.BoardWarningThreshold
                && not (askedThisSeason facts talks)
            then
                Some(talks, gs.CurrentDate.AddDays(float config.ExpiryDays))
            else
                None

        rest |> Option.orElse contract

    let private relevance (config: WorldSituationConfig) (kind: SituationKind) : float =
        match kind with
        | SituationKind.BoardOffer _
        | SituationKind.YouthPlea _
        | SituationKind.IdolFarewell _
        | SituationKind.BoardNeedsSale _
        | SituationKind.DressingRoomSplit _
        | SituationKind.MovePromiseCalled _
        | SituationKind.ContractTalks _
        | SituationKind.ClubWantsRest _
        | SituationKind.RivalTalks _ -> config.UrgentWeight
        | SituationKind.StarWantsMove _
        | SituationKind.JournalistTip _
        | SituationKind.SupportersWant _
        | SituationKind.SupportersAgainst _
        | SituationKind.TrialRequest _
        | SituationKind.StaffRequest _
        | SituationKind.CountryWants _
        | SituationKind.AsksForCallUp _ -> config.TimelyWeight
        | SituationKind.WageDemand _
        | SituationKind.PlayingTimeDemand _
        | SituationKind.FamilyLeave _
        | SituationKind.TeammatesFallOut _
        | SituationKind.HomesickForeigner _
        | SituationKind.VeteranMentor _ -> 1.0

    /// What the manager is known for draws some matters to him: a man who breaks his word hears more grievances, and
    /// the academy brings its own to one who trusts youngsters.
    let private fame (character: ManagerCharacterConfig) (gs: GameState) (kind: SituationKind) : float =
        match kind with
        | SituationKind.WageDemand _
        | SituationKind.PlayingTimeDemand _
        | SituationKind.StarWantsMove _
        | SituationKind.DressingRoomSplit _ -> ManagerTraits.scaled character TraitChannel.Grievances gs 1.0
        | SituationKind.YouthPlea _
        | SituationKind.VeteranMentor _
        | SituationKind.StaffRequest _ -> ManagerTraits.scaled character TraitChannel.AcademyMatters gs 1.0
        | _ -> 1.0

    /// Days a kind rests after it was raised. Weight alone cannot hold back what some player always has reason to ask:
    /// in a quiet week it is the only thing to draw.
    let private restDays (config: WorldSituationConfig) (kind: SituationKind) : int =
        match kind with
        | SituationKind.PlayingTimeDemand _
        | SituationKind.FamilyLeave _ -> config.EverydayRestDays
        | _ -> config.KindRestDays

    /// Days since the newest situation that matches, or None when there is none on record.
    let private daysSince (date: DateTime) (gs: GameState) (matches: Situation -> bool) : float option =
        gs.Situations
        |> List.filter matches
        |> List.map (fun s -> (date.Date - s.Created.Date).TotalDays)
        |> function
            | [] -> None
            | days -> Some(List.min days)

    /// How fresh a matter is, 0..1: full when it has not come up for `full` days or ever.
    let private freshness (full: int) (days: float option) : float =
        match days with
        | None -> 1.0
        | Some days -> days / float full |> max 0.0 |> min 1.0

    /// Everything that could be raised today with the weight each has in the draw. Several people with the same matter
    /// share one kind's weight, so ten tired players do not outweigh one derby.
    let weighted (facts: Facts) : (SituationKind * float) list =
        let config = facts.Engine.Situations

        detectors
        |> List.collect (fun detect -> detect facts)
        |> List.map (fun kind ->
            let sinceKind =
                daysSince facts.Date facts.State (fun s -> SituationRules.sameKind s.Kind kind)

            kind, sinceKind)
        |> List.filter (fun (kind, since) -> since |> Option.forall (fun days -> days >= float (restDays config kind)))
        |> fun found ->
            found
            |> List.map (fun (kind, since) ->
                let sharing =
                    found
                    |> List.filter (fun (other, _) -> SituationRules.sameKind other kind)
                    |> List.length

                let person =
                    match SituationRules.people kind with
                    | [] -> 1.0
                    | people ->
                        daysSince facts.Date facts.State (fun s ->
                            SituationRules.people s.Kind
                            |> List.exists (fun pid -> List.contains pid people))
                        |> freshness config.PersonFullDays

                kind,
                relevance config kind
                * fame facts.Engine.Character facts.State kind
                * freshness config.KindFullDays since
                * person
                / float sharing)
            |> List.filter (fun (_, weight) -> weight > 0.0)

    /// One draw over the weights, seeded by the career and the day.
    let choose (facts: Facts) : SituationKind option =
        match weighted facts with
        | [] -> None
        | candidates ->
            let total = candidates |> List.sumBy snd

            let mark =
                total
                * PulseRandom.roll (PulseRandom.seedFor facts.State.ExecutionSeed facts.Date "situation" 0)

            let rec walk left remaining =
                match remaining with
                | [] -> candidates |> List.last |> fst
                | (kind, weight) :: rest -> if left < weight then kind else walk (left - weight) rest

            Some(walk mark candidates)
