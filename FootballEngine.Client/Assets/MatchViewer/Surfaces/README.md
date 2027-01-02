# Turf

`turf.texture` is the pitch's grass, 1.0 metre per tile, compressed for the card with every mip: its colour, its relief
(normal and roughness) and its surface (occlusion, roughness and height of the canopy). It is original FootballEngine
content: modelled grass blades (~30k shoots/m², seeded) instanced with Geometry Nodes on a 3x3 copy of one tile and
rendered top-down. Seamless by construction. Nothing is downloaded.

1. `Tools/MatchViewer3D/Surfaces/author_turf.py` renders the passes, in Blender.
2. `Tools/MatchViewer3D/Surfaces/turf_pack.py` turns them into three images, with the colour calibrated to the pitch's
   target in linear light.
3. `dotnet fsi scripts/dev.fsx textures turf` makes `turf.texture` from the images, as
   `Tools/MatchViewer3D/Surfaces/recipe.json` says.
