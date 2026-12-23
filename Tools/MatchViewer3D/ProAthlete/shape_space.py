"""The body as numbers: every side of every shapes.json axis as an offset from the base, in the bind pose.

build_body.py builds each side through the full body pipeline; this reads them back. Motion, contact and boots are
authored on the base legs and pelvis, so every side keeps those joints and the feet; the flesh around them moves.
"""
import json
from pathlib import Path
import numpy as np

SIDES = ('minus', 'plus')
LEG = ('thigh', 'shin', 'foot', 'toe', 'knee_support', 'hip_support')


class ShapeSpace:
    def __init__(self, folder, recipe=Path(__file__).with_name('shapes.json')):
        base = np.load(Path(folder) / 'base.npz')
        self.axes = list(json.loads(Path(recipe).read_text())['axes'])
        self.V, self.eyes, self.J = base['skin'], base['eyes'], base['joints']
        self.triangles, self.weights = base['triangles'], base['weights']
        self.groups, self.bones = [str(g) for g in base['groups']], [str(b) for b in base['bones']]
        at = {name: i for i, name in enumerate(self.bones)}
        column = [at[g] for g in self.groups]
        n = len(self.axes)
        leg = self.weights[:, [self.groups.index(f'{b}.{x}') for b in ('shin', 'foot', 'toe') for x in ('L', 'R')]].sum(1)
        rise = np.clip((self.V[:, 2] - .10) / .12, 0, 1)
        ankle = np.where(leg > 0, rise * rise * (3 - 2 * rise), 1.0)
        self.skin = np.zeros((n, 2, *self.V.shape))
        self.eye = np.zeros((n, 2, *self.eyes.shape))
        self.joint = np.zeros((n, 2, *self.J.shape))
        for a, axis in enumerate(self.axes):
            for s, side in enumerate(SIDES):
                data = np.load(Path(folder) / f'{axis}-{side}.npz')
                assert data['skin'].shape == self.V.shape and list(data['bones']) == self.bones
                raw = data['joints'] - self.J
                kept = raw.copy()
                kept[at['root']] = kept[at['pelvis']] = 0
                kept[[at[f'{name}.{suffix}'] for name in LEG for suffix in ('L', 'R')]] = 0
                correction = (kept - raw)[column]
                self.skin[a, s] = data['skin'] - self.V + self.weights @ correction
                self.eye[a, s] = data['eyes'] - self.eyes + (kept - raw)[at['head']]
                self.joint[a, s] = kept
                # Boots do not change shape, so the flesh settles onto the base ankle between the calf and the boot.
                self.skin[a, s] *= ankle[:, None]

    def side(self, w):
        """Weight per (axis, side) for signed axis weights."""
        w = np.asarray(w, float)
        return np.stack([np.maximum(-w, 0), np.maximum(w, 0)], 1)

    def body(self, w):
        V, J = self.V.copy(), self.J.copy()
        for a, s in zip(*np.nonzero(k := self.side(w))):
            V += k[a, s] * self.skin[a, s]
            J += k[a, s] * self.joint[a, s]
        return V, J
