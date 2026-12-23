namespace FootballEngine.Domain

open System
open FootballEngine

/// The manager's name from country to country. `Staff.Reputation` is what is known of him everywhere; `Regard` is what
/// each country adds or takes for what he did there. Neither repeats the other: his standing is the sum.
module ManagerStanding =

    let private fame (gs: GameState) : int =
        GameState.userManager gs |> Option.map _.Reputation |> Option.defaultValue 0

    let inCountry (config: ManagerCharacterConfig) (gs: GameState) (country: CountryCode) : int =
        fame gs + (gs.Manager.Regard |> Map.tryFind country |> Option.defaultValue 0)
        |> max 0
        |> min config.ReputationMax

    /// His standing before the board of one club: what its country thinks of him.
    let at (config: ManagerCharacterConfig) (gs: GameState) (club: Club) : int = inCountry config gs club.Nationality

    /// The country he works in, or last worked in.
    let home (gs: GameState) : CountryCode option =
        gs.Clubs |> Map.tryFind gs.UserClubId |> Option.map _.Nationality

    /// Moves his standing in `country` by `delta`. FameAbroadShare of it is heard everywhere; the rest stays there.
    let move (config: ManagerCharacterConfig) (country: CountryCode) (delta: int) (gs: GameState) : GameState =
        match GameState.userManager gs with
        | None -> gs
        | Some manager ->
            let before = inCountry config gs country
            let target = Math.Clamp(before + delta, 0, config.ReputationMax)

            let everywhere =
                int (Math.Round(config.FameAbroadShare * float (target - before), MidpointRounding.AwayFromZero))

            let known = Math.Clamp(manager.Reputation + everywhere, 0, config.ReputationMax)

            { gs with
                Staff = GameState.addStaff { manager with Reputation = known } gs.Staff
                Manager =
                    { gs.Manager with
                        Regard = gs.Manager.Regard |> Map.add country (target - known) } }
