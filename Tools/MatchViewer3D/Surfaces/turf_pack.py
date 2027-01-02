"""Turn the turf render passes into the images the turf's texture file is made from (PNG, 1 m tile).

    python3 Tools/MatchViewer3D/Surfaces/turf_pack.py
    dotnet fsi scripts/dev.fsx textures turf
"""
from pathlib import Path

import Imath
import numpy as np
import OpenEXR
from PIL import Image

HERE = Path(__file__).resolve().parent
# The target puts sunlit turf where broadcast photographs put it on screen (sRGB red about 0.75 of green, blue about
# 0.4, luminance 0.15 to 0.4); a darker, purer green is the first thing that reads as a painted floor.
TURF_COLOUR = np.array([0.120, 0.183, 0.046])


def calibrated(linear):
    """The rendered blades at the pitch's mean colour, with their own variation."""
    linear = linear / linear.mean(axis=(0, 1))
    # Half the hue spread of the modelled blades: straw and sheaths stay visible without speckling the near field.
    luminance = np.maximum(linear @ [0.2126, 0.7152, 0.0722], 1e-6)
    linear = luminance[..., None] * (linear / luminance[..., None]) ** 0.5
    return np.clip(linear / linear.mean(axis=(0, 1)) * TURF_COLOUR, 0, 1)


def channel(exr, name):
    dw = exr.header()["dataWindow"]
    w, h = dw.max.x - dw.min.x + 1, dw.max.y - dw.min.y + 1
    return np.frombuffer(exr.channel(name, Imath.PixelType(Imath.PixelType.FLOAT)), np.float32).reshape(h, w)


def rgb(name):
    exr = OpenEXR.InputFile(str(HERE / "_passes" / f"{name}.exr"))
    return np.stack([channel(exr, c) for c in "RGB"], -1)


def main():
    col = calibrated(np.clip(rgb("albedo"), 0, None))
    nrm = rgb("normal") * 2 - 1
    ao = rgb("ao")[..., 0]
    height = rgb("height")[..., 0]
    # Top-down ortho camera, image up = +Y: world normals are the OpenGL tangent-space normal.
    nrm /= np.maximum(np.linalg.norm(nrm, axis=-1, keepdims=True), 1e-6)
    srgb = np.where(col <= 0.0031308, col * 12.92, 1.055 * np.power(col, 1 / 2.4) - 0.055)
    Image.fromarray((np.clip(srgb, 0, 1) * 255 + 0.5).astype(np.uint8)).save(HERE / "turf_albedo.png")
    Image.fromarray(((nrm * 0.5 + 0.5) * 255 + 0.5).astype(np.uint8)).save(HERE / "turf_normal.png")
    # Shaded crevices between blades are also rougher (dust, thatch): AO drives roughness up slightly.
    # Grass is never metal, so its third channel carries the canopy height the pitch shader marches through.
    arm = np.stack([ao, 0.8 + 0.15 * (1 - ao), height], -1)
    Image.fromarray((np.clip(arm, 0, 1) * 255 + 0.5).astype(np.uint8)).save(HERE / "turf_arm.png")
    print("turf sources written", col.shape)


main()
