module FootballEngine.Client.Tests.SaveShapeTests

open System
open System.Collections.Generic
open System.Security.Cryptography
open System.Text
open Expecto
open Microsoft.FSharp.Reflection
open FootballEngine.Database
open FootballEngine.Domain

/// Every record and union a career is made of, one line each, with its fields and their types.
let private linesOf (root: Type) : string list =
    let seen = HashSet<Type>()
    let lines = SortedSet<string>(StringComparer.Ordinal)

    let rec name (t: Type) =
        if t.IsGenericType then
            let arguments = t.GetGenericArguments() |> Array.map name |> String.concat ","
            $"{t.Namespace}.{t.Name}<{arguments}>"
        else
            t.FullName

    let rec visit (t: Type) =
        if seen.Add t then
            if t.IsArray then
                visit (t.GetElementType())

            if t.IsGenericType then
                t.GetGenericArguments() |> Array.iter visit

            // Only the game's own types can change under a save; the library's are fixed by the runtime.
            if t.FullName.StartsWith "FootballEngine" then
                let describe owner (fields: Reflection.PropertyInfo[]) =
                    let inside =
                        fields
                        |> Array.map (fun f -> $"{f.Name}:{name f.PropertyType}")
                        |> String.concat ";"

                    lines.Add $"{owner}({inside})" |> ignore
                    fields |> Array.iter (fun f -> visit f.PropertyType)

                if FSharpType.IsRecord t then
                    describe t.FullName (FSharpType.GetRecordFields t)
                elif FSharpType.IsUnion t then
                    for case in FSharpType.GetUnionCases t do
                        describe $"{t.FullName}.{case.Name}" (case.GetFields())
                elif t.IsEnum then
                    let cases = Enum.GetNames t |> String.concat ";"
                    lines.Add $"{t.FullName}({cases})" |> ignore

    visit root
    List.ofSeq lines

let private codeOf (lines: string list) : string =
    lines
    |> String.concat "\n"
    |> Encoding.UTF8.GetBytes
    |> SHA256.HashData
    |> Convert.ToHexString
    |> fun code -> code.Substring(0, 16)

let tests =
    testList
        "Save shape"
        [ testCase "a career's stored shape does not change without a new save schema"
          <| fun _ ->
              // When this fails, raise SaveFormat.CurrentSchema and write both new values here in the same commit.
              let known = 36, "1C88FFDC36B503B2"

              Expect.equal
                  (SaveFormat.CurrentSchema, codeOf (linesOf typeof<GameState>))
                  known
                  "schema and shape move together"

          testCase "the shape reaches a field deep inside a career, and losing it is another shape"
          <| fun _ ->
              let lines = linesOf typeof<GameState>
              let field = ";Refusals:System.Int32"

              let without =
                  lines
                  |> List.map (fun line ->
                      if line.Contains ".Negotiation(" then
                          line.Replace(field, "")
                      else
                          line)

              Expect.notEqual without lines "a negotiation is reached through the career's map"
              Expect.notEqual (codeOf without) (codeOf lines) "and its field counts" ]
