// Generates FootballEngine.Client/Views/Ui/IconData.fs from Tabler Icons (MIT), pinned below.
//
//   dotnet fsi scripts/icons.fsx
//
// Every IconKind maps to one Tabler icon: an outline icon is drawn as 2-unit strokes on a 24-unit grid with round
// caps and joins, which is how Fenix strokes a glyph; a name starting with "filled/" is drawn filled. A kind Tabler
// has no icon for is drawn here, in the same grid and stroke. To change an icon, change the table and run the script.

open System
open System.IO
open System.Net.Http
open System.Text
open System.Text.Json

let version = "3.60.0"

let icons =
  [ "AccountGroupOutline", "users-group"
    "AccountTieOutline", "tie"
    "AlertCircle", "filled/alert-circle"
    "AlertCircleOutline", "alert-circle"
    "AlertOutline", "alert-triangle"
    "Ambulance", "ambulance"
    "ArrowDownBoldCircleOutline", "circle-arrow-down"
    "ArrowDownCircleOutline", "circle-arrow-down"
    "ArrowLeft", "arrow-left"
    "ArrowRight", "arrow-right"
    "ArrowUpBold", "arrow-big-up"
    "ArrowUpBoldCircleOutline", "circle-arrow-up"
    "ArrowUpCircleOutline", "circle-arrow-up"
    "Bandage", "bandage"
    "BankOutline", "building-bank"
    "BatteryCharging", "battery-vertical-charging"
    "Binoculars", "binoculars"
    "Brain", "brain"
    "Briefcase", "briefcase"
    "Bullhorn", "speakerphone"
    "CakeVariantOutline", "cake"
    "CalendarMonthOutline", "calendar-month"
    "Card", "filled/rectangle-vertical"
    "CardOutline", "rectangle-vertical"
    "ChartBar", "chart-bar"
    "ChartBellCurve", "chart-area-line"
    "CheckCircle", "filled/circle-check"
    "CheckCircleOutline", "circle-check"
    "ChevronDown", "chevron-down"
    "ChevronLeft", "chevron-left"
    "ChevronRight", "chevron-right"
    "ChevronUp", "chevron-up"
    "Close", "x"
    "CloseCircleOutline", "circle-x"
    "CloseNetwork", "plug-connected-x"
    "CogOutline", "settings"
    "ContentCopy", "copy"
    "ContentPaste", "clipboard"
    "ContentSave", "device-floppy"
    "ContentSaveOutline", "device-floppy"
    "CurrencyUsd", "currency-dollar"
    "Dumbbell", "barbell"
    "EmailOutline", "mail"
    "EmoticonHappyOutline", "mood-smile"
    "EmoticonSadOutline", "mood-sad"
    "ExpandAll", "arrows-maximize"
    "FastForward", "player-track-next"
    "FileDocumentEditOutline", "file-pencil"
    "FileDocumentOutline", "file-text"
    "FilterOutline", "filter"
    "Flag", "filled/flag"
    "FlagCheckered", "flag-2"
    "FlagOutline", "flag"
    "FlagVariant", "flag-2"
    "FolderOutline", "folder"
    "FootballPitch", "soccer-field"
    "Glove", "hand-stop"
    "HandBackLeft", "hand-stop"
    "HandshakeOutline", "heart-handshake"
    "HeadCogOutline", "brain"
    "HeartPulse", "heartbeat"
    "HelpCircleOutline", "help-circle"
    "History", "history"
    "HomeOutline", "home"
    "Hourglass", "hourglass"
    "InboxArrowDown", "inbox"
    "InformationOutline", "info-circle"
    "LightningBolt", "bolt"
    "Magnify", "search"
    "MailOutline", "mail"
    "Menu", "menu-2"
    "Minus", "minus"
    "Palette", "palette"
    "Pause", "player-pause"
    "PencilOutline", "pencil"
    "Play", "player-play"
    "PlayCircleOutline", "circle-caret-right"
    "Plus", "plus"
    "ProgressClock", "clock-hour-4"
    "Redo", "arrow-forward-up"
    "Refresh", "refresh"
    "Rewind", "player-track-prev"
    "Run", "run"
    "RunFast", "run"
    "School", "school"
    "Shield", "filled/shield"
    "ShieldOutline", "shield"
    "ShoeCleat", "shoe"
    "ShoeSneaker", "shoe"
    "SkipNext", "player-skip-forward"
    "SkipPrevious", "player-skip-back"
    "Soccer", "ball-football"
    "SoccerField", "soccer-field"
    "SortVariant", "sort-descending"
    "Stadium", "building-stadium"
    "Star", "filled/star"
    "StarOutline", "star"
    "Stop", "player-stop"
    "SwapHorizontal", "arrows-exchange"
    "SwapHorizontalCircleOutline", "arrows-exchange-2"
    "Target", "target"
    "TrashCanOutline", "trash"
    "TrendingUp", "trending-up"
    "Trophy", "filled/trophy"
    "TrophyOutline", "trophy"
    "Undo", "arrow-back-up"
    "Upload", "upload"
    "Whistle", "own/whistle"
    "Globe", "world" ]

/// Kinds Tabler has no icon for, drawn on Tabler's grid: 2-unit strokes, round caps, 2 units of margin.
let own =
  Map
    [ "whistle",
      [ "M2 14a6 6 0 1 0 12 0a6 6 0 1 0 -12 0"
        "M8 8h12a1 1 0 0 1 1 1v2a1 1 0 0 1 -1 1h-6.5"
        "M8 14h.01" ] ]

let root = Path.GetFullPath(Path.Combine(__SOURCE_DIRECTORY__, ".."))
let cache = Path.Combine(root, "artifacts", "icons", $"tabler-{version}")

let package =
  let marker = Path.Combine(cache, "package", "tabler-nodes-outline.json")

  if not (File.Exists marker) then
    Directory.CreateDirectory cache |> ignore
    use http = new HttpClient()
    let url = $"https://registry.npmjs.org/@tabler/icons/-/icons-{version}.tgz"
    printfn "downloading %s" url
    let archive = Path.Combine(cache, "icons.tgz")
    File.WriteAllBytes(archive, http.GetByteArrayAsync(url).Result)
    use tar = Diagnostics.Process.Start("tar", [| "-xzf"; archive; "-C"; cache |])
    tar.WaitForExit()

    if tar.ExitCode <> 0 then
      failwithf "tar could not extract %s" archive

  Path.Combine(cache, "package")

let nodes (style: string) =
  use doc =
    JsonDocument.Parse(File.ReadAllText(Path.Combine(package, $"tabler-nodes-{style}.json")))

  doc.RootElement.EnumerateObject()
  |> Seq.map (fun icon ->
    let paths =
      [ for node in icon.Value.EnumerateArray() do
          let tag = node[0].GetString()

          if tag <> "path" then
            failwithf "%s: <%s> is not a path; convert it before using this icon" icon.Name tag

          node[1].GetProperty("d").GetString() ]

    icon.Name, paths)
  |> Map.ofSeq

let outline, filled = nodes "outline", nodes "filled"

let resolve (kind: string) (source: string) =
  let lookup (set: Map<string, string list>) name =
    match set.TryFind name with
    | Some paths -> paths
    | None -> failwithf "%s: Tabler %s has no icon %s" kind version source

  match source.Split('/', 2) with
  | [| "filled"; name |] -> lookup filled name, true
  | [| "own"; name |] -> own[name], false
  | _ -> lookup outline source, false

let licence =
  File.ReadAllLines(Path.Combine(package, "LICENSE"))
  |> Array.map (fun line -> ("// " + line).TrimEnd())

let quote (s: string) = "\"" + s.Replace("\"", "\\\"") + "\""

let text =
  let sb = StringBuilder()
  let line (s: string) = sb.AppendLine s |> ignore
  line "// <auto-generated>"
  line $"// Generated by scripts/icons.fsx from Tabler Icons {version} (https://tabler.io/icons). Do not edit by hand."
  line "// Tabler Icons are used under the MIT License:"
  line "//"
  licence |> Array.iter line
  line "// </auto-generated>"
  line ""
  line "namespace FootballEngine.Views"
  line ""
  line "open FootballEngine"
  line ""
  line "module IconData ="
  line "    let paths (kind: IconKind) : string list ="
  line "        match kind with"

  let resolved = icons |> List.map (fun (kind, source) -> kind, resolve kind source)

  for kind, (paths, _) in resolved do
    let items = paths |> List.map quote |> String.concat "; "
    line $"        | IconKind.{kind} -> [ {items} ]"

  line ""
  line "    let filled (kind: IconKind) : bool ="
  line "        match kind with"

  for kind, _ in resolved |> List.filter (fun (_, (_, isFilled)) -> isFilled) do
    line $"        | IconKind.{kind}"

  line "            -> true"
  line "        | _ -> false"
  sb.ToString()

let target =
  Path.Combine(root, "FootballEngine.Client", "Views", "Ui", "IconData.fs")

File.WriteAllText(target, text)
printfn "wrote %s (%d icons)" (Path.GetRelativePath(root, target)) icons.Length
