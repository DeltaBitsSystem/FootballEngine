namespace FootballEngine

open System
open FootballEngine.AppTypes
open FootballEngine.Domain
open FootballEngine.Routing
open FootballEngine.World.Supervisors

/// Shared decisions keep the header, home and preparation screen consistent without advancing the world in a view.
module CareerFlow =
    type Continuation =
        | Unavailable
        | Working
        | ReturnToMatch of MatchId * MatchPhase
        | PrepareMatch of MatchId
        | AdvanceDay of DateTime

    type LineupReadiness =
        {
            SlotCount: int
            EmptySlots: int
            UnavailableStarters: string list
            /// Starters whose legs would ask their coach for a rest, most spent first, once the match is close enough
            /// for them to arrive like that. They can play; it will show.
            TiredStarters: (string * int) list
            HasDuplicates: bool
        }

        member this.IsReady =
            this.SlotCount = 11
            && this.EmptySlots = 0
            && this.UnavailableStarters.IsEmpty
            && not this.HasDuplicates

    // Legs recover between matches: a warning two weeks early asks for a change nobody needs.
    let private tiredWarningDays = 3

    let private playsSoon (gs: GameState) =
        GameState.getUserNextFixture gs
        |> Option.exists (fun (_, fixture) ->
            (fixture.ScheduledDate.Date - gs.CurrentDate.Date).Days <= tiredWarningDays)

    let lineupReadiness (gs: GameState) =
        // A national squad borrows its players, so who plays for the user is not always who has a contract with him.
        let squad = gs.Clubs[gs.UserClubId].Squad |> Set.ofList

        let slots =
            GameState.getLineup gs.UserClubId gs
            |> Option.map _.Slots
            |> Option.defaultValue []

        let ids = slots |> List.choose _.PlayerId

        { SlotCount = slots.Length
          EmptySlots = slots |> List.filter (fun slot -> slot.PlayerId.IsNone) |> List.length
          HasDuplicates = (ids |> List.distinct |> List.length) <> ids.Length
          UnavailableStarters =
            ids
            |> List.choose (fun id ->
                match Map.tryFind id gs.Players with
                | Some player when squad.Contains player.Id && player.Status = Available -> None
                | Some player -> Some player.Name
                | None -> Some(GameState.playerName gs id |> Option.defaultValue (string (int id))))
          TiredStarters =
            (if playsSoon gs then ids else [])
            |> List.choose gs.Players.TryFind
            |> List.filter (fun player ->
                player.Status = Available
                && player.Fitness.Condition < WorldEngineConfig.defaults.RestBelowCondition)
            |> List.sortBy _.Fitness.Condition
            |> List.map (fun player -> player.Name, player.Fitness.Condition) }

    let todayFixture (gs: GameState) =
        GameState.getUserNextFixture gs
        |> Option.filter (fun (_, fixture) -> fixture.ScheduledDate.Date = gs.CurrentDate.Date)

    let continuation (state: State) =
        match state.Mode with
        | InGame(_, _) when state.IsProcessing -> Working
        | InGame(gs, _) ->
            match state.Match.RequestedMatchId with
            | Some id when state.Match.PendingResult.IsSome -> ReturnToMatch(id, Postmatch)
            | Some id when state.Match.RuntimeId.IsSome -> ReturnToMatch(id, Live)
            | _ ->
                match todayFixture gs with
                | Some(id, _) -> PrepareMatch id
                | None -> AdvanceDay(gs.CurrentDate.AddDays 1.0)
        | _ -> Unavailable

    let lastResult (gs: GameState) =
        gs.Competitions
        |> Map.toSeq
        |> Seq.collect (fun (_, competition) -> competition.Fixtures |> Map.toSeq)
        |> Seq.filter (fun (_, fixture) -> fixture.Played && MatchFixture.involves gs.UserClubId fixture)
        |> Seq.sortByDescending (fun (id, fixture) -> fixture.ScheduledDate, id)
        |> Seq.tryHead

    let newAttention (before: GameState) (after: GameState) =
        let pending gs =
            gs.Inbox
            |> List.filter (fun message -> message.RequiresAction && message.ActionTaken <> Some true)
            |> List.map _.Id
            |> Set.ofList

        let unavailable gs =
            GameState.getUserSquad gs
            |> List.filter (fun player -> player.Status <> Available)
            |> List.map _.Id
            |> Set.ofList

        // The last day of a window is the last chance to answer, so an advance never runs past it with talks open.
        let lastHours =
            TransferSupervisor.roundsLeft WorldEngineConfig.defaults.Market after > 0
            && (GameState.managedClub after).IsSome
            && after.PendingNegotiations.Values
               |> Seq.exists (fun n ->
                   not (Negotiation.isClosed n)
                   && (n.BuyerClubId = after.UserClubId || n.SellerClubId = after.UserClubId))

        lastHours
        || not (Set.isEmpty (Set.difference (pending after) (pending before)))
        || not (Set.isEmpty (Set.difference (unavailable after) (unavailable before)))
