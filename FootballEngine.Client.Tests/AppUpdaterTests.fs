module FootballEngine.Client.Tests.AppUpdaterTests

open System
open System.IO
open System.IO.Compression
open Expecto
open FootballEngine

[<Tests>]
let tests =
    testList
        "FootballEngine.Client.AppUpdater"
        [ test "SemVer parses standard, v-prefixed, prerelease and build-metadata versions and orders them" {
              let v010Rc1 = AppUpdater.SemVer.tryParse "0.1.0-rc.1" |> Option.get
              let v010 = AppUpdater.SemVer.tryParse "v0.1.0+abc1234" |> Option.get
              let v011 = AppUpdater.SemVer.tryParse "0.1.1" |> Option.get
              let v020 = AppUpdater.SemVer.tryParse "v0.2.0" |> Option.get
              let v100 = AppUpdater.SemVer.tryParse "1.0.0" |> Option.get

              Expect.equal (v010.Format()) "0.1.0" "strips v prefix and build metadata"
              Expect.isTrue (AppUpdater.SemVer.isNewer v010 v010Rc1) "stable beats prerelease"
              Expect.isTrue (AppUpdater.SemVer.isNewer v011 v010) "patch bump is newer"
              Expect.isTrue (AppUpdater.SemVer.isNewer v020 v011) "minor bump is newer"
              Expect.isTrue (AppUpdater.SemVer.isNewer v100 v020) "major bump is newer"
              Expect.isFalse (AppUpdater.SemVer.isNewer v010 v010) "equal version is not newer"
              Expect.isNone (AppUpdater.SemVer.tryParse "not-a-version") "invalid tag returns None"
          }

          test "parseGitHubRelease selects the platform asset and extracts its inline SHA-256 checksum" {
              let winHash = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef"
              let linuxHash = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210"

              let json =
                  $$"""
                  {
                    "tag_name": "v0.2.0",
                    "html_url": "https://github.com/DeltaBitsSystem/FootballEngine/releases/tag/v0.2.0",
                    "body": "### Highlights\nBetter set pieces.\n\n<details>\n<summary>SHA-256 checksums</summary>\n\n```\n{{winHash}}  FootballEngine-v0.2.0-win-x64.zip\n{{linuxHash}}  FootballEngine-v0.2.0-linux-x64.tar.gz\n```\n</details>",
                    "assets": [
                      {
                        "name": "FootballEngine-v0.2.0-win-x64.zip",
                        "browser_download_url": "https://github.com/DeltaBitsSystem/FootballEngine/releases/download/v0.2.0/FootballEngine-v0.2.0-win-x64.zip",
                        "size": 95000000
                      },
                      {
                        "name": "FootballEngine-v0.2.0-linux-x64.tar.gz",
                        "browser_download_url": "https://github.com/DeltaBitsSystem/FootballEngine/releases/download/v0.2.0/FootballEngine-v0.2.0-linux-x64.tar.gz",
                        "size": 91000000
                      }
                    ]
                  }
                  """

              let win = AppUpdater.parseGitHubRelease "win-x64" json
              let linux = AppUpdater.parseGitHubRelease "linux-x64" json

              match win with
              | Error err -> failtest $"expected win release, got error: {err}"
              | Ok rel ->
                  Expect.equal rel.Tag "v0.2.0" "tag parsed"
                  Expect.equal (rel.Asset |> Option.map _.Name) (Some "FootballEngine-v0.2.0-win-x64.zip") "win asset"
                  Expect.equal rel.ExpectedSha256 (Some winHash) "win sha256 parsed from body"
                  Expect.isFalse (rel.Notes.Contains("<details")) "details block trimmed from summary notes"

              match linux with
              | Error err -> failtest $"expected linux release, got error: {err}"
              | Ok rel ->
                  Expect.equal
                      (rel.Asset |> Option.map _.Name)
                      (Some "FootballEngine-v0.2.0-linux-x64.tar.gz")
                      "linux asset"

                  Expect.equal rel.ExpectedSha256 (Some linuxHash) "linux sha256 parsed from body"
          }

          test "extractArchiveSafe unpacks valid nested zip and rejects path traversal entries" {
              let work = Path.Combine(Path.GetTempPath(), $"fe-updater-test-{Guid.NewGuid():N}")
              Directory.CreateDirectory work |> ignore

              try
                  let goodZip = Path.Combine(work, "good.zip")

                  do
                      use archive = ZipFile.Open(goodZip, ZipArchiveMode.Create)
                      let entry = archive.CreateEntry("FootballEngine-win-x64/FootballEngine.Client.exe")
                      use writer = new StreamWriter(entry.Open())
                      writer.Write("binary-payload")

                  let outGood = Path.Combine(work, "out-good")

                  match AppUpdater.extractArchiveSafe goodZip outGood with
                  | Error err -> failtest $"expected valid zip to extract: {err}"
                  | Ok payload ->
                      Expect.isTrue
                          (File.Exists(Path.Combine(payload, "FootballEngine.Client.exe")))
                          "unwraps top-level package folder"

                  let badZip = Path.Combine(work, "bad.zip")

                  do
                      use archive = ZipFile.Open(badZip, ZipArchiveMode.Create)
                      let entry = archive.CreateEntry("../escape.txt")
                      use writer = new StreamWriter(entry.Open())
                      writer.Write("evil")

                  let outBad = Path.Combine(work, "out-bad")

                  match AppUpdater.extractArchiveSafe badZip outBad with
                  | Ok _ -> failtest "expected traversal entry to be rejected"
                  | Error msg -> Expect.stringContains msg "escapes" "reports path traversal"
              finally
                  if Directory.Exists work then
                      Directory.Delete(work, true)
          }

          test "isPackagedInstall rejects bin/Release and bin/Debug source builds" {
              Expect.isFalse
                  (AppUpdater.isPackagedInstall "C:/Users/Dev/FootballEngine/FootballEngine.Client/bin/Release/net11.0")
                  "never overwrites source Release bin"

              Expect.isFalse
                  (AppUpdater.isPackagedInstall "/home/dev/FootballEngine/FootballEngine.Client/bin/Debug/net11.0")
                  "never overwrites source Debug bin"
          } ]
