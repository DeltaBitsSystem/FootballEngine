"""The relief of a lean athlete's body: muscles, tendons, bones and veins as paths over the skin of the base body.

The mesh carries a body's masses at two centimetres a vertex; what makes a limb read as trained is finer than that: the
furrow between two muscles, the drop over the knee, a tendon at the wrist. `Anatomy.height` gives that relief in metres
at any point of the skin, and paint_atlas.py turns it into normals and cavity shade.

A point of a path is (part, along, around). Along runs from 0 at the near joint to 1 at the far one. Around is degrees
round the limb: upper arm and thigh count 0 front, 90 outward, 180 back, 270 inward; the forearm, whose rest pose holds
the thumb up, counts 0 thumb side, 90 back of the hand, 180 little finger side, 270 palm. The neck counts 0 front, 90
the side, and its along is the height in metres. Both sides of the body share one description.
"""
import numpy as np

# Every table row is a name, a half width and a height in metres, and its path.
# Muscle bellies: spindles that swell between their ends. Where two meet, the furrow is where neither reaches.
BELLIES = [
    ('deltoid front', .021, .0040, [('upper', -.02, 38), ('upper', .20, 52), ('upper', .50, 80)]),
    ('deltoid side', .024, .0056, [('upper', -.02, 92), ('upper', .22, 92), ('upper', .54, 88)]),
    ('deltoid back', .021, .0040, [('upper', .0, 148), ('upper', .22, 130), ('upper', .50, 98)]),
    ('biceps long head', .020, .0072, [('upper', .16, 14), ('upper', .50, 15), ('upper', .78, 8), ('upper', .97, 2)]),
    ('biceps short head', .019, .0065, [('upper', .18, -34), ('upper', .50, -30), ('upper', .78, -18), ('upper', .95, -6)]),
    ('brachialis', .012, .0034, [('upper', .48, 60), ('upper', .72, 55), ('upper', .94, 42)]),
    ('triceps lateral head', .021, .0077, [('upper', .10, 122), ('upper', .38, 121), ('upper', .72, 136)]),
    ('triceps long head', .023, .0075, [('upper', .06, 215), ('upper', .40, 217), ('upper', .76, 206)]),
    ('triceps medial head', .013, .0030, [('upper', .58, 250), ('upper', .92, 238)]),
    ('brachioradialis', .019, .0070, [('upper', .80, 62), ('fore', .06, 22), ('fore', .28, 6), ('fore', .60, 2)]),
    ('radial extensors', .013, .0040, [('upper', .92, 88), ('fore', .14, 50), ('fore', .36, 38), ('fore', .64, 24)]),
    ('finger extensors', .015, .0044, [('fore', .04, 88), ('fore', .26, 90), ('fore', .50, 86), ('fore', .70, 76)]),
    ('ulnar extensor', .012, .0038, [('fore', .06, 126), ('fore', .30, 130), ('fore', .62, 126)]),
    ('ulnar flexor', .016, .0044, [('fore', .02, 212), ('fore', .26, 205), ('fore', .64, 214)]),
    ('finger flexors', .017, .0042, [('fore', .08, 262), ('fore', .34, 254), ('fore', .68, 262)]),
    ('radial flexor', .016, .0046, [('fore', .02, 304), ('fore', .28, 304), ('fore', .62, 292)]),
    ('rectus femoris', .029, .0090, [('thigh', .10, 6), ('thigh', .42, 4), ('thigh', .70, 3), ('thigh', .86, 2)]),
    ('vastus lateralis', .031, .0100, [('thigh', .18, 62), ('thigh', .50, 56), ('thigh', .76, 50), ('thigh', .93, 40)]),
    ('vastus medialis', .026, .0120, [('thigh', .48, -38), ('thigh', .72, -47), ('thigh', .87, -50), ('thigh', .99, -40)]),
    ('sartorius', .014, .0044, [('thigh', .20, -58), ('thigh', .62, -88), ('thigh', .98, -112)]),
    ('inner hamstrings', .026, .0078, [('thigh', .30, 222), ('thigh', .66, 224), ('thigh', .98, 230)]),
    ('outer hamstring', .024, .0084, [('thigh', .30, 150), ('thigh', .68, 140), ('thigh', .98, 118)]),
    ('neck strap', .011, .0046, [('neck', 1.500, 13), ('neck', 1.560, 40), ('neck', 1.620, 72), ('neck', 1.680, 102)]),
    ('trapezius', .030, .0036, [('neck', 1.500, 118), ('neck', 1.580, 146), ('neck', 1.660, 160)]),
    ('thumb web', .011, .0026, [('hand', 'thumb_02', .8), ('hand', 'index_01', .5)]),
]
# Tendons, and bones that run just under the skin: ridges of one height that only fade at their ends.
CORDS = [
    ('palmar tendon', .0026, .0014, [('fore', .66, 284), ('fore', 1.00, 276)]),
    ('radial flexor tendon', .0026, .0013, [('fore', .62, 302), ('fore', 1.00, 294)]),
    ('ulnar flexor tendon', .0030, .0011, [('fore', .66, 222), ('fore', .98, 226)]),
    ('outer hamstring tendon', .0070, .0042, [('thigh', .76, 134), ('thigh', 1.03, 112)]),
    ('inner hamstring tendon', .0060, .0036, [('thigh', .74, 212), ('thigh', 1.03, 236)]),
    ('patellar tendon', .0105, .0030, [('thigh', .97, 0), ('shin', .17, 0)]),
    ('ulna', .0050, .0014, [('fore', .02, 172), ('fore', .50, 170), ('fore', .96, 146)]),
    ('collarbone', .0075, .0042, [('collar', .015, 0), ('collar', .07, 0), ('collar', .13, 0)]),
    ('index tendon', .0025, .0006, [('fore', 1.02, 84), ('hand', 'index_01', 0)]),
    ('middle tendon', .0025, .0007, [('fore', 1.02, 92), ('hand', 'middle_01', 0)]),
    ('ring tendon', .0024, .0006, [('fore', 1.02, 100), ('hand', 'ring_01', 0)]),
    ('little tendon', .0022, .0005, [('fore', 1.02, 110), ('hand', 'little_01', 0)]),
]
# Bones and pads under the skin: a radius, a height (below zero for a hollow) and how flat the top is.
KNOBS = [
    ('kneecap', .0270, .0060, ('thigh', .985, 0), 1.5),
    ('shin tuberosity', .0120, .0034, ('shin', .135, 0), 1),
    ('inner knee pad', .0120, .0026, ('shin', .045, -30), 1),
    ('outer knee pad', .0120, .0022, ('shin', .045, 30), 1),
    ('inner knee hollow', .0130, -.0034, ('thigh', 1.02, -58), 1),
    ('outer knee hollow', .0150, -.0034, ('thigh', .97, 58), 1),
    ('back of the knee', .0260, -.0034, ('thigh', .99, 176), 1),
    ('elbow point', .0170, .0036, ('fore', -.02, 182), 1.2),
    ('inner elbow bone', .0140, .0026, ('upper', .97, 262), 1),
    ('outer elbow bone', .0130, .0016, ('upper', .97, 100), 1),
    ('elbow crease', .0150, -.0026, ('upper', .99, 4), 1),
    ('ulna head', .0090, .0034, ('fore', .95, 142), 1.3),
    ('larynx', .0100, .0036, ('neck', 1.590, 0), 1),
    ('throat notch', .0120, -.0046, ('neck', 1.499, 0), 1),
    ('index knuckle', .0075, .0020, ('hand', 'index_01', 0), 1),
    ('middle knuckle', .0078, .0024, ('hand', 'middle_01', 0), 1),
    ('ring knuckle', .0072, .0020, ('hand', 'ring_01', 0), 1),
    ('little knuckle', .0066, .0017, ('hand', 'little_01', 0), 1),
]
# Veins stand out on a lean arm that has been working; they wander instead of following the bone.
VEINS = [
    ('cephalic', .0023, .00100, [('upper', .52, 44), ('upper', .84, 36), ('fore', .10, -14), ('fore', .34, -24), ('fore', .62, -10), ('fore', .90, 26), ('fore', 1.06, 62)]),
    ('cubital', .0023, .00085, [('fore', .08, -12), ('upper', .96, -26), ('upper', .80, -52)]),
    ('forearm', .0021, .00085, [('fore', .10, -16), ('fore', .30, -58), ('fore', .52, -74), ('fore', .80, -66)]),
    ('forearm branch', .0016, .00090, [('fore', .30, -58), ('fore', .44, -40), ('fore', .60, -44), ('fore', .74, -28)]),
    ('forearm outer', .0017, .00085, [('fore', .34, 60), ('fore', .56, 48), ('fore', .78, 66), ('fore', 1.00, 78)]),
    ('forearm outer branch', .0015, .00070, [('fore', .56, 48), ('fore', .72, 22), ('fore', .90, 26)]),
    ('hand first', .0018, .00055, [('fore', 1.04, 70), ('between', 'index_01', 'middle_01', .55), ('between', 'index_01', 'middle_01', .92)]),
    ('hand second', .0018, .00060, [('fore', 1.02, 96), ('between', 'middle_01', 'ring_01', .50), ('between', 'middle_01', 'ring_01', .90)]),
    ('hand third', .0017, .00055, [('fore', 1.02, 116), ('between', 'ring_01', 'little_01', .45), ('between', 'ring_01', 'little_01', .90)]),
    ('hand arch', .0016, .00045, [('between', 'index_01', 'middle_01', .55), ('between', 'middle_01', 'ring_01', .72), ('between', 'ring_01', 'little_01', .55)]),
    ('thigh', .0022, .00040, [('thigh', .62, -20), ('thigh', .76, -34), ('thigh', .92, -72), ('thigh', 1.04, -86)]),
]
FINGERS = ('index', 'middle', 'ring', 'little')
# Sharper than the plain larger of two muscles would read as a cut; this many metres of blend round the furrow's floor.
FURROW = .0008
# How far a belly's flanks run, in half widths.
FLANK = 1.6


def unit(v):
    return v / np.linalg.norm(v)


class Anatomy:
    """Reads the rest joints and the skin of the left side; every query is mirrored onto it."""

    def __init__(self, bones, joints, skin, triangles):
        self.J = {str(n)[:-2]: np.asarray(j, float) for n, j in zip(bones, joints) if str(n).endswith('.L')}
        self.J.update({str(n): np.asarray(j, float) for n, j in zip(bones, joints) if not str(n).endswith(('.L', '.R'))})
        face = np.cross(skin[triangles[:, 1]] - skin[triangles[:, 0]], skin[triangles[:, 2]] - skin[triangles[:, 0]])
        normals = np.zeros_like(skin)
        np.add.at(normals, triangles, face[:, None])
        left = skin[:, 0] > -.03
        self.skin, self.outward = skin[left], (normals / np.maximum(np.linalg.norm(normals, axis=1, keepdims=True), 1e-12))[left]
        J, front, out = self.J, np.array([0., -1, 0]), np.array([1., 0, 0])
        thumbward = J['index_01'] - J['little_01']
        self.limbs = {'upper': self.frame(J['upper_arm'], J['forearm'], front, out), 'fore': self.frame(J['forearm'], J['hand'], thumbward, out),
                      'thigh': self.frame(J['thigh'], J['shin'], front, out), 'shin': self.frame(J['shin'], J['foot'], front, out)}
        self.back_of_hand = unit(out - unit(J['middle_01'] - J['hand']) * (out @ unit(J['middle_01'] - J['hand'])))
        self.shapes = []
        for table, kind in ((BELLIES, 'belly'), (CORDS, 'cord'), (VEINS, 'vein')):
            for name, half, tall, path in table:
                self.shapes.append((kind, name, half, tall, self.settle(self.trace([self.place(p) for p in path]))))
        self.knobs = [(name, radius, tall, self.place(at), flat) for name, radius, tall, at, flat in KNOBS]

    @staticmethod
    def frame(a, b, zero, quarter):
        axis = unit(b - a)
        x = unit(zero - axis * (zero @ axis))
        y = np.cross(axis, x)
        return a, b, x, y if y @ quarter > 0 else -y

    def cast(self, origin, direction, reach=.02):
        """The skin a ray from inside the body leaves through: the farthest vertices close to it, averaged."""
        d = self.skin - origin
        along = d @ direction
        off = np.linalg.norm(d - along[:, None] * direction, axis=1)
        for width in (reach * .5, reach, reach * 2):
            near = (along > .003) & (along < .16) & (off < width)
            if near.sum() >= 3:
                break
        share = np.exp(-(off[near] / (width * .5)) ** 2)
        return origin + direction * float((along[near] * share).sum() / share.sum())

    def place(self, point):
        part = point[0]
        if part == 'hand':
            _, joint, toward = point
            if joint == 'thumb_02':
                return self.cast(self.J[joint], self.back_of_hand, .012)
            at = self.J[joint] + (self.J['hand'] - self.J[joint]) * toward * .4
            return self.cast(at, self.back_of_hand, .010)
        if part == 'between':
            _, a, b, share = point
            knuckle = (self.J[a] + self.J[b]) / 2
            return self.cast(self.J['hand'] + (knuckle - self.J['hand']) * share, self.back_of_hand, .012)
        if part == 'neck':
            _, z, degrees = point
            low, high = self.J['neck'], self.J['head']
            t = (z - low[2]) / (high[2] - low[2])
            turn = np.radians(degrees)
            return self.cast(np.array([0, low[1] + (high[1] - low[1]) * t, z]), np.array([np.sin(turn), -np.cos(turn), 0]))
        if part == 'collar':
            _, x, _ = point
            return self.cast(np.array([x, self.J['clavicle'][1] + .02, self.J['clavicle'][2] - .012 + .12 * x]), unit(np.array([0, -.94, .34])))
        a, b, x, y = self.limbs[part]
        _, along, degrees = point
        turn = np.radians(degrees)
        return self.cast(a + (b - a) * along, np.cos(turn) * x + np.sin(turn) * y)

    @staticmethod
    def trace(points, step=.006):
        """A smooth curve through the points (Catmull-Rom), as short segments."""
        P = np.array(points)
        P = np.vstack([2 * P[0] - P[1], P, 2 * P[-1] - P[-2]])
        out = []
        for i in range(1, len(P) - 2):
            a, b, c, d = P[i - 1:i + 3]
            n = max(2, int(np.linalg.norm(c - b) / step))
            t = np.linspace(0, 1, n, endpoint=False)[:, None]
            out.append(.5 * (2 * b + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t ** 2 + (3 * b - a - 3 * c + d) * t ** 3))
        return np.vstack([*out, P[-2]])

    def settle(self, curve):
        """A curve through points of the skin cuts under it between them; this lays it back on the surface."""
        out = curve.copy()
        for i, p in enumerate(curve):
            d = np.linalg.norm(self.skin - p, axis=1)
            near = np.argpartition(d, 8)[:8]
            share = 1 / (d[near] ** 2 + .004 ** 2)
            share /= share.sum()
            normal = unit(share @ self.outward[near])
            out[i] = p - normal * (normal @ (p - share @ self.skin[near]))
        # The mesh's facets would kink the path, and a kink shows as a step across the whole muscle.
        for _ in range(4):
            out[1:-1] = (out[:-2] + 2 * out[1:-1] + out[2:]) / 4
        return out

    @staticmethod
    def beside(p, curve):
        """Distance to the curve and how far along it, from 0 to 1."""
        length = np.r_[0, np.cumsum(np.linalg.norm(np.diff(curve, axis=0), axis=1))]
        best, where = np.full(len(p), np.inf), np.zeros(len(p))
        for i in range(len(curve) - 1):
            a, ab = curve[i], curve[i + 1] - curve[i]
            t = np.clip((p - a) @ ab / (ab @ ab), 0, 1)
            d = ((p - a - t[:, None] * ab) ** 2).sum(1)
            closer = d < best
            best[closer] = d[closer]
            where[closer] = length[i] + t[closer] * (length[i + 1] - length[i])
        return np.sqrt(best), where / length[-1]

    def height(self, p, wander=None):
        """Relief in metres at points of the skin, and how much of a vein each one is. `wander` shifts the points the
        veins see, so they meander."""
        q = np.array(p, np.float64)
        q[:, 0] = np.abs(q[:, 0])
        muscle, ridge, vein, blood = (np.zeros(len(q)) for _ in range(4))
        for kind, _, half, tall, curve in self.shapes:
            at = q if kind != 'vein' or wander is None else q + wander
            reach = half * (FLANK if kind == 'belly' else 3)
            box = ((at > curve.min(0) - reach) & (at < curve.max(0) + reach)).all(1)
            if not box.any():
                continue
            d, u = self.beside(at[box], curve)
            if kind == 'belly':
                # Full at a third to a half of its length, running out into the tendon at either end. The flanks reach
                # past the half width, so neighbours overlap and the furrow lies where they cross.
                swell = np.sin(np.pi * np.clip(u, 0, 1) ** .85)
                rise = tall * swell ** 1.1 * np.clip(1 - (d / (FLANK * half * (.65 + .35 * swell))) ** 2, 0, 1) ** 1.6
                here = muscle[box]
                # Smooth maximum: muscles lie side by side, they do not pile up.
                near = np.clip(1 - np.abs(rise - here) / FURROW, 0, 1) * np.clip(np.minimum(rise, here) / FURROW, 0, 1)
                muscle[box] = np.maximum(rise, here) + FURROW / 4 * near ** 2
            else:
                ends = np.clip(np.minimum(u, 1 - u) / .3, 0, 1)
                rise = np.exp(-(d / half) ** 2) * ends * ends * (3 - 2 * ends)
                if kind == 'cord':
                    ridge[box] = np.maximum(ridge[box], tall * rise)
                else:
                    vein[box] = np.maximum(vein[box], tall * rise)
                    blood[box] = np.maximum(blood[box], rise)
        for _, radius, tall, centre, flat in self.knobs:
            d = np.linalg.norm(q - centre, axis=1) / radius
            near = d < 2.6
            ridge[near] += tall * np.exp(-d[near] ** (2 * flat))
        return muscle + ridge + vein, blood

    def creases(self, p):
        """How deep each point lies in the skin folds over the finger joints and the wrist, 0 to 1."""
        q = np.array(p, np.float64)
        q[:, 0] = np.abs(q[:, 0])
        out = np.zeros(len(q))
        joints = [(f'{f}_{k}', f'{f}_01') for f in FINGERS for k in ('02', '03')] + [('thumb_03', 'thumb_02')]
        for joint, before in joints:
            axis = unit(self.J[joint] - self.J[before])
            d = q - self.J[joint]
            near = (d ** 2).sum(1) < .017 ** 2
            along = d[near] @ axis
            # Three or four close folds, the middle one deepest.
            out[near] = np.maximum(out[near], (.5 + .5 * np.cos(along * 2 * np.pi / .0024)) * np.exp(-(along / .0034) ** 2))
        a, b, _, _ = self.limbs['fore']
        d = q - b
        near = (d ** 2).sum(1) < .045 ** 2
        along = d[near] @ unit(b - a)
        palm = np.clip(-(d[near] @ self.back_of_hand) / .012, 0, 1)
        for offset, deep in ((.004, 1.0), (-.006, .6)):
            out[near] = np.maximum(out[near], deep * palm * np.exp(-((along - offset) / .0009) ** 2))
        return out
