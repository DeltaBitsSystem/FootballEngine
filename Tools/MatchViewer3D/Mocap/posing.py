"""Whole-body motion keyed as poses and put on the pitch by a few physical rules. Needs only NumPy.

A clip is a list of poses at times. Each names some of these channels; one left out at a key passes through it:

    at      (x, y, z)            hips on the pitch, metres: left, up, ahead
    hips    (turn, lean, bend)   degrees: to his left, to his right, forward
    chest   (turn, lean, bend)   the same, from the hips
    head    (turn, lean, bend)   the same, from the chest
    arm.S   (swing, out, elbow, twist)   forward and up (180 overhead), away from the body, elbow bend, turn of the arm
    leg.S   (lift, out, knee, point)     thigh forward, away from the body, knee bend, toes down

Between keys a channel follows a cubic that never overshoots a key. Then the rules, in order:

- `Flight`: from push-off to landing the hips fall freely, at 9.81 m/s2, whatever the keys said of their height;
- `Plant`: a foot stands where it was put, and its leg is solved for it;
- the floor: the body has thickness, no part of it goes into the grass, and where `rests` says so its lowest part lies
  on it.

Axes are the database's: Y up, he faces +Z, his left is +X. Rotations are written as author_run.py writes them.
"""

import gzip
import json
import math
import pathlib
import sys

import numpy as np

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
from build_motion_db import Rig, matrix_to_quat  # noqa: E402

RATE = 60
GRAVITY = 9.81
SIDE = {"L": 1.0, "R": -1.0}
# How thick the body is about each joint (metres): what lies on the grass is the skin, not the bone.
THICKNESS = {
    "pelvis": 0.115, "spine": 0.11, "chest": 0.13, "neck": 0.07, "head": 0.085,
    "upper_arm.L": 0.075, "upper_arm.R": 0.075, "forearm.L": 0.045, "forearm.R": 0.045, "hand.L": 0.03, "hand.R": 0.03,
    "middle_01.L": 0.02, "middle_01.R": 0.02, "thigh.L": 0.10, "thigh.R": 0.10, "shin.L": 0.06, "shin.R": 0.06,
    "foot.L": 0.045, "foot.R": 0.045, "toe.L": 0.02, "toe.R": 0.02,
}
# The crown is a head's length past the joint it turns about.
CROWN = 0.17
CHANNELS = {"at": 3, "hips": 3, "chest": 3, "head": 3, "arm.L": 4, "arm.R": 4, "leg.L": 4, "leg.R": 4}


def turn(axis, degrees):
    a = math.radians(degrees)
    c, s = math.cos(a), math.sin(a)
    return np.array({
        "x": [[1, 0, 0], [0, c, -s], [0, s, c]],
        "y": [[c, 0, s], [0, 1, 0], [-s, 0, c]],
        "z": [[c, -s, 0], [s, c, 0], [0, 0, 1]],
    }[axis], float)


def about(axis, angle):
    x, y, z = axis / np.linalg.norm(axis)
    k = np.array([[0, -z, y], [z, 0, -x], [-y, x, 0]])
    return np.eye(3) + math.sin(angle) * k + (1 - math.cos(angle)) * k @ k


def onto(a, b):
    """The least rotation that takes direction a to direction b."""
    a, b = a / np.linalg.norm(a), b / np.linalg.norm(b)
    axis = np.cross(a, b)
    length = np.linalg.norm(axis)
    if length < 1e-9:
        return np.eye(3)
    return about(axis, math.atan2(length, float(np.dot(a, b))))


def ease(x):
    x = min(1.0, max(0.0, x))
    return x * x * (3.0 - 2.0 * x)


def carriage(angles):
    yaw, lean, bend = angles
    return turn("y", yaw) @ turn("z", lean) @ turn("x", bend)


class Curve:
    """A cubic through (time, vector) keys that is level at each key that is a peak, one component at a time."""

    def __init__(self, keys):
        self.t = [k[0] for k in keys]
        self.v = np.array([k[1] for k in keys], float)
        self.m = np.zeros_like(self.v)
        for i in range(1, len(keys) - 1):
            a = (self.v[i] - self.v[i - 1]) / (self.t[i] - self.t[i - 1])
            b = (self.v[i + 1] - self.v[i]) / (self.t[i + 1] - self.t[i])
            same = a * b > 0.0
            self.m[i][same] = 2.0 * a[same] * b[same] / (a[same] + b[same])

    def __call__(self, t):
        if t <= self.t[0]:
            return self.v[0].copy()
        if t >= self.t[-1]:
            return self.v[-1].copy()
        i = next(k for k in range(len(self.t) - 1) if t <= self.t[k + 1])
        h = self.t[i + 1] - self.t[i]
        u = (t - self.t[i]) / h
        return ((2 * u**3 - 3 * u**2 + 1) * self.v[i] + (u**3 - 2 * u**2 + u) * h * self.m[i]
                + (3 * u**2 - 2 * u**3) * self.v[i + 1] + (u**3 - u**2) * h * self.m[i + 1])


class Plant:
    """A foot held flat on the grass from `on` to `off`, its ankle over (x, z), pointing `heading` degrees to his left."""

    def __init__(self, side, on, off, x, z, heading=0.0, rise=0.0):
        self.side, self.on, self.off, self.x, self.z, self.heading, self.rise = side, on, off, x, z, heading, rise


class Flight:
    def __init__(self, leaves, lands):
        self.leaves, self.lands = leaves, lands


class Poser:
    def __init__(self, glb):
        self.rig = Rig(glb)
        self.index = self.rig.index
        at = lambda name: self.rig.rest_position[self.index[name]]
        self.rest = at
        self.straight = {s: onto(at(f"forearm.{s}") - at(f"upper_arm.{s}"), np.array([0.0, -1.0, 0.0])) for s in SIDE}
        self.hinge, self.bent = {}, {}
        for s in SIDE:
            upper, fore = at(f"forearm.{s}") - at(f"upper_arm.{s}"), at(f"hand.{s}") - at(f"forearm.{s}")
            self.hinge[s] = np.cross(upper, fore)
            self.bent[s] = math.acos(float(np.dot(upper, fore) / np.linalg.norm(upper) / np.linalg.norm(fore)))
        self.leg = {s: np.linalg.norm(at(f"shin.{s}") - at(f"thigh.{s}")) + np.linalg.norm(at(f"foot.{s}") - at(f"shin.{s}")) for s in SIDE}

    def body(self, pose):
        """How each joint has turned since the rest pose, in the world."""
        since = {}
        hips = carriage(pose["hips"])
        chest = hips @ carriage(pose["chest"])
        since["pelvis"] = hips
        since["spine"] = hips @ carriage(0.45 * np.asarray(pose["chest"]))
        since["chest"] = chest
        since["head"] = chest @ carriage(pose["head"])
        since["neck"] = chest @ carriage(0.5 * np.asarray(pose["head"]))
        for s, k in SIDE.items():
            swing, out, elbow, twist = pose[f"arm.{s}"]
            # A shoulder blade goes up and round with an arm raised past the shoulder.
            raised = max(0.0, max(swing, out) - 70.0)
            blade = chest @ turn("z", k * 0.22 * raised)
            since[f"clavicle.{s}"] = blade
            upper = chest @ turn("x", -swing) @ turn("z", k * out) @ turn("y", -k * twist) @ self.straight[s]
            since[f"upper_arm.{s}"] = upper
            since[f"forearm.{s}"] = upper @ about(self.hinge[s], math.radians(elbow) - self.bent[s])
            since[f"hand.{s}"] = since[f"forearm.{s}"]
            lift, out, knee, point = pose[f"leg.{s}"]
            thigh = hips @ turn("x", -lift) @ turn("z", k * out)
            since[f"thigh.{s}"] = thigh
            since[f"shin.{s}"] = thigh @ turn("x", knee)
            since[f"foot.{s}"] = since[f"shin.{s}"] @ turn("x", point)
            since[f"toe.{s}"] = since[f"foot.{s}"]
        return since

    def world(self, since):
        rig = self.rig
        world = np.zeros((len(rig.names), 3, 3))
        for joint in rig.order:
            name, parent = rig.names[joint], rig.parent[joint]
            if name in since:
                world[joint] = since[name] @ rig.rest_rotation[joint]
            elif parent < 0:
                world[joint] = rig.rest_rotation[joint]
            else:
                world[joint] = world[parent] @ rig.bind_rotation[joint]
        return world

    def places(self, since, hips):
        return self.rig.forward(self.world(since), np.asarray(hips, float))

    def depth(self, places):
        """How far the lowest part of him is above the grass; negative in it."""
        low = min(places[self.index[name]][1] - r for name, r in THICKNESS.items())
        head, neck = places[self.index["head"]], places[self.index["neck"]]
        crown = head + (head - neck) / np.linalg.norm(head - neck) * CROWN
        return min(low, crown[1] - 0.07)

    def stand(self, since, hips, side, ankle, foot, weight):
        """Solves a leg so its ankle is at `ankle`, keeping the way its knee faces."""
        i = self.index
        for _ in range(3):
            places = self.places(since, hips)
            hip, knee, now = (places[i[f"{n}.{side}"]] for n in ("thigh", "shin", "foot"))
            a, b = np.linalg.norm(knee - hip), np.linalg.norm(now - knee)
            wanted = min(np.linalg.norm(ankle - hip), 0.995 * (a + b))
            bend = lambda c: math.pi - math.acos(min(1.0, max(-1.0, (a * a + b * b - c * c) / (2 * a * b))))
            change = bend(wanted) - bend(np.linalg.norm(now - hip))
            shin = since[f"thigh.{side}"].T @ since[f"shin.{side}"]
            since[f"shin.{side}"] = since[f"thigh.{side}"] @ shin @ about(np.array([1.0, 0.0, 0.0]), change)
            now = self.places(since, hips)[i[f"foot.{side}"]]
            swing = onto(now - hip, ankle - hip)
            for name in ("thigh", "shin"):
                since[f"{name}.{side}"] = swing @ since[f"{name}.{side}"]
        for name in ("foot", "toe"):
            blended = quat_mix(since[f"{name}.{side}"], foot, weight)
            since[f"{name}.{side}"] = blended

    def clip(self, keys, seconds, flights=(), plants=(), rests=()):
        """Frames of (since, hips, contacts) for a keyed motion that starts at keys[0] and lasts `seconds`."""
        start = keys[0][0]
        curves = {}
        for name in CHANNELS:
            channel = [(t, pose[name]) for t, pose in keys if name in pose]
            curves[name] = Curve(channel)
        frames = []
        count = int(round(seconds * RATE)) + 1
        for f in range(count):
            t = start + f / RATE
            pose = {name: c(t) for name, c in curves.items()}
            hips = pose["at"].copy()
            for flight in flights:
                if flight.leaves < t < flight.lands:
                    a, b = curves["at"](flight.leaves), curves["at"](flight.lands)
                    u = (t - flight.leaves) / (flight.lands - flight.leaves)
                    hips = a + (b - a) * u
                    hips[1] += 0.5 * GRAVITY * (t - flight.leaves) * (flight.lands - t)
            since = self.body(pose)
            rest = max([ease((t - on) / 0.08) * ease((off - t) / 0.12) for on, off in rests], default=0.0)
            above = self.depth(self.places(since, hips))
            hips[1] -= above * rest if above > 0.0 else above
            contacts = [False, False]
            for plant in plants:
                into, out = ease((t - plant.on + 0.10) / 0.10), ease((plant.off + 0.10 - t) / 0.10)
                weight = min(into, out)
                if weight <= 0.0:
                    continue
                side = plant.side
                heel = plant.rise * ease((t - plant.off + 0.14) / 0.14)
                foot = turn("y", plant.heading) @ turn("x", heel)
                ball = self.rest(f"toe.{side}") - self.rest(f"foot.{side}")
                flat = turn("y", plant.heading) @ ball
                ankle = np.array([plant.x, self.rest(f"foot.{side}")[1], plant.z]) + flat - foot @ ball
                now = self.places(since, hips)[self.index[f"foot.{side}"]]
                self.stand(since, hips, side, now + (ankle - now) * weight, foot, weight)
                contacts[0 if side == "L" else 1] = plant.on <= t <= plant.off
            frames.append((since, hips, contacts))
        return frames


def quat_mix(a, b, weight):
    p, q = matrix_to_quat(a), matrix_to_quat(b)
    if np.dot(p, q) < 0:
        q = -q
    r = p + (q - p) * weight
    x, y, z, w = r / np.linalg.norm(r)
    return np.array([
        [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
        [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
        [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
    ])


def write(out, name, family, source, frames, touch=None, yaw=None):
    """touch maps a marked frame to 'L' or 'R'; yaw a function of the frame, in degrees."""
    data = {
        "name": name, "rateHz": RATE, "family": family, "asKeyed": True, "source": f"FootballEngine authored: {source}",
        "frames": [
            {"rotations": {n: [round(float(v), 6) for v in matrix_to_quat(m)] for n, m in since.items()},
             "pelvis": [round(float(v), 6) for v in hips], "yaw": math.radians(yaw(i)) if yaw else 0.0,
             "contacts": contacts,
             "touches": [(touch or {}).get(i) == side for side in "LR"]}
            for i, (since, hips, contacts) in enumerate(frames)
        ],
    }
    out = pathlib.Path(out)
    out.mkdir(parents=True, exist_ok=True)
    # mtime 0, so the same motion always gives the same bytes.
    (out / f"{name}.json.gz").write_bytes(gzip.compress(json.dumps(data).encode(), mtime=0))
