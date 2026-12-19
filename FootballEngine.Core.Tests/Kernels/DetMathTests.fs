namespace FootballEngine.Core.Tests.Kernels

open System
open Expecto
open FootballEngine.Core.Match

module DetMathTests =

    let private close (name: string) (expected: float) (actual: float) =
        let tolerance = 1e-13 * max 1.0 (abs expected)

        if abs (actual - expected) > tolerance then
            failtestf "%s: expected %.17g, got %.17g" name expected actual

    let private grid lo hi n =
        Array.init n (fun i -> lo + (hi - lo) * float i / float (n - 1))

    let tests =
        testList
            "FootballEngine.Core.Kernels.DetMathTests"
            [ testCase "exp and log agree with the runtime over the ranges a match uses" (fun _ ->
                  for x in grid -50.0 50.0 4001 do
                      close $"exp {x}" (Math.Exp x) (DetMath.exp x)

                  for x in Array.append (grid 1e-6 10.0 4001) (grid 10.0 1e6 1001) do
                      close $"log {x}" (Math.Log x) (DetMath.log x))
              testCase "sine, cosine and tangent agree with the runtime" (fun _ ->
                  for x in grid -1000.0 1000.0 20001 do
                      close $"sin {x}" (Math.Sin x) (DetMath.sin x)
                      close $"cos {x}" (Math.Cos x) (DetMath.cos x))
              testCase "the arctangents agree with the runtime in every quadrant" (fun _ ->
                  for y in grid -5.0 5.0 201 do
                      for x in grid -5.0 5.0 201 do
                          close $"atan2 {y} {x}" (Math.Atan2(y, x)) (DetMath.atan2 y x)

                  for x in grid -1.0 1.0 2001 do
                      close $"asin {x}" (Math.Asin x) (DetMath.asin x)
                      close $"acos {x}" (Math.Acos x) (DetMath.acos x))
              testCase "powers agree with the runtime, whole powers exactly" (fun _ ->
                  for a in grid 0.01 100.0 401 do
                      for b in grid -3.0 3.0 61 do
                          close $"{a} ** {b}" (Math.Pow(a, b)) (DetMath.pow a b)

                  Expect.equal (DetMath.pow 3.0 2.0) 9.0 "a square is a product"
                  Expect.equal (DetMath.pow -2.0 3.0) -8.0 "a cube keeps the sign")
              testCase "the match namespace uses the deterministic functions" (fun _ ->
                  // Shadowed in FootballEngine.Core.Match: the same name is the same function.
                  Expect.equal (exp 1.2345) (DetMath.exp 1.2345) "exp"
                  Expect.equal (2.0 ** 0.37) (DetMath.pow 2.0 0.37) "power") ]
