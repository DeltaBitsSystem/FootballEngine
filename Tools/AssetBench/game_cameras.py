"""The game's five match cameras, ported from FootballEngine.Client/Match3D/ViewerCamera.fs.

Assets are judged from the exact cameras the player uses; a change to ViewerCamera.fs must be mirrored here or the
bench silently judges assets at distances the game never shows. Coordinates in and out are runtime space (Y up,
X along the pitch, Z across it); `to_blender` converts to the layout/Blender space (Z up) the kit pieces live in.
"""

import math


def _v(x, y, z):
    return (float(x), float(y), float(z))


def _sub(a, b):
    return (a[0] - b[0], a[1] - b[1], a[2] - b[2])


def _scale(a, s):
    return (a[0] * s, a[1] * s, a[2] * s)


def _clamp(v, lo, hi):
    return max(lo, min(hi, v))


def frame(mode, aspect, focus):
    """Returns (position, target, vertical_fov_radians) in runtime space, as ViewerCamera.frame does."""
    aspect = max(0.1, aspect)
    fx, fy, fz = focus
    if mode == "Broadcast":
        distance = 48.0 * max(1.0, 1.5 / aspect)
        edge = _clamp((fz - 16.0) / 14.0, 0.0, 1.0)
        pitch, yaw = math.radians(31.0 + edge * 14.0), math.radians(6.0)
        forward = _v(math.sin(yaw) * math.cos(pitch), -math.sin(pitch), -math.cos(yaw) * math.cos(pitch))
        target = _v(fx, fy, _clamp(fz - 2.5, -14.0, 22.0))
        return _sub(target, _scale(forward, distance)), target, math.radians(30.0)
    if mode == "Tactical":
        distance = 78.0 * max(1.0, 1.55 / aspect)
        return _v(0.0, distance, distance * 0.28), _v(0, 0, 0), math.radians(60.0)
    if mode == "BehindGoal":
        return (_v(58.0, 11.0, 0.0), _v(_clamp(fx * 0.45, -20.0, 20.0), 0.7, fz * 0.35), math.radians(48.0))
    if mode == "Touchline":
        return _v(fx * 0.65, 9.0, 39.0), _v(fx, 0.9, _clamp(fz, -22.0, 14.0)), math.radians(40.0)
    if mode == "CloseUp":
        target = _v(fx, 0.95, fz)
        return _v(fx + 4.2, 0.95 + 1.9, fz + 5.8), target, math.radians(32.0)
    raise ValueError(f"unknown camera {mode}")


def to_blender(p):
    """Runtime (X, Y up, Z) to layout space (x, y, z up): the inverse of the runtime's (x, z, -y)."""
    return (p[0], -p[2], p[1])
