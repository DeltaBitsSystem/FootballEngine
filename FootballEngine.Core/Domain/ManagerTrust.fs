namespace FootballEngine.Domain

open System
open FootballEngine

/// What a player feels for the user's manager and the three things it moves: whether he signs or renews, what a promise
/// is worth to him, and how hard the manager's words land. Nothing here reaches the match engine.
module ManagerTrust =

    let memoriesOf (gs: GameState) (player: PlayerId) : ManagerMemory list =
        gs.ManagerMemories |> Map.tryFind player |> Option.defaultValue []

    let trustOf (config: ManagerMemoryConfig) (gs: GameState) (player: PlayerId) : int =
        match gs.ManagerMemories |> Map.tryFind player with
        | None -> 0
        | Some memories -> ManagerMemory.trust config memories gs.CurrentDate

    /// Writes one memory where the fact happens. The acts of a club nobody runs belong to no manager.
    let remember
        (config: ManagerMemoryConfig)
        (date: DateTime)
        (kind: ManagerMemoryKind)
        (player: PlayerId)
        (gs: GameState)
        : GameState =
        match GameState.managedClub gs with
        | Some club when gs.Players.ContainsKey player ->
            let memory =
                { Date = date
                  Club = club
                  Kind = kind
                  Weight = ManagerMemory.weightOf config kind }

            { gs with
                ManagerMemories =
                    gs.ManagerMemories
                    |> Map.add player (ManagerMemory.add config memory (memoriesOf gs player)) }
        | _ -> gs

    let rememberAll config date kind (players: PlayerId list) (gs: GameState) : GameState =
        players |> List.fold (fun state pid -> remember config date kind pid state) gs

    /// The season roll forgets what has faded and everyone who has left the game.
    let prune (config: ManagerMemoryConfig) (gs: GameState) : GameState =
        { gs with
            ManagerMemories =
                gs.ManagerMemories
                |> Map.toSeq
                |> Seq.choose (fun (pid, memories) ->
                    match ManagerMemory.fade config gs.CurrentDate memories with
                    | kept when not kept.IsEmpty && gs.Players.ContainsKey pid -> Some(pid, kept)
                    | _ -> None)
                |> Map.ofSeq }

    /// Someone whose feeling is strong enough to be spoken of, with the memory behind it.
    let strongFeeling (config: ManagerMemoryConfig) (gs: GameState) (player: PlayerId) : (int * ManagerMemory) option =
        match memoriesOf gs player with
        | [] -> None
        | memories ->
            let trust = ManagerMemory.trust config memories gs.CurrentDate

            if abs trust < config.StrongTrust then
                None
            else
                ManagerMemory.deepest config gs.CurrentDate memories
                |> Option.map (fun memory -> trust, memory)

    /// What working for the club's manager is worth to him, in the units of a move's appeal. Only the user's manager is
    /// remembered, so it is zero at every other club.
    let rapport (config: ManagerMemoryConfig) (gs: GameState) (club: ClubId) (player: PlayerId) : float =
        if GameState.managedClub gs = Some club then
            config.AppealAtFullTrust * float (trustOf config gs player) / 100.0
        else
            0.0

    /// The share of its plain value a new promise has for him: nothing to someone who no longer believes a word.
    let promiseWorth (config: ManagerMemoryConfig) (trust: int) : float =
        1.0 + float trust / float config.PromiseTrustSpan
        |> max 0.0
        |> min config.PromiseWorthMax

    /// A morale move the manager causes, as it lands on this player: praise from someone he trusts lifts more and a blow
    /// hurts less, and the other way round.
    let moraleMove (config: ManagerMemoryConfig) (trust: int) (delta: int) : int =
        let lean = config.MoraleSwing * float trust / 100.0
        let share = if delta < 0 then 1.0 - lean else 1.0 + lean
        int (Math.Round(float delta * share, MidpointRounding.AwayFromZero))
