"""Anthropometry of a closed body mesh (Blender axes, metres): girths as a tape reads them, breadths and volume.

A tape bridges hollows, so a girth is the perimeter of the slice's convex hull, square to the limb it goes round.
"""
import numpy as np


# A convex outline's length is the integral of its support function over the circle (Cauchy); 120 directions hold a
# body slice to a fraction of a millimetre.
TURN = np.linspace(0, 2 * np.pi, 120, endpoint=False)
DIRECTIONS = np.stack([np.cos(TURN), np.sin(TURN)])


def hull_perimeter(points):
    return float((points @ DIRECTIONS).max(0).sum() * (TURN[1] - TURN[0]))


class Tape:
    """Measures any body of the same topology as the base; `weights` say which limb a triangle belongs to."""

    def __init__(self, base, triangles, weights, groups, bones):
        self.F = np.asarray(triangles)
        owner = np.asarray(groups)[np.asarray(weights).argmax(1)]
        stem = np.array([name.split('.')[0].split('_')[0] for name in owner])
        self.bones = {str(name): i for i, name in enumerate(bones)}
        of = lambda *names: np.isin(owner, names)[self.F].any(1)  # triangles touching those bones
        arms = np.isin(stem, ['upper', 'forearm', 'hand', 'elbow', 'index', 'middle', 'ring', 'little', 'thumb'])[self.F].any(1)
        self.arm = self.F[of('upper_arm.L', 'forearm.L', 'elbow_support.L')]
        leg = self.F[of('thigh.L', 'shin.L', 'knee_support.L', 'hip_support.L')]
        lefts = np.char.endswith(owner, '.L') | (np.asarray(base)[:, 0] > 0)
        self.leg = leg[lefts[leg].all(1)]
        self.trunk = self.F[~arms & ~of('foot.L', 'foot.R', 'toe.L', 'toe.R')]
        self.neck = self.F[of('neck', 'head')]
        self.head = np.isin(owner, ['head'])
        self.shoulder = np.isin(owner, ['upper_arm.L', 'axilla_support.L', 'clavicle.L'])

    def girth(self, V, point, normal, part):
        normal = normal / np.linalg.norm(normal)
        side = (V - point) @ normal
        above = (side > 0)[part]
        T = part[above.any(1) & ~above.all(1)]
        cuts = []
        for a, b in ((0, 1), (1, 2), (2, 0)):
            A, B = T[:, a], T[:, b]
            crosses = (side[A] > 0) != (side[B] > 0)
            A, B = A[crosses], B[crosses]
            t = side[A] / (side[A] - side[B])
            cuts.append(V[A] + (V[B] - V[A]) * t[:, None])
        cuts = np.concatenate(cuts) - point
        u = np.cross(normal, [1, 0, 0] if abs(normal[0]) < .9 else [0, 1, 0])
        u /= np.linalg.norm(u)
        return 100 * hull_perimeter(np.c_[cuts @ u, cuts @ np.cross(normal, u)])

    def volume(self, V):
        a, b, c = (V[self.F[:, i]] for i in range(3))
        return 1000 * float(np.einsum('ij,ij->i', a, np.cross(b, c)).sum() / 6)

    def measure(self, V, joints):
        J = {name: joints[i] for name, i in self.bones.items()}
        up = np.array([0., 0., 1.])
        hip, knee, ankle = J['thigh.L'], J['shin.L'], J['foot.L']
        shoulder, elbow, wrist = J['upper_arm.L'], J['forearm.L'], J['hand.L']
        level = lambda z, part=self.trunk: self.girth(V, np.array([0, 0, z]), up, part)
        along = lambda a, b, t, part: self.girth(V, a + (b - a) * t, b - a, part)
        skull = V[self.head & (V[:, 2] > J['head'][2] + .05)]
        return {
            'volume': self.volume(V),
            'waist': min(level(z) for z in np.linspace(J['spine'][2], J['chest'][2], 9)),
            'hip': max(level(z) for z in np.linspace(hip[2] - .09, hip[2] + .06, 7)),
            'chest': level(J['chest'][2] + .45 * (J['neck'][2] - J['chest'][2])),
            'neck': min(along(J['neck'], J['head'], t, self.neck) for t in (.35, .5, .65)),
            'thigh': along(hip, knee, .22, self.leg),
            'calf': max(along(knee, ankle, t, self.leg) for t in (.25, .3, .35, .4)),
            'arm': along(shoulder, elbow, .5, self.arm),
            'forearm': max(along(elbow, wrist, t, self.arm) for t in (.15, .22, .3)),
            'bideltoid': 200 * float(V[self.shoulder & (V[:, 2] > shoulder[2] - .07)][:, 0].max()),
            'armLength': 100 * float(np.linalg.norm(elbow - shoulder) + np.linalg.norm(wrist - elbow)),
            'headWidth': 100 * float(np.ptp(skull[np.abs(skull[:, 1] - np.median(skull[:, 1])) < .02][:, 0])),
            'headHeight': 100 * float(V[:, 2].max() - V[self.head & (np.abs(V[:, 0]) < .02) & (V[:, 1] < J['head'][1] - .06)][:, 2].min()),
        }
