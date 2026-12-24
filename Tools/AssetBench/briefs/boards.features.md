# boards feature sheet (perimeter LED, tier fascias, scoreboard)

References, recorded in words, with no pixels kept here:

- Manufacturer stadium perimeter cabinets: 1600 x 900 mm screens on 10 mm pitch, depth 105 to 125 mm,
  front and rear service access, protective design for players, 6,000 nit.
- Supplier descriptions of perimeter systems: a soft module mask against player impact, and a rear bracket that
  adjusts the viewing angle.
- Daylight match photographs of pitch-side LED rings. Not kept: the downloads were rate-limited.

Built by `Tools/MatchViewer3D/StadiumKit/kit_pieces.py` (`adboard`, `led_ribbon`, `scoreboard`). Content is drawn
by `FootballEngine.Client/Match3D/Boards/` and the `led*` functions in `StadiumScene.wgsl`, and authored in
`Assets/MatchViewer/Boards/boards.json`.

## Runtime contract

| Item | Value |
|---|---|
| Pieces | `adboard`: one 1.6 m cabinet per instance, laid end to end. `led_ribbon`: a 10 m tier fascia. `scoreboard`: a 16 x 6.4 m screen. |
| Screen | a `led_screen` quad whose UV spans 0..1; the fascia's v runs past that for its bezel, which the shader draws as dark as its projected width allows. `kit.json` gives each screen its size and a `channel`: 0 perimeter, 1 fascia, 2 scoreboard. |
| Content | A strip is an 800 x 90 layer holding one creative, so a panel is as long as the screen is high times 800/90. The scoreboard is its own 1600 x 640 texture. Both are mipmapped. |
| Placement of content | `BoardRuns` chains screens that meet end to end and gives each instance its metres along the run and that run's panel length. A run holds whole panels and a creative is centred in each, so it crosses joints and follows curves unstretched and uncut, left to right from the pitch. The scoreboard uses its own UV. |
| Schedule | `BoardSchedule` is a pure function of viewing seconds and the goals so far, so fast playback never speeds the boards up. A takeover pauses the rotation, and a withdrawn goal slides off. Each channel gets a current layer, a next layer and a slide progress, packed into the camera uniform. |
| Depth | reversed float depth (`ReversedDepth`), so a screen recessed millimetres inside its bezel never z-fights at 200 m |
| Budget | `adboard` is a repeated piece: LOD0 at most 150 triangles, LOD1 60, LOD2 20. `vomitory`: LOD1 at most 60, keeping its front guard. |

## Features

| # | Feature | How it is built |
|---|---|---|
| 1 | A modular cabinet run with hairline joints every 1.6 m | one cabinet per instance, with no gap between neighbours. The joint is a 6 mm dark seam the shader filters by covered area. |
| 2 | Screen recessed inside a black bezel; aluminium cabinet behind it | the bezel is a frame, not a box face behind the screen, so no coplanar surfaces |
| 3 | Soft padded top cover against player impact | a rounded foam bolster swept along the top edge, matte black |
| 4 | Leans away from the pitch about 10 degrees, on rear struts with ground feet | two legs per cabinet and rubber foot pads; a service door with dark gaps and a galvanized latch on the back |
| 5 | A 10 mm diode grid visible up close | content sampled at diode centres, with round emitters in a dark mask. It fades to the area average once a pixel covers half a pitch. |
| 6 | Clean colour masses at broadcast distance; no shimmer or moire | mipmapped content sampled with real derivatives and filtered seams |
| 7 | Readable creatives: club and competition names, and sponsors | Skia vector art in Barlow Condensed (OFL), rendered once per match. Sponsors are invented. Club and competition names are whatever the loaded game data says. |
| 8 | Rotation with a quick slide every slot; never a strobe at any match speed | slot and slide time from `boards.json`, in viewing seconds; the fascia phase never repeats what the perimeter shows |
| 9 | Goal takeover in the scoring club's colours, home or away | when the score rises, every channel and the scoreboard slide to that club's goal creative, then the rotation resumes where it paused |
| 10 | LEDs dim off-axis; the black face reflects the sky | brightness scales with the viewing angle, and the face is shaded as a dark glossy material under the emission |
| 11 | Scoreboard shows both clubs' badges, their names at one size, the score and the minute | redrawn when the score or the minute changes; on a beam and posts below the roof truss's bottom chord, clear of the steel |

## Review captures

Native renders from a camera placed at each subject, never enlarged crops:

    ENABLE_GAMESCOPE_WSI=0 gamescope --backend headless -W 2560 -H 1440 -w 2560 -h 1440 -- \
      ./FootballEngine.Client --viewer-scenes <out> --shots-size 2560x1440 --match-seed 7 \
      --viewer-inspect Tools/AssetBench/shots/boards.json

Run it from the client's output directory, with an absolute path to the shot list. The fixed game scenes use the same
command without `--viewer-inspect`.

## Must not happen

- No broken hatching, stair-stepping or z-fighting at any distance.
- No mirrored text.
- Brightness must not pump when the diode grid fades in or out.
- No real sponsor brands or logos. Club badges are the game's own, drawn from the kit's colours (`ClubCrest.fs`).
- No stretched or cut creative on any run, straight or curved.
- No ambient occlusion on emissive screens.
- No strobing content.
