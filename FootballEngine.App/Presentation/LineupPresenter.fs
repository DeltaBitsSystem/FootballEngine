namespace FootballEngine

open FootballEngine.Domain

/// What the manager needs to know about the selected XI before kick-off, shared by the
/// home, tactics and pre-match screens. Pure: pages decide how to show it.
module LineupPresenter =

    type Readiness =
        { SlotCount: int
          EmptySlots: int
          UnavailableStarters: string list
          HasDuplicates: bool }

        member this.IsReady =
            this.SlotCount = 11
            && this.EmptySlots = 0
            && this.UnavailableStarters.IsEmpty
            && not this.HasDuplicates

    let readiness (gs: GameState) =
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
                | Some player when Player.clubOf player = Some gs.UserClubId && player.Status = Available -> None
                | Some player -> Some player.Name
                | None -> Some(GameState.playerName gs id |> Option.defaultValue "—")) }
