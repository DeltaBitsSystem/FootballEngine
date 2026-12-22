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

    /// Careers, drafts and diagnostics.
    let gameDirectory () : string =
        Path.Combine(userData (), "FootballEngine")
