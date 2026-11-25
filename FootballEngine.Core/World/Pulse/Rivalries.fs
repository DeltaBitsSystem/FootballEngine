namespace FootballEngine.World.Pulse

open System
open FootballEngine.Domain

/// Rivalries grow from what clubs do to each other: meetings near the top or around the drop, cup knockouts, finals, star sales and sackings
/// after a defeat to the other. The pulse reads each day's facts and is the only place heat changes; a pair is announced
/// on the day its heat first crosses the clasico threshold.
module Rivalries =

    /// What added heat to a pair. The soak tallies heat by source to find which story drives a league's rivalries.
    type HeatSource =
        | LeagueRace
        | RelegationBattle
        | CupElimination
        | CupFinal
        | RedCard
        | Sacking
        | StarTransfer

    // Write-only measurement: the tally never feeds back into heat, so the pulse is unaffected by reading it. Concurrent
    // because the test runner may apply heat from several tests at once.
    let private tally =
        System.Collections.Concurrent.ConcurrentDictionary<HeatSource, float>()

    /// Heat added since the last reset, by source.
    let heatTally () : (HeatSource * float) list =
        tally |> Seq.map (fun kv -> kv.Key, kv.Value) |> List.ofSeq

    let resetHeatTally () = tally.Clear()

    let private record (source: HeatSource) (amount: float) =
        tally.AddOrUpdate(source, amount, (fun _ old -> old + amount)) |> ignore

    /// Adds heat to a pair. The announcement is made only when this addition takes the pair over the threshold.
    let addHeat
        (config: RivalryConfig)
        (date: DateTime)
        (a: ClubId)
        (b: ClubId)
        (amount: float)
        (gs: GameState)
        : GameState * NewsCandidate list =
        if a = b || amount <= 0.0 then
            gs, []
        else
            let low, high = min a b, max a b
            let before = GameState.rivalryHeat low high gs
            let after = before + amount

            let rivalry: Rivalry =
                { Clubs = (low, high)
                  Heat = after
                  LastFlare = date }

            let state =
                { gs with
                    Rivalries = gs.Rivalries |> Map.add (GameState.rivalryKey low high) rivalry }

            let news =
                if before < config.ClasicoHeat && after >= config.ClasicoHeat then
                    let clubs = [ low; high ]

                    let importance =
                        if clubs |> List.contains gs.UserClubId then
                            NewsImportance.Headline
                        else
                            NewsImportance.Notable

                    [ NewsKind.RivalryBorn(low, high), importance, NewsDesk.classifyScope gs clubs, clubs, [] ]
                else
                    []

            state, news

    /// A league meeting is a rivalry trigger when both clubs are among the top places, or, once the table has settled,
    /// when they are close on points.
    let private leagueHeat
        (config: RivalryConfig)
        (m: MatchFacts.PlayedMatch)
        : (HeatSource * ClubId * ClubId * float) list =
        if not (MatchFacts.isLeague m.Competition) then
            []
        else
            let table =
                Competition.rankedStandings m.Competition
                |> List.mapi (fun index (club, standing) -> club, (index, standing))
                |> Map.ofList

            match Map.tryFind m.Fixture.HomeClubId table, Map.tryFind m.Fixture.AwayClubId table with
            | Some(homeIndex, home), Some(awayIndex, away) ->
                let bothAtTop =
                    homeIndex < config.TopPlacesForMeeting && awayIndex < config.TopPlacesForMeeting

                // A double round robin: each club plays every other twice.
                let rounds = 2 * (List.length m.Competition.ClubIds - 1)
                let lateRound = int (ceil (config.LateRoundShare * float rounds))

                let closeAfterSettling =
                    homeIndex < config.RacePlaces
                    && awayIndex < config.RacePlaces
                    && home.Played >= lateRound
                    && abs (home.Points - away.Points) <= config.NearPointsGap

                let relegationSlots =
                    match m.Competition.Type with
                    | NationalLeague(_, rules) ->
                        rules.Relegation
                        |> List.sumBy (function
                            | AutomaticRelegation slots
                            | PlayoffRelegation slots -> slots)
                    | _ -> 0

                // The drop is a race as decisive as the title: a late meeting between two clubs near it, a few points
                // apart, is a six-pointer. A league nobody leaves has no such race at its foot.
                let fightingTheDrop (index: int) =
                    index
                    >= m.Competition.ClubIds.Length - relegationSlots - config.RelegationRaceMargin

                let relegationBattle =
                    relegationSlots > 0
                    && fightingTheDrop homeIndex
                    && fightingTheDrop awayIndex
                    && home.Played >= lateRound
                    && abs (home.Points - away.Points) <= config.NearPointsGap

                if bothAtTop || closeAfterSettling then
                    [ LeagueRace, m.Fixture.HomeClubId, m.Fixture.AwayClubId, config.LeagueMeetingHeat ]
                elif relegationBattle then
                    [ RelegationBattle, m.Fixture.HomeClubId, m.Fixture.AwayClubId, config.LeagueMeetingHeat ]
                else
                    []
            | _ -> []

    /// A decided cup tie: the final is a rivalry in itself, any other knockout defeat is a grudge. Draws are left alone,
    /// since the shootout that decides them is not a result the pulse can attribute.
    let private cupHeat
        (config: RivalryConfig)
        (m: MatchFacts.PlayedMatch)
        : (HeatSource * ClubId * ClubId * float) list =
        let source =
            match m.Fixture.Round with
            | Some Final -> Some(CupFinal, config.FinalHeat)
            | Some(KnockoutRound entrants) when entrants <= config.CupStoryMaxEntrants ->
                Some(CupElimination, config.CupEliminationHeat)
            | _ -> None

        match source with
        | Some(kind, heat) when m.HomeGoals <> m.AwayGoals -> [ kind, m.Fixture.HomeClubId, m.Fixture.AwayClubId, heat ]
        | _ -> []

    /// Each red card shown to a player of either club in the meeting adds a little heat.
    let private redCardHeat
        (config: RivalryConfig)
        (gs: GameState)
        (m: MatchFacts.PlayedMatch)
        : (HeatSource * ClubId * ClubId * float) list =
        let homeAndAway = [ m.Fixture.HomeClubId; m.Fixture.AwayClubId ]

        m.Fixture.Events
        |> List.choose (fun event ->
            match event.Data with
            | FootballEngine.Core.Match.EventData.RedCardIssued(FootballEngine.Core.Match.PlayerId pid) -> Some pid
            | _ -> None)
        |> List.choose (fun pid -> gs.Players.TryFind pid |> Option.bind Player.clubOf)
        |> List.filter (fun club -> List.contains club homeAndAway)
        |> List.map (fun _ -> RedCard, m.Fixture.HomeClubId, m.Fixture.AwayClubId, config.RedCardHeat)

    /// A coach sacked within SackedAfterLossDays of losing to a club: the board blames that defeat, so the rival is written
    /// into the story. Only the club's most recent match counts.
    let private sackingHeat
        (config: RivalryConfig)
        (date: DateTime)
        (gs: GameState)
        (club: ClubId)
        : (HeatSource * ClubId * ClubId * float) list =
        match MatchFacts.playedByClubUntil club date gs with
        | last :: _ when
            MatchFacts.outcomeFor last club = MatchOutcomeTag.Lost
            && (date.Date - last.Fixture.ScheduledDate.Date).TotalDays
               <= float config.SackedAfterLossDays
            ->
            let rival =
                if last.Fixture.HomeClubId = club then
                    last.Fixture.AwayClubId
                else
                    last.Fixture.HomeClubId

            [ Sacking, club, rival, config.SackedAfterLossHeat ]
        | _ -> []

    /// A top player sold to a rival is a grievance for both sets of fans. The seller's squad no longer holds him, so his
    /// rank is the number of better players left there.
    let private transferHeat
        (config: RivalryConfig)
        (gs: GameState)
        (transfer: CompletedTransfer)
        : (HeatSource * ClubId * ClubId * float) list =
        match transfer.From, gs.Players.TryFind transfer.Player with
        | Some seller, Some player when seller <> transfer.To ->
            let betterLeft =
                GameState.getSquad seller gs
                |> List.filter (fun p ->
                    p.Id <> player.Id
                    && (p.CurrentSkill > player.CurrentSkill
                        || (p.CurrentSkill = player.CurrentSkill && p.Id < player.Id)))
                |> List.length

            if betterLeft < config.StarTransferRank then
                [ StarTransfer, seller, transfer.To, config.StarTransferHeat ]
            else
                []
        | _ -> []

    /// The day's heat events, in a fixed order, applied one after another so every crossing is announced once.
    let apply
        (config: RivalryConfig)
        (date: DateTime)
        (fresh: MatchFacts.PlayedMatch list)
        (sacked: ClubId list)
        (gs: GameState)
        : GameState * NewsCandidate list =
        let events =
            [ for m in fresh do
                  let meeting = leagueHeat config m @ cupHeat config m
                  yield! meeting
                  // A red card inflames a meeting that already matters; in an ordinary fixture it is just a red card,
                  // and counting every one made almost every pair of a league rivals over enough seasons.
                  if not meeting.IsEmpty then
                      yield! redCardHeat config gs m
              for club in sacked do
                  yield! sackingHeat config date gs club
              for transfer in gs.PulseQueues.Transfers |> List.rev do
                  yield! transferHeat config gs transfer ]

        events
        |> List.fold
            (fun (state, news) (source, a, b, amount) ->
                record source amount
                let next, crossed = addHeat config date a b amount state
                next, news @ crossed)
            (gs, [])

    /// Seasonal decay, applied at the roll: a rivalry keeps RivalryDecay of its heat each season.
    let decay (config: RivalryConfig) (gs: GameState) : GameState = GameState.decayRivalries config gs
