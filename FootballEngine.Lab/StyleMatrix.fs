namespace FootballEngine.Lab

open FootballEngine.Domain
open FootballEngine.Core.Match
open FootballEngine.Core.Tests.World

/// How each playing philosophy fares against each other one. Every corpus fixture is played twice per pair, once with
/// each philosophy at home, by the same two clubs from the same seed, so club strength and home advantage cancel and
/// what is left is the style. Both sides keep their own players; each fields the formation and instructions of its
/// philosophy, as a fresh coach of that philosophy would.
module StyleMatrix =

    open StyleCorpus

    let playPlans = StyleCorpus.playPlans
    let ofPhilosophy = StyleCorpus.ofPhilosophy
    let private fielding = StyleCorpus.fielding
    let measure = StyleCorpus.measure

    let run (ownFormation: bool) (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        let styles = Philosophy.all
        let matrix = measure ownFormation cfg n seedBase

        if ownFormation then
            printfn "Each club keeps its own formation; only the philosophy's instructions change."

        let name (p: Philosophy) = (sprintf "%A" p).PadRight 11

        printfn "Points per match of the row philosophy against the column one (%d seeds, both legs each):" n
        printfn ""
        printf "%s" (String.replicate 11 " ")

        for b in styles do
            printf " %s" (name b)

        printfn "  overall"

        for a in styles do
            printf "%s" (name a)

            for b in styles do
                if a = b then
                    printf " %s" ("-".PadRight 11)
                else
                    let cell = matrix[a, b]

                    printf
                        " %s"
                        ((sprintf "%.2f %+d" cell.PointsPerMatch (cell.GoalsFor - cell.GoalsAgainst)).PadRight 11)

            let overall = styles |> List.filter ((<>) a) |> List.map (fun b -> matrix[a, b])

            let points = overall |> List.sumBy _.Points
            let matches = overall |> List.sumBy _.Matches
            printfn "  %.2f" (float points / float matches)

        printfn ""

        printfn
            "A row at 1.5 is level with its column; the number after it is the goal difference over all its matches."

    /// One philosophy against each other one: a fifth of the matches of the whole table, to tune with.
    let row (cfg: BalanceConfig) (n: int) (seedBase: uint64) (a: Philosophy) =
        let matrix =
            StyleCorpus.measurePairs (fun home away -> home = a || away = a) false cfg n seedBase

        let cells =
            Philosophy.all
            |> List.filter ((<>) a)
            |> List.map (fun b -> b, StyleCorpus.recordOf matrix (a, b))

        for b, cell in cells do
            printfn "  %A against %A: %.2f  goals %d-%d" a b cell.PointsPerMatch cell.GoalsFor cell.GoalsAgainst

        let all = cells |> List.map snd
        let matches = all |> List.sumBy _.Matches

        // Points of a match spread about 1.3 around their mean, so this is one standard error.
        printfn
            "  %A overall: %.2f (one standard error %.2f)"
            a
            (float (all |> List.sumBy _.Points) / float matches)
            (1.3 / sqrt (float matches))

    /// One knob at a time: a neutral side against the same side with a single knob moved, both legs per corpus
    /// fixture. The spread shows which knob decides matches on its own, which no single knob should.
    let knobs (cfg: BalanceConfig) (only: string) (n: int) (seedBase: uint64) =
        let basePlan =
            { Formation = Some F442
              Instructions = TacticalInstructions.defaultInstructions }

        let variants =
            [ for instruction in TacticalInstructions.all do
                  for level in [ 0; TacticalInstructions.MaxLevel ] do
                      yield
                          $"{instruction} {level}",
                          { basePlan with
                              Instructions = TacticalInstructions.set instruction level basePlan.Instructions }
              for marking in [ Marking.Zonal; Marking.ManToMan ] do
                  yield
                      $"Marking {marking}",
                      { basePlan with
                          Instructions =
                              { basePlan.Instructions with
                                  Marking = marking } }
              yield
                  "Movement Free",
                  { basePlan with
                      Instructions =
                          { basePlan.Instructions with
                              Movement = Movement.Free } }
              for p in Philosophy.all do
                  yield
                      $"Formation of {p}",
                      { basePlan with
                          Formation = Some(Philosophy.formation p) } ]
            |> List.filter (fun (name, _) -> name.Contains(only, System.StringComparison.OrdinalIgnoreCase))

        let jobs =
            [| for seed in MatchCorpus.seeds seedBase n do
                   for index, (_, plan) in List.indexed variants do
                       yield seed, index, plan, true
                       yield seed, index, plan, false |]

        let results =
            jobs
            |> Array.Parallel.map (fun (seed, index, plan, variantHome) ->
                if variantHome then
                    let h, a = playPlans cfg seed plan basePlan
                    index, h, a
                else
                    let h, a = playPlans cfg seed basePlan plan
                    index, a, h)

        printfn
            "Points per match of the neutral 4-4-2 with one knob moved, against the neutral side (%d seeds, both legs):"
            n

        for index, (name, _) in List.indexed variants do
            let cell =
                results
                |> Array.filter (fun (i, _, _) -> i = index)
                |> Array.fold (fun c (_, f, a) -> record c f a) empty

            printfn "  %-28s %.2f  goals %d-%d" name cell.PointsPerMatch cell.GoalsFor cell.GoalsAgainst

    /// Where two philosophies' shots come from: per side, shots per match and goals by distance band, over both legs
    /// of `n` corpus fixtures. A style that loses should lose for a football reason this table makes visible.
    let shots (cfg: BalanceConfig) (n: int) (seedBase: uint64) (a: Philosophy) (b: Philosophy) =
        let bands = [| 11.0; 16.5; 25.0; infinity |]
        let names = [| "< 11 m"; "11-16.5"; "16.5-25"; ">= 25 m" |]
        let shotsBy = System.Collections.Generic.Dictionary<Philosophy, int[]>()
        let goalsBy = System.Collections.Generic.Dictionary<Philosophy, int[]>()
        let xgBy = System.Collections.Generic.Dictionary<Philosophy, float>()

        for p in [ a; b ] do
            shotsBy[p] <- Array.zeroCreate bands.Length
            goalsBy[p] <- Array.zeroCreate bands.Length
            xgBy[p] <- 0.0

        let mutable matches = 0
        let feedCounts = System.Collections.Generic.Dictionary<Philosophy * string, int>()

        for seed in MatchCorpus.seeds seedBase n do
            for home, away in [ a, b; b, a ] do
                matches <- matches + 1

                let ctx =
                    MatchCorpus.contextEdited cfg seed (fielding (ofPhilosophy false home) (ofPhilosophy false away))

                let styleOf side =
                    if side = ClubSide.Home then home else away

                let lastBand = [| 0; 0 |]
                let index side = if side = ClubSide.Home then 0 else 1
                // The Shot event closes a shot where it ended; where it was struck from is the shot impulse's origin.
                let origins =
                    System.Collections.Generic.Dictionary<FootballEngine.PlayerId, float * float>()

                let feeds = System.Collections.Generic.Dictionary<FootballEngine.PlayerId, string>()
                let mutable lastImpulse: BallImpulse option = None
                let mutable previous = "none"

                MatchCorpus.runObserved ctx seed (fun world events ->
                    match world.State.Ball.Impulse with
                    | Some impulse when Some impulse <> lastImpulse ->
                        if impulse.StrikeKind = StrikeKind.Shot then
                            origins[impulse.ActorId] <- (float impulse.Origin.X, float impulse.Origin.Y)
                            feeds[impulse.ActorId] <- previous

                        previous <-
                            match impulse.StrikeKind with
                            | StrikeKind.Restart _ -> "set piece"
                            | kind -> sprintf "%A" kind

                        lastImpulse <- Some impulse
                    | _ -> ()

                    for event in events do
                        match event.Data with
                        | EventData.Shot(shooter, _, xg, _, x, y) ->
                            match MatchWorld.sideOfPlayer ctx shooter with
                            | ValueSome side ->
                                let x, y =
                                    match origins.TryGetValue shooter with
                                    | true, origin -> origin
                                    | _ -> float x, float y

                                let goalX = float (MatchMath.ownGoalX (MatchWorld.oppOf side))
                                let distance = sqrt ((x - goalX) ** 2.0 + y ** 2.0)
                                let band = bands |> Array.findIndex (fun limit -> distance < limit)
                                lastBand[index side] <- band

                                if band = 0 then
                                    let feed =
                                        match feeds.TryGetValue shooter with
                                        | true, f -> f
                                        | _ -> "none"

                                    lock feedCounts (fun () ->
                                        let key = (styleOf side, feed)

                                        feedCounts[key] <-
                                            (match feedCounts.TryGetValue key with
                                             | true, c -> c
                                             | _ -> 0)
                                            + 1)

                                let style = styleOf side
                                shotsBy[style][band] <- shotsBy[style][band] + 1
                                xgBy[style] <- xgBy[style] + xg
                            | ValueNone -> ()
                        | EventData.Goal(side, _, _, _) ->
                            let style = styleOf side
                            let band = lastBand[index side]
                            goalsBy[style][band] <- goalsBy[style][band] + 1
                        | _ -> ())
                |> ignore

        let perSide = float matches

        printfn "Shots per match and goals by distance, %A against %A (%d matches, both legs):" a b matches

        for p in [ a; b ] do
            printfn "  %A  xG %.2f per match" p (xgBy[p] / perSide)

            for i in 0 .. bands.Length - 1 do
                let s = shotsBy[p][i]
                let g = goalsBy[p][i]

                printfn
                    "    %-8s shots %5.2f  goals %4.2f  conversion %4.1f%%"
                    names[i]
                    (float s / perSide)
                    (float g / perSide)
                    (if s = 0 then 0.0 else 100.0 * float g / float s)

            let feeds =
                feedCounts
                |> Seq.filter (fun kv -> fst kv.Key = p)
                |> Seq.sortByDescending (fun kv -> kv.Value)
                |> Seq.map (fun kv -> sprintf "%s %.2f" (snd kv.Key) (float kv.Value / perSide))
                |> String.concat ", "

            printfn "    shots under 11 m per match by the ball before them: %s" feeds

    /// How often a generated career's sides field their coach's philosophy formation rather than the shape their
    /// squad suits better: says which matrix, philosophy formations or own formations, the career mostly plays.
    let formationShare (cfg: BalanceConfig) (seed: uint64) =
        let modsDir =
            System.IO.Path.Combine(System.IO.Path.GetTempPath(), "fe-styles-nomods")

        System.IO.Directory.CreateDirectory modsDir |> ignore

        match FootballEngine.Data.ModPackageFile.loadInstalledPackages (WorldSoak.findBuiltins ()) modsDir [] [] with
        | Error error -> printfn "could not load the shipped data: %A" error.Diagnostics
        | Ok resolved ->
            let countries =
                [ "BRA"; "ESP"; "ENG"; "ITA"; "GER"; "FRA"; "JPN"; "MEX"; "NGA"; "EGY" ]

            match
                FootballEngine.Generation.WorldGen.generateNewGame
                    resolved
                    seed
                    (System.DateTime(2026, 7, 1))
                    "ARG"
                    "Styles"
                    countries
            with
            | Error error -> printfn "could not generate the world: %A" error.Diagnostics
            | Ok gs ->
                let fixtures =
                    gs.Competitions.Values
                    |> Seq.collect (fun c -> c.Fixtures |> Map.toSeq)
                    |> List.ofSeq

                let ready =
                    FootballEngine.World.Agents.GamePlanner.prepareForFixtures cfg fixtures gs

                let sides =
                    [ for club in ready.Clubs.Values do
                          match club.TeamSheet, GameState.headCoach club.Id ready with
                          | Some sheet, Some coach when club.Id <> ready.UserClubId ->
                              yield coach.Mind.Philosophy, sheet.Formation = Philosophy.formation coach.Mind.Philosophy
                          | _ -> () ]

                printfn "Sides fielding their coach's philosophy formation:"

                for philosophy, entries in sides |> List.groupBy fst do
                    let own = entries |> List.filter snd |> List.length

                    printfn
                        "  %-11s %4d of %4d  %3.0f%%"
                        (Philosophy.code philosophy)
                        own
                        entries.Length
                        (100.0 * float own / float entries.Length)

    /// Where completed passes received within 11 m of goal come from and how closely the receiver is marked when he
    /// gets the ball: the geometry behind close-range shots.
    let boxReceptions (cfg: BalanceConfig) (n: int) (seedBase: uint64) (a: Philosophy) (b: Philosophy) =
        let rows = System.Collections.Generic.List<Philosophy * float * float * int * int>()

        for seed in MatchCorpus.seeds seedBase n do
            for home, away in [ a, b; b, a ] do
                let ctx =
                    MatchCorpus.contextEdited cfg seed (fielding (ofPhilosophy false home) (ofPhilosophy false away))

                let styleOf side =
                    if side = ClubSide.Home then home else away

                MatchCorpus.runObserved ctx seed (fun world events ->
                    for event in events do
                        match event.Data with
                        | EventData.Pass(passer, Some _receiver, _, _, true, fromX, fromY, toX, toY) ->
                            match MatchWorld.sideOfPlayer ctx passer with
                            | ValueSome side ->
                                let goalX = float (MatchMath.ownGoalX (MatchWorld.oppOf side))
                                let distance = sqrt ((float toX - goalX) ** 2.0 + float toY ** 2.0)

                                if distance < 11.0 then
                                    let defending = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
                                    let mutable nearest = infinity
                                    let mutable inBox = 0

                                    for slot in MatchWorld.activeSlots defending do
                                        if defending.SlotRoles[slot] <> SlotRole.Goalkeeper then
                                            let x = float (MatchWorld.posX defending slot)
                                            let y = float (MatchWorld.posY defending slot)

                                            nearest <-
                                                min nearest (sqrt ((x - float toX) ** 2.0 + (y - float toY) ** 2.0))

                                            if abs (x - goalX) <= 16.5 && abs y <= 20.16 then
                                                inBox <- inBox + 1

                                    let from = sqrt ((float fromX - goalX) ** 2.0 + float fromY ** 2.0)
                                    lock rows (fun () -> rows.Add(styleOf side, nearest, from, inBox, 1))
                            | ValueNone -> ()
                        | _ -> ())
                |> ignore

        let matches = float (n * 2)

        printfn "Completed passes received within 11 m of goal, %A against %A (%d matches):" a b (n * 2)

        for p in [ a; b ] do
            let mine = rows |> Seq.filter (fun (s, _, _, _, _) -> s = p) |> List.ofSeq

            if mine.IsEmpty then
                printfn "  %A: none" p
            else
                let nearest = mine |> List.map (fun (_, d, _, _, _) -> d)
                let free = nearest |> List.filter (fun d -> d > 2.0) |> List.length

                printfn
                    "  %-10A %.2f per match; nearest defender %.1f m (over 2 m: %.0f%%); passed from %.1f m; defenders in the box %.1f"
                    p
                    (float mine.Length / matches)
                    (List.average nearest)
                    (100.0 * float free / float mine.Length)
                    (mine |> List.averageBy (fun (_, _, f, _, _) -> f))
                    (mine |> List.averageBy (fun (_, _, _, b, _) -> float b))

    /// For shots struck within 11 m: where the shooter gained the ball, how far he carried it, how many dribbles he
    /// attempted on the way and how close the nearest defender was when he struck.
    let closeShots (cfg: BalanceConfig) (n: int) (seedBase: uint64) (a: Philosophy) (b: Philosophy) =
        let rows =
            System.Collections.Generic.List<Philosophy * float * float * int * float>()

        for seed in MatchCorpus.seeds seedBase n do
            for home, away in [ a, b; b, a ] do
                let ctx =
                    MatchCorpus.contextEdited cfg seed (fielding (ofPhilosophy false home) (ofPhilosophy false away))

                let styleOf side =
                    if side = ClubSide.Home then home else away

                let gained =
                    System.Collections.Generic.Dictionary<FootballEngine.PlayerId, float * float>()

                let dribbles = System.Collections.Generic.Dictionary<FootballEngine.PlayerId, int>()
                let mutable lastImpulse: BallImpulse option = None

                let mutable holder: FootballEngine.PlayerId option = None

                MatchCorpus.runObserved ctx seed (fun world events ->
                    let current =
                        match world.State.Ball.Control with
                        | BallControl.Controlled(_, player)
                        | BallControl.Receiving(_, player, _) -> Some player
                        | _ -> None

                    match current with
                    | Some player when current <> holder ->
                        gained[player] <- (float world.State.Ball.Position.X, float world.State.Ball.Position.Y)
                        dribbles[player] <- 0
                    | _ -> ()

                    holder <- current

                    for event in events do
                        match event.Data with
                        | EventData.Dribble(player, _, _, _) ->
                            dribbles[player] <-
                                (match dribbles.TryGetValue player with
                                 | true, c -> c + 1
                                 | _ -> 1)
                        | _ -> ()

                    match world.State.Ball.Impulse with
                    | Some impulse when Some impulse <> lastImpulse ->
                        lastImpulse <- Some impulse

                        if impulse.StrikeKind = StrikeKind.Shot then
                            match MatchWorld.sideOfPlayer ctx impulse.ActorId with
                            | ValueSome side ->
                                let goalX = float (MatchMath.ownGoalX (MatchWorld.oppOf side))
                                let x, y = float impulse.Origin.X, float impulse.Origin.Y
                                let distance = sqrt ((x - goalX) ** 2.0 + y ** 2.0)

                                if distance < 11.0 then
                                    let gx, gy =
                                        match gained.TryGetValue impulse.ActorId with
                                        | true, p -> p
                                        | _ -> x, y

                                    let defending = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
                                    let mutable nearest = infinity

                                    for slot in MatchWorld.activeSlots defending do
                                        if defending.SlotRoles[slot] <> SlotRole.Goalkeeper then
                                            let dx = float (MatchWorld.posX defending slot) - x
                                            let dy = float (MatchWorld.posY defending slot) - y
                                            nearest <- min nearest (sqrt (dx * dx + dy * dy))

                                    let from = sqrt ((gx - goalX) ** 2.0 + gy ** 2.0)

                                    let attempted =
                                        match dribbles.TryGetValue impulse.ActorId with
                                        | true, c -> c
                                        | _ -> 0

                                    lock rows (fun () ->
                                        rows.Add(
                                            styleOf side,
                                            from,
                                            sqrt ((x - gx) ** 2.0 + (y - gy) ** 2.0),
                                            attempted,
                                            nearest
                                        ))
                            | ValueNone -> ()
                    | _ -> ())
                |> ignore

        let matches = float (n * 2)
        printfn "Shots struck within 11 m, %A against %A (%d matches):" a b (n * 2)

        for p in [ a; b ] do
            let mine = rows |> Seq.filter (fun (s, _, _, _, _) -> s = p) |> List.ofSeq

            if not mine.IsEmpty then
                let gainedClose =
                    mine |> List.filter (fun (_, f, _, _, _) -> f < 11.0) |> List.length

                printfn
                    "  %-10A %.2f per match; ball gained %.1f m from goal (within 11 m: %.0f%%); carried %.1f m; dribbles %.2f; nearest defender at the strike %.1f m"
                    p
                    (float mine.Length / matches)
                    (mine |> List.averageBy (fun (_, f, _, _, _) -> f))
                    (100.0 * float gainedClose / float mine.Length)
                    (mine |> List.averageBy (fun (_, _, c, _, _) -> c))
                    (mine |> List.averageBy (fun (_, _, _, d, _) -> float d))
                    (mine |> List.averageBy (fun (_, _, _, _, d) -> d))

    /// What the nearest defender is doing while a carrier runs at goal within 30 m: his intent, how near he is, and
    /// how often the ball is off the carrier's foot, so a block that watches the carrier walk shows why.
    let carryDuels (cfg: BalanceConfig) (n: int) (seedBase: uint64) (a: Philosophy) (b: Philosophy) =
        let tally = System.Collections.Generic.Dictionary<string, int>()

        let bump key =
            lock tally (fun () ->
                tally[key] <-
                    (match tally.TryGetValue key with
                     | true, c -> c + 1
                     | _ -> 1))

        let intentName code =
            match code with
            | c when c = IntentCode.Press -> "Press"
            | c when c = IntentCode.Mark -> "Mark"
            | c when c = IntentCode.Recover -> "Recover"
            | c when c = IntentCode.Cover -> "Cover"
            | c when c = IntentCode.HoldPosition -> "Hold"
            | c when c = IntentCode.Contain -> "Contain"
            | c when c = IntentCode.Engage -> "Engage"
            | c when c = IntentCode.None -> "None"
            | c -> string c

        for seed in MatchCorpus.seeds seedBase n do
            for home, away in [ a, b; b, a ] do
                let ctx =
                    MatchCorpus.contextEdited cfg seed (fielding (ofPhilosophy false home) (ofPhilosophy false away))

                MatchCorpus.runObserved ctx seed (fun world events ->
                    match world.State.Ball.Control with
                    | BallControl.Controlled(side, player) when world.State.Flow = MatchFlow.Live ->
                        let style = if side = ClubSide.Home then home else away

                        if style = a then
                            let goalX = float (MatchMath.ownGoalX (MatchWorld.oppOf side))
                            let ball = world.State.Ball.Position
                            let bx, by = float ball.X, float ball.Y

                            if sqrt ((bx - goalX) ** 2.0 + by ** 2.0) < 30.0 then
                                bump "ticks"
                                let defending = (MatchWorld.team world (MatchWorld.oppOf side)).Frame
                                let mutable nearest = -1
                                let mutable best = infinity

                                for slot in MatchWorld.activeSlots defending do
                                    if defending.SlotRoles[slot] <> SlotRole.Goalkeeper then
                                        let dx = float (MatchWorld.posX defending slot) - bx
                                        let dy = float (MatchWorld.posY defending slot) - by
                                        let d = sqrt (dx * dx + dy * dy)

                                        if d < best then
                                            best <- d
                                            nearest <- slot

                                let bucket =
                                    if best < 1.0 then "<1"
                                    elif best < 2.0 then "1-2"
                                    elif best < 4.0 then "2-4"
                                    else ">4"

                                bump ("near " + bucket)

                                if best < 2.0 && nearest >= 0 then
                                    bump ("intent<2 " + intentName defending.SteerIntent.Kind[nearest])

                                    match MatchWorld.slotIndex ctx side player with
                                    | carrier when carrier >= 0 ->
                                        let attacking = (MatchWorld.team world side).Frame
                                        let ox = bx - float attacking.PosX[carrier]
                                        let oy = by - float attacking.PosY[carrier]

                                        if sqrt (ox * ox + oy * oy) >= float cfg.ContactAction.LooseTouchDistance then
                                            bump "ball off foot <2"

                                        let vx = float attacking.VelX[carrier]
                                        let vy = float attacking.VelY[carrier]
                                        let speed = sqrt (vx * vx + vy * vy)
                                        bump (sprintf "speed<2 %.0f m/s" (floor speed))
                                        // Goal-side: the defender lies between the carrier and the goal he attacks.
                                        let tx, ty = goalX - bx, -by
                                        let rx = float (MatchWorld.posX defending nearest) - bx
                                        let ry = float (MatchWorld.posY defending nearest) - by
                                        let ahead = (rx * tx + ry * ty) / max 1e-6 (sqrt (tx * tx + ty * ty))

                                        bump (
                                            if ahead > 0.3 then
                                                "defender goal-side<2"
                                            else
                                                "defender level/behind<2"
                                        )
                                        // Closing: carrier's velocity toward the defender.
                                        let towards = (vx * rx + vy * ry) / max 1e-6 (sqrt (rx * rx + ry * ry))
                                        bump (sprintf "toward def<2 %.0f m/s" (floor towards))
                                    | _ -> ()
                    | _ -> ()

                    for event in events do
                        match event.Data with
                        | EventData.Tackle _ -> bump "event Tackle"
                        | EventData.Foul _ -> bump "event Foul"
                        | EventData.Dribble(_, true, _, _) -> bump "event Dribble won"
                        | EventData.Dribble(_, false, _, _) -> bump "event Dribble lost"
                        | _ -> ())
                |> ignore

        printfn "%A carrying within 30 m of goal against %A (%d matches, both legs):" a b (n * 2)

        for KeyValue(key, count) in tally |> Seq.sortBy (fun kv -> kv.Key) do
            printfn "  %-24s %8d  (%.1f per match)" key count (float count / float (n * 2))

    /// Which of A's instructions earns its record against B: A's plan with one instruction at a time set to B's value,
    /// played against B, both legs per corpus fixture, each club in its own formation.
    let ablate (cfg: BalanceConfig) (n: int) (seedBase: uint64) (a: Philosophy) (b: Philosophy) =
        let mine = Philosophy.instructions a
        let theirs = Philosophy.instructions b
        let opponent = ofPhilosophy true b

        let variants =
            [ yield "as defined", mine
              for instruction in TacticalInstructions.all do
                  let value = TacticalInstructions.get instruction theirs

                  if TacticalInstructions.get instruction mine <> value then
                      yield $"{instruction} {value}", TacticalInstructions.set instruction value mine
              if mine.Marking <> theirs.Marking then
                  yield $"Marking {theirs.Marking}", { mine with Marking = theirs.Marking }
              if mine.Movement <> theirs.Movement then
                  yield $"Movement {theirs.Movement}", { mine with Movement = theirs.Movement } ]

        let jobs =
            [| for seed in MatchCorpus.seeds seedBase n do
                   for index, (_, instructions) in List.indexed variants do
                       yield seed, index, instructions, true
                       yield seed, index, instructions, false |]

        let results =
            jobs
            |> Array.Parallel.map (fun (seed, index, instructions, home) ->
                let plan =
                    { Formation = None
                      Instructions = instructions }

                if home then
                    let h, g = playPlans cfg seed plan opponent
                    index, h, g
                else
                    let h, g = playPlans cfg seed opponent plan
                    index, g, h)

        printfn "%A with one instruction set to %A's value, against %A (%d seeds, both legs):" a b b n

        for index, (name, _) in List.indexed variants do
            let cell =
                results
                |> Array.filter (fun (i, _, _) -> i = index)
                |> Array.fold (fun c (_, f, g) -> record c f g) empty

            printfn "  %-24s %.2f  goals %d-%d" name cell.PointsPerMatch cell.GoalsFor cell.GoalsAgainst

    /// How hard each philosophy runs: seconds per outfielder above 5.5 m/s (high-speed running) and his condition at
    /// full time, both legs per corpus fixture, each club in its own formation.
    let fatigue (cfg: BalanceConfig) (n: int) (seedBase: uint64) (a: Philosophy) (b: Philosophy) =
        let rows = System.Collections.Generic.List<Philosophy * float * float>()
        let distances = System.Collections.Generic.List<float>()
        let byIntent = System.Collections.Generic.Dictionary<byte, float>()
        let metresByIntent = System.Collections.Generic.Dictionary<byte, float>()
        let live = Array.zeroCreate<float> 2
        let deadBy = System.Collections.Generic.Dictionary<string, float * int>()
        let lastRestart = System.Collections.Generic.HashSet<string>()
        let liveMetres = Array.zeroCreate<float> 2
        let bands = Array.zeroCreate<float> 5
        let dt = 1.0 / 40.0

        for seed in MatchCorpus.seeds seedBase n do
            for home, away in [ a, b; b, a ] do
                let ctx =
                    MatchCorpus.contextEdited cfg seed (fielding (ofPhilosophy true home) (ofPhilosophy true away))

                let fast = Array.zeroCreate<float> 2
                let distance = Array.zeroCreate<float> 2

                let final =
                    MatchCorpus.runObserved ctx seed (fun world _ ->
                        let isLive = if world.State.Flow = MatchFlow.Live then 1 else 0
                        lock live (fun () -> live[isLive] <- live[isLive] + dt)

                        let label, startTick =
                            match world.State.Flow with
                            | MatchFlow.Restart r ->
                                sprintf "%A" r.Kind,
                                lock lastRestart (fun () -> lastRestart.Add(sprintf "%d/%A/%A" seed home r.Id))
                            | MatchFlow.GoalPause _ -> "GoalPause", false
                            | MatchFlow.InjuryPause _ -> "InjuryPause", false
                            | MatchFlow.HalfTime _ -> "HalfTime", false
                            | MatchFlow.VARReview _ -> "VAR", false
                            | MatchFlow.Live -> "", false
                            | other -> (sprintf "%A" other).Split(' ').[0], false

                        if label <> "" then
                            lock deadBy (fun () ->
                                let t, c =
                                    match deadBy.TryGetValue label with
                                    | true, v -> v
                                    | _ -> 0.0, 0

                                deadBy[label] <- (t + dt, c + (if startTick then 1 else 0)))

                        for index, side in List.indexed [ ClubSide.Home; ClubSide.Away ] do
                            let frame = (MatchWorld.team world side).Frame

                            for slot in MatchWorld.activeSlots frame do
                                if frame.SlotRoles[slot] <> SlotRole.Goalkeeper then
                                    let vx = float frame.VelX[slot]
                                    let vy = float frame.VelY[slot]

                                    distance[index] <- distance[index] + sqrt (vx * vx + vy * vy) * dt / 10.0
                                    let k = frame.SteerIntent.Kind[slot]

                                    lock liveMetres (fun () ->
                                        liveMetres[isLive] <-
                                            liveMetres[isLive] + sqrt (vx * vx + vy * vy) * dt / 10.0)

                                    lock metresByIntent (fun () ->
                                        metresByIntent[k] <-
                                            (match metresByIntent.TryGetValue k with
                                             | true, t -> t
                                             | _ -> 0.0)
                                            + sqrt (vx * vx + vy * vy) * dt / 10.0)

                                    let band = min 4 (int (sqrt (vx * vx + vy * vy) / 2.0))
                                    lock bands (fun () -> bands[band] <- bands[band] + dt / 10.0)

                                    if vx * vx + vy * vy > 5.5 * 5.5 then
                                        fast[index] <- fast[index] + dt / 10.0
                                        let kind = frame.SteerIntent.Kind[slot]

                                        lock byIntent (fun () ->
                                            byIntent[kind] <-
                                                (match byIntent.TryGetValue kind with
                                                 | true, t -> t
                                                 | _ -> 0.0)
                                                + dt / 10.0))

                for index, side in List.indexed [ ClubSide.Home; ClubSide.Away ] do
                    let frame = (MatchWorld.team final side).Frame

                    let condition =
                        MatchWorld.activeSlots frame
                        |> Array.filter (fun slot -> frame.SlotRoles[slot] <> SlotRole.Goalkeeper)
                        |> Array.averageBy (fun slot -> float frame.Condition[slot])

                    rows.Add((if side = ClubSide.Home then home else away), fast[index], condition)
                    distances.Add(distance[index])

        printfn "Running and fatigue, %A against %A (%d matches):" a b (n * 2)

        for p in [ a; b ] do
            let mine = rows |> Seq.filter (fun (s, _, _) -> s = p) |> List.ofSeq

            printfn
                "  %-10A high-speed running %.0f s per outfielder; condition at full time %.3f"
                p
                (mine |> List.averageBy (fun (_, f, _) -> f))
                (mine |> List.averageBy (fun (_, _, c) -> c))

        printfn "  distance per outfielder %.1f km" (Seq.average distances / 1000.0)
        let total = Array.sum bands

        printfn
            "  time share by speed: 0-2 m/s %.0f%%, 2-4 %.0f%%, 4-6 %.0f%%, 6-8 %.0f%%, 8+ %.0f%%"
            (100.0 * bands[0] / total)
            (100.0 * bands[1] / total)
            (100.0 * bands[2] / total)
            (100.0 * bands[3] / total)
            (100.0 * bands[4] / total)

        printfn "  high-speed seconds per outfielder per match by intent:"

        for KeyValue(kind, seconds) in byIntent |> Seq.sortByDescending (fun kv -> kv.Value) do
            printfn "    intent %2d  %6.0f s" kind (seconds / float (n * 4))

        printfn
            "  ball in play %.0f%% of the time; metres per outfielder per match live %.0f, dead %.0f"
            (100.0 * live[1] / (live[0] + live[1]))
            (liveMetres[1] / float (n * 4))
            (liveMetres[0] / float (n * 4))

        printfn "  dead time per match by cause (seconds, restarts awarded):"

        for KeyValue(label, (t, c)) in deadBy |> Seq.sortByDescending (fun kv -> fst kv.Value) do
            printfn "    %-14s %6.0f s  %5.1f" label (t / float (n * 2)) (float c / float (n * 2))

        printfn "  metres per outfielder per match by intent:"

        for KeyValue(kind, metres) in metresByIntent |> Seq.sortByDescending (fun kv -> kv.Value) do
            printfn "    intent %2d  %6.0f m" kind (metres / float (n * 4))

    /// A philosophy against each other one as defined and with one thing changed at a time: a dial a step either way, its
    /// marking, or its formation. Says which change of the preset would bring it level.
    let reshape (cfg: BalanceConfig) (n: int) (seedBase: uint64) (a: Philosophy) =
        let mine =
            { Formation = Some(Philosophy.formation a)
              Instructions = Philosophy.instructions a }

        let edited name instructions =
            name,
            { mine with
                Instructions = instructions }

        let variants =
            [ yield edited "as defined" mine.Instructions
              for instruction in TacticalInstructions.all do
                  let value = TacticalInstructions.get instruction mine.Instructions

                  for level in [ value - 1; value + 1 ] do
                      if level >= 0 && level <= TacticalInstructions.MaxLevel then
                          yield
                              edited
                                  $"{instruction} {value} to {level}"
                                  (TacticalInstructions.set instruction level mine.Instructions)
              for marking in [ Marking.Zonal; Marking.Mixed; Marking.ManToMan ] do
                  if marking <> mine.Instructions.Marking then
                      yield
                          edited
                              $"Marking {marking}"
                              { mine.Instructions with
                                  Marking = marking }
              for other in Philosophy.all do
                  if other <> a then
                      let formation = Philosophy.formation other
                      yield $"Formation {formation}", { mine with Formation = Some formation } ]

        let results =
            [| for seed in MatchCorpus.seeds seedBase n do
                   for index in 0 .. variants.Length - 1 do
                       for b in Philosophy.all do
                           if b <> a then
                               yield seed, index, b, true
                               yield seed, index, b, false |]
            |> Array.Parallel.map (fun (seed, index, b, home) ->
                let plan = snd variants[index]

                let opponent =
                    { Formation = Some(Philosophy.formation b)
                      Instructions = Philosophy.instructions b }

                if home then
                    let scored, conceded = playPlans cfg seed plan opponent
                    index, scored, conceded
                else
                    let conceded, scored = playPlans cfg seed opponent plan
                    index, scored, conceded)

        printfn "%A against every other philosophy with one thing changed (%d seeds, both legs):" a n

        for index, (name, _) in List.indexed variants do
            let cell =
                results
                |> Array.filter (fun (i, _, _) -> i = index)
                |> Array.fold
                    (fun cell (_, scored, conceded) -> StyleCorpus.record cell scored conceded)
                    StyleCorpus.empty

            printfn "  %-28s %.2f  goals %d-%d" name cell.PointsPerMatch cell.GoalsFor cell.GoalsAgainst

    /// What a philosophy does with a ball won in its own half in open play, over the next ten seconds: how far it gets, how
    /// it loses it, what its first strike is, and how many men each side has goal side of the ball. A side that sits deep
    /// lives on these.
    let breaks (cfg: BalanceConfig) (n: int) (seedBase: uint64) (a: Philosophy) (b: Philosophy) =
        let play seed =
            let ctx =
                MatchCorpus.contextEdited cfg seed (fielding (ofPhilosophy false a) (ofPhilosophy false b))

            let wins =
                ResizeArray<
                    {| Start: float
                       Best: float
                       Held: float
                       First: string
                       Shot: bool
                       Rivals: int
                       Mates: int
                       End: string |}
                 >()

            let half = float Pitch.HalfLength
            let mutable since = -1
            let mutable start, best = 0.0, 0.0
            let mutable first = "none"
            let mutable shot = false
            let mutable rivals, mates = 0, 0
            let mutable lastImpulse: BallImpulse option = None
            let mutable was = ValueNone

            let close tick ending =
                if since >= 0 then
                    wins.Add
                        {| Start = start
                           Best = best
                           Held = float (tick - since) / 40.0
                           First = first
                           Shot = shot
                           Rivals = rivals
                           Mates = mates
                           End = ending |}

                    since <- -1

            MatchCorpus.runObserved ctx seed (fun world _ ->
                let tick = int world.State.Tick
                let ball = float world.State.Ball.Position.X + half
                let holding = MatchWorld.sideInPossession ctx world

                if world.State.Flow <> MatchFlow.Live then
                    close tick (if shot then "shot" else "dead ball")
                    was <- ValueNone
                else
                    match holding with
                    | ValueSome side ->
                        if side = ClubSide.Away then
                            close tick "lost"
                        elif was = ValueSome ClubSide.Away && ball < half then
                            start <- ball
                            best <- ball
                            first <- "none"
                            shot <- false
                            since <- tick

                            let ahead (team: TeamWorld) =
                                MatchWorld.activeSlots team.Frame
                                |> Array.filter (fun slot -> float team.Frame.PosX[slot] + half > ball)
                                |> Array.length

                            rivals <- ahead world.Away - 1
                            mates <- ahead world.Home

                        was <- holding
                    | ValueNone -> ()

                    if since >= 0 then
                        best <- max best ball

                        match world.State.Ball.Impulse with
                        | Some impulse when Some impulse <> lastImpulse && int world.State.Tick > since ->
                            let name = sprintf "%A" impulse.StrikeKind

                            if first = "none" then
                                first <- name

                            if impulse.StrikeKind = StrikeKind.Shot then
                                shot <- true
                                close tick "shot"
                        | _ -> ()

                    if since >= 0 && tick - since >= 400 then
                        close tick "kept"

                lastImpulse <- world.State.Ball.Impulse)
            |> ignore

            wins.ToArray()

        let wins =
            MatchCorpus.seeds seedBase n |> Seq.toArray |> Array.Parallel.collect play

        let mean f =
            if wins.Length = 0 then 0.0 else Array.averageBy f wins

        let shares name key =
            wins
            |> Array.countBy key
            |> Array.sortByDescending snd
            |> Array.truncate 8
            |> Array.map (fun (k, c) -> sprintf "%s %.0f %%" k (100.0 * float c / float wins.Length))
            |> String.concat ", "
            |> printfn "  %s: %s" name

        printfn "%A winning the ball in its own half against %A: %.1f a match" a b (float wins.Length / float n)

        printfn
            "  won %.1f m from its goal, %.1f rivals and %.1f team-mates ahead of the ball; reaches %.1f m, held %.1f s, crosses halfway %.0f %%, reaches the last third %.0f %%"
            (mean _.Start)
            (mean (fun w -> float w.Rivals))
            (mean (fun w -> float w.Mates))
            (mean _.Best)
            (mean _.Held)
            (100.0 * mean (fun w -> if w.Best > 52.5 then 1.0 else 0.0))
            (100.0 * mean (fun w -> if w.Best > 70.0 then 1.0 else 0.0))

        shares "ends" _.End
        shares "first strike" _.First

    /// Where a philosophy's outfielders stand when the other side has the ball, against where they were told to: metres
    /// from their own goal line, deepest first, for each third the ball is in. A block that is longer than its orders,
    /// or that has men caught ahead of the ball, shows here.
    let block (withBall: bool) (cfg: BalanceConfig) (n: int) (seedBase: uint64) (a: Philosophy) (b: Philosophy) =
        let play seed =
            let ctx =
                MatchCorpus.contextEdited cfg seed (fielding (ofPhilosophy true a) (ofPhilosophy true b))

            let stood, told = Array2D.zeroCreate 3 10, Array2D.zeroCreate 3 10

            let samples, ahead, retreating =
                Array.zeroCreate 3, Array.zeroCreate 3, Array.zeroCreate 3

            MatchCorpus.runObserved ctx seed (fun world _ ->
                match world.State.Flow, MatchWorld.sideInPossession ctx world with
                | MatchFlow.Live, ValueSome holder when
                    int world.State.Tick % 20 = 0 && (holder = ClubSide.Home) = withBall
                    ->
                    let team = world.Home
                    let half = float Pitch.HalfLength
                    let ball = float world.State.Ball.Position.X + half
                    let third = min 2 (max 0 (int (ball / 35.0)))

                    let men =
                        MatchWorld.activeSlots team.Frame
                        |> Array.filter (TransitionGeometry.outfielder team.Frame)

                    if men.Length = 10 then
                        let sorted (value: int -> float) = men |> Array.map value |> Array.sort

                        sorted (fun slot -> float team.Frame.PosX[slot] + half)
                        |> Array.iteri (fun i x -> stood[third, i] <- stood[third, i] + x)

                        sorted (fun slot ->
                            match team.Defense.Tasks[slot] with
                            | ValueSome task -> float task.Target.X + half
                            | ValueNone -> float team.Shape.TargetsX[slot] + half)
                        |> Array.iteri (fun i x -> told[third, i] <- told[third, i] + x)

                        samples[third] <- samples[third] + 1

                        ahead[third] <-
                            ahead[third]
                            + (men
                               |> Array.filter (fun slot -> float team.Frame.PosX[slot] + half > ball)
                               |> Array.length)

                        if team.Defense.Episode |> Option.exists _.EndedAt.IsNone then
                            retreating[third] <- retreating[third] + 1
                | _ -> ())
            |> ignore

            stood, told, samples, ahead, retreating

        let runs = MatchCorpus.seeds seedBase n |> Seq.toArray |> Array.Parallel.map play

        printfn
            "%A %s the ball against %A (%d matches), metres from its own goal line, deepest man first"
            a
            (if withBall then "with" else "without")
            b
            n

        for third, name in List.indexed [ "own"; "middle"; "last" ] do
            let count = runs |> Array.sumBy (fun (_, _, s, _, _) -> s[third])
            let per total = total / float (max 1 count)

            let row pick =
                String.concat
                    " "
                    [ for i in 0..9 ->
                          sprintf "%5.1f" (per (runs |> Array.sumBy (fun r -> (pick r: float[,])[third, i]))) ]

            let ahead = per (runs |> Array.sumBy (fun (_, _, _, a, _) -> float a[third]))
            let back = per (runs |> Array.sumBy (fun (_, _, _, _, r) -> float r[third]))

            printfn
                "  ball in its %s third, %.0f s a match: %.1f men ahead of the ball, falling back %.0f %% of the time"
                name
                (float count / float n / 2.0)
                ahead
                (100.0 * back)

            printfn "    stood %s" (row (fun (s, _, _, _, _) -> s))
            printfn "    told  %s" (row (fun (_, t, _, _, _) -> t))

    /// How own goals go in: the scorer's last touch before each one, with his intent then and his distance from his
    /// own goal, over `n` corpus matches.
    let ownGoals (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        let play seed =
            let rows = System.Collections.Generic.List<string>()
            let goals = ref 0
            let ctx = MatchCorpus.context cfg seed
            let last = System.Collections.Generic.Dictionary<FootballEngine.PlayerId, string>()

            MatchCorpus.runObserved ctx seed (fun world events ->
                for event in events do
                    match event.Data with
                    | EventData.FootContact(player, _, kind, x, y, _) ->
                        match MatchWorld.sideOfPlayer ctx player with
                        | ValueSome side ->
                            let slot = MatchWorld.slotIndex ctx side player
                            let frame = (MatchWorld.team world side).Frame
                            let intent = if slot >= 0 then frame.SteerIntent.Kind[slot] else 255uy
                            let goalX = float (MatchMath.ownGoalX side)
                            let d = sqrt ((float x - goalX) ** 2.0 + float y ** 2.0)
                            last[player] <- sprintf "%A intent %d at %.1f m from own goal" kind intent d
                        | ValueNone -> ()
                    | EventData.BlockLunge(player, _, _, _, _) -> last[player] <- "block lunge"
                    | EventData.PhysicalContact record when record.BallTouched ->
                        match MatchWorld.sideOfPlayer ctx record.Actor with
                        | ValueSome side ->
                            let goalX = float (MatchMath.ownGoalX side)
                            let d = sqrt ((float record.PointX - goalX) ** 2.0 + float record.PointY ** 2.0)

                            let flight =
                                match world.State.Ball.Impulse with
                                | Some impulse ->
                                    sprintf
                                        "%A by %s"
                                        impulse.StrikeKind
                                        (if MatchWorld.sideOfPlayer ctx impulse.ActorId = ValueSome side then
                                             "own side"
                                         else
                                             "opponent")
                                | None -> "no strike"

                            let slot = MatchWorld.slotIndex ctx side record.Actor
                            let frame = (MatchWorld.team world side).Frame
                            let back = -float(MatchMath.goalDirection side)

                            let towardGoal = if slot >= 0 then float frame.VelX[slot] * back else 0.0

                            let ballToward = float world.State.Ball.Position.Vx * back

                            last[record.Actor] <-
                                sprintf
                                    "%A at %.1f m from own goal, ball %s; he runs %.1f m/s toward his goal, ball %.1f m/s toward it, %A"
                                    record.ActionKind
                                    d
                                    flight
                                    towardGoal
                                    ballToward
                                    record.ControlAfter.Kind
                        | ValueNone -> ()
                    | EventData.Goal(side, Some scorer, _, _) ->
                        goals.Value <- goals.Value + 1

                        match MatchWorld.sideOfPlayer ctx scorer with
                        | ValueSome scorerSide when scorerSide <> side ->
                            rows.Add(
                                match last.TryGetValue scorer with
                                | true, touch -> touch
                                | _ -> "no touch recorded"
                            )
                        | _ -> ()
                    | _ -> ())
            |> ignore

            goals.Value, rows.ToArray()

        let played = MatchCorpus.seeds seedBase n |> Array.Parallel.map play
        let rows = played |> Array.collect snd
        printfn "%d own goals in %d goals (%d matches):" rows.Length (played |> Array.sumBy fst) n

        for row in rows do
            printfn "  %s" row

    /// Where the receiver of each open-play aimed pass stands against the offside line when the ball is struck, and
    /// how many of those passes are flagged: the runs that hold the line and the ones that beat it.
    let offsides (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        let edges = [| -10.0; -5.0; -3.0; -1.5; 0.0; 1.0; 3.0 |]

        let labels =
            [| "<-10"; "-10..-5"; "-5..-3"; "-3..-1.5"; "-1.5..0"; "0..1"; "1..3"; ">3" |]

        let bins = Array.zeroCreate<int> labels.Length
        let front = Array.zeroCreate<int> labels.Length
        let mutable passes = 0
        let mutable flagged = 0

        for seed in MatchCorpus.seeds seedBase n do
            let ctx = MatchCorpus.context cfg seed
            let mutable lastKey = None

            MatchCorpus.runObserved ctx seed (fun world events ->
                for event in events do
                    match event.Data with
                    | EventData.Offside _ -> flagged <- flagged + 1
                    | _ -> ()

                let ball = world.State.Ball

                match ball.Trajectory, ball.Impulse with
                | Some(TrajectoryIntent.Aimed(passer, receiver, _)), Some impulse when
                    lastKey <> Some(passer, receiver, impulse.ContactTick)
                    && impulse.ExecutionContext = ExecutionContext.OpenPlay
                    ->
                    lastKey <- Some(passer, receiver, impulse.ContactTick)

                    match MatchWorld.sideOfPlayer ctx receiver with
                    | ValueSome side ->
                        let slot = MatchWorld.slotIndex ctx side receiver

                        if slot > 0 then
                            let dir = float (MatchMath.goalDirection side)
                            let line = float (MatchWorld.offsideLine world side)
                            let rx = float (MatchWorld.posX (MatchWorld.team world side).Frame slot)
                            let d = rx * dir - max (line * dir) (float impulse.Origin.X * dir)
                            passes <- passes + 1

                            let i = edges |> Array.tryFindIndex (fun edge -> d < edge) |> Option.defaultValue 7

                            bins[i] <- bins[i] + 1
                            let frame = (MatchWorld.team world side).Frame
                            let mutable ahead = System.Double.MinValue

                            for other in MatchWorld.activeSlots frame do
                                if other > 0 then
                                    ahead <-
                                        max
                                            ahead
                                            (float (MatchWorld.posX frame other) * dir
                                             - max (line * dir) (float impulse.Origin.X * dir))

                            let j =
                                edges |> Array.tryFindIndex (fun edge -> ahead < edge) |> Option.defaultValue 7

                            front[j] <- front[j] + 1
                    | ValueNone -> ()
                | _ -> ())
            |> ignore

        let per (count: int) = float count / float n
        printfn "%d matches: %.1f open-play aimed passes, %.2f offsides per match" n (per passes) (per flagged)
        printfn "receiver beyond the line when the pass leaves (m, + is offside), per match:"

        for i in 0 .. labels.Length - 1 do
            printfn "  %-9s %6.2f   most advanced team-mate %6.2f" labels[i] (per bins[i]) (per front[i])

    /// Each change of the side in control of the ball, by what ended the possession and how far from his own goal
    /// the winning side took it. A side that rarely wins the ball back shows here before it shows in the score.
    let turnovers (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        let causes = System.Collections.Generic.Dictionary<string, int>()
        let mutable changes = 0
        let zones = Array.zeroCreate<int> 4

        let add key =
            causes[key] <-
                match causes.TryGetValue key with
                | true, count -> count + 1
                | _ -> 1

        for seed in MatchCorpus.seeds seedBase n do
            let ctx = MatchCorpus.context cfg seed
            let mutable owner: ClubSide option = None
            let mutable cause = "unseen"

            MatchCorpus.runObserved ctx seed (fun world events ->
                for event in events do
                    let sideOf p = MatchWorld.sideOfPlayer ctx p

                    match event.Data with
                    | EventData.Pass(_, _, _, _, false, _, _, _, _) -> cause <- "pass not completed"
                    | EventData.Shot _ -> cause <- "shot"
                    | EventData.Foul _ -> cause <- "foul"
                    | EventData.SetPiece _
                    | EventData.SetPieceAt _ ->
                        if cause <> "foul" && cause <> "shot" then
                            cause <- "ball out"
                    | EventData.PhysicalContact record when record.BallTouched ->
                        match owner, sideOf record.Actor, record.ActionKind with
                        | Some o, ValueSome s, ValueSome ContactActionKind.ContactStandingTackle
                        | Some o, ValueSome s, ValueSome ContactActionKind.ContactSlidingTackle when s <> o ->
                            cause <- "tackle"
                        | Some o, ValueSome s, ValueSome ContactActionKind.ContactTrap when
                            s = o && record.ControlAfter.Kind = ContactControlKind.UncontrolledBall
                            ->
                            cause <- "first touch lost"
                        | Some o, ValueSome s, _ when s <> o && cause = "unseen" -> cause <- "loose ball"
                        | _ -> ()
                    | _ -> ()

                match world.State.Ball.Control with
                | BallControl.Controlled(side, _) ->
                    match owner with
                    | Some o when o <> side ->
                        changes <- changes + 1
                        add cause

                        let fromGoal =
                            abs (float world.State.Ball.Position.X - float (MatchMath.ownGoalX side))

                        let zone = min 3 (int (fromGoal / 26.25))
                        zones[zone] <- zones[zone] + 1
                    | _ -> ()

                    if owner <> Some side then
                        cause <- "unseen"

                    owner <- Some side
                | _ -> ())
            |> ignore

        printfn "%d matches: %.1f changes of control per match" n (float changes / float n)

        for KeyValue(key, count) in causes |> Seq.sortByDescending (fun kv -> kv.Value) do
            printfn "  %6.1f  %s" (float count / float n) key

        printfn
            "  won the ball, metres from own goal: 0-26 %.1f, 26-52 %.1f, 52-79 %.1f, 79+ %.1f"
            (float zones[0] / float n)
            (float zones[1] / float n)
            (float zones[2] / float n)
            (float zones[3] / float n)

    /// Headed shots and goals by the strike that delivered the ball to the header: a cross, a corner, a long pass, a
    /// clearance or another header. Says which delivery feeds a surplus of headers.
    let headers (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        let shots = System.Collections.Generic.Dictionary<string, int>()
        let goals = System.Collections.Generic.Dictionary<string, int>()

        let add (d: System.Collections.Generic.Dictionary<string, int>) key =
            d[key] <-
                match d.TryGetValue key with
                | true, count -> count + 1
                | _ -> 1

        for seed in MatchCorpus.seeds seedBase n do
            let ctx = MatchCorpus.context cfg seed
            let mutable previous = "none"
            let mutable current = "none"
            let mutable header: (FootballEngine.PlayerId * string) option = None

            MatchCorpus.runObserved ctx seed (fun _ events ->
                for event in events do
                    match event.Data with
                    | EventData.FootContact(player, _, FootTouchKind.Kick kind, _, _, _) ->
                        previous <- current
                        current <- sprintf "%A" kind

                        header <-
                            if kind = StrikeKind.Header then
                                Some(player, previous)
                            else
                                None
                    | EventData.FootContact _ -> header <- None
                    | EventData.Shot(shooter, _, _, _, _, _) ->
                        match header with
                        | Some(p, from) when p = shooter -> add shots from
                        | _ -> ()
                    | EventData.Goal(_, Some scorer, _, _) ->
                        match header with
                        | Some(p, from) when p = scorer -> add goals from
                        | _ -> ()
                    | _ -> ())
            |> ignore

        printfn "%d matches: headed shots and goals per match by the delivery" n

        for KeyValue(key, count) in shots |> Seq.sortByDescending (fun kv -> kv.Value) do
            let g =
                match goals.TryGetValue key with
                | true, c -> c
                | _ -> 0

            printfn "  %6.2f shots %5.2f goals  %s" (float count / float n) (float g / float n) key

    /// What happens to each open-play cross: who touches it first and how, and which restart, if any, follows before
    /// anyone controls it. Corners come mostly from crosses turned behind, so this is where a shortage shows.
    let crosses (shots: bool) (cfg: BalanceConfig) (n: int) (seedBase: uint64) =
        let outcomes = System.Collections.Generic.Dictionary<string, int>()
        let mutable total = 0
        let mutable attackersInBox = 0
        let mutable attackHeaders = 0
        let mutable attackDuelsWon = 0
        let mutable defendersInBox = 0
        let nearest = Array.zeroCreate<int> 6

        let add key =
            outcomes[key] <-
                match outcomes.TryGetValue key with
                | true, count -> count + 1
                | _ -> 1

        for seed in MatchCorpus.seeds seedBase n do
            let ctx = MatchCorpus.context cfg seed
            // The crossing side and the first touch, until a restart or a controlled possession settles the cross.
            let mutable open': (ClubSide * string) option = None

            let settle (rest: string) =
                match open' with
                | Some(_, touch) ->
                    add (sprintf "%s -> %s" touch rest)
                    open' <- None
                | None -> ()

            let touch (world: World) (player: FootballEngine.PlayerId) (how: string) =
                match open' with
                | Some(side, "untouched") ->
                    let who =
                        match MatchWorld.sideOfPlayer ctx player with
                        | ValueSome s when s = side -> "attacker"
                        | ValueSome _ when MatchWorld.slotIndex ctx (MatchWorld.oppOf side) player = 0 -> "keeper"
                        | ValueSome _ -> "defender"
                        | ValueNone -> "nobody"

                    // How fast the ball leaves the first touch: a keeper who kills a shot dead gathers it.
                    let v = world.State.Ball.Position

                    let off =
                        sqrt (float v.Vx * float v.Vx + float v.Vy * float v.Vy + float v.Vz * float v.Vz)

                    let pace =
                        if off < 4.0 then "dead"
                        elif off < 8.0 then "soft"
                        else "live"

                    open' <- Some(side, sprintf "%s %s %s" who how pace)
                | _ -> ()

            MatchCorpus.runObserved ctx seed (fun world events ->
                for event in events do
                    let start (striker: FootballEngine.PlayerId) =
                        settle "next strike"

                        match MatchWorld.sideOfPlayer ctx striker with
                        | ValueSome side ->
                            total <- total + 1
                            open' <- Some(side, "untouched")
                        | ValueNone -> ()

                    match event.Data with
                    | EventData.CrossAttempt(crosser, _, _) when not shots ->
                        start crosser

                        match MatchWorld.sideOfPlayer ctx crosser with
                        | ValueSome side ->
                            let goal = float (MatchMath.goalX side)

                            let inBox (frame: TeamFrame) =
                                MatchWorld.activeSlots frame
                                |> Array.filter (fun slot ->
                                    slot <> 0
                                    && abs (goal - float frame.PosX[slot]) <= float Pitch.PenaltyAreaDepth
                                    && abs (float frame.PosY[slot]) <= 20.16)
                                |> Array.length

                            attackersInBox <- attackersInBox + inBox (MatchWorld.team world side).Frame

                            defendersInBox <-
                                defendersInBox + inBox (MatchWorld.team world (MatchWorld.oppOf side)).Frame
                        | ValueNone -> ()
                    | EventData.FootContact(player, _, FootTouchKind.Kick StrikeKind.Shot, _, _, _) when shots ->
                        start player
                    | EventData.AerialDuel(winner, _) ->
                        match open' with
                        | Some(side, _) when MatchWorld.sideOfPlayer ctx winner = ValueSome side ->
                            attackDuelsWon <- attackDuelsWon + 1
                        | _ -> ()
                    | EventData.FootContact(player, _, kind, _, _, _) ->
                        match open', kind with
                        | Some(side, "untouched"), FootTouchKind.Kick StrikeKind.Header when
                            MatchWorld.sideOfPlayer ctx player = ValueSome side
                            ->
                            attackHeaders <- attackHeaders + 1
                            let bx = float world.State.Ball.Position.X
                            let by = float world.State.Ball.Position.Y
                            let opp = (MatchWorld.team world (MatchWorld.oppOf side)).Frame

                            let d =
                                MatchWorld.activeSlots opp
                                |> Array.filter (fun s -> s <> 0)
                                |> Array.map (fun s ->
                                    let dx = float opp.PosX[s] - bx
                                    let dy = float opp.PosY[s] - by
                                    sqrt (dx * dx + dy * dy))
                                |> Array.fold min 99.0

                            let bin = min 5 (int d)
                            nearest[bin] <- nearest[bin] + 1
                        | _ -> ()

                        touch world player (sprintf "%A" kind)
                    | EventData.PhysicalContact record when record.BallTouched ->
                        let rv =
                            sqrt (
                                float record.RelativeVelocityX * float record.RelativeVelocityX
                                + float record.RelativeVelocityY * float record.RelativeVelocityY
                                + float record.RelativeVelocityZ * float record.RelativeVelocityZ
                            )

                        let arriving =
                            if rv < 12.0 then "in<12"
                            elif rv < 20.0 then "in12-20"
                            else "in20+"

                        touch world record.Actor (sprintf "body %A %A %s" record.ActionKind record.SurfaceA arriving)
                    | EventData.Save(gk, _) -> touch world gk "save"
                    | EventData.Goal _ -> settle "goal"
                    | EventData.SetPiece(kind, side)
                    | EventData.SetPieceAt(kind, side, _, _) ->
                        match open' with
                        | Some(crossing, _) ->
                            settle (sprintf "%A for %s" kind (if side = crossing then "attack" else "defence"))
                        | None -> ()
                    | _ -> ()

                match open', world.State.Ball.Control with
                | Some(_, touched), BallControl.Controlled(_, _) when touched <> "untouched" -> settle "controlled"
                | _ -> ())
            |> ignore

        printfn
            "%d matches: %.1f open-play %s per match"
            n
            (float total / float n)
            (if shots then "shots" else "crosses")

        if not shots && total > 0 then
            printfn
                "  in the box as the cross is struck: %.1f attackers, %.1f outfield defenders; attackers' first headers %d, aerial duels they won %d"
                (float attackersInBox / float total)
                (float defendersInBox / float total)
                attackHeaders
                attackDuelsWon

            printfn "  nearest outfield defender to an attacker's first header, by metre: %A" nearest

        for KeyValue(key, count) in outcomes |> Seq.sortByDescending (fun kv -> kv.Value) do
            printfn "  %6.2f  %s" (float count / float n) key
