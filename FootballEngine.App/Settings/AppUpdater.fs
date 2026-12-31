namespace FootballEngine

open System
open System.Diagnostics
open System.Formats.Tar
open System.IO
open System.IO.Compression
open System.Net.Http
open System.Net.Http.Headers
open System.Reflection
open System.Runtime.InteropServices
open System.Security.Cryptography
open System.Text.Json
open System.Text.RegularExpressions
open System.Threading
open System.Threading.Tasks

/// Offline-safe, integrity-checked self-updater against GitHub Releases.
module AppUpdater =

    [<Literal>]
    let Repository = "DeltaBitsSystem/FootballEngine"

    let private latestReleaseApiUrl =
        $"https://api.github.com/repos/{Repository}/releases/latest"

    [<Struct>]
    type SemVer =
        { Major: int
          Minor: int
          Patch: int
          PreRelease: string option }

        member this.Format() =
            match this.PreRelease with
            | Some pre -> $"{this.Major}.{this.Minor}.{this.Patch}-{pre}"
            | None -> $"{this.Major}.{this.Minor}.{this.Patch}"

    module SemVer =
        let private pattern =
            Regex(@"^v?(\d+)\.(\d+)\.(\d+)(?:-([0-9A-Za-z.-]+))?(?:\+[0-9A-Za-z.-]+)?$", RegexOptions.Compiled)

        let tryParse (text: string) : SemVer option =
            if String.IsNullOrWhiteSpace text then
                None
            else
                let m = pattern.Match(text.Trim())

                if not m.Success then
                    None
                else
                    let pre =
                        if m.Groups[4].Success && not (String.IsNullOrWhiteSpace m.Groups[4].Value) then
                            Some m.Groups[4].Value
                        else
                            None

                    Some
                        { Major = int m.Groups[1].Value
                          Minor = int m.Groups[2].Value
                          Patch = int m.Groups[3].Value
                          PreRelease = pre }

        let compare (a: SemVer) (b: SemVer) : int =
            let c1 = compare a.Major b.Major

            if c1 <> 0 then
                c1
            else
                let c2 = compare a.Minor b.Minor

                if c2 <> 0 then
                    c2
                else
                    let c3 = compare a.Patch b.Patch

                    if c3 <> 0 then
                        c3
                    else
                        match a.PreRelease, b.PreRelease with
                        | None, None -> 0
                        | Some _, None -> -1
                        | None, Some _ -> 1
                        | Some pa, Some pb -> StringComparer.Ordinal.Compare(pa, pb)

        let isNewer (candidate: SemVer) (current: SemVer) : bool = compare candidate current > 0

    type ReleaseAsset =
        { Name: string
          DownloadUrl: string
          SizeBytes: int64 }

    type ReleaseInfo =
        { Tag: string
          Version: SemVer
          HtmlUrl: string
          Notes: string
          Asset: ReleaseAsset option
          ExpectedSha256: string option }

    type UpdateCheckOutcome =
        | AlreadyUpToDate of current: SemVer
        | UpdateFound of ReleaseInfo

    let currentVersion () : SemVer =
        let asm =
            match Assembly.GetEntryAssembly() with
            | null -> Assembly.GetExecutingAssembly()
            | entry -> entry

        let info =
            asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            |> Option.ofObj
            |> Option.bind (fun attr -> SemVer.tryParse attr.InformationalVersion)

        match info with
        | Some v -> v
        | None ->
            let v = asm.GetName().Version

            if isNull v then
                { Major = 0
                  Minor = 1
                  Patch = 0
                  PreRelease = None }
            else
                { Major = max 0 v.Major
                  Minor = max 0 v.Minor
                  Patch = max 0 v.Build
                  PreRelease = None }

    let currentRuntimeId () : string =
        let os =
            if OperatingSystem.IsWindows() then "win"
            elif OperatingSystem.IsLinux() then "linux"
            elif OperatingSystem.IsMacOS() then "osx"
            else "unknown"

        let arch =
            match RuntimeInformation.ProcessArchitecture with
            | Architecture.X64 -> "x64"
            | Architecture.Arm64 -> "arm64"
            | Architecture.X86 -> "x86"
            | _ -> "unknown"

        $"{os}-{arch}"

    /// Development builds live inside bin/Debug or bin/Release trees and must never be overwritten in place.
    let isPackagedInstall (baseDir: string) : bool =
        if String.IsNullOrWhiteSpace baseDir then
            false
        else
            let normalized = baseDir.Replace('\\', '/').TrimEnd('/')

            let inDevBuild =
                normalized.Contains("/bin/Debug/", StringComparison.OrdinalIgnoreCase)
                || normalized.Contains("/bin/Release/", StringComparison.OrdinalIgnoreCase)
                || normalized.EndsWith("/bin/Debug", StringComparison.OrdinalIgnoreCase)
                || normalized.EndsWith("/bin/Release", StringComparison.OrdinalIgnoreCase)

            let exeName =
                if OperatingSystem.IsWindows() then
                    "FootballEngine.Client.exe"
                else
                    "FootballEngine.Client"

            not inDevBuild && File.Exists(Path.Combine(baseDir, exeName))

    let extractExpectedSha256 (assetName: string) (body: string) : string option =
        if String.IsNullOrWhiteSpace assetName || String.IsNullOrWhiteSpace body then
            None
        else
            let escaped = Regex.Escape assetName

            let standard =
                Regex($@"(?i)\b([0-9a-f]{{64}})\s+\*?`?{escaped}`?", RegexOptions.Multiline)

            let m = standard.Match body

            if m.Success then
                Some(m.Groups[1].Value.ToLowerInvariant())
            else
                let reversed =
                    Regex($@"(?i)`?{escaped}`?\s*[:|\s]+\s*`?([0-9a-f]{{64}})`?", RegexOptions.Multiline)

                let m2 = reversed.Match body

                if m2.Success then
                    Some(m2.Groups[1].Value.ToLowerInvariant())
                else
                    None

    let parseGitHubRelease (runtime: string) (json: string) : Result<ReleaseInfo, string> =
        try
            use doc = JsonDocument.Parse json
            let root = doc.RootElement

            let getString (name: string) =
                match root.TryGetProperty name with
                | true, el when el.ValueKind = JsonValueKind.String -> el.GetString()
                | _ -> ""

            let tag = getString "tag_name"
            let htmlUrl = getString "html_url"
            let body = getString "body"

            match SemVer.tryParse tag with
            | None -> Error $"Release tag '{tag}' is not a valid semantic version."
            | Some version ->
                let expectedExt = if runtime.StartsWith "win-" then ".zip" else ".tar.gz"
                let exactName = $"FootballEngine-{tag}-{runtime}{expectedExt}"
                let suffix = $"-{runtime}{expectedExt}"

                let assets =
                    match root.TryGetProperty "assets" with
                    | true, arr when arr.ValueKind = JsonValueKind.Array ->
                        [ for item in arr.EnumerateArray() do
                              let name =
                                  match item.TryGetProperty "name" with
                                  | true, el when el.ValueKind = JsonValueKind.String -> el.GetString()
                                  | _ -> ""

                              let url =
                                  match item.TryGetProperty "browser_download_url" with
                                  | true, el when el.ValueKind = JsonValueKind.String -> el.GetString()
                                  | _ -> ""

                              let size =
                                  match item.TryGetProperty "size" with
                                  | true, el when el.ValueKind = JsonValueKind.Number -> el.GetInt64()
                                  | _ -> 0L

                              if not (String.IsNullOrWhiteSpace name) && not (String.IsNullOrWhiteSpace url) then
                                  yield
                                      { Name = name
                                        DownloadUrl = url
                                        SizeBytes = size } ]
                    | _ -> []

                let matchedAsset =
                    assets
                    |> List.tryFind (fun a -> a.Name.Equals(exactName, StringComparison.OrdinalIgnoreCase))
                    |> Option.orElseWith (fun () ->
                        assets
                        |> List.tryFind (fun a -> a.Name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))

                let expectedHash =
                    matchedAsset |> Option.bind (fun a -> extractExpectedSha256 a.Name body)

                let summaryNotes =
                    body.Split([| "\r\n"; "\n" |], StringSplitOptions.None)
                    |> Array.takeWhile (fun line ->
                        not (line.TrimStart().StartsWith("<details", StringComparison.OrdinalIgnoreCase)))
                    |> String.concat "\n"
                    |> fun s -> s.Trim()

                Ok
                    { Tag = tag
                      Version = version
                      HtmlUrl =
                        if String.IsNullOrWhiteSpace htmlUrl then
                            $"https://github.com/{Repository}/releases/tag/{tag}"
                        else
                            htmlUrl
                      Notes = summaryNotes
                      Asset = matchedAsset
                      ExpectedSha256 = expectedHash }
        with ex ->
            Error $"Could not read release metadata: {ex.Message}"

    let private createHttpClient (timeoutSeconds: int) =
        let client = new HttpClient()
        client.Timeout <- TimeSpan.FromSeconds(float timeoutSeconds)

        client.DefaultRequestHeaders.UserAgent.Add(
            ProductInfoHeaderValue("FootballEngine", (currentVersion ()).Format())
        )

        client.DefaultRequestHeaders.Accept.Add(MediaTypeWithQualityHeaderValue("application/vnd.github+json"))
        client

    let checkForUpdateAsync
        (current: SemVer)
        (runtime: string)
        (ct: CancellationToken)
        : Task<Result<UpdateCheckOutcome, string>> =
        task {
            try
                use client = createHttpClient 10
                use! response = client.GetAsync(latestReleaseApiUrl, ct)

                if response.StatusCode = Net.HttpStatusCode.NotFound then
                    return Ok(AlreadyUpToDate current)
                elif not response.IsSuccessStatusCode then
                    return Error $"Update server returned HTTP {int response.StatusCode}."
                else
                    let! json = response.Content.ReadAsStringAsync(ct)

                    match parseGitHubRelease runtime json with
                    | Error err -> return Error err
                    | Ok info ->
                        if SemVer.isNewer info.Version current then
                            return Ok(UpdateFound info)
                        else
                            return Ok(AlreadyUpToDate current)
            with
            | :? OperationCanceledException -> return Error "Update check timed out."
            | :? HttpRequestException as ex -> return Error $"Could not reach GitHub Releases: {ex.Message}"
            | ex -> return Error $"Update check failed: {ex.Message}"
        }

    let private safeDestination (rootFull: string) (entryPath: string) : Result<string, string> =
        let cleaned = entryPath.Replace('\\', '/').TrimStart('/')

        if String.IsNullOrWhiteSpace cleaned then
            Ok rootFull
        else
            let fullDest = Path.GetFullPath(Path.Combine(rootFull, cleaned))

            let rootPrefix =
                if rootFull.EndsWith(Path.DirectorySeparatorChar) then
                    rootFull
                else
                    rootFull + string Path.DirectorySeparatorChar

            let comparison =
                if OperatingSystem.IsWindows() then
                    StringComparison.OrdinalIgnoreCase
                else
                    StringComparison.Ordinal

            if
                fullDest.StartsWith(rootPrefix, comparison)
                || fullDest.Equals(rootFull, comparison)
            then
                Ok fullDest
            else
                Error $"Archive entry '{entryPath}' escapes destination directory."

    let extractArchiveSafe (archivePath: string) (targetDir: string) : Result<string, string> =
        try
            if Directory.Exists targetDir then
                Directory.Delete(targetDir, true)

            Directory.CreateDirectory targetDir |> ignore
            let rootFull = Path.GetFullPath targetDir

            let extractResult =
                if archivePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) then
                    use archive = ZipFile.OpenRead archivePath
                    let mutable error: string option = None

                    for entry in archive.Entries do
                        if error.IsNone then
                            match safeDestination rootFull entry.FullName with
                            | Error err -> error <- Some err
                            | Ok dest ->
                                if entry.FullName.EndsWith "/" || entry.FullName.EndsWith "\\" then
                                    Directory.CreateDirectory dest |> ignore
                                else
                                    Directory.CreateDirectory(Path.GetDirectoryName dest) |> ignore
                                    entry.ExtractToFile(dest, true)

                    match error with
                    | Some err -> Error err
                    | None -> Ok()
                elif archivePath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) then
                    use fileStream = File.OpenRead archivePath
                    use gzip = new GZipStream(fileStream, CompressionMode.Decompress)
                    use reader = new TarReader(gzip)
                    let mutable error: string option = None
                    let mutable entry = reader.GetNextEntry()

                    while not (isNull entry) && error.IsNone do
                        match safeDestination rootFull entry.Name with
                        | Error err -> error <- Some err
                        | Ok dest ->
                            match entry.EntryType with
                            | TarEntryType.Directory -> Directory.CreateDirectory dest |> ignore
                            | TarEntryType.RegularFile
                            | TarEntryType.V7RegularFile ->
                                Directory.CreateDirectory(Path.GetDirectoryName dest) |> ignore
                                entry.ExtractToFile(dest, true)
                            | _ -> ()

                        entry <- reader.GetNextEntry()

                    match error with
                    | Some err -> Error err
                    | None -> Ok()
                else
                    Error $"Unsupported archive format: {Path.GetFileName archivePath}"

            match extractResult with
            | Error err -> Error err
            | Ok() ->
                // Archives wrap the payload in a single top-level folder (FootballEngine-<runtime>/).
                let topDirs = Directory.GetDirectories rootFull
                let topFiles = Directory.GetFiles rootFull

                let payloadDir =
                    if topFiles.Length = 0 && topDirs.Length = 1 then
                        topDirs[0]
                    else
                        rootFull

                Ok payloadDir
        with ex ->
            Error $"Failed to extract update archive: {ex.Message}"

    let computeFileSha256 (path: string) : string =
        use stream = File.OpenRead path
        let hash = SHA256.HashData stream
        Convert.ToHexString(hash).ToLowerInvariant()

    let downloadAndStageAsync (release: ReleaseInfo) (ct: CancellationToken) : Task<Result<string, string>> =
        task {
            match release.Asset with
            | None -> return Error $"No downloadable package was found for {currentRuntimeId ()}."
            | Some asset ->
                try
                    let updatesRoot = Path.Combine(AppPaths.gameDirectory (), "updates", release.Tag)
                    Directory.CreateDirectory updatesRoot |> ignore
                    let archivePath = Path.Combine(updatesRoot, asset.Name)
                    let extractDir = Path.Combine(updatesRoot, "staged")

                    use client = createHttpClient 300
                    use! response = client.GetAsync(asset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct)

                    if not response.IsSuccessStatusCode then
                        return Error $"Download failed with HTTP {int response.StatusCode}."
                    else
                        use! src = response.Content.ReadAsStreamAsync(ct)
                        use dst = File.Create archivePath
                        do! src.CopyToAsync(dst, ct)
                        dst.Close()

                        let hashOk =
                            match release.ExpectedSha256 with
                            | Some expected ->
                                let actual = computeFileSha256 archivePath

                                if actual.Equals(expected, StringComparison.OrdinalIgnoreCase) then
                                    true
                                else
                                    File.Delete archivePath
                                    false
                            | None -> true

                        if not hashOk then
                            return Error "Downloaded package failed SHA-256 integrity verification."
                        else
                            match extractArchiveSafe archivePath extractDir with
                            | Error err -> return Error err
                            | Ok payloadDir ->
                                let exeName =
                                    if OperatingSystem.IsWindows() then
                                        "FootballEngine.Client.exe"
                                    else
                                        "FootballEngine.Client"

                                if not (File.Exists(Path.Combine(payloadDir, exeName))) then
                                    return Error $"Extracted update is missing {exeName}."
                                else
                                    return Ok payloadDir
                with
                | :? OperationCanceledException -> return Error "Update download was cancelled."
                | ex -> return Error $"Update download failed: {ex.Message}"
        }

    let openReleasePage (url: string) : Result<unit, string> =
        try
            if not (url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) then
                Error "Refused to open non-GitHub release URL."
            else
                let info = ProcessStartInfo(url, UseShellExecute = true)
                Process.Start info |> ignore
                Ok()
        with ex ->
            Error $"Could not open browser: {ex.Message}"

    /// Launches a detached helper that waits for this process to exit, replaces the installed files and restarts the game.
    let applyAndRestart (stagedDir: string) (installDir: string) : Result<unit, string> =
        if not (Directory.Exists stagedDir) then
            Error "Staged update folder no longer exists."
        elif not (isPackagedInstall installDir) then
            Error "Self-update only applies to packaged installs, not source builds."
        else
            try
                let pid = Environment.ProcessId
                let helperDir = Path.Combine(AppPaths.gameDirectory (), "updates")
                Directory.CreateDirectory helperDir |> ignore

                if OperatingSystem.IsWindows() then
                    let scriptPath = Path.Combine(helperDir, "apply-update.cmd")
                    let exePath = Path.Combine(installDir, "FootballEngine.Client.exe")

                    let script =
                        String.concat
                            "\r\n"
                            [ "@echo off"
                              "setlocal"
                              $"set PID={pid}"
                              $"set SRC={stagedDir}"
                              $"set DST={installDir}"
                              ":waitloop"
                              "tasklist /FI \"PID eq %PID%\" 2>NUL | find /I \"%PID%\" >NUL"
                              "if not errorlevel 1 ("
                              "  timeout /t 1 /nobreak >NUL"
                              "  goto waitloop"
                              ")"
                              "robocopy \"%SRC%\" \"%DST%\" /E /NFL /NDL /NJH /NJS /R:5 /W:1 >NUL"
                              $"start \"\" \"{exePath}\""
                              "rmdir /S /Q \"%SRC%\" >NUL 2>&1"
                              "endlocal" ]

                    File.WriteAllText(scriptPath, script)

                    let info =
                        ProcessStartInfo(
                            "cmd.exe",
                            $"/c \"{scriptPath}\"",
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            WorkingDirectory = helperDir
                        )

                    Process.Start info |> ignore
                    Ok()
                else
                    let scriptPath = Path.Combine(helperDir, "apply-update.sh")
                    let exePath = Path.Combine(installDir, "FootballEngine.Client")

                    let escape (s: string) = s.Replace("'", "'\\''")

                    let script =
                        String.concat
                            "\n"
                            [ "#!/bin/sh"
                              $"PID={pid}"
                              $"SRC='{escape stagedDir}'"
                              $"DST='{escape installDir}'"
                              $"EXE='{escape exePath}'"
                              "while kill -0 \"$PID\" 2>/dev/null; do sleep 0.5; done"
                              "cp -a \"$SRC\"/. \"$DST\"/"
                              "chmod +x \"$EXE\""
                              "nohup \"$EXE\" >/dev/null 2>&1 &"
                              "rm -rf \"$SRC\"" ]

                    File.WriteAllText(scriptPath, script)

                    let info =
                        ProcessStartInfo(
                            "/bin/sh",
                            $"\"{scriptPath}\"",
                            UseShellExecute = false,
                            CreateNoWindow = true,
                            WorkingDirectory = helperDir
                        )

                    Process.Start info |> ignore
                    Ok()
            with ex ->
                Error $"Could not launch updater: {ex.Message}"
