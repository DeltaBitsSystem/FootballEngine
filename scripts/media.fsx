// Media workflow: find the goals worth showing, record them and publish them for the README, in a few commands.
//
//   dotnet fsi scripts/media.fsx catalog [seeds]           rank every goal of the demo fixture over execution seeds 1..seeds
//   dotnet fsi scripts/media.fsx clip <seed> <second> [options]
//                                                         record one goal: --camera <Broadcast|Tactical|BehindGoal|
//                                                         Touchline|CloseUp>, --reading, --lead s, --tail s, --name stem
//   dotnet fsi scripts/media.fsx goals [count] [seeds]     catalog, then record the best `count` goals twice: as played,
//                                                         and with the play reading drawn over the pitch
//   dotnet fsi scripts/media.fsx doc [count]               rewrite docs/media/CATALOG.md from the last search, recording nothing
//   dotnet fsi scripts/media.fsx shots                     every page of the demo career in English, as README stills
//   dotnet fsi scripts/media.fsx ground                    the README's stadium stills, from the fixed cameras in
//                                                         docs/media/match/cameras.json, rendered at 5K and downscaled
//   dotnet fsi scripts/media.fsx store                     the shop page's 1920x1080 stills of the match, from
//                                                         docs/media/store/cameras.json, into artifacts/media/store
//   dotnet fsi scripts/media.fsx film [name]...            film the trailer's shots from docs/media/store/trailer.json into
//                                                         artifacts/media/trailer-<name>
//   dotnet fsi scripts/media.fsx trailer                   cut those shots, the stills of `shots` and the covers to the
//                                                         music of Tools/KeyArt/author_score.py, as the same file says
//   dotnet fsi scripts/media.fsx covers [layout]...        render the cover scene of Tools/KeyArt/author_keyart.py in
//                                                         Blender, one picture per layout, into artifacts/media/covers
//   dotnet fsi scripts/media.fsx capsules                  the shop's covers, library pictures and icons, from those
//                                                         renders and the game's mark, into artifacts/media/capsules;
//                                                         also the window icon in Assets
//   dotnet fsi scripts/media.fsx upload <name>...          attach artifacts/media/publish/<name>.mp4 to the media issue
//                                                         with gh and print each file's user-attachments link
//
// Common options: --size WxH (render size, default 2560x1440, scaled to 1080p for publishing), --jobs n (recordings
// run side by side, default 2), --desktop (record on the current display instead of an isolated virtual one),
// --keep-master (keep the lossless master next to the published files).
//
// Recordings run inside a headless KWin with XWayland, so the capture never depends on what covers the window on the
// desktop and can render above the screen's resolution. Every clip is captured frame by frame at match speed into a
// lossless master under artifacts/media; publishing encodes from the master:
//   artifacts/media/publish/<name>.mp4   1080p60 H.264 under GitHub's upload limit, for the README's attached videos
//   docs/media/clips/<name>.webp         an animated preview that plays inline wherever Markdown renders images
//   docs/media/CATALOG.md                which seed, second, camera and command produced every published clip

open System
open System.Diagnostics
open System.IO
open System.Threading.Tasks

let root = Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, ".."))
let work = Path.Combine(root, "artifacts", "media")
let publishDir = Path.Combine(work, "publish")
let previewDir = Path.Combine(root, "docs", "media", "clips")
let uiDir = Path.Combine(root, "docs", "media", "ui")
let catalogDoc = Path.Combine(root, "docs", "media", "CATALOG.md")
let client = "FootballEngine.Client/FootballEngine.Client.fsproj"
let matchDir = Path.Combine(root, "docs", "media", "match")
// A closed issue that only hosts the README's videos: GitHub plays an MP4 inline in Markdown only from an attachment.
let mediaIssue = "7"
let repo = "DeltaBitsSystem/FootballEngine"

let args = fsi.CommandLineArgs |> Array.skip 1 |> List.ofArray

let option (name: string) =
  args
  |> List.tryFindIndex ((=) name)
  |> Option.bind (fun i -> List.tryItem (i + 1) args)

let flag (name: string) = List.contains name args
let size = option "--size" |> Option.defaultValue "2560x1440"
let jobs = option "--jobs" |> Option.map int |> Option.defaultValue 2
let desktop = flag "--desktop"

// The words of the command, without the options and their values.
let positional =
  let valued = set [ "--size"; "--jobs"; "--camera"; "--lead"; "--tail"; "--name" ]

  let rec go acc rest =
    match rest with
    | [] -> List.rev acc
    | name :: _ :: tail when valued.Contains name -> go acc tail
    | name :: tail when name.StartsWith "--" -> go acc tail
    | word :: tail -> go (word :: acc) tail

  go [] args

let run (file: string) (arguments: string list) =
  let info = ProcessStartInfo(file, WorkingDirectory = root, UseShellExecute = false)
  arguments |> List.iter info.ArgumentList.Add
  use child = Process.Start info
  child.WaitForExit()
  child.ExitCode

let runQuiet (file: string) (arguments: string list) =
  let info =
    ProcessStartInfo(file, WorkingDirectory = root, UseShellExecute = false, RedirectStandardError = true)

  arguments |> List.iter info.ArgumentList.Add
  use child = Process.Start info
  let errors = child.StandardError.ReadToEnd()
  child.WaitForExit()
  child.ExitCode, errors

let fail (message: string) =
  eprintfn "%s" message
  exit 1

let build () =
  printfn "> building the client (Release)"

  if run "dotnet" [ "build"; client; "-c"; "Release"; "-v"; "quiet"; "-nologo" ] <> 0 then
    fail "the client did not build"

/// The client with the capture arguments, wrapped in a headless KWin unless --desktop. Each wrapped run gets its own
/// Wayland socket so recordings can run side by side.
let capture (label: string) (display: string) (scale: int) (clientArgs: string list) =
  let dotnetArgs =
    [ "run"; "--project"; client; "-c"; "Release"; "--no-build"; "--" ] @ clientArgs

  let width, height =
    match display.Split 'x' with
    | [| w; h |] -> w, h
    | _ -> fail $"--size must be WxH, not {display}"

  let file, arguments =
    if desktop then
      "dotnet", dotnetArgs
    else
      let script = Path.Combine(work, $"run-{label}.sh")

      let quoted =
        dotnetArgs
        |> List.map (fun a -> "'" + a.Replace("'", "'\\''") + "'")
        |> String.concat " "

      File.WriteAllText(script, $"#!/bin/sh\ncd '{root}'\nexec dotnet {quoted}\n")
      File.SetUnixFileMode(script, UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute)

      "kwin_wayland",
      [ "--virtual"
        "--xwayland"
        "--width"
        width
        "--height"
        // Room for the title bar KWin adds, so the client area keeps the full requested size.
        string (int height + 64)
        "--socket"
        $"fe-media-{label}"
        "--exit-with-session"
        script ]

  let info =
    ProcessStartInfo(
      file,
      WorkingDirectory = root,
      UseShellExecute = false,
      RedirectStandardOutput = true,
      RedirectStandardError = true
    )

  arguments |> List.iter info.ArgumentList.Add
  // KWin passes its environment on to the session it runs; Fenix draws the same layout at this density.
  info.Environment["FENIX_SCALE"] <- string scale
  use child = Process.Start info

  let relay (reader: StreamReader) =
    Task.Run(fun () ->
      let mutable line = reader.ReadLine()

      while not (isNull line) do
        if
          line.StartsWith "[video]"
          || line.StartsWith "[catalog]"
          || line.StartsWith "[shots]"
        then
          printfn "  %s %s" label line

        line <- reader.ReadLine())

  let outputs = [ relay child.StandardOutput; relay child.StandardError ]
  child.WaitForExit()
  Task.WaitAll(outputs |> Array.ofList)

type Row =
  { Interest: float
    Seed: int
    Second: int
    MoveSeconds: int
    Side: string
    Scorer: string
    Assist: string
    Origin: string
    Passes: int
    Players: int
    StartMetres: int
    ShotMetres: int
    Dribbles: int
    Cross: bool
    Patterns: string
    XG: float }

let readCatalog path =
  File.ReadAllLines path
  |> Array.skip 1
  |> Array.map (fun line ->
    let c = line.Split '\t'

    { Interest = float c[0]
      Seed = int c[1]
      Second = int c[2]
      MoveSeconds = int c[3]
      Side = c[4]
      Scorer = c[5]
      Assist = c[6]
      Origin = c[7]
      Passes = int c[8]
      Players = int c[9]
      StartMetres = int c[10]
      ShotMetres = int c[11]
      Dribbles = int c[12]
      Cross = c[13] = "cross"
      Patterns = c[14]
      XG = float c[15] })

let catalog (seeds: int) =
  let dir = Path.Combine(work, "catalog")
  Directory.CreateDirectory dir |> ignore
  let started = Stopwatch.StartNew()
  // The search is headless: it plays matches without a window, so it needs no display of its own.
  let code =
    run
      "dotnet"
      [ "run"
        "--project"
        client
        "-c"
        "Release"
        "--no-build"
        "--"
        "--shots"
        dir
        "--video-catalog"
        string seeds ]

  if code <> 0 then
    fail "the goal search failed"

  let rows = readCatalog (Path.Combine(dir, "catalog.tsv"))

  printfn
    "> %d goals from %d seeds in %.0fs -> %s"
    rows.Length
    seeds
    started.Elapsed.TotalSeconds
    (Path.Combine(dir, "catalog.tsv"))

  rows

// The clip opens on the move: a couple of seconds before it starts, but never so long that a slow build-up drags.
let leadFor (row: Row) =
  option "--lead"
  |> Option.map int
  |> Option.defaultValue (min 12 (max 6 (row.MoveSeconds + 2)))

let tailFor () =
  option "--tail" |> Option.map int |> Option.defaultValue 4

type Take =
  {
    Name: string
    Seed: int
    Second: int
    Lead: int
    Tail: int
    Camera: string option
    /// A shot list with the lens to film with, instead of a camera of the game.
    Lens: string option
    Reading: bool
  }

let takeArgs (take: Take) (dir: string) =
  [ "--shots"
    dir
    "--shots-lang"
    "en"
    "--match-video"
    Path.Combine(dir, $"{take.Name}.mp4")
    "--match-seed"
    string take.Seed
    "--video-goal-at"
    string take.Second
    "--video-lead"
    string take.Lead
    "--video-tail"
    string take.Tail
    "--video-stepped"
    "--video-fps"
    "60"
    "--video-surface"
    "--video-master-only"
    "--viewer-quality"
    "ultra"
    "--shots-size"
    size ]
  @ (match take.Camera with
     | Some camera -> [ "--viewer-camera"; camera ]
     | None -> [])
  @ (match take.Lens with
     | Some shot -> [ "--video-lens"; shot ]
     | None -> [])
  @ (if take.Reading then [ "--video-reading" ] else [])

/// Publishing encodes: an upload-ready 1080p60 file under GitHub's 10 MB attachment limit, and an animated preview
/// small enough to commit.
let publish (take: Take) (master: string) =
  Directory.CreateDirectory publishDir |> ignore
  Directory.CreateDirectory previewDir |> ignore
  let mp4 = Path.Combine(publishDir, $"{take.Name}.mp4")
  let seconds = take.Lead + take.Tail
  // Target bitrate that fits 9.5 MB over the clip, capped where 1080p60 football stops gaining from more bits.
  let kbps = min 12000 (9_500 * 8 / max 1 seconds)

  let code, errors =
    runQuiet
      "ffmpeg"
      [ "-y"
        "-hide_banner"
        "-i"
        master
        "-i"
        Path.ChangeExtension(master, ".wav")
        "-c:a"
        "aac"
        "-b:a"
        "192k"
        "-vf"
        "scale=1920:-2:flags=lanczos"
        "-c:v"
        "libx264"
        "-preset"
        "slow"
        "-b:v"
        $"{kbps}k"
        "-maxrate"
        $"{kbps * 3 / 2}k"
        "-bufsize"
        $"{kbps * 2}k"
        "-pix_fmt"
        "yuv420p"
        "-movflags"
        "+faststart"
        mp4 ]

  if code <> 0 then
    eprintfn "  encoding %s failed: %s" mp4 errors

  let webp = Path.Combine(previewDir, $"{take.Name}.webp")
  // The preview keeps the last six seconds of the move and two after the goal: the part that reads at a glance.
  // Animated WebP has no motion prediction, so size, rate and quality are held to about 2.5 MB a preview.
  let from = max 0 (take.Lead - 6)

  let code, errors =
    runQuiet
      "ffmpeg"
      [ "-y"
        "-hide_banner"
        "-ss"
        string from
        "-t"
        "8"
        "-i"
        master
        "-vf"
        "fps=12,scale=720:-2:flags=lanczos"
        "-c:v"
        "libwebp"
        "-quality"
        "40"
        "-compression_level"
        "6"
        "-loop"
        "0"
        "-an"
        webp ]

  if code <> 0 then
    eprintfn "  preview %s failed: %s" webp errors

  mp4, webp

let record (takes: Take list) =
  let started = Stopwatch.StartNew()

  let results =
    takes
    |> List.chunkBySize (max 1 jobs)
    |> List.collect (fun batch ->
      batch
      |> List.map (fun take ->
        Task.Run(fun () ->
          let dir = Path.Combine(work, take.Name)

          if Directory.Exists dir then
            Directory.Delete(dir, true)

          Directory.CreateDirectory dir |> ignore
          capture take.Name size 1 (takeArgs take dir)
          let master = Path.Combine(dir, $"{take.Name}-01-master.mkv")

          if take.Lens.IsSome && File.Exists master then
            // A shot of the trailer is cut from its master.
            printfn "> %s" master
            Some(take, master, "")
          elif File.Exists master then
            let mp4, webp = publish take master

            // A lossless master runs to gigabytes; the published files are what the docs use.
            if not (flag "--keep-master") then
              File.Delete master
              File.Delete(Path.ChangeExtension(master, ".wav"))

            printfn "> %s: %s, %s" take.Name mp4 webp
            Some(take, mp4, webp)
          else
            eprintfn "> %s: no master was recorded" take.Name
            None))
      |> List.map (fun task -> task.Result))
    |> List.choose id

  printfn "> %d of %d clips in %.0fs" results.Length takes.Length started.Elapsed.TotalSeconds
  results

let describe (row: Row) =
  let origin =
    match row.Origin with
    | "interception" -> "won by an interception"
    | "tackle" -> "won in a tackle"
    | "counterpress" -> "won back by the counterpress"
    | "loose-ball" -> "picked up loose"
    | "restart:ThrowIn" -> "from a throw-in"
    | "restart:GoalKick" -> "from a goal kick"
    | "restart:Corner" -> "from a corner"
    | "restart:FreeKick" -> "from a free kick"
    | "restart:KickOff" -> "from the kick-off"
    | other when other.StartsWith "restart:" -> $"from a {other.Substring 8}"
    | other -> other

  let passes = if row.Passes = 1 then "1 pass" else $"{row.Passes} passes"

  let named =
    function
    | "ThirdMan" -> "third man"
    | "AttractSwitch" -> "draw and switch"
    | "ExploitDepth" -> "run in behind"
    | "SecureProgression" -> "patient build-up"
    | other -> other

  let patterns =
    if row.Patterns = "-" then
      ""
    else
      let names = row.Patterns.Split ',' |> Array.map named |> String.concat " then "
      $", team pattern: {names}"

  $"{row.Side}, ball {origin} {row.StartMetres} m from goal, {passes} between {row.Players} players{patterns}, finished by {row.Scorer} from {row.ShotMetres} m"

/// One row per goal: its previews, what the events say about the move and the command that records it again.
let writeCatalogDoc (goals: (string * Row) list) =
  let relative path =
    Path.GetRelativePath(Path.GetDirectoryName catalogDoc, path).Replace('\\', '/')

  let lines =
    [ "# Published match clips"
      ""
      "Every clip is a replay of the demo career's first fixture, played with the execution seed in its row, so the same"
      "build reproduces it. `dotnet fsi scripts/media.fsx goals` ranks the goals of many seeds with `GoalCatalog`, records"
      "the best of them twice (as played, and with the play reading on) and writes this page. The move is described from"
      "the match's events. The upload-ready MP4s are written to `artifacts/media/publish`, which is not committed."
      ""
      "| Goal | Seed | Match second | Previews | The move | Record it again |"
      "|---|---|---|---|---|---|"
      for name, row in goals do
        let preview suffix =
          let path = Path.Combine(previewDir, $"{name}{suffix}.webp")
          let label = if suffix = "" then "as played" else "reading"

          if File.Exists path then
            $"[{label}]({relative path})"
          else
            ""

        let previews =
          [ preview ""; preview "-reading" ]
          |> List.filter ((<>) "")
          |> String.concat ", "

        let command =
          $"`dotnet fsi scripts/media.fsx clip {row.Seed} {row.Second} --lead {leadFor row} --reading`"

        $"| {name} | {row.Seed} | {row.Second} | {previews} | {describe row} | {command} |" ]

  File.WriteAllLines(catalogDoc, lines)
  printfn "> %s" catalogDoc

// Photographs of the match from a list of fixed cameras, one client run per match seed; the client takes a shot list in
// the same format, without the seed. Rendered at 5K and downscaled: at native size the crowd and the net alias.
let photographs (name: string) (extra: string list) (cameraFile: string) (publish: string -> string -> string list) =
  let dir = Path.Combine(work, name)

  if Directory.Exists dir then
    Directory.Delete(dir, true)

  Directory.CreateDirectory dir |> ignore
  use cameras = Text.Json.JsonDocument.Parse(File.ReadAllText cameraFile)

  let bySeed =
    cameras.RootElement.GetProperty("shots").EnumerateArray()
    |> Seq.groupBy (fun shot -> shot.GetProperty("seed").GetInt32())
    |> List.ofSeq

  for seed, shots in bySeed do
    let list = Path.Combine(dir, $"seed{seed}.json")
    let out = Path.Combine(dir, $"seed{seed}")
    Directory.CreateDirectory out |> ignore
    let raws = shots |> Seq.map _.GetRawText() |> String.concat ",\n"
    File.WriteAllText(list, "{ \"shots\": [" + raws + "] }")

    capture
      $"{name}{seed}"
      "5600x3200"
      1
      ([ "--viewer-scenes"
         out
         "--shots-size"
         "5120x2880"
         "--match-seed"
         string seed
         "--viewer-quality"
         "ultra"
         "--viewer-inspect"
         list ]
       @ extra)

    for png in Directory.GetFiles(out, "scene*.png") do
      // scene<n>-<name>.png, the whole presented frame: the runner hides the side panel for scenes.
      let shot = Path.GetFileNameWithoutExtension(png).Split('-', 2)[1]

      match runQuiet "ffmpeg" ([ "-y"; "-hide_banner"; "-i"; png ] @ publish dir shot) with
      | 0, _ -> printfn "  %s" (publish dir shot |> List.last)
      | _, errors -> eprintfn "  %s failed: %s" shot errors

/// The takes of the trailer: a camera list like that of the stills, with the seconds to film before and after each.
let trailerTakes () =
  let dir = Path.Combine(work, "trailer")
  Directory.CreateDirectory dir |> ignore

  use document =
    Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "docs", "media", "store", "trailer.json")))

  [ for shot in document.RootElement.GetProperty("shots").EnumerateArray() do
      let name = shot.GetProperty("name").GetString()
      let whole (field: string) = shot.GetProperty(field).GetInt32()
      let lens = Path.Combine(dir, name + ".json")
      File.WriteAllText(lens, "{ \"shots\": [" + shot.GetRawText() + "] }")

      { Name = "trailer-" + name
        Seed = whole "seed"
        Second = whole "second"
        Lead = whole "lead"
        Tail = whole "tail"
        Camera = None
        Lens = Some lens
        Reading = false } ]

match positional with
| "catalog" :: rest ->
  build ()
  let seeds = rest |> List.tryHead |> Option.map int |> Option.defaultValue 48

  for row in catalog seeds |> Array.truncate 15 do
    printfn "  %5.1f  seed %3d  %4d s  %s" row.Interest row.Seed row.Second (describe row)
| "film" :: names ->
  build ()

  trailerTakes ()
  |> List.filter (fun take -> names.IsEmpty || List.contains (take.Name.Substring 8) names)
  |> record
  |> ignore
| "trailer" :: _ ->
  build ()
  let dir = Path.Combine(work, "trailer")
  Directory.CreateDirectory dir |> ignore

  use document =
    Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "docs", "media", "store", "trailer.json")))

  let film = document.RootElement
  let length = film.GetProperty("seconds").GetInt32()

  let field (cut: Text.Json.JsonElement) (name: string) =
    match cut.TryGetProperty name with
    | true, value -> Some value
    | _ -> None

  let cuts =
    film.GetProperty("cuts").EnumerateArray()
    |> Seq.mapi (fun i cut -> i, cut)
    |> List.ofSeq

  let words cut =
    field cut "caption" |> Option.map _.GetString()

  let ffmpeg label arguments =
    match runQuiet "ffmpeg" ([ "-y"; "-hide_banner"; "-loglevel"; "error" ] @ arguments) with
    | 0, _ -> ()
    | _, errors -> fail $"{label} failed: {errors}"

  if
    run
      "dotnet"
      ([ "run"
         "--project"
         client
         "-c"
         "Release"
         "--no-build"
         "--"
         "--brand"
         dir
         "title:name.png:1920x1080" ]
       @ [ for i, cut in cuts do
             match words cut with
             | Some text -> $"caption:caption{i}.png:1920x1080:{text}"
             | None -> () ])
    <> 0
  then
    fail "the client could not draw the captions"

  let score = Path.Combine(dir, "score.wav")

  if
    run
      "python3"
      [ Path.Combine(root, "Tools", "KeyArt", "author_score.py")
        score
        string length ]
    <> 0
  then
    fail "the music was not made"

  let parts =
    [ for i, cut in cuts do
        let seconds = cut.GetProperty("seconds").GetInt32()
        let part = Path.Combine(dir, $"part{i:D2}.mkv")

        // Where a picture is looked at, as shares of its spare width and height, and how close.
        let zoom = field cut "zoom" |> Option.map _.GetDouble() |> Option.defaultValue 1.0

        let across, down =
          match field cut "at" with
          | Some at -> at[0].GetDouble(), at[1].GetDouble()
          | None -> 0.5, 0.5

        // Slow pushes on a picture; the size it is scaled to first keeps the push from stepping by whole pixels.
        let push =
          $"scale=7680:4320:force_original_aspect_ratio=increase:flags=lanczos,crop=7680:4320,zoompan=z='{zoom}*(1+0.03*on/{60 * seconds})':x='{across}*(iw-iw/zoom)':y='{down}*(ih-ih/zoom)':d=1:s=1920x1080:fps=60"

        let picture, sound, shape =
          match field cut "shot", field cut "still", field cut "cover" with
          | Some shot, _, _ ->
            let name = "trailer-" + shot.GetString()
            let master = Path.Combine(work, name, $"{name}-01-master.mkv")

            if not (File.Exists master) then
              fail $"{name} has not been filmed; run media.fsx film first"

            let from = string (cut.GetProperty("from").GetDouble())

            [ "-ss"; from; "-i"; master ],
            [ "-ss"; from; "-i"; Path.ChangeExtension(master, ".wav") ],
            "scale=1920:1080:flags=lanczos"
          | _, still, cover ->
            let file =
              match still, cover with
              | Some still, _ -> Path.Combine(work, "shots", still.GetString() + ".png")
              | None, Some cover -> Path.Combine(work, "covers", cover.GetString() + ".png")
              | None, None -> fail $"cut {i} shows nothing"

            [ "-loop"; "1"; "-framerate"; "60"; "-i"; file ],
            [ "-f"; "lavfi"; "-i"; "anullsrc=r=48000:cl=stereo" ],
            push

        // A caption held over two cuts fades only at its ends.
        let same other =
          cuts
          |> List.tryItem other
          |> Option.exists (fun (_, next) -> words next = words cut)

        let overlay, filter =
          match words cut, field cut "cover" with
          | Some _, _ ->
            let enter =
              if i > 0 && same (i - 1) then
                ""
              else
                ",fade=in:st=0.15:d=0.3:alpha=1"

            let leave =
              if same (i + 1) then
                ""
              else
                $",fade=out:st={float seconds - 0.3}:d=0.3:alpha=1"

            [ "-loop"; "1"; "-framerate"; "60"; "-i"; Path.Combine(dir, $"caption{i}.png") ],
            $"[0:v]{shape}[p];[2:v]format=rgba{enter}{leave}[c];[p][c]overlay=format=rgb"
          | None, Some _ ->
            [ "-loop"; "1"; "-framerate"; "60"; "-i"; Path.Combine(dir, "name.png") ],
            $"[0:v]{shape}[p];[2:v]format=rgba,fade=in:st=0:d=0.4:alpha=1[c];[p][c]overlay=format=rgb"
          | None, None -> [], $"[0:v]{shape}"

        ffmpeg
          $"cut {i}"
          (picture
           @ sound
           @ overlay
           @ [ "-filter_complex"
               filter + ",fps=60,format=yuv444p[v]"
               "-map"
               "[v]"
               "-map"
               "1:a"
               "-af"
               // Long enough to hide the click of a cut, too short to hear as a fade.
               $"afade=in:d=0.04,afade=out:st={float seconds - 0.06}:d=0.06"
               "-t"
               string seconds
               "-c:v"
               "libx264"
               "-preset"
               "fast"
               "-crf"
               "8"
               "-c:a"
               "pcm_s16le"
               part ])

        part ]

  let list = Path.Combine(dir, "parts.txt")
  File.WriteAllLines(list, parts |> List.map (fun part -> $"file '{part}'"))
  Directory.CreateDirectory publishDir |> ignore
  let trailer = Path.Combine(publishDir, "trailer.mp4")

  ffmpeg
    "the trailer"
    [ "-f"
      "concat"
      "-safe"
      "0"
      "-i"
      list
      "-i"
      score
      "-filter_complex"
      // The match is made for a living room, well under a mastered piece of music. The music steps back for the
      // crowd and comes forward over the screens, which make no sound of their own.
      $"[0:v]fade=in:d=0.6,fade=out:st={float length - 0.7}:d=0.7,format=yuv420p[v];[0:a]volume=10dB,asplit[m][key];[1:a]volume=-1dB[loud];[loud][key]sidechaincompress=threshold=0.06:ratio=3:attack=40:release=500[s];[m][s]amix=2:normalize=0,alimiter=limit=0.89:level=0,loudnorm=I=-15:TP=-1.5:LRA=11,aresample=48000[a]"
      "-map"
      "[v]"
      "-map"
      "[a]"
      "-c:v"
      "libx264"
      "-preset"
      "slow"
      // Steam asks for more than 5 Mb/s and encodes again from this file.
      "-b:v"
      "20M"
      "-maxrate"
      "30M"
      "-bufsize"
      "40M"
      "-c:a"
      "aac"
      "-b:a"
      "320k"
      "-movflags"
      "+faststart"
      trailer ]

  printfn "> %s" trailer
| "clip" :: seed :: second :: _ ->
  build ()

  let take =
    { Name = option "--name" |> Option.defaultValue $"seed{seed}-{second}"
      Seed = int seed
      Second = int second
      Lead = option "--lead" |> Option.map int |> Option.defaultValue 10
      Tail = tailFor ()
      Camera = option "--camera"
      Lens = None
      Reading = flag "--reading" }

  record [ take ] |> ignore
| "goals" :: rest ->
  build ()
  let count = rest |> List.tryHead |> Option.map int |> Option.defaultValue 6
  let seeds = rest |> List.tryItem 1 |> Option.map int |> Option.defaultValue 48

  // One goal per seed: a second goal of the same match would show the same teams and ground again.
  let best =
    catalog seeds |> Array.distinctBy _.Seed |> Array.truncate count |> List.ofArray

  let takes =
    best
    |> List.mapi (fun i row ->
      let name = $"goal-{i + 1:D2}"

      [ row,
        { Name = name
          Seed = row.Seed
          Second = row.Second
          Lead = leadFor row
          Tail = tailFor ()
          Camera = None
          Lens = None
          Reading = false }
        row,
        { Name = $"{name}-reading"
          Seed = row.Seed
          Second = row.Second
          Lead = leadFor row
          Tail = tailFor ()
          Camera = None
          Lens = None
          Reading = true } ])
    |> List.concat

  let recorded = record (takes |> List.map snd)

  let recordedNames = recorded |> List.map (fun (take, _, _) -> take.Name) |> set

  best
  |> List.mapi (fun i row -> $"goal-{i + 1:D2}", row)
  |> List.filter (fun (name, _) -> recordedNames.Contains name || recordedNames.Contains $"{name}-reading")
  |> writeCatalogDoc
| "doc" :: rest ->
  // Rewrites CATALOG.md from the last search and the previews on disk, without recording anything.
  let count = rest |> List.tryHead |> Option.map int |> Option.defaultValue 6

  readCatalog (Path.Combine(work, "catalog", "catalog.tsv"))
  |> Array.distinctBy _.Seed
  |> Array.truncate count
  |> Array.mapi (fun i row -> $"goal-{i + 1:D2}", row)
  |> List.ofArray
  |> writeCatalogDoc
| "shots" :: _ ->
  build ()
  let dir = Path.Combine(work, "shots")

  if Directory.Exists dir then
    Directory.Delete(dir, true)

  Directory.CreateDirectory dir |> ignore
  // A 1600x900 layout drawn at twice the density, six weeks into the season so pages have results. The match page is
  // left out: its stills come from the clips.
  capture
    "shots"
    "3200x1800"
    2
    [ "--shots"
      dir
      "--shots-lang"
      "en"
      "--shots-size"
      "1600x900"
      "--shots-days"
      "45"
      "--shots-pages"
      "setup,home,calendar,news,board,inbox,squad,tactics,training,scouting,transfers,finances,modeditor" ]

  Directory.CreateDirectory uiDir |> ignore

  for png in Directory.GetFiles(dir, "*.png") do
    let name = Path.GetFileNameWithoutExtension png
    let webp = Path.Combine(dir, name + ".webp")

    match
      runQuiet
        "ffmpeg"
        [ "-y"
          "-hide_banner"
          "-i"
          png
          "-c:v"
          "libwebp"
          "-lossless"
          "1"
          "-compression_level"
          "6"
          webp ]
    with
    | 0, _ -> printfn "  %s" webp
    | _, errors -> eprintfn "  %s failed: %s" webp errors

  printfn "> stills in %s; compare them with %s and copy the ones that changed" dir uiDir
| "ground" :: _ ->
  build ()

  photographs "ground" [] (Path.Combine(matchDir, "cameras.json")) (fun _ shot ->
    [ "-vf"
      "scale=2560:1440:flags=lanczos"
      "-c:v"
      "libwebp"
      "-quality"
      "92"
      Path.Combine(matchDir, shot + ".webp") ])
| "store" :: _ ->
  build ()

  photographs "store" [] (Path.Combine(root, "docs", "media", "store", "cameras.json")) (fun dir shot ->
    [ "-vf"; "scale=1920:1080:flags=lanczos"; Path.Combine(dir, shot + ".png") ])

  // The shop page needs five pictures or more, and half of this game is its screens.
  for page in [ "06_squad"; "07_tactics"; "10_transfers"; "04_board" ] do
    let source = Path.Combine(work, "shots", page + ".png")

    if not (File.Exists source) then
      fail $"{page} is missing; run media.fsx shots first"

    let still = Path.Combine(work, "store", page.Substring 3 + ".png")

    match
      runQuiet
        "ffmpeg"
        [ "-y"
          "-loglevel"
          "error"
          "-i"
          source
          "-vf"
          "scale=1920:1080:flags=lanczos"
          still ]
    with
    | 0, _ -> printfn "  %s" still
    | _, errors -> fail $"{page} failed: {errors}"
| "covers" :: layouts ->
  // Half a minute to five minutes each on six cores.
  for layout in
    (if layouts.IsEmpty then
       [ "tall"; "poster"; "strip"; "wide"; "hero" ]
     else
       layouts) do
    let file = Path.Combine(work, "covers", layout + ".png")

    match
      runQuiet
        "blender"
        [ "-b"
          "--quiet"
          "--factory-startup"
          "--python-exit-code"
          "1"
          "-P"
          Path.Combine(root, "Tools", "KeyArt", "author_keyart.py")
          "--"
          layout
          file
          "1"
          "128" ]
    with
    | 0, _ -> printfn "  %s" file
    | _, errors -> fail $"the {layout} cover failed: {errors}"
| "capsules" :: _ ->
  build ()
  let raw = Path.Combine(work, "covers")
  let out = Path.Combine(work, "capsules")
  Directory.CreateDirectory out |> ignore

  // The sizes Steam asks for, with the render each one is cut from. The hero carries no name: Steam lays the logo
  // over it.
  let pictures =
    [ "header", 920, 430, "strip", true
      "small", 462, 174, "strip", true
      "main", 1232, 706, "wide", true
      "vertical", 748, 896, "poster", true
      "library", 600, 900, "tall", true
      "library-header", 920, 430, "strip", true
      "library-hero", 3840, 1240, "hero", false ]

  for _, _, _, layout, _ in pictures do
    if not (File.Exists(Path.Combine(raw, layout + ".png"))) then
      fail $"the {layout} cover has not been rendered; run media.fsx covers first"

  let brand (directory: string) (requests: string list) =
    if
      run
        "dotnet"
        ([ "run"
           "--project"
           client
           "-c"
           "Release"
           "--no-build"
           "--"
           "--brand"
           directory ]
         @ requests)
      <> 0
    then
      fail "the client could not draw the name and the icons"

  brand raw [ for name, width, height, _, _ in pictures -> $"title:{name}-title.png:{width}x{height}" ]

  brand
    out
    [ "logo:library-logo.png:1280x720"
      "icon:shortcut.png:256x256"
      "icon:community.png:184x184" ]
  // The game's own window and executable use the same mark.
  brand (Path.Combine(root, "FootballEngine.Client", "Assets")) [ "icon:icon.png:256x256"; "ico:icon.ico:256x256" ]

  for name, width, height, layout, named in pictures do
    let cut =
      $"[0:v]scale={width}:{height}:force_original_aspect_ratio=increase:flags=lanczos,crop={width}:{height}"

    let file = Path.Combine(out, name + ".png")

    let arguments =
      [ "-y"; "-hide_banner"; "-i"; Path.Combine(raw, layout + ".png") ]
      @ (if named then
           [ "-i"
             Path.Combine(raw, name + "-title.png")
             "-filter_complex"
             cut + "[p];[p][1:v]overlay=format=rgb" ]
         else
           [ "-filter_complex"; cut ])
      @ [ "-frames:v"; "1"; "-pix_fmt"; "rgb24"; file ]

    match runQuiet "ffmpeg" arguments with
    | 0, _ -> printfn "  %s" file
    | _, errors -> fail $"{name} failed: {errors}"

  // Steam takes the community icon as a JPEG, which has no transparency: the corners go on the mark's own dark blue.
  match
    runQuiet
      "ffmpeg"
      [ "-y"
        "-hide_banner"
        "-f"
        "lavfi"
        "-i"
        "color=0x050B12:s=184x184"
        "-i"
        Path.Combine(out, "community.png")
        "-filter_complex"
        "overlay=format=rgb"
        "-frames:v"
        "1"
        "-q:v"
        "2"
        Path.Combine(out, "community.jpg") ]
  with
  | 0, _ -> File.Delete(Path.Combine(out, "community.png"))
  | _, errors -> fail $"the community icon failed: {errors}"
| "upload" :: names when not names.IsEmpty ->
  let files = names |> List.map (fun n -> Path.Combine(publishDir, n + ".mp4"))

  for file in files do
    if not (File.Exists file) then
      fail $"{file} does not exist; record it first"

  let attach = files |> List.collect (fun f -> [ "--attach"; f ])

  if
    run
      "gh"
      ([ "issue"
         "comment"
         mediaIssue
         "-R"
         repo
         "--body"
         "README clips: " + String.Join(", ", names) ]
       @ attach)
    <> 0
  then
    fail "gh could not attach the videos"

  // The comment lists the attachments in the order they were given.
  let info =
    ProcessStartInfo("gh", WorkingDirectory = root, UseShellExecute = false, RedirectStandardOutput = true)

  [ "api"; $"repos/{repo}/issues/{mediaIssue}/comments"; "-q"; ".[-1].body" ]
  |> List.iter info.ArgumentList.Add

  use child = Process.Start info
  let body = child.StandardOutput.ReadToEnd()
  child.WaitForExit()

  let links =
    body.Split('\n')
    |> Array.map _.Trim()
    |> Array.filter (fun l -> l.StartsWith "https://github.com/user-attachments/")

  for name, link in Seq.zip names links do
    printfn "  %s  %s" name link
| _ ->
  printfn
    "usage: dotnet fsi scripts/media.fsx catalog|clip|goals|doc|shots|ground|upload (see the header of scripts/media.fsx)"

  exit 2
