namespace FootballEngine

open System
open System.IO

/// Where this computer keeps the player's files.
module AppPaths =

    /// Asked for with Create: without it .NET answers an empty path when the folder does not exist yet, and careers
    /// would be written to whatever folder the game was launched from.
    let private userData () : string =
        Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.Create
        )

    let settingsFile () : string =
        Path.Combine(userData (), "football_engine_settings.json")

    let mutable private demoDirectory: string option = None

    /// The demo career saves like any other and would take the player's first slot, so a run that starts with it keeps
    /// its files in a temporary folder. Called once, before anything is saved.
    let keepDemoApart () =
        demoDirectory <- Some(Directory.CreateTempSubdirectory("football-engine-demo-").FullName)

    /// Careers, drafts and diagnostics.
    let gameDirectory () : string =
        demoDirectory
        |> Option.defaultWith (fun () -> Path.Combine(userData (), "FootballEngine"))
