// Day-to-day entry point: one place for the commands a change goes through, so nobody has to remember which
// projects sit outside the solution or which FootballEngine.Lab command measures what.
//
//   dotnet fsi scripts/dev.fsx build              solution plus the separately built test and benchmark projects
//   dotnet fsi scripts/dev.fsx test               fast tier (edit loop)
//   dotnet fsi scripts/dev.fsx test --full        every suite: the gate
//   dotnet fsi scripts/dev.fsx format [--check]   Fantomas over the repository
//   dotnet fsi scripts/dev.fsx profile            one headless match, time and allocation per system
//   dotnet fsi scripts/dev.fsx perf               the profile held to perf/budget.txt: a regression fails here
//   dotnet fsi scripts/dev.fsx hash [n]           event hash over n tuning seeds: a pure refactor must not change it
//   dotnet fsi scripts/dev.fsx collective-audit   mirror collective intelligence scorecard
//   dotnet fsi scripts/dev.fsx philosophy-audit   tactical KPI fingerprint per Philosophy
//   dotnet fsi scripts/dev.fsx stat-audit         strength gap & single-attribute ablation battery
//   dotnet fsi scripts/dev.fsx play-film          render 10 fps MP4 & storyboard clips for one match
//   dotnet fsi scripts/dev.fsx play-scenarios     render 4 fixed 6s tactical micro-scenarios
//   dotnet fsi scripts/dev.fsx par '<lab args>' '<lab args>' ...
//                                                 several Lab commands at once, with a private copy of the build so the
//                                                 code can go on being edited; prints how each ended, keeps every log
//   dotnet fsi scripts/dev.fsx look home,squad [flags]
//                                                 builds the client, captures the pages in both languages at the smallest
//                                                 and the usual window, and joins each run in one sheet under
//                                                 artifacts/look; further flags go to the capture (--shots-days 60)
//   dotnet fsi scripts/dev.fsx package [runtime] [version]
//                                                 the single-file game a release ships, under artifacts/package; on
//                                                 Linux it also starts a career and plays a match with it, from
//                                                 an empty folder
//   dotnet fsi scripts/dev.fsx check              build, then the fast tier: before every commit
//   dotnet fsi scripts/dev.fsx builtins           reseal Content/Builtins and pack it into Data/Builtins

open System
open System.Diagnostics
open System.IO

let root = Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, ".."))

let runIn (directory: string) (file: string) (args: string list) =
  let info =
    ProcessStartInfo(file, WorkingDirectory = directory, UseShellExecute = false)

  args |> List.iter info.ArgumentList.Add
  printfn "> %s %s" file (String.concat " " args)
  use child = Process.Start info
  child.WaitForExit()
  child.ExitCode

let run = runIn root

let rec sequence steps =
  match steps with
  | [] -> 0
  | step :: rest ->
    match step () with
    | 0 -> sequence rest
    | code -> code

let build () =
  sequence
    [ for project in
        [ "FootballEngine.slnx"
          "FootballEngine.Client.Tests/FootballEngine.Client.Tests.fsproj"
          "FootballEngine.Benchmarks/FootballEngine.Benchmarks.fsproj" ] ->
        fun () -> run "dotnet" [ "build"; project; "-c"; "Release"; "--nologo" ] ]

let test full =
  run "dotnet" ([ "fsi"; "scripts/test.fsx" ] @ (if full then [] else [ "--fast" ]))

let lab args =
  sequence
    [ fun () -> run "dotnet" [ "build"; "FootballEngine.Lab"; "-c"; "Release"; "--nologo" ]
      fun () -> run "dotnet" ([ "FootballEngine.Lab/bin/Release/net11.0/FootballEngine.Lab.dll" ] @ args) ]

// Each command writes its own log under artifacts/lab, and only the lines that judge the run are printed.
let par (commands: string list) =
  match run "dotnet" [ "build"; "FootballEngine.Lab"; "-c"; "Release"; "--nologo"; "-v"; "q" ] with
  | 0 ->
    let logs =
      Path.Combine(root, "artifacts", "lab", DateTime.Now.ToString "yyyyMMdd-HHmmss")

    let bin = Path.Combine(logs, "bin")
    let built = Path.Combine(root, "FootballEngine.Lab", "bin", "Release", "net11.0")

    for file in Directory.EnumerateFiles(built, "*", SearchOption.AllDirectories) do
      let copy = Path.Combine(bin, Path.GetRelativePath(built, file))
      Directory.CreateDirectory(Path.GetDirectoryName copy) |> ignore
      File.Copy(file, copy)

    let start index (command: string) =
      async {
        let clock = Stopwatch.StartNew()

        // A measurement takes every core for minutes; at the lowest priority a build started meanwhile still gets its turn
        // (without it one took ten minutes instead of half of one).
        let launcher = if OperatingSystem.IsWindows() then "dotnet" else "nice"

        let info =
          ProcessStartInfo(
            launcher,
            WorkingDirectory = root,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
          )

        if launcher = "nice" then
          [ "-n"; "19"; "dotnet" ] |> List.iter info.ArgumentList.Add

        info.ArgumentList.Add(Path.Combine(bin, "FootballEngine.Lab.dll"))

        command.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        |> Array.iter info.ArgumentList.Add

        use child = Process.Start info
        let errors = child.StandardError.ReadToEndAsync()
        let! output = child.StandardOutput.ReadToEndAsync() |> Async.AwaitTask
        let! errors = errors |> Async.AwaitTask
        child.WaitForExit()
        let log = Path.Combine(logs, $"{index + 1}.log")
        File.WriteAllText(log, output + errors)
        let lines = (output + errors).TrimEnd().Split '\n'

        let judged =
          lines |> Array.filter (fun line -> line.Contains "FAIL" || line.Contains "PASS")

        let shown =
          if judged.Length > 0 then
            judged
          else
            lines |> Array.skip (max 0 (lines.Length - 5))

        lock logs (fun () ->
          printfn "\n%s: exit %d in %.0f s, %s" command child.ExitCode clock.Elapsed.TotalSeconds log
          shown |> Array.iter (printfn "  %s"))

        return child.ExitCode
      }

    let codes = commands |> List.mapi start |> Async.Parallel |> Async.RunSynchronously
    Directory.Delete(bin, true)
    Array.max codes
  | code -> code

// The built-in world is edited as mod workspaces in Content/Builtins; Data/Builtins holds only their packed output.
let builtins () =
  let workspaces =
    Directory.GetDirectories(Path.Combine(root, "Content", "Builtins"))
    |> Array.sort
    |> Array.toList

  run
    "dotnet"
    ([ "run"
       "--project"
       "Tools/ModCli"
       "-c"
       "Release"
       "--"
       "build"
       "Data/Builtins" ]
     @ workspaces)

// Pages are judged at 1280x720, where they break, and at 1920x1080, where they leave holes. A failed build ends the run:
// a capture of the old client looks exactly like a change that did nothing.
let look (pages: string) (flags: string list) =
  let client = "FootballEngine.Client/FootballEngine.Client.fsproj"
  let built = run "dotnet" [ "build"; client; "-c"; "Release"; "-v"; "q"; "--nologo" ]

  if built <> 0 then
    built
  else
    let dir =
      Path.Combine(root, "artifacts", "look", DateTime.Now.ToString "yyyyMMdd-HHmmss")

    // The capture never touches the player's own saves and settings.
    Environment.SetEnvironmentVariable("XDG_DATA_HOME", Path.Combine(dir, "data"))

    [ for lang, size in [ "es", "1280x720"; "en", "1920x1080" ] ->
        fun () ->
          let shots = Path.Combine(dir, $"{lang}-{size}")

          let captured =
            run
              "dotnet"
              ([ "run"; "--no-build"; "-c"; "Release"; "--project"; client; "--" ]
               @ [ "--shots"
                   shots
                   "--shots-pages"
                   pages
                   "--shots-lang"
                   lang
                   "--shots-size"
                   size ]
               @ flags)

          if captured <> 0 then
            captured
          else
            let images = Directory.GetFiles(shots, "*.png") |> Array.sort |> List.ofArray
            let sheet = Path.Combine(dir, $"{lang}-{size}.png")
            printfn "%s" sheet

            run
              "magick"
              ([ "montage" ]
               @ images
               @ [ "-tile"; "2x"; "-geometry"; "960x+4+4"; "-background"; "#555"; sheet ]) ]
    |> sequence

// The game as a player downloads it. A build in the repository finds its native libraries beside the packages it was
// built from, so only the package itself, started elsewhere and with no saves or settings, shows that nothing is missing.
let package (runtime: string) (version: string option) =
  let dir = Path.Combine(root, "artifacts", "package", $"FootballEngine-{runtime}")

  let published =
    run
      "dotnet"
      ([ "publish"; "FootballEngine.Client/FootballEngine.Client.fsproj" ]
       @ [ "-c"; "Release"; "-r"; runtime; "--self-contained"; "true"; "-o"; dir ]
       @ [ "--nologo"; "-v"; "q" ]
       @ [ for flag in
             [ "PublishSingleFile"
               "PublishReadyToRun"
               "IncludeNativeLibrariesForSelfExtract"
               "EnableCompressionInSingleFile" ] -> $"-p:{flag}=true" ]
       @ [ match version with
           | Some version -> $"-p:VersionPrefix={version}"
           | None -> () ])

  // Only on Linux does the data folder follow a variable; elsewhere the trial career would land among the player's own.
  if
    published <> 0
    || not (OperatingSystem.IsLinux())
    || runtime <> Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier
  then
    published
  else
    let elsewhere = Directory.CreateTempSubdirectory("footballengine-package-").FullName
    Environment.SetEnvironmentVariable("XDG_DATA_HOME", Path.Combine(elsewhere, "data"))

    let game = Path.Combine(dir, "FootballEngine.Client")

    sequence
      [ for smoke in [ "start"; "live" ] ->
          fun () -> runIn elsewhere game [ $"--smoke-{smoke}"; Path.Combine(elsewhere, smoke) ] ]

let usage () =
  eprintfn
    "usage: dotnet fsi scripts/dev.fsx build | test [--full] | format [--check] | profile | perf | hash [n] | par '<lab args>' ... | look <pages> [flags] | package [runtime] [version] | check | builtins"

  2

let code =
  match fsi.CommandLineArgs |> Array.skip 1 |> Array.toList with
  | [ "build" ] -> build ()
  | [ "test" ] -> test false
  | [ "test"; "--full" ] -> test true
  | [ "format" ] -> run "dotnet" [ "fantomas"; "." ]
  | [ "format"; "--check" ] -> run "dotnet" [ "fantomas"; "."; "--check" ]
  | [ "profile" ] -> lab [ "profile" ]
  | [ "perf" ] -> lab [ "profile"; "--gate"; "perf/budget.txt" ]
  | [ "hash" ] -> lab [ "hash"; "4" ]
  | [ "hash"; n ] -> lab [ "hash"; n ]
  | [ "collective-audit" ] -> lab [ "collective-audit"; "4"; "--mirror" ]
  | [ "philosophy-audit" ] -> lab [ "philosophy-audit"; "2" ]
  | [ "stat-audit" ] -> lab [ "stat-audit"; "2" ]
  | [ "play-film" ] -> lab [ "play-film"; "42"; "--mirror" ]
  | [ "play-scenarios" ] -> lab [ "play-scenarios" ]
  | "par" :: (_ :: _ as commands) -> par commands
  | "look" :: pages :: flags -> look pages flags
  | [ "package" ] -> package Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier None
  | [ "package"; runtime ] -> package runtime None
  | [ "package"; runtime; version ] -> package runtime (Some version)
  | [ "check" ] -> sequence [ build; fun () -> test false ]
  | [ "builtins" ] -> builtins ()
  | _ -> usage ()

exit code
