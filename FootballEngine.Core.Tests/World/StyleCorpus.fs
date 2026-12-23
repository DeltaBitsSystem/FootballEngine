namespace FootballEngine.Core.Tests.World

open Expecto
open FootballEngine.Domain
open FootballEngine.Core.Match

/// How each playing philosophy fares against each other one. Every corpus fixture is played twice per pair, once with
/// each philosophy at home, by the same two clubs from the same seed, so club strength and home advantage cancel and
/// what is left is the style. Both sides keep their own players; each fields its philosophy's instructions and either
/// its philosophy's formation or the shape its squad already plays. The calibration tool and the balance test read
/// the same matrix.
module StyleCorpus =

    type Cell =
        { Matches: int
          Points: int
          GoalsFor: int
          GoalsAgainst: int }

        member c.PointsPerMatch =
            if c.Matches = 0 then
                0.0
            else
                float c.Points / float c.Matches

    let empty =
        { Matches = 0
          Points = 0
          GoalsFor = 0
          GoalsAgainst = 0 }

    /// A plan a side fields: instructions, and the formation unless the side keeps its own.
    type Plan =
        { Formation: Formation option
          Instructions: TacticalInstructions }

    let ofPhilosophy (ownFormation: bool) (p: Philosophy) =
        { Formation = if ownFormation then None else Some(Philosophy.formation p)
          Instructions = Philosophy.instructions p }

    /// Edits a corpus world so the fixture's two clubs field these plans.
    let fielding (home: Plan) (away: Plan) (gs: GameState) (fixture: MatchFixture) =
        let lineup (plan: Plan) clubId state =
            let players = GameState.getSquad clubId state

            let formation =
                plan.Formation
                |> Option.orElse (GameState.getLineup clubId state |> Option.map _.Formation)
                |> Option.defaultValue F442

            let fresh =
                { LineupOps.autoLineup Philosophy.Possession None players formation with
                    Instructions = plan.Instructions }

            GameState.setLineup clubId (Some fresh) state

        gs |> lineup home fixture.HomeClubId |> lineup away fixture.AwayClubId

    /// Goals for the home and away plan of one match.
    let playPlans (cfg: BalanceConfig) (seed: uint64) (home: Plan) (away: Plan) =
        let ctx = MatchCorpus.contextEdited cfg seed (fielding home away)

        let session =
            match Simulator.start Scheduler.systems ctx seed MatchRunMode.Fast with
            | Ok session -> session
            | Error error -> failtestf "match session rejected: %A" error

        match MatchSession.finish session with
        | Ok outcome -> outcome.Final.State.HomeScore, outcome.Final.State.AwayScore
        | Error error ->
            let state = session.World.State

            failtestf
                "match did not finish: %A (seed %d, home %A, away %A, flow %A, clock %A, added %A, score %d-%d)"
                error
                seed
                home
                away
                state.Flow
                state.Clock
                state.Stoppage
                state.HomeScore
                state.AwayScore

    let record (cell: Cell) (scored: int) (conceded: int) =
        { Matches = cell.Matches + 1
          Points =
            cell.Points
            + (if scored > conceded then 3
               elif scored = conceded then 1
               else 0)
          GoalsFor = cell.GoalsFor + scored
          GoalsAgainst = cell.GoalsAgainst + conceded }

    /// The matrix over `n` corpus seeds of the pairs `wanted` picks: cell [a, b] is philosophy a's record against b, both
    /// legs counted.
    let measurePairs
        (wanted: Philosophy -> Philosophy -> bool)
        (ownFormation: bool)
        (cfg: BalanceConfig)
        (n: int)
        (seedBase: uint64)
        : Map<Philosophy * Philosophy, Cell> =
        let styles = Philosophy.all

        let jobs =
            [| for seed in MatchCorpus.seeds seedBase n do
                   for a in styles do
                       for b in styles do
                           if a <> b && wanted a b then
                               yield seed, a, b |]

        jobs
        |> Array.Parallel.map (fun (seed, home, away) ->
            let h, a =
                playPlans cfg seed (ofPhilosophy ownFormation home) (ofPhilosophy ownFormation away)

            home, away, h, a)
        |> Array.fold
            (fun (matrix: Map<Philosophy * Philosophy, Cell>) (home, away, h, a) ->
                let get key =
                    matrix |> Map.tryFind key |> Option.defaultValue empty

                matrix
                |> Map.add (home, away) (record (get (home, away)) h a)
                |> Map.add (away, home) (record (get (away, home)) a h))
            Map.empty

    let recordOf (matrix: Map<Philosophy * Philosophy, Cell>) key =
        matrix |> Map.tryFind key |> Option.defaultValue empty

    let measure = measurePairs (fun _ _ -> true)

    /// A philosophy's points per match over all its matches against the others.
    let overall (matrix: Map<Philosophy * Philosophy, Cell>) (a: Philosophy) =
        let cells =
            Philosophy.all |> List.filter ((<>) a) |> List.map (fun b -> matrix[a, b])

        float (cells |> List.sumBy _.Points) / float (cells |> List.sumBy _.Matches)
