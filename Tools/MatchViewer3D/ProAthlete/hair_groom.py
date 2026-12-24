"""Locks of hair as cards: thin strips swept along a groomed path over the head.

A shell alone always reads as a helmet, because real hair breaks its own outline. The shell stays as the undercoat that
hides the scalp, and these locks carry the silhouette, the parting and the fringe. Each group in appearance.json names
where its locks grow, which way they are combed, how long they are and how far they stand off the head.

Pure geometry: numpy only, no Blender, so the same groom gives the same locks on every run.
"""
import math
import numpy as np

# Every style's quarter of the atlas: the shell takes the left part, the locks share painted strips on the right.
CARD_FROM = 0.625
STRIPS = 4
# The share of a strip's length that carries hair. What is past it stays clear, or the tip of every lock samples the
# tile below and draws it as a dash floating on the skin; the margin still holds four mips down.
PAINTED = 0.93


def unit(v):
    v = np.asarray(v, float)
    return v / max(1e-9, float(np.linalg.norm(v)))


class Head:
    """The head as a distance from its centre in every direction, sampled where the shell was."""

    def __init__(self, centre, directions, radii):
        self.centre = np.asarray(centre, float)
        self.dirs = np.array([list(d) for d in directions])
        self.radii = np.asarray(radii, float)

    def radius(self, direction):
        near = self.dirs @ direction
        best = np.argpartition(-near, 4)[:4]
        weight = 1.0 / (1e-6 + 1.0 - near[best])
        return float(weight @ self.radii[best] / weight.sum())

    def split(self, point):
        offset = point - self.centre
        length = float(np.linalg.norm(offset))
        return offset / length, length


def angles(direction):
    azimuth = math.degrees(math.atan2(direction[0], -direction[1]))
    return azimuth, math.degrees(math.asin(max(-1.0, min(1.0, direction[2]))))


def roots(head, group, inside, rng):
    """Root directions spread evenly (best candidate of several) over the group's part of the scalp."""
    low, high = group.get('elevationDeg', [-90, 90])
    side_low, side_high = group.get('azimuthDeg', [0, 180])
    within = group['inside']
    chosen = []
    tries = 0
    while len(chosen) < group['count'] and tries < group['count'] * 400:
        candidates = []
        while len(candidates) < 6 and tries < group['count'] * 400:
            tries += 1
            d = unit(rng.normal(size=3))
            azimuth, elevation = angles(d)
            if low <= elevation <= high and side_low <= abs(azimuth) <= side_high:
                root = head.centre + d * head.radius(d)
                if abs(root[0] - group.get('partX', 0.0)) > group.get('nearPart', math.inf):
                    continue
                if inside(root) >= np.interp(abs(azimuth), within['azimuthDeg'], within['metres']):
                    candidates.append(d)
        if not candidates:
            break
        if chosen:
            taken = np.array(chosen)
            candidates.sort(key=lambda d: float((taken @ d).max()))
        chosen.append(candidates[0])
    return chosen


def flow(group, direction, point, rng):
    comb = group['comb']
    if comb == 'any':
        want = rng.normal(size=3)
    elif comb == 'part':
        # Hair falls to either side of the parting line.
        side = 1.0 if point[0] >= group['partX'] else -1.0
        want = np.array([side * group['away'][0], group['away'][1], group['away'][2]])
    elif comb == 'tie':
        want = np.asarray(group['tie'], float) - point
    else:
        want = np.asarray(comb, float)
    tangent = want - direction * float(want @ direction)
    if np.linalg.norm(tangent) < 1e-4:
        tangent = np.cross(direction, [1.0, 0.0, 0.0])
    return unit(tangent)


def turned(vector, axis, angle):
    axis = unit(axis)
    return (vector * math.cos(angle) + np.cross(axis, vector) * math.sin(angle)
            + axis * float(axis @ vector) * (1 - math.cos(angle)))


def lock(head, group, direction, rng):
    """The path of one lock from its root, with the outward direction at every step."""
    segments = group['segments']
    length = rng.uniform(*group['length'])
    step = length / segments
    lift = math.radians(group['liftDeg'] * rng.uniform(0.7, 1.3))
    sway = math.radians(rng.normal(0.0, group['jitterDeg']))
    depth = group.get('root', -0.001)
    point = head.centre + direction * (head.radius(direction) + depth)
    # Later locks lie over earlier ones, as layers of a cut do, instead of all sharing one surface.
    rest = rng.uniform(*group['layer'])
    path, outward = [point.copy()], [direction]
    axis = point.copy()
    heading = flow(group, direction, point, rng)
    for k in range(segments):
        t = (k + 0.5) / segments
        out, _ = head.split(axis)
        if axis[2] < group.get('hangsBelow', -1e9):
            # Past the ears nothing holds long hair to the head: it drops straight, drawn a little toward the neck.
            axis = axis + unit([-axis[0] * 1.2, 0.0, -1.0]) * step
            path.append(axis.copy())
            outward.append(unit([out[0], out[1], 0.0]))
            continue
        if group['comb'] != 'any':
            heading = turned(flow(group, out, axis, rng), out, sway)
        comb = unit(heading - out * float(heading @ out))
        rise = lift * (1 - t) ** group.get('settle', 1.0)
        move = comb * math.cos(rise) + out * math.sin(rise) - np.array([0, 0, 1.0]) * group.get('fall', 0.0) * t
        axis = axis + unit(move) * step
        out, distance = head.split(axis)
        floor = head.radius(out) + depth + rest * min(1.0, 2.0 * t + 0.3)
        # A straight step leaves a round head by its tangent; combed hair clings and a standing lock does not.
        axis = head.centre + out * (floor + max(0.0, distance - floor) * (1 - group.get('cling', 0.0)))
        point = axis.copy()
        path.append(point)
        outward.append(out)
        if group['comb'] == 'tie' and np.linalg.norm(np.asarray(group['tie']) - axis) < group['reach']:
            break
    return np.array(path), np.array(outward)


def strip(path, outward, width, tip, roll, rng):
    """Two rows of vertices along a path, their shading normals and their place on a painted strip."""
    count = len(path)
    column = int(rng.integers(STRIPS))
    flip = bool(rng.integers(2))
    verts, normals, uvs = [], [], []
    for i in range(count):
        ahead = unit(path[min(count - 1, i + 1)] - path[max(0, i - 1)])
        across = np.cross(ahead, outward[i])
        across = turned(unit(across), ahead, roll)
        t = i / (count - 1)
        half = 0.5 * width * (1 + (tip - 1) * t ** 1.5)
        face = unit(np.cross(across, ahead))
        if face @ outward[i] < 0:
            face = -face
        # Locks take most of their light as the mass they belong to: a card lit by its own plane reads as paper.
        shade = unit(outward[i] * 0.72 + face * 0.38)
        for side in (-1, 1):
            verts.append(path[i] + across * half * side)
            # The strip bows, so its edges turn away from the light like the round of a lock.
            normals.append(unit(shade + across * 0.35 * side))
            u = (side + 1) / 2
            uvs.append(((column + (1 - u if flip else u)) / STRIPS, t * PAINTED))
    faces = [(2 * i, 2 * i + 1, 2 * i + 3, 2 * i + 2) for i in range(count - 1)]
    return verts, normals, uvs, faces


def knot_locks(group, rng):
    """Hair wound round a knot: arcs over a small ball, each on its own tilted great circle."""
    centre, radius = np.asarray(group['centre'], float), group['radius']
    squash = np.asarray(group['squash'], float)
    for _ in range(group['count']):
        pole = unit(np.asarray(group['axis'], float) + rng.normal(size=3) * 0.55)
        a = unit(np.cross(pole, rng.normal(size=3)))
        b = np.cross(pole, a)
        start, span = rng.uniform(0, 2 * math.pi), rng.uniform(1.6, 2.8)
        offset = rng.uniform(-0.6, 0.6)
        ring = math.sqrt(1 - offset * offset)
        turn = np.linspace(start, start + span, group['segments'] + 1)
        out = np.array([unit((a * math.cos(s) + b * math.sin(s)) * ring + pole * offset) for s in turn])
        yield centre + out * radius * squash * rng.uniform(0.94, 1.06), out


def groom(head, groups, inside, seed):
    """All the locks of a style as one mesh: vertices, normals, strip coordinates, quads, which hang free of the scalp and
    how far each vertex may swing (0 to 1, growing from the root to the tip)."""
    rng = np.random.default_rng(seed)
    verts, normals, uvs, faces, free, swing = [], [], [], [], [], []

    def add(path, outward, group):
        v, n, uv, f = strip(path, outward, group['width'] * rng.uniform(0.75, 1.25), group.get('tip', 0.45),
                            math.radians(rng.normal(0.0, group.get('rollDeg', 14))), rng)
        base = len(verts)
        verts.extend(v); normals.extend(n); uvs.extend(uv)
        faces.extend(tuple(base + i for i in quad) for quad in f)
        free.extend([group.get('free', False)] * len(v))
        swing.extend(group.get('swing', 0.0) * (v / PAINTED) ** 1.5 for _, v in uv)

    for group in groups:
        if group['kind'] == 'knot':
            for path, outward in knot_locks(group, rng):
                add(path, outward, group)
        elif group['kind'] == 'tail':
            tie = np.asarray(group['tie'], float)
            for _ in range(group['count']):
                spread = rng.normal(size=3) * group['spread']
                length = rng.uniform(*group['length'])
                point, heading = tie + spread * 0.5, unit(np.asarray(group['comb'], float) + spread * 14)
                path, outward = [point.copy()], [unit(spread + np.array([0, 0.002, 0]))]
                for k in range(group['segments']):
                    heading = unit(heading + np.array([0, 0, -group['fall']]))
                    point = point + heading * length / group['segments']
                    path.append(point.copy()); outward.append(outward[0])
                add(np.array(path), np.array(outward), group)
        else:
            for direction in roots(head, group, inside, rng):
                path, outward = lock(head, group, direction, rng)
                if len(path) > 2:
                    add(path, outward, group)
    return np.array(verts), np.array(normals), np.array(uvs), faces, free, swing


def paint_strips(width, height, seed, coil=None):
    """Coverage, shade and relief of the strips every lock is cut from, root at the top row and tip at the bottom.

    `coil` winds the strands into curls: how many turns they make along the lock and how wide, in strip widths."""
    rng = np.random.default_rng(seed)
    alpha = np.zeros((height, width)); shade = np.zeros((height, width)); relief = np.zeros((height, width))
    column = width / STRIPS
    rows = (np.arange(height) + 0.5) / height
    x = np.arange(width) + 0.5
    for c in range(STRIPS):
        strands = 15
        for order in rng.permutation(strands):
            # The middle of a lock is its fullest and longest part; the outer strands leave it early.
            place = (order + rng.uniform(0.2, 0.8)) / strands
            edge = abs(place - 0.5) * 2
            ends = PAINTED * (1.0 - 0.42 * edge ** 1.5 - rng.uniform(0.0, 0.16))
            thick = column * rng.uniform(0.055, 0.1)
            wander = np.sin(rows * rng.uniform(2, 6) + rng.uniform(0, 6)) * column * 0.035
            # Strands gather toward the tip, which ends in points and not in a cut edge.
            centre = column * (c + 0.5 + (place - 0.5) * 0.86 * (1 - 0.35 * rows ** 2)) + wander
            if coil:
                # Neighbours in a curl wind together, slightly out of step, so the lock reads as one ringlet.
                turn = 2 * np.pi * coil['turns'] * rows + 2.4 * c + rng.normal(0, 0.9)
                centre = column * (c + 0.5 + (place - 0.5) * 0.5) + np.sin(turn) * column * coil['width']
            half = thick * np.clip((ends - rows) / 0.3, 0, 1) ** 0.6
            # A strand leaves the skin thin and at its own height: full width at the root showed the strip's cut end.
            half = half * np.clip((rows - rng.uniform(0.0, 0.07)) / 0.1, 0, 1) ** 0.5
            distance = np.abs(x[None, :] - centre[:, None])
            cover = np.clip(half[:, None] - distance + 0.5, 0, 1)
            inside = (x >= column * c + 0.6) & (x <= column * (c + 1) - 0.6)
            cover = cover * inside[None, :] * (rows < ends)[:, None]
            tone = rng.uniform(0.72, 1.28)
            crown = np.clip(1 - (distance / np.maximum(half[:, None], 1e-3)) ** 2, 0, 1)
            body = tone * (0.82 + 0.26 * crown)
            shade = shade * (1 - cover) + body * cover
            relief = relief * (1 - cover) + (rng.uniform(0.3, 1.0) + crown) * cover
            alpha = np.maximum(alpha, cover)
    # Light does not reach the roots under the locks above; the tips are thin and catch it.
    shade = np.where(alpha > 0, shade, 1.0) * (0.52 + 0.62 * np.clip(rows / 0.6, 0, 1) ** 0.8)[:, None]
    return alpha, shade, relief
