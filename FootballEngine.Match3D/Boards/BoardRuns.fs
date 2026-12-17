namespace FootballEngine.Client.Match3D

open System.Numerics

/// Which content stream a kit screen shows; the number is authored per screen in kit.json.
type BoardChannel =
    | Perimeter = 0
    | Fascia = 1
    | Scoreboard = 2

/// One placed screen in layout space: its ends as someone on the pitch sees them, and its length in metres.
[<Struct>]
type BoardSegment =
    { Left: Vector3
      Right: Vector3
      Length: float32 }

/// Where a screen sits on its LED run.
[<Struct>]
type BoardPlacement = { Start: float32; RunLength: float32 }

/// Screens laid end to end form one LED run, whatever the shape of the ground. Content position is arc length along
/// that run, so a creative crosses cabinet joints and follows curved fascias without stretching.
module BoardRuns =
    // Layout positions round to a millimetre and yaws to 0.01 degree, which is 2 mm at the end of a 12 m fascia.
    let private joinTolerance = 0.05f

    /// Where each segment's left end sits on its run and how long that run is, in input order. An open run starts at its left
    /// end; a closed ring starts at its first segment in input order, which puts its one cut on a module joint.
    let place (segments: BoardSegment[]) : BoardPlacement[] =
        let follower =
            segments
            |> Array.map (fun segment ->
                segments
                |> Array.tryFindIndex (fun next ->
                    Vector3.DistanceSquared(segment.Right, next.Left) < joinTolerance * joinTolerance))

        let preceded = Array.zeroCreate<bool> segments.Length

        for next in follower do
            next |> Option.iter (fun index -> preceded[index] <- true)

        let result = Array.zeroCreate<BoardPlacement> segments.Length
        let visited = Array.zeroCreate<bool> segments.Length

        let walk first =
            let mutable at = Some first
            let mutable travelled = 0.0f
            let members = ResizeArray<int>()

            while at |> Option.exists (fun index -> not visited[index]) do
                let index = at.Value
                visited[index] <- true
                result[index] <- { Start = travelled; RunLength = 0.0f }
                members.Add index
                travelled <- travelled + segments[index].Length
                at <- follower[index]

            for index in members do
                result[index] <-
                    { result[index] with
                        RunLength = travelled }

        for index in 0 .. segments.Length - 1 do
            if not preceded[index] then
                walk index

        // Whatever is left has no open end: closed rings.
        for index in 0 .. segments.Length - 1 do
            if not visited[index] then
                walk index

        result

    // A run a hair short of one more creative loses at most this share of the creative's empty margins.
    let private fitTolerance = 0.02f

    /// Every run carries whole panels: each holds one creative at true proportions, centred, and its ground fills
    /// what is left over. No wordmark is cut where a run ends or a ring closes.
    let panelLength (runLength: float32) (creativeLength: float32) =
        runLength / max 1.0f (floor (runLength / creativeLength + fitTolerance))
