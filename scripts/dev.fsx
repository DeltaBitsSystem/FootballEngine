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
//   dotnet fsi scripts/dev.fsx check              build, then the fast tier: before every commit
//   dotnet fsi scripts/dev.fsx builtins           reseal Content/Builtins and pack it into Data/Builtins

open System
open System.Diagnostics
open System.IO

let root = Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, ".."))

let run (file: string) (args: string list) =
  let info = ProcessStartInfo(file, WorkingDirectory = root, UseShellExecute = false)
  args |> List.iter info.ArgumentList.Add
  printfn "> %s %s" file (String.concat " " args)
  use child = Process.Start info
  child.WaitForExit()
  child.ExitCode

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

let usage () =
  eprintfn
    "usage: dotnet fsi scripts/dev.fsx build | test [--full] | format [--check] | profile | perf | hash [n] | check | builtins"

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
  | [ "check" ] -> sequence [ build; fun () -> test false ]
  | [ "builtins" ] -> builtins ()
  | _ -> usage ()

exit code
