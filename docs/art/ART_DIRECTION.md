# Art direction

The single reference every asset is judged against. If an asset is "fine" but does not follow this page, it is
not fine: inconsistency is what makes a game look cheap, more than a missing detail does.

## The look: broadcast realism, clean

The match should read like a well produced television broadcast on a clear day.

* **Real proportions, real scale, physically based materials.** A goal is 7.32 m by 2.44 m, a seat is 45 cm high,
  painted steel behaves like painted steel. Never "game sized" props.
* **Restrained surface detail.** Clean, maintained, professional venues. No grime, rust streaks or decals for the
  sake of detail. Wear appears only where football really wears things (goalmouth turf, touchline runoff).
* **Readable first.** Team colours, the ball, the lines and the players must read at every camera. Furniture and
  architecture are neutral and recede: white, light greys, charcoal, glass. Club colour appears only on surfaces that
  carry identity (seats, primary steel, boards).
* **Craft in the shapes, not the noise.** Quality comes from correct silhouettes, joints, bevels, thicknesses and
  how parts connect. A crisp joint between a post and a crossbar is worth more than a scratched texture.
* **Original.** Everything is authored here: no photographs, scans, stock textures or third-party meshes as final
  content. No real brands, logos or kit designs.

## What the player actually sees

Every asset is designed for the distance it is seen from. Pixel density at 1080p, from `ViewerCamera.fs`:

| Camera | Typical distance to subject | Vertical FOV | Pixels per metre at 1080p |
|---|---|---|---|
| Close up | 7.4 m | 32° | about 250 |
| Behind the goal | 6 to 60 m | 48° | 170 at the goal mouth, 20 at midfield |
| Broadcast | 48 m | 30° | about 42 |
| Touchline | 25 to 45 m | 40° | 35 to 60 |
| Tactical | 80 m and more | 60° | about 11 |

Consequences:

* A feature smaller than **one pixel at the closest camera that shows it** is noise. Put it in the normal or
  roughness map, or leave it out.
* A geometric feature should span **at least three pixels** at that camera, or it shimmers in motion.
* Silhouettes matter at every distance; interior detail only where the close cameras reach.
* Lower LODs must keep the silhouette and the colour masses. Losing a bevel at 40 m is fine; losing a crossbar
  is not.

## Lighting the assets are judged under

Daylight first: a clear sky, sun about 40 to 55 degrees high, AgX view transform, no bloom or grading to hide
defects. Night and rain are made in the shaders from the same clear day (`MatchSky.fs`), so no
albedo is authored for them; check a new asset under them with `dotnet fsi scripts/dev.fsx viewer sky`. Never bake lighting or ambient
occlusion into albedo.

## Materials

Values are linear, roughness is perceptual (Principled BSDF).

| Material | Albedo | Roughness | Notes |
|---|---|---|---|
| Painted steel, white | 0.75 to 0.82 | 0.35 to 0.5 | Powder coat. Never pure white: 1.0 albedo blows out in sun. |
| Painted steel, charcoal | 0.04 to 0.07 | 0.4 to 0.55 | |
| Galvanised steel | 0.55 to 0.65, metallic | 0.35 to 0.6 | Mottled roughness, not mottled colour. |
| Concrete | 0.35 to 0.5 | 0.75 to 0.9 | |
| Seat plastic | club tint | 0.35 to 0.5 | |
| Glass | 0.04 reflectance | 0.02 to 0.1 | Transmission, never opaque blue. |
| Net and flag cloth | 0.7 to 0.85 | 0.7 to 0.9 | Thin geometry or alpha; reads as a mass, not as strands, beyond 20 m. |
| Grass | from the surface pack | 0.6 to 0.85 | Owned by the pitch renderer. |

Club colours and kit colours are runtime tints over neutral albedo. An asset never bakes a club colour.

## Budgets

Triangles per instance, per LOD (LOD0 near, LOD1 from 40 m, LOD2 from 110 m; the kit LOD rule in `kit.json`).

| Category | LOD0 | LOD1 | LOD2 | Textures |
|---|---|---|---|---|
| Pitch furniture (goal, flags, benches) | 2,500 | 900 | 250 | shared kit materials |
| Repeated stadium pieces (seats, rails) | 150 | 60 | 20 | shared kit materials |
| Unique stadium pieces (towers, gantry, scoreboard) | 6,000 | 2,000 | 500 | shared kit materials |
| Ball | 8,000 | 2,000 | | runtime palette |
| Player | from the player pipeline | | | 2K atlas |

Players, spectators and seats do not switch at those distances. The viewer builds steps between their authored levels
when it loads them and draws the one that is off by about a pixel in the picture (`AthleteDetail.fs`, `StandDetail.fs`).

A budget is a ceiling, not a target. Spend triangles on silhouette and joints first.

## References

Store no photographs in the repository. A brief names its references in words with real dimensions (regulation
sizes, manufacturer catalogue dimensions, measured photographs the author looked at) and the bench renders are the
visual record. If a reference image is needed while authoring, keep it outside the repository.
