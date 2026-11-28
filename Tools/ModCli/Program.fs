namespace FootballEngine.ModCli

open System
open FootballEngine.Data

module Program =
    let private usage () =
        Console.Error.WriteLine(
            "Usage: ModCli validate <workspace> | seal <workspace> | build <output-dir> <workspace>... | pack <workspace> <output.femod> | inspect <package.femod>"
        )

        2

    let private printDiagnostics (error: ModError) =
        for item in error.Diagnostics do
            let location =
                [ item.RelativePath; item.JsonPath; item.EntityId ]
                |> List.choose id
                |> String.concat ""

            Console.Error.WriteLine($"{item.Code} {location}: {item.Message} Action: {item.SuggestedAction}")

    let private runResult onSuccess result =
        match result with
        | Ok value ->
            onSuccess value
            0
        | Error error ->
            printDiagnostics error
            1

    [<EntryPoint>]
    let main argv =
        match argv with
        | [| "validate"; workspace |] ->
            ModWorkspace.loadPackage workspace
            |> runResult (fun selection ->
                printfn "%s@%s" selection.Package.Manifest.ModId selection.Package.Manifest.Version)
        | [| "seal"; workspace |] ->
            ModPackageFile.sealWorkspace workspace
            |> runResult (fun () -> printfn "Sealed %s" workspace)
        // Seals and packs each workspace as <output-dir>/<modId>-<version>.femod, the name the built-in loader expects.
        | args when args.Length >= 3 && args[0] = "build" ->
            let outputDir = args[1]
            IO.Directory.CreateDirectory outputDir |> ignore

            args[2..]
            |> Array.map (fun workspace ->
                ModPackageFile.sealWorkspace workspace
                |> Result.bind (fun () -> ModWorkspace.loadPackage workspace)
                |> Result.bind (fun selection ->
                    let manifest = selection.Package.Manifest

                    let output =
                        IO.Path.Combine(outputDir, $"{manifest.ModId}-{manifest.Version}.femod")

                    ModPackageFile.packWorkspace workspace output |> Result.map (fun () -> output))
                |> runResult (printfn "Built %s"))
            |> Array.max
        | [| "pack"; workspace; output |] ->
            ModPackageFile.packWorkspace workspace output
            |> runResult (fun () -> printfn "Packed %s" output)
        | [| "inspect"; packagePath |] ->
            ModPackageFile.loadFemod packagePath
            |> runResult (fun selection ->
                printfn "%s@%s" selection.Package.Manifest.ModId selection.Package.Manifest.Version
                printfn "Package hash: %s" selection.Package.PackageSha256
                printfn "Sports content: %d" selection.Package.SportsContent.Count
                printfn "Translations: %d" selection.Package.Translations.Count
                printfn "Assets: %d" selection.Package.Assets.Count)
        | _ -> usage ()
