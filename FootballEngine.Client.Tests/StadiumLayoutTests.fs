module FootballEngine.Client.Tests.StadiumLayoutTests

open System
open System.Numerics
open Expecto
open FootballEngine.Domain
open FootballEngine.Client.Match3D

// The rules a real ground is built by, checked on what the generator raises for many clubs of every size.

let private plans =
    [ for seed in 1..40 do
          for seats in [ 5000; 18000; 40000; 200000 ] do
              Stadium.forCapacity seed seats ]

let private stands =
    lazy
        [ for plan in plans do
              for stand in StadiumLayout.standsOf plan do
                  plan, stand ]

/// Height of a seated eye above the pitch, and its distance from the touchline, row by row.
let private eyes (tier: StadiumLayout.Tier) =
    [| for row in 0 .. tier.Rows - 1 ->
           7.5 + tier.FrontOffset + float row * tier.RowDepth, tier.BaseHeight + float row * tier.Riser + 1.2 |]

let tests =
    testList
        "Stadium layout"
        [ testCase "goal posts stand exactly on the painted goal line" (fun _ ->
              let goals =
                  (StadiumLayout.generate (Stadium.forCapacity 7 40000)).Pieces
                  |> List.filter (fun piece -> piece.Piece = "goal")

              Expect.hasLength goals 2 "one goal at each end"

              for goal in goals do
                  // The deepest point of a stroke is its centre, half a line width from either edge.
                  Expect.floatClose
                      Accuracy.medium
                      (float (PitchMarkings.signedDistance (Vector2(float32 goal.X, 3.72f))))
                      (-0.5 * float PitchMarkings.lineWidth)
                      "the post's centre is the line's centre")
          testCase "every row sees the touchline over the heads in front, or the stand is as steep as stairs may be"
          <| fun _ ->
              for plan, stand in stands.Value do
                  for tier in stand.Tiers do
                      let rake = Math.Atan2(tier.Riser, tier.RowDepth) * 180.0 / Math.PI
                      Expect.isLessThan rake 34.1 $"{plan}: stairs too steep"

                      if rake < 33.5 then
                          for (nearX, nearZ), (farX, farZ) in Array.pairwise (eyes tier) do
                              // Where the line from the far eye to the touchline passes the head in front.
                              let passes = farZ * nearX / farX
                              Expect.isGreaterThan (passes - nearZ) 0.059 $"{plan} {stand.Side}: a head hides the line"
          testCase "nobody stands up into the tier above"
          <| fun _ ->
              for plan, stand in stands.Value do
                  for lower, upper in List.pairwise stand.Tiers do
                      for row in 0 .. lower.Rows - 1 do
                          let offset = lower.FrontOffset + float (row + 1) * lower.RowDepth

                          if offset > upper.FrontOffset then
                              let tread = lower.BaseHeight + float row * lower.Riser

                              Expect.isGreaterThan
                                  (upper.Soffit offset - tread)
                                  2.2
                                  $"{plan} {stand.Side} row {row} has no headroom"
          testCase "a closed corner continues the rows of its lower neighbour"
          <| fun _ ->
              for plan in plans |> List.filter _.CornersClosed do
                  let all = StadiumLayout.standsOf plan

                  let tiers side =
                      (all |> List.find (fun stand -> stand.Side = side)).Tiers

                  for corner, a, b in
                      [ "corner_se", "south", "east"
                        "corner_ne", "east", "north"
                        "corner_nw", "north", "west"
                        "corner_sw", "west", "south" ] do
                      let lower = [ tiers a; tiers b ] |> List.minBy (List.sumBy _.Rows)
                      Expect.equal (tiers corner) lower $"{plan} {corner}"
          testCase "a roof covers the first row and clears the last"
          <| fun _ ->
              for plan, stand in stands.Value |> List.filter (fun (_, stand) -> stand.Roofed) do
                  let last = List.last stand.Tiers

                  Expect.isGreaterThan
                      (StadiumLayout.roofHeight stand last.BackOffset - last.TopHeight)
                      2.5
                      $"{plan} {stand.Side}: the last row touches the roof"
          testCase "the seats a club is sold are the seats its ground shows"
          <| fun _ ->
              for plan in plans |> List.filter (fun plan -> plan.DesignSeed <= 10) do
                  let sold = float (Stadium.capacity plan)
                  let shown = float (StadiumLayout.generate plan).Capacity
                  Expect.isLessThan (abs (sold - shown) / shown) 0.03 $"{plan}: sold {sold}, shown {shown}"
          testCase "forty clubs do not share a handful of grounds"
          <| fun _ ->
              let looks =
                  [ for seed in 1..40 ->
                        let design = StadiumDesign.ofSeed seed
                        design.Envelope, design.Roof, design.Steel, design.Masonry, Stadium.section seed ]

              Expect.hasLength (List.distinct looks) 40 "no two alike"

              let fronts =
                  [ for seed in 1..40 -> Stadium.envelope seed ]
                  |> List.countBy (fun front -> front)

              Expect.hasLength fronts 6 "every kind of front is in use"
              Expect.isLessThan (fronts |> List.map snd |> List.max) 16 "no front dominates" ]
