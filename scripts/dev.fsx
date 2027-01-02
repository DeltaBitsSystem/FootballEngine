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
//   dotnet fsi scripts/dev.fsx versus <commit> '<lab args>' ...
//                                                 the same Lab commands on an older commit and on the working tree, side by
//                                                 side: whether a change moved a measurement or only the luck of a seed
//   dotnet fsi scripts/dev.fsx bake-beliefs <log>
//                                                 writes the beliefs a `fit-beliefs` log ended on into BalanceConfig
//   dotnet fsi scripts/dev.fsx look home,squad [flags]
//                                                 builds the client, captures the pages in both languages at the smallest
//                                                 and the usual window, and joins each run in one sheet under
//                                                 artifacts/look; further flags go to the capture (--shots-days 60)
//   dotnet fsi scripts/dev.fsx viewer scenes,stadium [before]
//                                                 builds the client and captures the match at 2560x1440 without a window:
//                                                 'scenes' is the fixed set, any other name a shot list of
//                                                 Tools/AssetBench/shots. Given the folder of an earlier run, each sheet
//                                                 pairs its images with the new ones, before on the left
//   dotnet fsi scripts/dev.fsx textures [kit | turf | player]
//                                                 makes the compressed textures of the match viewer from their images,
//                                                 downloading the photographs that are missing
//   dotnet fsi scripts/dev.fsx faces [pixels]
//                                                 a page of thirty-two portraits, as the game draws them, over every
//                                                 haircut, beard and skin, under artifacts/faces
//   dotnet fsi scripts/dev.fsx package [runtime] [version]
//                                                 the single-file game a release ships, under artifacts/package; on
//                                                 Linux it also starts a career and plays a match with it, from
//                                                 an empty folder
//   dotnet fsi scripts/dev.fsx sync               test the commits of external/Fenix and take them to every game
//   dotnet fsi scripts/dev.fsx version            prints and validates the repository VERSION file
//   dotnet fsi scripts/dev.fsx check              build, then the fast tier: before every commit
//   dotnet fsi scripts/dev.fsx builtins           reseal Content/Builtins and pack it into Data/Builtins

open System
open System.Diagnostics
open System.IO
open System.Text.RegularExpressions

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
let copyTree (source: string) (target: string) =
  for file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories) do
    let copy = Path.Combine(target, Path.GetRelativePath(source, file))
    Directory.CreateDirectory(Path.GetDirectoryName copy) |> ignore
    File.Copy(file, copy)

let labFolder () =
  Path.Combine(root, "artifacts", "lab", DateTime.Now.ToString "yyyyMMdd-HHmmss")

let labOutput = Path.Combine("FootballEngine.Lab", "bin", "Release", "net11.0")

/// Runs one Lab command with the build in `bin`, writes its log and answers with its exit code and its lines.
let labRun (bin: string) (log: string) (command: string) =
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

    Directory.CreateDirectory(Path.GetDirectoryName(log: string)) |> ignore
    // Written line by line, so a run of minutes can be read while it goes.
    use file = new StreamWriter(log, false, AutoFlush = true)
    let kept = Collections.Generic.List<string>()

    let keep (line: string) =
      if not (isNull line) then
        lock kept (fun () ->
          kept.Add line
          file.WriteLine line)

    use child = new Process(StartInfo = info)
    child.OutputDataReceived.Add(fun e -> keep e.Data)
    child.ErrorDataReceived.Add(fun e -> keep e.Data)
    child.Start() |> ignore
    child.BeginOutputReadLine()
    child.BeginErrorReadLine()
    do! child.WaitForExitAsync() |> Async.AwaitTask
    let lines = kept.ToArray()

    let judged =
      lines |> Array.filter (fun line -> line.Contains "FAIL" || line.Contains "PASS")

    let shown =
      if judged.Length > 0 then
        judged
      else
        lines |> Array.skip (max 0 (lines.Length - 5))

    lock root (fun () ->
      printfn "\n%s: exit %d in %.0f s, %s" command child.ExitCode clock.Elapsed.TotalSeconds log
      shown |> Array.iter (printfn "  %s"))

    return child.ExitCode, lines
  }

let buildLab (directory: string) =
  runIn directory "dotnet" [ "build"; "FootballEngine.Lab"; "-c"; "Release"; "--nologo"; "-v"; "q" ]

let par (commands: string list) =
  match buildLab root with
  | 0 ->
    let logs = labFolder ()
    let bin = Path.Combine(logs, "bin")
    copyTree (Path.Combine(root, labOutput)) bin

    let codes =
      commands
      |> List.mapi (fun index -> labRun bin (Path.Combine(logs, $"{index + 1}.log")))
      |> Async.Parallel
      |> Async.RunSynchronously
      |> Array.map fst

    Directory.Delete(bin, true)
    Array.max codes
  | code -> code

let read (directory: string) (file: string) (args: string list) =
  let info =
    ProcessStartInfo(file, WorkingDirectory = directory, UseShellExecute = false, RedirectStandardOutput = true)

  args |> List.iter info.ArgumentList.Add
  use child = Process.Start info
  let output = child.StandardOutput.ReadToEnd()
  child.WaitForExit()
  if child.ExitCode = 0 then Some(output.Trim()) else None

/// The Lab of an older commit, built once in a throwaway worktree and kept under artifacts/versus.
let labOf (commit: string) : string option =
  let toolkit = Path.Combine("external", "Fenix")

  match read root "git" [ "rev-parse"; "--short=12"; commit + "^{commit}" ] with
  | None -> None
  | Some sha ->
    let kept = Path.Combine(root, "artifacts", "versus", sha)

    if Directory.Exists kept then
      Some kept
    else
      let tree = Path.Combine(root, "artifacts", "versus", $"{sha}-tree")
      let archive = Path.Combine(root, "artifacts", "versus", $"{sha}-fenix.tar")

      let steps =
        [ fun () -> run "git" [ "worktree"; "add"; "--detach"; tree; sha ]
          // The toolkit's commit may exist only on this machine, so it is unpacked from the local clone, not fetched.
          fun () ->
            match read root "git" [ "rev-parse"; $"{sha}:external/Fenix" ] with
            | Some pin -> runIn (Path.Combine(root, toolkit)) "git" [ "archive"; "-o"; archive; pin ]
            | None -> 1
          fun () -> run "tar" [ "-xf"; archive; "-C"; Path.Combine(tree, toolkit) ]
          fun () -> buildLab tree ]

      let code = sequence steps

      if code = 0 then
        copyTree (Path.Combine(tree, labOutput)) kept

      if File.Exists archive then
        File.Delete archive

      run "git" [ "worktree"; "remove"; "--force"; tree ] |> ignore
      if code = 0 then Some kept else None

/// Prints the judged lines of both versions, and how many checks failed in each.
let versus (commit: string) (commands: string list) =
  match labOf commit, buildLab root with
  | Some before, 0 ->
    let logs = labFolder ()
    let bin = Path.Combine(logs, "bin")
    copyTree (Path.Combine(root, labOutput)) bin

    let results =
      [ for index, command in List.indexed commands do
          labRun before (Path.Combine(logs, $"{index + 1}-before.log")) command
          labRun bin (Path.Combine(logs, $"{index + 1}-now.log")) command ]
      |> Async.Parallel
      |> Async.RunSynchronously

    Directory.Delete(bin, true)

    let failures (lines: string[]) =
      lines |> Array.filter _.Contains("FAIL") |> Array.length

    printfn "\nfailed checks, %s against the working tree; logs in %s" commit logs

    for index, command in List.indexed commands do
      let before, now = snd results[2 * index], snd results[2 * index + 1]
      let same = before = now

      printfn
        "  %s: %d before, %d now%s"
        command
        (failures before)
        (failures now)
        (if same then ", identical output" else "")

    0
  | None, _ ->
    eprintfn "could not build the Lab of %s" commit
    1
  | _, code -> code

// The built-in world is edited as mod workspaces in Content/Builtins; Data/Builtins holds only their packed output.
let bakeBeliefs (log: string) =
  let config =
    Path.Combine(root, "FootballEngine.Core", "Match", "Contracts", "BalanceConfig.fs")

  let text = File.ReadAllText log
  let last = text.LastIndexOf "beliefs:"

  if last < 0 then
    eprintfn "%s holds no finished fit" log
    1
  else
    let fitted =
      Regex.Matches(text.Substring last, @"ExpectedValue\.(\w+)=(\S+)")
      |> Seq.map (fun m -> m.Groups[1].Value, m.Groups[2].Value)
      |> Seq.toList

    let source = File.ReadAllText config

    // The value keeps its unit; a name found nowhere or twice means the log and the source are from different versions.
    let line (name: string) =
      Regex($@"(?m)^(\s+{name} = )-?[0-9.eE+-]+")

    match fitted |> List.filter (fun (name, _) -> (line name).Matches(source).Count <> 1) with
    | [] when not fitted.IsEmpty ->
      let baked =
        fitted
        |> List.fold
          (fun text (name, value: string) ->
            let value =
              if value.IndexOfAny [| '.'; 'e' |] < 0 then
                value + ".0"
              else
                value

            (line name).Replace(text, fun (m: Match) -> m.Groups[1].Value + value))
          source

      File.WriteAllText(config, baked)
      printfn "baked %d beliefs" fitted.Length
      0
    | wrong ->
      eprintfn "not found exactly once in BalanceConfig: %s" (wrong |> List.map fst |> String.concat ", ")
      1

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

let hasCommand (name: string) =
  let probe = if OperatingSystem.IsWindows() then "where" else "which"

  let info =
    ProcessStartInfo(probe, name, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true)

  try
    use child = Process.Start info
    child.WaitForExit()
    child.ExitCode = 0
  with _ ->
    false

let montage (images: string list) (geometry: string) (sheet: string) =
  if hasCommand "magick" then
    printfn "%s" sheet

    run
      "magick"
      ([ "montage" ]
       @ images
       @ [ "-tile"; "2x"; "-geometry"; geometry; "-background"; "#555"; sheet ])
  else
    // ImageMagick is optional on Windows; keep the individual captures rather than failing the run.
    for image in images do
      printfn "%s" image

    0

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
            montage images "960x+4+4" sheet ]
    |> sequence

// The match as the player sees it. On Linux this runs under gamescope so the capture never depends on the monitor;
// on Windows the client renders directly at 2560x1440.
let viewer (sets: string) (before: string option) =
  let client = "FootballEngine.Client/FootballEngine.Client.fsproj"
  let built = run "dotnet" [ "build"; client; "-c"; "Release"; "-v"; "q"; "--nologo" ]

  let recipe set =
    Path.Combine(root, "Tools", "AssetBench", "shots", $"{set}.json")

  let names = sets.Split(',', StringSplitOptions.RemoveEmptyEntries) |> List.ofArray

  let missing =
    names
    |> List.filter (fun set -> set <> "scenes" && not (File.Exists(recipe set)))

  if built <> 0 then
    built
  elif not missing.IsEmpty then
    let known =
      Directory.GetFiles(Path.GetDirectoryName(recipe "x"), "*.json")
      |> Array.map Path.GetFileNameWithoutExtension
      |> Array.sort

    eprintfn "no shot list named %s; there are: scenes, %s" (String.concat ", " missing) (String.concat ", " known)
    1
  else
    let dir =
      Path.Combine(root, "artifacts", "viewer", DateTime.Now.ToString "yyyyMMdd-HHmmss")

    Environment.SetEnvironmentVariable("XDG_DATA_HOME", Path.Combine(dir, "data"))

    [ for set in names ->
        fun () ->
          let shots = Path.Combine(dir, set)

          let viewerArgs =
            [ "--viewer-scenes"; shots ]
            @ (if set = "scenes" then
                 []
               else
                 [ "--viewer-inspect"; recipe set ])
            @ [ "--viewer-frames"; "20"; "--shots-size"; "2560x1440" ]
            // Nobody scores with this seed, so the scene named goal is only one more moment of play, always the same.
            @ [ "--match-seed"; "7"; "--viewer-goal-at"; "1200" ]

          let captured =
            if OperatingSystem.IsWindows() then
              let assembly =
                Path.Combine(root, "FootballEngine.Client", "bin", "Release", "net11.0", "FootballEngine.Client.dll")

              // WinExe detaches from console stdout; running the assembly through dotnet keeps logs and exit codes.
              run "dotnet" (assembly :: viewerArgs)
            else
              let executable =
                Path.Combine(root, "FootballEngine.Client/bin/Release/net11.0/FootballEngine.Client")

              run
                "timeout"
                ([ "400"; "gamescope"; "--backend"; "headless" ]
                 @ [ "-W"; "2560"; "-H"; "1440"; "-w"; "2560"; "-h"; "1440"; "--"; executable ]
                 @ viewerArgs)

          let images =
            if Directory.Exists shots then
              Directory.GetFiles(shots, "*.png") |> Array.sort |> List.ofArray
            else
              []

          if captured <> 0 || images.IsEmpty then
            eprintfn "%s: no images (exit %d)" set captured
            max 1 captured
          else
            let paired =
              images
              |> List.collect (fun image ->
                let old =
                  before
                  |> Option.map (fun folder -> Path.Combine(folder, set, Path.GetFileName image))
                  |> Option.filter File.Exists

                Option.toList old @ [ image ])

            let sheet = Path.Combine(dir, $"{set}.png")
            montage paired "1280x+4+4" sheet ]
    |> sequence

let faces (side: string) =
  let dir = Path.Combine(root, "artifacts", "faces")
  Directory.CreateDirectory dir |> ignore
  let page = Path.Combine(dir, DateTime.Now.ToString "yyyyMMdd-HHmmss" + ".png")
  let probe = "Tools/MatchViewer3D/StadiumRendererProbe.fsproj"

  match run "dotnet" [ "run"; "--project"; probe; "-c"; "Release"; "--"; "--portraits"; page; side ] with
  | 0 ->
    printfn "%s" page
    0
  | failed -> failed

let fenix (arguments: string list) =
  run
    "dotnet"
    ([ "run"; "--project"; "external/Fenix/tools/Fenix.Tool"; "-c"; "Release"; "--" ]
     @ arguments)

/// Makes the texture files of the match viewer from their images: of the kit, of the turf or of the players.
let textures (name: string) (folder: string option) =
  let assets = Path.Combine("FootballEngine.Client", "Assets", "MatchViewer")

  let build recipe target =
    fenix [ "textures"; recipe; "--out"; target ]

  match name with
  | "kit" ->
    let kit = Path.Combine(assets, "StadiumKit")
    build (Path.Combine(kit, "Textures", "recipe.json")) (Path.Combine(kit, "Materials"))
  | "turf" ->
    build (Path.Combine("Tools", "MatchViewer3D", "Surfaces", "recipe.json")) (Path.Combine(assets, "Surfaces"))
  | "player" ->
    let pack = defaultArg folder assets

    fenix
      [ "textures"
        Path.Combine(assets, "player.recipe.json")
        "--images"
        pack
        "--out"
        pack ]
  | other ->
    eprintfn "no textures named %s; there are: kit, turf, player" other
    1

let readVersion () =
  let path = Path.Combine(root, "VERSION")

  if File.Exists path then
    let text = File.ReadAllText(path).Trim()

    if Regex.IsMatch(text, @"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$") then
      Ok text
    else
      Error $"VERSION '{text}' is not valid SemVer (expected MAJOR.MINOR.PATCH[-prerelease])"
  else
    Error "VERSION file not found at repository root"

// The game as a player downloads it. A build in the repository finds its native libraries beside the packages it was
// built from, so only the package itself, started elsewhere and with no saves or settings, shows that nothing is missing.
let package (runtime: string) (version: string option) =
  let resolvedVersion =
    match version with
    | Some v -> Ok v
    | None -> readVersion ()

  match resolvedVersion with
  | Error err ->
    eprintfn "%s" err
    1
  | Ok ver ->
    let dir = Path.Combine(root, "artifacts", "package", $"FootballEngine-{runtime}")

    let published =
      fenix
        [ "publish"
          "FootballEngine.Client"
          "--runtime"
          runtime
          "--name"
          $"FootballEngine-{runtime}"
          "--out"
          Path.Combine(root, "artifacts", "package")
          "--single-file"
          "--pack"
          "*.bin"
          "--pack"
          "*.glb"
          // The game runs for hours, so it ships without precompiled code: the package is smaller, and what runs often is
          // compiled for the machine it plays on. This comes after the default of `fenix publish`, and the last one wins.
          "--property"
          "PublishReadyToRun=false"
          "--property"
          $"VersionPrefix={ver}" ]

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
    "usage: dotnet fsi scripts/dev.fsx build | test [--full] | format [--check] | version | profile | perf | hash [n] | par '<lab args>' ... | versus <commit> '<lab args>' ... | look <pages> [flags] | textures [kit | turf | player] | package [runtime] [version] | check | builtins | sync"

  2

let code =
  match fsi.CommandLineArgs |> Array.skip 1 |> Array.toList with
  | [ "build" ] -> build ()
  | [ "test" ] -> test false
  | [ "test"; "--full" ] -> test true
  | [ "format" ] -> run "dotnet" [ "fantomas"; "." ]
  | [ "format"; "--check" ] -> run "dotnet" [ "fantomas"; "."; "--check" ]
  | [ "version" ] ->
    match readVersion () with
    | Ok ver ->
      printfn "%s" ver
      0
    | Error err ->
      eprintfn "%s" err
      1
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
  | [ "bake-beliefs"; log ] -> bakeBeliefs log
  | "versus" :: commit :: (_ :: _ as commands) -> versus commit commands
  | "look" :: pages :: flags -> look pages flags
  | [ "faces" ] -> faces "384"
  | [ "faces"; side ] -> faces side
  | [ "textures" ] -> sequence [ for name in [ "kit"; "turf"; "player" ] -> fun () -> textures name None ]
  | [ "textures"; name ] -> textures name None
  | [ "textures"; name; folder ] -> textures name (Some folder)
  | [ "viewer"; sets ] -> viewer sets None
  | [ "viewer"; sets; before ] -> viewer sets (Some before)
  | [ "package" ] -> package Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier None
  | [ "package"; runtime ] -> package runtime None
  | [ "package"; runtime; version ] -> package runtime (Some version)
  | [ "check" ] -> sequence [ build; fun () -> test false ]
  | [ "builtins" ] -> builtins ()
  | [ "sync" ] -> run "dotnet" [ "fsi"; "external/Fenix/scripts/sync.fsx" ]
  | _ -> usage ()

exit code
