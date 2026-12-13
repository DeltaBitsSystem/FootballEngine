namespace FootballEngine.World.Phases

open FootballEngine
open FootballEngine.Domain
open FootballEngine.World

/// The AI coach picks his team again at the start of each month, in the formation and with the philosophy he already
/// plays. Between picks the team sheet only changes when it can no longer field eleven, so a player who has grown or
/// been promoted waits for the next month to be considered.
module TeamSelection =

    /// Re-picks the team of `club` from its players under contract, rated by ClubPolicy.selectionScore. Academy
    /// prospects are not picked: they reach the team through promotion.
    let pick (identity: IdentityConfig) (gs: GameState) (club: Club) : Club =
        match club.TeamSheet with
        | None -> club
        | Some sheet ->
            let players =
                club.Squad
                |> List.choose gs.Players.TryFind
                |> List.filter (fun p -> (Player.contractOf p).IsSome)

            let score = ClubPolicy.selectionScore identity gs.CurrentDate club
            let slots = LineupOps.slotsBy score sheet.Formation players

            // A sheet that could not be filled is left for the lineup check before the match to rebuild.
            if slots |> List.forall (fun s -> s.PlayerId.IsSome) then
                { club with
                    TeamSheet = Some { sheet with Slots = slots } }
            else
                club

    let run (ctx: WorldContext) (gs: GameState) : GameState =
        if not (WorldAgenda.contains MonthStarts ctx.DayEvents) then
            gs
        else
            { gs with
                Clubs =
                    gs.Clubs
                    |> Map.map (fun clubId club ->
                        if club.Kind = ClubKind.Professional && ctx.ManagedClub <> Some clubId then
                            pick ctx.Engine.Identity gs club
                        else
                            club) }
