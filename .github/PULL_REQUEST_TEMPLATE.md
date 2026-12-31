## Summary

Explain what changed and why.

## Validation

List the checks you ran and their outcomes:

- [ ] `dotnet fantomas --check .`
- [ ] `dotnet fsi scripts/dev.fsx check` (build + fast test tier)
- [ ] `dotnet fsi scripts/dev.fsx hash` (report if the hash changed and why)
- [ ] Calibration run (`FootballEngine.Lab validate`) if match behaviour changed
- [ ] Screenshots or viewer captures checked if UI or 3D assets changed
- [ ] `CHANGELOG.md` and affected guides in `docs/` updated
