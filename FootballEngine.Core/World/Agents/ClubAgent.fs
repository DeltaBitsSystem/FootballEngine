namespace FootballEngine.World.Agents

open FootballEngine

open FootballEngine.Data
open FootballEngine.Domain
open FootballEngine.Generation
open FootballEngine.Stats
open FootballEngine.World

type ClubFinanceIntent =
    | BypassAcceptOffer of NegotiationId
    | ForwardOfferToManager of NegotiationId
    | AssignSeasonBudget of ClubId * transferBudget: Money * wageBudget: Money

module ClubAgent =

    let private project (clubId: ClubId) (state: GameState) : AgentView =
        match state.Clubs |> Map.tryFind clubId with
        // A club that is not in the world has nothing to decide; the empty manager view yields no finance intents.
        | None -> ManagerView(clubId, [])
        | Some club ->
            let budget = Finance.availableForTransfers club.Finance

            // Only a player whose affiliation names this club can be in its squad, so the scan skips free agents and
            // retirees without asking each one for a club.
            let squad =
                state.Players
                |> Map.values
                |> Seq.filter (fun p ->
                    match p.Affiliation with
                    | Contracted(c, _)
                    | YouthProspect c -> c = clubId
                    | FreeAgent
                    | Retired -> false)
                |> List.ofSeq

            let incomingNegotiations =
                state.PendingNegotiations
                |> Map.toList
                |> List.map snd
                |> List.filter (fun n -> n.SellerClubId = clubId)
                |> List.choose (fun n ->
                    squad |> List.tryFind (fun p -> p.Id = n.PlayerId) |> Option.map (fun p -> n, p))

            ClubView(club, budget, squad, incomingNegotiations)

    let private decideFinance (view: AgentView) : Intent<ClubFinanceIntent> list =
        match view with
        | ClubView(club, _budget, _squad, incomingNegotiations) ->
            incomingNegotiations
            |> List.map (fun (neg, player) ->
                let marketValue = Player.playerValue player.CurrentSkill

                let fee =
                    match neg.Stage with
                    | OfferMade fee
                    | CounterReceived(fee, _)
                    | AwaitingPlayerResponse(fee, _)
                    | Agreed(fee, _, _) -> fee
                    | _ -> Money.zero

                let payload =
                    if fee >= marketValue * 2.0m then
                        BypassAcceptOffer neg.Id
                    else
                        ForwardOfferToManager neg.Id

                { AgentId = ClubAgentId club.Id
                  Priority = 1
                  Payload = payload })
        | _ -> []

    let makeFinance (clubId: ClubId) : Agent<ClubFinanceIntent> =
        { Id = ClubAgentId clubId
          Project = project clubId
          Decide = decideFinance }

module YouthGen =

    /// Academies make a prospect for each thin position of the squad template before they make a second one for a
    /// deep one; the floor keeps every position possible, so a club is never forced into a single role.
    let private positionWeight (squad: Player list) (position: Position) : float =
        let target = ClubGen.minimumSquad |> List.filter ((=) position) |> List.length

        let have = squad |> List.filter (fun p -> p.Position = position) |> List.length
        float (max 0 (target - have)) + 0.5

    /// Prospects a club takes in at the roll: a base for every club, more for a club with a big reputation.
    let intakeSize (config: PopulationConfig) (club: Club) : int =
        config.YouthIntakeBase
        + int (floor (float club.Reputation / 10000.0 * float config.YouthIntakeReputationBonus))

    let generateOne (config: PopulationConfig) (clubId: ClubId) (state: GameState) : GameState =
        match state.Clubs |> Map.tryFind clubId with
        | None -> state
        | Some club ->
            let countryDataOpt = state.Countries |> Map.tryFind club.Nationality

            match countryDataOpt with
            | None -> state
            | Some countryData ->
                let squad =
                    state.Players
                    |> Map.values
                    |> Seq.filter (fun p -> Player.clubOf p = Some clubId)
                    |> List.ofSeq

                let senior = squad |> List.filter (fun p -> (Player.contractOf p).IsSome)

                let nextId =
                    state.Players
                    |> Map.toList
                    |> List.map (fst >> PlayerId.value)
                    |> fun ids ->
                        if ids.IsEmpty then
                            PlayerId 1
                        else
                            PlayerId(List.max ids + 1)

                // A youth cohort must not depend on a process-global RNG after loading a career.
                let seed =
                    (uint64 (uint32 state.Season) <<< 32)
                    ^^^ (uint64 (uint32 (ClubId.value clubId)) <<< 16)
                    ^^^ uint64 (uint32 (PlayerId.value nextId))

                let raw =
                    FootballEngine.RNG.withSeed seed (fun () ->
                        let pos =
                            ClubGen.minimumSquad
                            |> List.distinct
                            |> List.map (fun p -> positionWeight squad p, p)
                            |> pickWeighted

                        // A prospect's quality follows the club's senior level, so a big academy has better youth
                        // without the youth ever matching the first team.
                        let median = float (Club.medianSkill senior)

                        let skill =
                            normalInt
                                (median * config.YouthSkillShareOfMedian)
                                config.YouthSkillSd
                                config.YouthSkillMin
                                config.YouthSkillMax

                        // The floor keeps a prospect's potential above his skill, so a weak draw still leaves room to grow.
                        let projected =
                            normalInt
                                (median * config.YouthPotentialShareOfMedian)
                                config.YouthPotentialSd
                                (skill + 5)
                                config.WonderkidPotentialCap

                        let potential =
                            if bernoulli config.WonderkidChance then
                                min config.WonderkidPotentialCap (projected + config.WonderkidPotentialBonus)
                            else
                                projected

                        // A hidden academy multiplies the potential it projects; an ordinary one (1.0) leaves it as drawn.
                        let academied =
                            float potential * club.AcademyQuality
                            |> round
                            |> int
                            |> min config.WonderkidPotentialCap
                            |> max (skill + 1)

                        PlayerGen.createYouthProspect nextId pos clubId countryData state.Season skill academied)

                Roster.addGenerated clubId raw state
