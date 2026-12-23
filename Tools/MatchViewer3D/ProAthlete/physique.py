"""What a footballer of a given mass and muscularity measures, and the shape weights that give him those measures.

Girths come from Petri et al. 2024 (Sports 12(3):69, 184 male Serie A players, ISAK): waist, hip, thigh, calf and
relaxed arm. At one build a girth grows with the square root of mass over stature, which also lines up the paper's
position groups, so each girth is a constant times sqrt(kg / cm). Neck, chest, forearm and shoulder breadth are not
in the paper; they are set to usual values for lean trained men of the same mass and marked below.

The paper's averages are the squad's; the game shows the footballer people picture, so ATHLETIC moves the average to
about the top fifth of the same squads: thicker arms, calves and thighs, and less waist for the same weight.
"""
import numpy as np

# Whole-body density of a lean athlete, lungs included, kg per litre.
DENSITY = 1.065
REFERENCE = np.sqrt(79.2 / 183.9)
GIRTHS = {
    'waist': 77.0, 'hip': 94.0, 'thigh': 55.5, 'calf': 37.7, 'arm': 29.6,
    'neck': 38.0, 'chest': 98.0, 'forearm': 27.0, 'bideltoid': 49.5,  # not in the paper
}
# The move from the squad's average man to a clearly muscular one, as a share of each girth.
ATHLETIC = {'waist': -.03, 'hip': -.01, 'thigh': .035, 'calf': .045, 'arm': .10, 'neck': .045, 'chest': .03,
            'forearm': .07, 'bideltoid': .03}
# Change of each measure, as a share, for a very muscular man against an average one of the same mass.
MUSCULAR = {'waist': -.035, 'hip': 0, 'thigh': .025, 'calf': .01, 'arm': .07, 'neck': .03, 'chest': .03,
            'forearm': .04, 'bideltoid': .025}
# How closely each measure is followed: one unit of error per this many centimetres (litres for volume).
SLACK = {'volume': .25, 'waist': .8, 'hip': .6, 'thigh': .6, 'calf': .4, 'arm': .4, 'neck': .6, 'chest': 1.2,
         'forearm': .8, 'bideltoid': 1.0}
AXES = ['weight', 'muscle', 'arms', 'calves', 'thighs', 'neck', 'shoulders', 'chest', 'waist', 'hips']
LIMIT = 1.4


def prior(muscularity):
    """Where the solve is drawn when the tape leaves it free: muscle says how a limb is built, not only how thick."""
    w = np.zeros(len(AXES))
    w[AXES.index('muscle')] = -.15 + .45 * muscularity
    return w


def targets(mass, muscularity):
    """Measures at the 1.80 m reference for a mass scaled to it (kg / (stature / 1.8) ** 3)."""
    build = np.sqrt(mass / 180.0) / REFERENCE
    return {'volume': mass / DENSITY,
            **{k: v * build * (1 + ATHLETIC[k]) * (1 + MUSCULAR[k] * muscularity) for k, v in GIRTHS.items()}}


def solve(space, tape, mass, muscularity, start=None, rounds=6):
    """Damped least squares on the taped body itself, one-sided slopes re-read every round."""
    want = targets(mass, muscularity)
    keys = list(SLACK)
    index = [space.axes.index(a) for a in AXES]
    w = np.zeros(len(space.axes)) if start is None else start.copy()
    read = lambda w: np.array([tape.measure(*space.body(w))[k] / SLACK[k] for k in keys])
    goal = np.array([want[k] / SLACK[k] for k in keys])
    for _ in range(rounds):
        here = read(w)
        J = np.zeros((len(keys), len(index)))
        for c, i in enumerate(index):
            step = .15 if w[i] >= 0 else -.15
            moved = w.copy(); moved[i] += step
            J[:, c] = (read(moved) - here) / step
        damping = .6
        A = J.T @ J + damping * np.eye(len(index))
        change = np.linalg.solve(A, J.T @ (goal - here) - damping * (w[index] - prior(muscularity)))
        w[index] = np.clip(w[index] + np.clip(change, -.5, .5), -LIMIT, LIMIT)
    return w
