namespace FootballEngine.Lab

open FootballEngine

open System
open FootballEngine.Core.Match

/// Where the shots go missing. Every carrier decision is re-evaluated on the tick it is made (same inputs the
/// carrier had) and sorted by distance to goal: how often the shot was an option, what the shot was worth against
/// the best other option, before and after the planner's search, and what the carrier chose. A shortage of shots is
/// then traced to the gate (no shot option), the valuation (shot never best) or the choice (best but not taken).
module AttackReport =

    let private bands = [| 11.0; 16.5; 25.0; 32.0; infinity |]

    let private bandNames =
        [| "< 11 m"; "11-16.5 m"; "16.5-25 m"; "25-32 m"; ">= 32 m" |]

    type private Band() =
        member val Decisions = 0 with get, set
        member val ShotOption = 0 with get, set
        member val ShotBestFirst = 0 with get, set
        member val ShotBestSearched = 0 with get, set
        member val ShotChosen = 0 with get, set
        member val Passes = 0 with get, set
        member val Carries = 0 with get, set
        member val Crosses = 0 with get, set
        member val XgSum = 0.0 with get, set
        member val ShotValueSum = 0.0 with get, set
        member val BestOtherFirstSum = 0.0 with get, set
        member val ShotSearchedSum = 0.0 with get, set
        member val BestOtherSearchedSum = 0.0 with get, set

    let run (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        let acc = Array.init bands.Length (fun _ -> Band())
        let mutable shotsTaken = 0

        for i in 0 .. n - 1 do
            let seed = seedBase + uint64 i * 1013UL
            let ctx = SimulatorRunner.corpusContext cfg seed

            let pparams =
                PassIntercept.passParams ctx.Config.Intercept ctx.Config.Movement ctx.Config.Ball

            let seen = Collections.Generic.HashSet<struct (ClubSide * int * int<subtick>)>()

            SimulatorRunner.runContextObserved ctx seed (fun world events ->
                for event in events do
                    match event.Data with
                    | EventData.Shot _ -> shotsTaken <- shotsTaken + 1
                    | _ -> ()

                for side in [ ClubSide.Home; ClubSide.Away ] do
                    let team = MatchWorld.team world side

                    for KeyValue(slot, proposal) in team.Proposals do
                        if
                            proposal.DecidedAt >= world.State.Tick - 1<subtick>
                            && seen.Add(struct (side, slot, proposal.DecidedAt))
                        then
                            let x = MatchWorld.posX team.Frame slot
                            let y = MatchWorld.posY team.Frame slot
                            let d = MatchMath.distanceToGoal side x y
                            let band = acc[Array.findIndex (fun limit -> d < limit) bands]
                            let plan = PlanSlot()
                            PlayerDecision.fillPlan ctx world side slot world.State.Tick plan
                            Planner.searchInto ctx.Config pparams plan
                            band.Decisions <- band.Decisions + 1
                            band.XgSum <- band.XgSum + PlayerDecision.xGValue ctx world side slot

                            let firstShot, firstOther =
                                let o = plan.Options
                                let mutable shot = nan
                                let mutable other = -infinity

                                for k in 0 .. o.Count - 1 do
                                    if o.Code[k] = 2 then
                                        shot <- o.Utility[k]
                                    elif o.Utility[k] > other then
                                        other <- o.Utility[k]

                                shot, other

                            let searchedShot, searchedOther =
                                let r = plan.Result
                                let mutable shot = nan
                                let mutable other = -infinity

                                for k in 0 .. r.Count - 1 do
                                    if r.ActionCode[k] = 2 then
                                        shot <- r.Value[k]
                                    elif r.Value[k] > other then
                                        other <- r.Value[k]

                                shot, other

                            if not (Double.IsNaN firstShot) then
                                band.ShotOption <- band.ShotOption + 1
                                band.ShotValueSum <- band.ShotValueSum + firstShot
                                band.BestOtherFirstSum <- band.BestOtherFirstSum + firstOther

                                if firstShot >= firstOther then
                                    band.ShotBestFirst <- band.ShotBestFirst + 1

                                if not (Double.IsNaN searchedShot) then
                                    band.ShotSearchedSum <- band.ShotSearchedSum + searchedShot
                                    band.BestOtherSearchedSum <- band.BestOtherSearchedSum + searchedOther

                                    if searchedShot >= searchedOther then
                                        band.ShotBestSearched <- band.ShotBestSearched + 1

                            match proposal.Choice with
                            | TakeShot -> band.ShotChosen <- band.ShotChosen + 1
                            | DeliverPass _ -> band.Passes <- band.Passes + 1
                            | ContestDuel -> band.Carries <- band.Carries + 1
                            | DeliverCross -> band.Crosses <- band.Crosses + 1
                            | ClearBall -> ())
            |> ignore

        let per (v: int) = float v / float n

        let mean (sum: float) (count: int) =
            if count = 0 then 0.0 else sum / float count

        printfn "attack funnel over %d matches (per match, both sides); shots launched %.1f" n (per shotsTaken)

        printfn
            "  %-10s %9s %7s %9s %10s %7s %6s %6s %6s %6s | %6s %7s %7s | %7s %7s"
            "distance"
            "decisions"
            "shotOpt"
            "bestFirst"
            "bestSearch"
            "chosen"
            "pass"
            "carry"
            "cross"
            "xG"
            "shotV"
            "otherV"
            "gap"
            "shotS"
            "otherS"

        for k in 0 .. bands.Length - 1 do
            let b = acc[k]

            printfn
                "  %-10s %9.1f %7.1f %9.1f %10.1f %7.1f %6.1f %6.1f %6.1f %6.3f | %6.3f %7.3f %7.3f | %7.3f %7.3f"
                bandNames[k]
                (per b.Decisions)
                (per b.ShotOption)
                (per b.ShotBestFirst)
                (per b.ShotBestSearched)
                (per b.ShotChosen)
                (per b.Passes)
                (per b.Carries)
                (per b.Crosses)
                (mean b.XgSum b.Decisions)
                (mean b.ShotValueSum b.ShotOption)
                (mean b.BestOtherFirstSum b.ShotOption)
                (mean b.ShotValueSum b.ShotOption - mean b.BestOtherFirstSum b.ShotOption)
                (mean b.ShotSearchedSum b.ShotOption)
                (mean b.BestOtherSearchedSum b.ShotOption)
