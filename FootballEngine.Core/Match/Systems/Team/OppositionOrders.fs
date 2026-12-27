namespace FootballEngine.Core.Match

open System
open FootballEngine.Domain
open FootballEngine.Core.Match

/// The manager's orders about single opponents, as the team systems read them. An order names a player, so it follows
/// him wherever he plays and does nothing once he is off the pitch.
module OppositionOrders =

    /// The opposing slots under `order`, one bit per slot. No orders is the usual case and costs one comparison.
    let slotsUnder (order: OppositionOrder) (tactics: TacticsConfig) (opponent: TeamWorld) : uint64 =
        let mutable mask = 0UL
        let mutable rest = tactics.Opposition

        while not rest.IsEmpty do
            if rest.Head.Order = order then
                let slot = Array.IndexOf(opponent.RosterIds, rest.Head.Rival)

                if slot >= 0 && MatchWorld.isActive opponent.Frame slot then
                    mask <- mask ||| (1UL <<< slot)

            rest <- rest.Tail

        mask

    /// The opposing slot on the ball, or about to receive it, when `order` is about him; -1 otherwise.
    let carrierUnder (order: OppositionOrder) (ctx: MatchContext) (world: World) (side: ClubSide) : int =
        let team = MatchWorld.team world side

        if team.Tactics.Opposition.IsEmpty then
            -1
        else
            match world.State.Ball.Control with
            | BallControl.Controlled(owner, player)
            | BallControl.Receiving(owner, player, _) when owner <> side ->
                let slot = MatchWorld.slotIndex ctx owner player

                if
                    slot >= 0
                    && (slotsUnder order team.Tactics (MatchWorld.team world owner) >>> slot) &&& 1UL = 1UL
                then
                    slot
                else
                    -1
            | _ -> -1
