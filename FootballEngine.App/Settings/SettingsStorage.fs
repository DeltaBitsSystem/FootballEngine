namespace FootballEngine

open System
open System.IO
open FootballEngine.Settings

/// The preferences file of this computer.
module SettingsStorage =

    /// Preferences never stop the game from starting: a file that cannot be read gives the defaults.
    let load () : GlobalSettings =
        try
            let path = AppPaths.settingsFile ()

            if File.Exists path then
                File.ReadAllText path
                |> GlobalSettings.fromJson
                |> Result.defaultValue GlobalSettings.defaults
            else
                GlobalSettings.defaults
        with
        | :? IOException
        | :? UnauthorizedAccessException -> GlobalSettings.defaults

    let private writing = obj ()

    /// Written beside the file and renamed over it, so a crash leaves the old preferences or the new ones, never half.
    let save (settings: GlobalSettings) : unit =
        lock writing (fun () ->
            let path = AppPaths.settingsFile ()
            Directory.CreateDirectory(Path.GetDirectoryName path) |> ignore
            let partial = path + ".tmp"
            File.WriteAllText(partial, GlobalSettings.toJson settings)
            File.Move(partial, path, true))
