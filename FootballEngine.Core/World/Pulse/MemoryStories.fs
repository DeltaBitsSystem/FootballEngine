namespace FootballEngine.World.Pulse

open FootballEngine

open System
open FootballEngine.Domain

/// The stories that come from what a player remembers of the user's manager: before he faces him, when the manager
/// comes for him, and on the day he settles the account on the pitch.
module MemoryStories =

    let private story (gs: GameState) kind importance clubs player : NewsCandidate =
        kind, importance, NewsDesk.classifyScope gs clubs, clubs, [ player ]

    let private opponentOf (club: ClubId) (fixture: MatchFixture) : ClubId =
        if fixture.HomeClubId = club then
            fixture.AwayClubId
        else
            fixture.HomeClubId

    /// The players of a club who feel strongly about the manager, the strongest feeling first.
    let private feelingAt
        (config: ManagerMemoryConfig)
        (gs: GameState)
        (club: ClubId)
        : (Player * int * ManagerMemory) list =
        gs.ManagerMemories
        |> Map.toList
        |> List.choose (fun (pid, _) ->
            gs.Players
            |> Map.tryFind pid
            |> Option.filter (fun p -> Player.clubOf p = Some club)
            |> Option.bind (fun p ->
                ManagerTrust.strongFeeling config gs pid
                |> Option.map (fun (trust, memory) -> p, trust, memory)))
        |> List.sortBy (fun (p, trust, _) -> -(abs trust), p.Id)

    /// Two days before a match, the one player on the other side with the most to say. One voice is a story; a list
    /// of them is not.
    let private beforeFacing (config: ManagerMemoryConfig) (date: DateTime) (club: ClubId) (gs: GameState) =
        let day = date.Date.AddDays(float config.FacesPreviewDays)

        gs.Competitions.Values
        |> Seq.collect _.Fixtures.Values
        |> Seq.filter (fun f ->
            f.ScheduledDate.Date = day
            && MatchFixture.isPending f
            && MatchFixture.involves club f)
        |> Seq.sortBy _.Id
        |> List.ofSeq
        |> List.choose (fun fixture ->
            feelingAt config gs (opponentOf club fixture)
            |> List.tryHead
            |> Option.map (fun (p, _, memory) ->
                let clubs = [ club; opponentOf club fixture ]

                story
                    gs
                    (NewsKind.RemembersManager(p.Id, MemoryOccasion.Faces(opponentOf club fixture), memory))
                    NewsImportance.Notable
                    clubs
                    p.Id))

    /// A move for somebody with a past: the bid when it is made, the signing when it is done.
    let private comingBack (config: ManagerMemoryConfig) (club: ClubId) (gs: GameState) =
        let remembering occasion importance pid =
            ManagerTrust.strongFeeling config gs pid
            |> Option.map (fun (_, memory) ->
                story gs (NewsKind.RemembersManager(pid, occasion, memory)) importance [ club ] pid)

        let signed =
            gs.PulseQueues.Transfers
            |> List.rev
            |> List.filter (fun t -> t.To = club && t.From <> Some club)
            |> List.map _.Player

        let bids =
            gs.PendingNegotiations.Values
            |> Seq.filter (fun n ->
                n.BuyerClubId = club
                && not (Negotiation.isClosed n)
                && not (gs.PulseQueues.NegotiationsSeen.Contains n.Id))
            |> Seq.map _.PlayerId
            |> Seq.filter (fun pid -> not (List.contains pid signed))
            |> List.ofSeq

        (signed |> List.choose (remembering MemoryOccasion.Signs NewsImportance.Major))
        @ (bids |> List.choose (remembering MemoryOccasion.Bids NewsImportance.Notable))

    /// The day of the match: he scored against the manager he remembers, or he played in the side that knocked him out.
    let private settled
        (config: ManagerMemoryConfig)
        (fresh: MatchFacts.PlayedMatch list)
        (club: ClubId)
        (gs: GameState)
        : NewsCandidate list =
        let playedToday = gs.PulseQueues.Appearances |> List.map _.Player |> Set.ofList

        fresh
        |> List.filter (fun m -> MatchFixture.involves club m.Fixture)
        |> List.collect (fun m ->
            let opponent = opponentOf club m.Fixture

            let eliminated =
                MatchFixture.isKnockout m.Fixture
                && MatchFacts.outcomeFor m club = MatchOutcomeTag.Lost

            let scorers =
                MatchFacts.scorers m.Fixture
                |> List.filter (fun (_, scoredFor) -> scoredFor = opponent)
                |> List.map fst
                |> Set.ofList

            feelingAt config gs opponent
            |> List.filter (fun (p, _, _) -> scorers.Contains p.Id || (eliminated && playedToday.Contains p.Id))
            // The scorer is the story; somebody who only played is one when nobody with a past scored.
            |> List.sortBy (fun (p, _, _) -> not (scorers.Contains p.Id))
            |> List.truncate 1
            |> List.map (fun (p, _, memory) ->
                story
                    gs
                    (NewsKind.SettlesScore(p.Id, opponent, scorers.Contains p.Id, eliminated, memory))
                    (if eliminated then
                         NewsImportance.Headline
                     else
                         NewsImportance.Major)
                    [ opponent; club ]
                    p.Id))

    /// The day's stories, read before the pulse drains the queues they come from.
    let detect
        (config: ManagerMemoryConfig)
        (fresh: MatchFacts.PlayedMatch list)
        (date: DateTime)
        (gs: GameState)
        : NewsCandidate list =
        match GameState.managedClub gs with
        | Some club when not gs.ManagerMemories.IsEmpty ->
            settled config fresh club gs
            @ comingBack config club gs
            @ beforeFacing config date club gs
        | _ -> []
