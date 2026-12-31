# Releasing FootballEngine

How to cut a versioned release (`v0.1.0`, `v0.2.0`, ..., `v1.0.0`). FootballEngine follows [Semantic Versioning](https://semver.org/) and keeps a single version source of truth in the root `VERSION` file.

## Versioning rules

* `0.x.0` minor releases ship new features, match calibration improvements, visual upgrades or career systems on the road to `1.0.0`.
* `0.x.y` patch releases fix bugs, crashes or regressions.
* Pre-releases use a hyphenated suffix such as `0.2.0-rc.1`; GitHub Actions automatically marks any tag containing `-` as a pre-release.

## Steps to cut a release

1. **Verify the working tree is green on `master`:**

   ```bash
   dotnet fantomas --check .
   dotnet fsi scripts/dev.fsx check
   dotnet fsi scripts/dev.fsx hash
   ```

2. **Update `VERSION` and `CHANGELOG.md`:**

   * Write the new version (for example `0.2.0`) to `VERSION`.
   * Run `dotnet fsi scripts/dev.fsx version` to verify it is valid SemVer.
   * Move the items under `## [Unreleased]` in `CHANGELOG.md` into `## [0.2.0] - YYYY-MM-DD`, leaving an empty `## [Unreleased]` heading above it, and update the comparison links at the bottom of `CHANGELOG.md`.
   * If milestone status changed, update `ROADMAP.md` and `README.md`.

3. **Commit the release preparation on `master`:**

   ```bash
   git add VERSION CHANGELOG.md ROADMAP.md README.md
   git commit -m "chore(release): prepare v0.2.0"
   ```

4. **Create an annotated tag and push both `master` and the tag:**

   ```bash
   git tag -a v0.2.0 -m "Release v0.2.0"
   git push origin master
   git push origin v0.2.0
   ```

## What GitHub Actions does automatically

Pushing a `v*.*.*` tag triggers `.github/workflows/release.yml`:

1. `verify` checks that the tag matches `VERSION` and that `CHANGELOG.md` contains a matching `## [X.Y.Z]` section.
2. `publish` builds native self-contained single-file packages on `windows-latest` (`win-x64`) and `ubuntu-latest` (`linux-x64`), running headless smoke tests on Linux and verifying required runtime files on Windows.
3. `create-release` generates a friendly release page with the changelog notes, inline collapsible SHA-256 checksums (read automatically by the in-game updater) and only the two platform archives (`win-x64.zip` and `linux-x64.tar.gz`) attached.

If a release build ever needs to be re-run for an existing tag, trigger the **Release** workflow manually from the GitHub Actions tab (`workflow_dispatch`) and pass the tag name.
