# player feature sheet (body, face, hair, beard, stature)

References: `~/Pictures/fe-refs/player/` (board.png; studied for proportion, skin, hair and beard only, never copied
into the repository). Built by `Tools/MatchViewer3D/ProAthlete/build_body.py` (body),
`build_hair_styles.py` (haircuts, beard shells, long sleeves) and painted by `paint_atlas.py`; the catalogue is
`appearance.json`. Kit and boots have their own sheets.

## Runtime contract

| Item | Value |
|---|---|
| Look | `PlayerLook` on every player (`FootballEngine.Core/Domain/PlayerLook.fs`): hair style and colour, beard, skin tone 1 to 10, boot colours, sleeves, preferred number. Derived from the player id and his country's `LookProfile` when the data names none; a mod's `Look` overrides field by field |
| Country profile | a country's content may carry `"Appearance": { "Preset": "eastAsia" }`, optionally with `"SkinTones"`: ten weights, lightest first, that replace the preset's skin scale. Presets: `neutral`, `northernEurope`, `westernEurope`, `southernEurope`, `southernCone`, `latinAmerica`, `brazil`, `northAmerica`, `westAfrica`, `southernAfrica`, `northAfricaMiddleEast`, `eastAsia`, `australasia`, `pacificIslands`. A country without the block gets `neutral`, every tone equally likely. Derivation hashes the player id and never draws from the world's random stream, so a profile changes looks and nothing else |
| Parts | one base body plus optional parts in `player.glb`: ten haircuts (parts 1 to 10), short and full beard shells (11, 12), long sleeves (13). The pack sorts the index buffer by part and records each part's index range; the viewer draws the base for every athlete and each part only for the runs of athletes who wear it |
| Colour | the atlas is neutral (shade, beard rank, brow and scalp mask, flush, hair density and coverage); skin, hair and beard colours come from the dress buffer |
| Stature | the posed body is scaled about the ground by height over the 180 cm reference, clamped to 0.8 to 1.23 (145 to 220 cm), so soles stay on the ground |
| Body | `player-shapes.bin` holds 31 axes (weight, muscle, shoulders, arms, jaw, nose and so on), each with a minus and a plus side that move vertices and joints of the base body. `AthleteShape.build` turns a `PlayerPhysique` (height, weight, strength, age) and the player id into one body when he takes a slot; the vertex shader only reads it. A chart solved offline over 52 to 110 kg and three levels of muscle gives the build, the id adds personal proportions and face, and the weight axis pays their volume back, so the body keeps the player's weight. Cloth and hair follow a smoothed copy of the skin's movement and are never left behind it; below the shoulders a shirt keeps a quarter of its width on a thinner man. No axis goes past 1.55 times the side it was modelled at. Hips, legs and feet keep their joints, so the authored motion and the ground contacts hold |
| Measures | targets for waist, hip, thigh, calf, arm and mass come from Petri et al. 2024 (Sports 12(3):69, 184 Serie A players); neck, chest, forearm and shoulder breadth are our own estimates. Between 64 and 94 kg at 1.80 m the worst error is 4.5 litres of volume, 6.1 cm at the hip (both on light, very muscular builds) and 2.2 cm at the chest; near 110 kg the body falls 5 to 14 % short of its volume |
| Muscle | girths aim over the squad mean (upper arm 10 %, calf 4.5 %, thigh 3.5 %, waist 3 % under), as an athlete in season. The painted relief of the muscles is scaled per player by `AthleteShape.definition`: strong men show more of it and softer ones less |
| Skin | micro-pore cells and a normal map for relief, a different softening per colour channel for light under the skin, and a thin oil film highlight (`AthleteSurface.wgsl`) |
| Standing | `Carriage.fs` stands a player at rest out of the captured ready crouch: nearly straight legs, weight on one leg at a time, open chest, head over the shoulders, hands at the sides or on the hips. Each player's timing comes from his seed. A throw takes only the arms, a fall takes the whole body by its own blend, and he bends his knees again 0.3 s before he plays a ball. Defending players keep the captured pose |
| Budget | base body 42,222 triangles; a player submits 43k to 46.5k with one haircut and the optional beard and sleeves, against 55,977 before parts became index ranges. There is no distance LOD |

## Features

| # | Feature (what the references show) | How it is built | Status |
|---|---|---|---|
| 1 | Clearly different statures and frames across a squad | a body of his own per player from height, weight, strength, age and id | close: six test athletes read apart from the front and from behind |
| 2 | Skin from very fair to very dark with warm undertones, lips and cheeks slightly flushed | ten measured-albedo tones; flush mask on lips and cheeks tinted per tone | close: tones are warmed toward a peach undertone and skin takes a share of soft scattered light, so the fairest tone no longer reads cool and the darkest keeps its form in shade |
| 3 | Eyebrows and a hairline in the player's hair colour | brow and scalp mask in the skin tile, coloured per player | matched |
| 4 | Haircuts from shaved to long and tied: buzz, fade, short, quiff, curly, afro, medium, ponytail, bun | ten shells grown from the scalp with a coverage fringe at the hairline and a side fade where the style has one | close: short cuts carry painted locks (anisotropic strands with shade and relief) and a thinned hairline; the grazing sheen is held down on the crown so a short cut never reads bald on top. Curly and afro shells are subdivided once and displaced by two noise scales (clumps and crowns), with painted coils, so their outline is lumpy; up close the afro is still one dark mass with no visible strands |
| 5 | Stubble, goatee and short and full beards that follow a real beard's lines | one beard rank field drawn by anatomical lines in the hairline's azimuth (moustache up to the nose, a cheek line falling from the sideburn to the nasolabial fold, sideburns that meet the hairline, a neck line under the jaw), shared by the painted skin and two shells; a style's threshold picks a nested region (goatee: moustache and chin) | close: a full beard reads as one connected growth from sideburn to sideburn; the moustache edge is trimmed and the cheek line thins over about a centimetre; the shells let a little skin through so a dark beard keeps its warmth; grey beards read salt and pepper |
| 6 | Long sleeves for some players | a separate sleeve part over the arm, hidden unless selected | matched: a ribbed wrist cuff in the club's trim colour |
| 7 | Boots in the player's own colourway | per-player boot and accent colours over the neutral boot tile | matched |

## Light on the face

The game's lights know nothing of a socket or a nostril, so `build_uv.py` casts rays from every vertex of the head and
`paint_atlas.py` darkens what the head hides from the sky, with a little blood in the folds. Lashes are a millimetre
along the open eye, found from the gap between the lids. Judge both on `dotnet fsi scripts/dev.fsx faces`: half of its
men walk the catalogue, half are drawn from real country profiles.

## Known limits

- With the hands on the hips the upper arm turns by about a right angle. The rig has no twist bones, so shoulder and
  elbow share the turn and the skin around the elbow stretches a little in close shots.
- The sleeve hem casts a hard shadow band on the upper arm in close shots: it is the real sun shadow at the shadow
  map's resolution, not a texture fault (checked with a material debug capture).
- There is no distance LOD: every athlete submits his full base body. Collapsing all athletes left the frame rate
  unchanged, so the frame cost lies elsewhere (crowd, stadium); an LOD earns its place only once that changes.
- Eyes take one of three iris colours mixed by skin and hair, so two men of the same colouring share theirs.
- The combed fringe ends in single strands whose tips break into dots within a head's length of the lens.
- The curly and afro shells cost about 3,200 and 3,400 triangles, against about 1,000 before.
- Stature scales stride and limbs with the body; ball contact sockets stay authored at 180 cm, so a very short or
  very tall player can touch the ball a few centimetres off.
- Country presets are broad regional mixes, not measured squad statistics; a mod reweighs its own country's skin
  scale. A player's look follows the country that generated him, not a later nationality change.

## Review

Captures with `python3 Tools/AssetBench/showcase.py` (recipes in `Tools/AssetBench/recipes/`), at the broadcast lens,
front, faces and back, plus one head-and-shoulders lens per athlete.
