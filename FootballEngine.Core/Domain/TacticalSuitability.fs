namespace FootballEngine.Domain

open FootballEngine

/// Role suitability: how natural a position is for a player, 0..5 stars from
/// real attributes. One function feeds the selection table, Quick Pick and
/// advice, so the three can never disagree. Weights sum to 1 per position.
module TacticalSuitability =

    let private w (weight: float) (value: int) : float = weight * float value

    let private rating (p: Player) (pos: Position) : float =
        let ph = p.Physical
        let te = p.Technical
        let me = p.Mental
        let gk = p.Goalkeeping

        match pos with
        | GK ->
            w 0.25 gk.Reflexes
            + w 0.20 gk.Handling
            + w 0.15 gk.OneOnOne
            + w 0.10 me.Positioning
            + w 0.10 me.Composure
            + w 0.10 gk.Kicking
            + w 0.10 gk.AerialReach
        | DC ->
            w 0.20 te.Marking
            + w 0.20 te.Tackling
            + w 0.15 ph.Strength
            + w 0.15 te.Heading
            + w 0.15 me.Positioning
            + w 0.05 ph.Pace
            + w 0.10 me.Composure
        | DL
        | DR ->
            w 0.15 ph.Pace
            + w 0.15 te.Tackling
            + w 0.15 te.Marking
            + w 0.15 te.Crossing
            + w 0.15 ph.Stamina
            + w 0.10 me.Positioning
            + w 0.05 te.Dribbling
            + w 0.10 me.Composure
        | WBL
        | WBR ->
            w 0.20 ph.Stamina
            + w 0.15 ph.Pace
            + w 0.15 te.Crossing
            + w 0.10 te.Tackling
            + w 0.10 te.Marking
            + w 0.10 te.Dribbling
            + w 0.10 me.Positioning
            + w 0.10 me.WorkRate
        | DM ->
            w 0.20 me.Positioning
            + w 0.15 te.Tackling
            + w 0.10 te.Marking
            + w 0.15 te.Passing
            + w 0.10 ph.Strength
            + w 0.10 me.Vision
            + w 0.10 me.WorkRate
            + w 0.10 me.Composure
        | MC ->
            w 0.20 te.Passing
            + w 0.15 me.Vision
            + w 0.10 te.BallControl
            + w 0.10 me.WorkRate
            + w 0.10 me.Positioning
            + w 0.10 te.Tackling
            + w 0.10 ph.Stamina
            + w 0.05 me.Composure
            + w 0.10 te.Dribbling
        | MR
        | ML ->
            w 0.15 ph.Pace
            + w 0.20 te.Crossing
            + w 0.15 te.Dribbling
            + w 0.10 te.Passing
            + w 0.15 ph.Stamina
            + w 0.10 te.BallControl
            + w 0.05 me.WorkRate
            + w 0.10 me.Positioning
        | AMC ->
            w 0.20 te.Passing
            + w 0.20 me.Vision
            + w 0.15 te.Dribbling
            + w 0.15 te.Finishing
            + w 0.10 te.BallControl
            + w 0.10 me.Composure
            + w 0.10 ph.Agility
        | AML
        | AMR ->
            w 0.20 ph.Pace
            + w 0.20 te.Dribbling
            + w 0.15 te.Finishing
            + w 0.10 te.Crossing
            + w 0.10 te.Passing
            + w 0.10 te.BallControl
            + w 0.10 ph.Agility
            + w 0.05 me.Composure
        | ST ->
            w 0.25 te.Finishing
            + w 0.15 ph.Pace
            + w 0.10 ph.Strength
            + w 0.10 te.Heading
            + w 0.10 te.BallControl
            + w 0.10 me.Composure
            + w 0.10 me.Positioning
            + w 0.10 te.LongShots

    /// Where a position sits on the pitch: depth from his own goal and lane, left negative.
    let private place (pos: Position) =
        match pos with
        | GK -> struct (0.0, 0.0)
        | DC -> struct (1.0, 0.0)
        | DL -> struct (1.0, -1.0)
        | DR -> struct (1.0, 1.0)
        | WBL -> struct (1.5, -1.0)
        | WBR -> struct (1.5, 1.0)
        | DM -> struct (2.0, 0.0)
        | MC -> struct (3.0, 0.0)
        | ML -> struct (3.0, -1.0)
        | MR -> struct (3.0, 1.0)
        | AMC -> struct (4.0, 0.0)
        | AML -> struct (4.0, -1.0)
        | AMR -> struct (4.0, 1.0)
        | ST -> struct (5.0, 0.0)

    /// How at home a man whose position is `natural` is in `role`, 0..1: whole in his own position, less the
    /// further the role sits from it, and nothing across the line between goal and outfield.
    let familiarity (natural: Position) (role: Position) : float =
        if natural = role then
            1.0
        elif natural = GK || role = GK then
            0.0
        else
            let struct (depth, lane) = place natural
            let struct (roleDepth, roleLane) = place role
            let distance = abs (depth - roleDepth) + 0.75 * abs (lane - roleLane)
            max 0.15 (1.0 - 0.3 * distance)

    /// 0..5 stars: his attributes for the role, discounted by how far it is from his own position.
    let stars (p: Player) (pos: Position) : float =
        rating p pos / 20.0 * 5.0 * familiarity p.Position pos

    let private score (p: Player) (pos: Position) : float =
        stars p pos * (0.7 + 0.3 * float p.Fitness.MatchFitness / 100.0)

    /// Pairs rows with columns so the summed value is the largest (Hungarian method). Every row of the smaller side
    /// is paired; returns for each row its column, or -1. Deterministic: ties keep the earlier column.
    let private maximise (rows: int) (columns: int) (value: int -> int -> float) : int[] =
        let transposed = rows > columns
        let n = if transposed then columns else rows
        let m = if transposed then rows else columns

        let cost i j =
            -(if transposed then value j i else value i j)

        let u = Array.zeroCreate<float> (n + 1)
        let v = Array.zeroCreate<float> (m + 1)
        let owner = Array.zeroCreate<int> (m + 1)
        let way = Array.zeroCreate<int> (m + 1)

        for i in 1..n do
            owner[0] <- i
            let mutable j0 = 0
            let minv = Array.create (m + 1) infinity
            let used = Array.zeroCreate<bool> (m + 1)

            while owner[j0] <> 0 do
                used[j0] <- true
                let i0 = owner[j0]
                let mutable delta = infinity
                let mutable j1 = 0

                for j in 1..m do
                    if not used[j] then
                        let current = cost (i0 - 1) (j - 1) - u[i0] - v[j]

                        if current < minv[j] then
                            minv[j] <- current
                            way[j] <- j0

                        if minv[j] < delta then
                            delta <- minv[j]
                            j1 <- j

                for j in 0..m do
                    if used[j] then
                        u[owner[j]] <- u[owner[j]] + delta
                        v[j] <- v[j] - delta
                    else
                        minv[j] <- minv[j] - delta

                j0 <- j1

            while j0 <> 0 do
                let j1 = way[j0]
                owner[j0] <- owner[j1]
                j0 <- j1

        let result = Array.create rows -1

        for j in 1..m do
            if owner[j] <> 0 then
                if transposed then
                    result[j - 1] <- owner[j] - 1
                else
                    result[owner[j] - 1] <- j - 1

        result

    /// The XI that rates highest as a whole: each slot paired with one player so the summed `score` is the largest,
    /// rather than each slot in turn taking the best man left. Fewer players than slots fill what they can.
    let bestAssignment
        (score: Player -> Position -> float)
        (slots: LineupSlot list)
        (players: Player list)
        : (LineupSlot * Player) list =
        let slotArray = List.toArray slots
        let playerArray = List.toArray players

        let picks =
            maximise slotArray.Length playerArray.Length (fun s p -> score playerArray[p] slotArray[s].Role)

        [ for s in 0 .. slotArray.Length - 1 do
              if picks[s] >= 0 then
                  yield slotArray[s], playerArray[picks[s]] ]

    /// Best XI for the given slots by suitability blended with sharpness, chosen as a whole.
    let quickPick (slots: LineupSlot list) (players: Player list) : Map<int, PlayerId> =
        bestAssignment score slots players
        |> List.map (fun (slot, p) -> slot.Index, p.Id)
        |> Map.ofList
