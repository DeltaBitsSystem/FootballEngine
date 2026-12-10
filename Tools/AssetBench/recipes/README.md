# Appearance recipes

A recipe describes one athlete: stature, weight, look and the kit he wears. It uses the same keys and the same
validation as a mod's player (`Height`, `Weight`, `Look`) and club (`Kit`), so a look that works here works in a mod.
`recipe.schema.json` describes the format for editors; `ResolvedWorldData.parseAppearanceRecipe` in Core is the
authority and reports each mistake with its JSON path.

| Key | Required | Meaning |
|---|---|---|
| `Name` | yes | label of the athlete |
| `Height` | yes | centimetres, 145 to 220; the viewer scales the rig by height over 180 cm |
| `Weight` | yes | kilograms, 45 to 130; picks the build from body-mass index when `Look.Build` is absent |
| `Look` | no | any of `HairStyle`, `HairColour`, `Beard`, `SkinTone` (1 to 10), `BootColour`, `BootAccent`, `Sleeves`, `Build`, `ShirtNumber`; each one left out is derived |
| `Kit` | yes | `Primary`, `Secondary`, optional `Trim` (all `#RRGGBB`) and `Pattern` (Plain, Sash, Stripes, Hoops, Band, Halves) |

## Showcase

```bash
dotnet build FootballEngine.Client/FootballEngine.Client.fsproj -c Release
python3 Tools/AssetBench/showcase.py Tools/AssetBench/recipes/compact-playmaker.json Tools/AssetBench/recipes/tall-striker.json --out /tmp/showcase
```

The client plays the seeded demo match, replaces the first home outfield starters with the recipes (presentation
only: the match never sees them), stands them side by side near the main-stand touchline and captures four lenses:
the broadcast camera at its usual subject size, the front, the faces and the back (`row-tv`, `row-front`,
`row-faces`, `row-back`), then `face-1` onward: one head-and-shoulders lens per athlete, in recipe order.
The row lenses back off until the whole row fits the frame left of the HUD strip. A bad recipe stops the run before
any capture and names the path of each mistake. `--client` points at another build; the run uses `gamescope` when it
is installed so captures do not depend on the desktop.

The four staging archetypes:

| Recipe | Athlete |
|---|---|
| `compact-playmaker.json` | 1.70 m, short brown hair, full beard, number 10, striped shirt |
| `tall-striker.json` | 1.95 m, blond hair in a bun, clean-shaven, number 9, plain shirt |
| `winger-afro.json` | 1.83 m, lean, skin tone 9 with a black afro and stubble, long sleeves with a trim cuff, hooped shirt |
| `veteran-defender.json` | 1.88 m, stocky, grey fade and short beard, number 4, sashed shirt |
