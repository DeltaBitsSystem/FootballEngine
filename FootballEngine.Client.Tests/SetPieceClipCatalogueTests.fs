module FootballEngine.Client.Tests.SetPieceClipCatalogueTests

open Expecto
open FootballEngine
open FootballEngine.Core.Match
open Microsoft.FSharp.Reflection

/// Every restart the engine can award has a clip, and the free kick has one per play, since a direct shot, a cross and
/// a short pass are three different pictures. Read from the union cases, so a new kind or play fails here until it
/// gets a clip name.
let tests =
    testList
        "FootballEngine.Client.SetPieceClipCatalogue"
        [ testCase "every restart kind and every free-kick play has a set-piece clip" (fun _ ->
              let expected kind =
                  match kind with
                  | "KickOff" -> [ "kick-off" ]
                  | "ThrowIn" -> [ "throw-in" ]
                  | "Corner" -> [ "corner" ]
                  | "GoalKick" -> [ "goal-kick" ]
                  | "FreeKick" -> []
                  | "Penalty" -> [ "penalty" ]
                  | "IndirectFreeKick" -> [ "indirect-free-kick" ]
                  | "DroppedBall" -> [ "dropped-ball" ]
                  | other -> failtestf "restart kind %s has no clip name" other

              let kinds =
                  FSharpType.GetUnionCases typeof<SetPieceKind>
                  |> Array.toList
                  |> List.collect (fun case -> expected case.Name)

              let plays =
                  FSharpType.GetUnionCases typeof<SetPieceTakers.FreeKickPlay>
                  |> Array.toList
                  |> List.map (fun case -> "free-kick-" + case.Name.ToLowerInvariant())

              for name in kinds @ plays @ [ "shootout" ] do
                  Expect.contains Shots.setPieceKinds name $"{name} is recorded")

          testCase "the clip catalogue names each set piece once" (fun _ ->
              Expect.equal (List.distinct Shots.setPieceKinds) Shots.setPieceKinds "no clip name is recorded twice") ]
