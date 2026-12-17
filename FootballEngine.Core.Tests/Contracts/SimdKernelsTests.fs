module FootballEngine.Core.Tests.Contracts.SimdKernelsTests

open System
open Expecto
open FootballEngine.Core.Match

let simdKernelTests =
    testList
        "SimdKernels"
        [ testCase "markPairMasks32 matches scalar broad-phase across 22 players" (fun _ ->
              let rng = Random(12345)
              let count = 22
              let padded = 24
              let xs = Array.create padded 1e9f
              let ys = Array.create padded 1e9f
              let reaches = Array.zeroCreate padded
              let actual = Array.zeroCreate<uint64> count

              for i = 0 to count - 1 do
                  xs[i] <- float32 (rng.NextDouble() * 105.0 - 52.5)
                  ys[i] <- float32 (rng.NextDouble() * 68.0 - 34.0)
                  reaches[i] <- float32 (1.0 + rng.NextDouble() * 3.0)

              let margin = 0.051f
              SimdKernels.markPairMasks32 count margin xs ys reaches actual

              for a = 0 to count - 1 do
                  let mutable expected = 0UL

                  for b = a + 1 to count - 1 do
                      let dx = xs[b] - xs[a]
                      let dy = ys[b] - ys[a]
                      let bound = reaches[a] + margin + reaches[b]

                      if dx * dx + dy * dy <= bound * bound then
                          expected <- expected ||| (1UL <<< b)

                  Expect.equal actual[a] expected $"pair mask mismatch at {a}")

          testCase "minDistSq32 matches scalar with and without exclusion" (fun _ ->
              let rng = Random(999)
              let count = 11
              let xs = Array.create 16 1e9f
              let ys = Array.create 16 1e9f

              for i = 0 to count - 1 do
                  xs[i] <- float32 (rng.NextDouble() * 100.0 - 50.0)
                  ys[i] <- float32 (rng.NextDouble() * 60.0 - 30.0)

              for ex in [ -1; 0; 5; 10 ] do
                  let px = float32 (rng.NextDouble() * 100.0 - 50.0)
                  let py = float32 (rng.NextDouble() * 60.0 - 30.0)
                  let actual = SimdKernels.minDistSq32 count xs ys ex px py
                  let mutable expected = Single.MaxValue

                  for i = 0 to count - 1 do
                      if i <> ex then
                          let dx = px - xs[i]
                          let dy = py - ys[i]
                          expected <- min expected (dx * dx + dy * dy)

                  Expect.floatClose Accuracy.high (float actual) (float expected) $"minDistSq32 mismatch ex={ex}")

          testCase "countWithinRadii32 matches scalar across 11 opponents" (fun _ ->
              let rng = Random(4242)
              let count = 11
              let xs = Array.create 16 1e9f
              let ys = Array.create 16 1e9f

              for i = 0 to count - 1 do
                  xs[i] <- float32 (rng.NextDouble() * 60.0 - 30.0)
                  ys[i] <- float32 (rng.NextDouble() * 40.0 - 20.0)

              let px, py = 3.5f, -2.0f
              let r1, r2, r3 = 400.0f, 49.0f, 12.25f

              let struct (any1, c2, c3) =
                  SimdKernels.countWithinRadii32 count xs ys px py r1 r2 r3

              let mutable exp1 = false
              let mutable exp2 = 0
              let mutable exp3 = 0

              for i = 0 to count - 1 do
                  let dx = xs[i] - px
                  let dy = ys[i] - py
                  let d2 = dx * dx + dy * dy

                  if d2 <= r1 then
                      exp1 <- true

                  if d2 <= r2 then
                      exp2 <- exp2 + 1

                  if d2 <= r3 then
                      exp3 <- exp3 + 1

              Expect.equal any1 exp1 "any1"
              Expect.equal c2 exp2 "c2"
              Expect.equal c3 exp3 "c3") ]
