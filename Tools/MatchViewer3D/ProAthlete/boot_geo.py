"""Original football boot geometry fitted to the athlete's foot: lasted upper, padded collar, tongue, criss-cross
laces, outsole plate and conical studs.

Every part is generated here from the foot it fits; nothing is copied from a scanned or third-party boot. Each vertex
carries `fe_boot_part`, which paint_atlas.py uses to give every part its own material values.
"""
import math

import bmesh
import numpy as np
from mathutils import Vector
from mathutils.bvhtree import BVHTree
from mathutils.kdtree import KDTree

UPPER, PLATE, STUD, TONGUE, LACE, LINING, TAB = range(7)
UP = Vector((0, 0, 1))


def smooth01(a, b, x):
    t = max(0.0, min(1.0, (x - a) / (b - a)))
    return t * t * (3 - 2 * t)


def taubin(bm, verts):
    """One smoothing step that does not shrink (Taubin): plain Laplacian smoothing shrank the heel cup onto the
    Achilles tendon and left a sharp ridge down the back of the boot."""
    for factor in (.5, -.53):
        bmesh.ops.smooth_vert(bm, verts=verts, factor=factor, use_axis_x=True, use_axis_y=True, use_axis_z=True)


class Foot:
    """A foot's own frame: u runs heel to toe along the sole, s across it, z is world up."""

    def __init__(self, points):
        low = points[points[:, 2] < .04]
        heel, toe = low[np.argmax(low[:, 1])], low[np.argmin(low[:, 1])]
        self.fwd = Vector((toe[0] - heel[0], toe[1] - heel[1], 0)).normalized()
        self.lat = Vector((-self.fwd.y, self.fwd.x, 0))
        self.origin = Vector((heel[0], heel[1], 0))

    def local(self, points):
        rel = points - np.array(self.origin[:])
        return rel @ np.array(self.fwd[:]), rel @ np.array(self.lat[:]), points[:, 2]

    def world(self, u, s, z):
        return self.origin + self.fwd * u + self.lat * s + UP * z


class Builder:
    def __init__(self, P):
        self.P = P
        self.bm = bmesh.new()
        self.deform = self.bm.verts.layers.deform.verify()
        self.part = self.bm.verts.layers.float.new('fe_boot_part')
        self.sides = {}
        self.skin = None

    def vert(self, co, part):
        v = self.bm.verts.new(co)
        v[self.part] = part
        return v

    def face(self, verts):
        return self.bm.faces.new(verts)

    # ------------------------------------------------------------------ upper
    def upper(self, sx, points, collar_z):
        """Loft the upper over a flat bottom at `upperBottom`; returns the per-station profile used by the other
        parts. Sections are rounded boxes whose lower and upper halves take their own measured widths."""
        P = self.P
        foot = Foot(points)
        u, sl, z = foot.local(points)
        u0, u1 = u.min() - P['heelEase'], u.max() + P['toeEase']
        n = P['stations']
        # Stations cluster at the heel and toe, where the caps curve fastest; even spacing pinched the toe.
        us = u0 + (u1 - u0) * (1 - np.cos(np.pi * np.linspace(0, 1, n))) / 2
        du = (u1 - u0) / (n - 1)
        lo, hi, top, ulo, uhi = (np.full(n, np.nan) for _ in range(5))
        for k, uk in enumerate(us):
            sel = np.abs(u - uk) < du
            if sel.any():
                lo[k], hi[k], top[k] = sl[sel].min(), sl[sel].max(), z[sel].max()
                # The ankle is narrower than the heel under it; one width per slice left a boxy collar.
                upper = sel & (z > .55 * top[k])
                if upper.any():
                    ulo[k], uhi[k] = sl[upper].min(), sl[upper].max()
        good = ~np.isnan(lo)
        ulo = np.where(np.isnan(ulo), lo, ulo)
        uhi = np.where(np.isnan(uhi), hi, uhi)
        for arr in (lo, hi, top, ulo, uhi):
            arr[:] = np.interp(us, us[good], arr[good])
            for _ in range(P['smooth']):
                arr[1:-1] = .25 * arr[:-2] + .5 * arr[1:-1] + .25 * arr[2:]
        centre, half = (lo + hi) / 2, (hi - lo) / 2 + P['ease']
        ucentre, uhalf = (ulo + uhi) / 2, (uhi - ulo) / 2 + P['ease']
        # A last, not the foot, shapes the toe box: from the ball forward the plan is a superellipse quadrant, so the
        # toe ends round and broad. Following the toe slices tapered it into a long point.
        kb = int(np.argmin(np.abs(us - (u0 + P['ballFrac'] * (u1 - u0)))))
        tb = np.clip((us - us[kb]) / (u1 - us[kb]), 0, 1)
        plan = (1 - tb ** P['toePlanExp']) ** (1 / P['toePlanExp'])
        front = us > us[kb]
        half = np.where(front, np.maximum(half[kb] * plan, half * plan), half)
        uhalf = np.where(front, np.maximum(uhalf[kb] * plan, uhalf * plan), uhalf)
        ucentre = np.where(front, centre, ucentre)
        # The toe box is a firm shell over the toes, not a sock: its roof falls steadily from the ball with room to
        # spare, so the push off the skin never meets single toes and print them as dents.
        for k in range(len(us) - 2, kb - 1, -1):
            top[k] = max(top[k], top[k + 1])
        # The extra room fades in from the ball; switching it on at one station left a shelf across the vamp.
        top = top + P['toeBoxEase'] * np.array([smooth01(us[kb], us[kb] + .04, x) for x in us])
        # Over the last few centimetres the roof sinks toward the toe tip: a full-height nose read as a clog.
        top = top - P['toeRoofDrop'] * np.array([smooth01(u1 - P['toeRoofLength'], u1, x) for x in us])
        height = np.minimum(top + P['ease'], collar_z + P['legAbove'])
        # Toward the tip the lower half rolls in to meet the plate, so the toe tapers seen from the front.
        roll = np.array([smooth01(us[kb] - P['toeRollLead'], u1, x) for x in us])

        def round_end(x, start, end):
            t = np.clip((x - start) / (end - start), 0, 1)
            return np.sqrt(np.clip(1 - t * t, 0, 1))

        # Width and height round off separately: the heel is an upright cup (round in plan, full height), while the
        # toe closes as a rounded bumper in both plan and elevation. A full-height tip with a narrow plan was a chisel.
        heel = round_end(-us, -(u0 + P['heelRound']), -u0)
        r = np.where(front, np.maximum(1.0, P['tipMin']), np.maximum(heel, P['heelMin']))
        r = np.minimum(r, 1.0)
        rh = np.maximum(round_end(us, u1 - P['toeBumper'], u1), P['tipMinHeight'])
        z0 = P['upperBottom']
        m = P['ring']
        rings, floor = [], []
        for k in range(n):
            span = height[k] - z0
            hh = span / 2 * rh[k]
            # Toe spring lifts the whole toe section, sole included, the way a last curves up at the tip; raising
            # only the section centre left the toe hanging above the plate as a beak. As the bumper closes, its centre
            # rises a little so the sole wraps up into the tip instead of ending in a flat shelf.
            zc = hh + (span / 2 - hh) * P['tipRise'] + P['toeSpringM'] * smooth01(P['toeSpringFrom'], 1.0, (us[k] - u0) / (u1 - u0)) ** 2
            ring = []
            for j in range(m):
                phi = 2 * math.pi * j / m
                c, sn = math.cos(phi), math.sin(phi)
                # A boxier lower half sits flat on the plate; the rounder upper half reads as a lasted vamp.
                # The exponent blends across the equator: switching it at one row left a horizontal lip, which showed
                # most across the small sections of the nose.
                low = P['powerLow'] + (P['toePowerLow'] - P['powerLow']) * roll[k]
                pw = low + (P['power'] - low) * smooth01(-.35, .35, sn)
                zz = zc + hh * math.copysign(abs(sn) ** (2 / pw), sn)
                blend = smooth01(.35, 1.0, zz / max(span, 1e-6))
                cc = centre[k] + (ucentre[k] - centre[k]) * blend
                hw = half[k] + (uhalf[k] - half[k]) * blend
                ss = cc + hw * r[k] * math.copysign(abs(c) ** (2 / pw), c)
                ring.append(self.vert(foot.world(us[k], ss, z0 + max(0.0, zz)), UPPER))
            rings.append(ring)
            floor.append(z0 + max(0.0, zc - hh))
        for a, b in zip(rings, rings[1:]):
            for j in range(m):
                self.face((a[j], a[(j + 1) % m], b[(j + 1) % m], b[j]))
        caps = []
        # The end rings close to slits about a millimetre wide; welding them leaves one smooth closing line instead
        # of a notch where a cap fan met.
        for end in (rings[0], rings[-1]):
            for j in range(m):
                k = (m // 2 - j) % m
                if j < k:
                    mid = (end[j].co + end[k].co) / 2
                    end[j].co = mid; end[k].co = mid
        for ring in (rings[0], rings[-1]):
            tip = self.vert(sum((v.co for v in ring), Vector()) / m, UPPER)
            caps.append(tip)
            for j in range(m):
                self.face((ring[j], ring[(j + 1) % m], tip))
        # A loft closes its ends on a line, which shows as a crease down the heel; smoothing the last few centimetres
        # rounds it into a cup. The toe is shaped analytically and smoothing it only pinched its tip to a point. The sole row stays put so the plate still fits under it.
        ends = [v for ring, uk in zip(rings, us) for v in ring
                if uk < u0 + P['endSmooth'] and v.co.z > z0 + .004]
        ends += caps
        bmesh.ops.remove_doubles(self.bm, verts=rings[0] + rings[-1], dist=1e-5)
        # The welded rings close heel and toe by themselves; the fans would only add zero-area triangles that shade
        # as a crack. The toe's closing line is also the rig's ball-contact edge.
        bmesh.ops.delete(self.bm, geom=caps, context='VERTS')
        ends = [v for v in ends if v.is_valid]
        for _ in range(P['endSmoothRepeat']):
            taubin(self.bm, ends)
        self.sides[sx] = dict(foot=foot, us=us, u0=u0, u1=u1, centre=centre, half=half, r=r, floor=np.array(floor))

    def heel_cup(self, sx, points):
        """A heel counter is a firm round cup: behind the heel centre the upper's plan outline is a circle whose radius
        at each height just clears the skin. Fitting the skin instead printed the Achilles tendon as a ridge."""
        P, S = self.P, self.sides[sx]
        foot = S['foot']
        u, sl, z = foot.local(points)
        uc = S['u0'] + P['heelCupR']
        c = float(np.interp(uc, S['us'], S['centre']))
        behind = u < uc
        dist = np.hypot(u - uc, sl - c)
        levels = np.linspace(P['upperBottom'], self.collar_z + P['legAbove'], 14)
        radius = np.array([dist[behind & (np.abs(z - h) < .012)].max(initial=0.0) for h in levels]) + P['sockClear']
        for _ in range(3):
            radius[1:-1] = .25 * radius[:-2] + .5 * radius[1:-1] + .25 * radius[2:]
        for v in self.bm.verts:
            if v.co.x * sx <= 0 or round(v[self.part]) != UPPER:
                continue
            uu = (v.co - foot.origin).dot(foot.fwd)
            if uu >= uc:
                continue
            ss = (v.co - foot.origin).dot(foot.lat)
            d = Vector((uu - uc, ss - c))
            if d.length < 1e-6:
                continue
            target = d.normalized() * float(np.interp(v.co.z, levels, radius))
            # Blends in over the first centimetre behind the centre so the cup meets the quarters without a step.
            w = smooth01(0.0, .012, uc - uu)
            nu, ns = uc + d.x + (target.x - d.x) * w, c + d.y + (target.y - d.y) * w
            v.co = foot.world(nu, ns, v.co.z)

    # ------------------------------------------------------------------ collar
    def collar(self, collar_z):
        """Cut the opening and roll a padded lining over its edge, so a look into the boot finds a lining."""
        P = self.P
        # The opening rises toward the throat: a low-cut boot is lowest at the heel and under the ankle bones and
        # closes high over the instep, where the tongue sits. A cut that fell toward the front opened the vamp into a
        # slipper.
        for sx, S in self.sides.items():
            verts = [v for v in self.bm.verts if v.co.x * sx > 0]
            vs = set(verts)
            centre = sum((v.co for v in verts), Vector()) / len(verts)
            normal = (UP * math.cos(P['collarTilt']) + S['foot'].fwd * math.sin(P['collarTilt'])).normalized()
            bmesh.ops.bisect_plane(self.bm, geom=verts + [e for e in self.bm.edges if all(v in vs for v in e.verts)]
                                   + [f for f in self.bm.faces if all(v in vs for v in f.verts)], dist=1e-6,
                                   plane_co=Vector((centre.x, centre.y, collar_z)), plane_no=normal, clear_outer=True)
            # The collar dips under both ankle bones and stays high at the heel and the throat; the band below the
            # edge follows with a falloff so the upper keeps an even spacing.
            foot = S['foot']
            slope = math.tan(P['collarTilt'])
            for v in [v for v in self.bm.verts if v.co.x * sx > 0]:
                # How far round the opening the vertex sits: 1 under the ankle bones, 0 at the heel and the throat.
                # Read from its bearing around the opening, which is smooth; surface normals rippled the heel rim.
                d = v.co - centre
                d.z = 0
                f = abs(d.normalized().dot(foot.lat)) if d.length > 1e-6 else 0.0
                plane_z = collar_z - slope * ((v.co - centre).dot(foot.fwd))
                below = plane_z - v.co.z
                if below < P['collarDipFalloff']:
                    v.co.z -= P['collarDip'] * f ** 4 * (1 - max(below, 0) / P['collarDipFalloff'])
        bmesh.ops.dissolve_degenerate(self.bm, dist=.0008, edges=self.bm.edges[:])
        # The cut edge is relaxed along itself so the collar reads as one clean line.
        edge_verts = [v for v in self.bm.verts if v.is_boundary]
        for _ in range(P['collarRelax']):
            new = {}
            for v in edge_verts:
                nb = [e.other_vert(v) for e in v.link_edges if e.is_boundary]
                if len(nb) == 2:
                    new[v] = (v.co * 2 + nb[0].co + nb[1].co) / 4
            for v, co in new.items():
                v.co = co
        self.bm.normal_update()
        edges = [e for e in self.bm.edges if e.is_boundary]
        for sx in self.sides:
            ring = {v for e in edges for v in e.verts if v.co.x * sx > 0}
            centre = sum((v.co for v in ring), Vector()) / len(ring)
            lip, inner = {}, {}
            for v in ring:
                inward = Vector((centre.x - v.co.x, centre.y - v.co.y, 0)).normalized()
                lip[v] = self.vert(v.co + inward * P['collarRoll'] + UP * P['collarPad'], LINING)
                inner[v] = self.vert(v.co + inward * (P['collarRoll'] * 2.5) - UP * P['liningDepth'], LINING)
            for e in edges:
                a, b = e.verts
                if a in ring and b in ring:
                    self.face((a, b, lip[b], lip[a]))
                    self.face((lip[a], lip[b], inner[b], inner[a]))
            front = max(ring, key=lambda v: (v.co - self.sides[sx]['foot'].origin).dot(self.sides[sx]['foot'].fwd))
            self.sides[sx]['openingFrontU'] = (front.co - self.sides[sx]['foot'].origin).dot(self.sides[sx]['foot'].fwd)
            self.sides[sx]['openingFrontZ'] = front.co.z
            self.heel_tab(sx, ring)
        bmesh.ops.recalc_face_normals(self.bm, faces=self.bm.faces[:])
        self.bm.normal_update()

    def heel_tab(self, sx, ring):
        """A pull tab folded over the back of the collar: the one detail that tells the heel is a stitched boot and not
        a moulded cup."""
        P = self.P
        foot = self.sides[sx]['foot']
        rim = max(sorted(ring, key=lambda v: (v.co - foot.origin).dot(foot.fwd))[:3], key=lambda v: v.co.z)
        back = -foot.fwd
        height, inside, width = P['heelTab']
        self.bm.normal_update()
        bvh = BVHTree.FromBMesh(self.bm)

        def outer(z):
            # The outer leg is sewn flat onto the counter: found by a ray from behind, so it follows the cup's curve.
            o = rim.co + UP * z + back * .05
            hit = bvh.ray_cast(o, -back, .1)
            return (hit[0] + back * .0008) if hit[0] is not None else rim.co + UP * z + back * .0015

        # One folded strip of webbing: its inner leg lies against the lining, it folds over the collar edge and its
        # outer leg is stitched down the counter. A free loop behind the heel read as a floating ring.
        lean = lambda z: back * (.002 * max(z, 0.0) / height)
        top_out = outer(0.0)
        b_out = (top_out - rim.co).dot(back)
        r = (b_out + inside) / 2
        centre = rim.co + UP * height + back * (b_out - r) + lean(height)
        path = [(rim.co - back * inside + UP * z + lean(z), -back) for z in (-.008, .0, height * .55)]
        for i in range(1, 6):
            a = math.pi * (1 - i / 6)
            radial = back * math.cos(a) + UP * math.sin(a)
            path.append((centre + radial * r, radial))
        for z in (height * .55, .0, -.006, -.012):
            p = outer(z) if z <= 0 else rim.co + back * b_out + UP * z
            path.append((p + lean(z), back))
        self.strip(path, width=width, thickness=.0011, part=TAB)

    # ------------------------------------------------------------------ outsole
    def plate(self, sx):
        """Outsole plate under the upper: its edge stands proud of the upper, its underside carries the studs."""
        P, S = self.P, self.sides[sx]
        foot, us = S['foot'], S['us']
        # The plate follows the upper's real bottom edge, measured after the heel cup and the fit to the skin moved it.
        # Each station's band sits on that station's own floor: toe spring lifts the sole at the tip, and a fixed band
        # there found nothing, so the plate stopped short under an overhanging toe.
        band = [(v.co - foot.origin, v.co.z) for v in self.bm.verts if v.co.x * sx > 0 and round(v[self.part]) == UPPER]
        bu = np.array([d.dot(foot.fwd) for d, _ in band])
        bs = np.array([d.dot(foot.lat) for d, _ in band])
        bz = np.array([z for _, z in band])
        inner_s, outer_s = np.full(len(us), np.nan), np.full(len(us), np.nan)
        for k in range(len(us)):
            sel = (np.abs(bu - us[k]) < max(.003, (us[min(k + 1, len(us) - 1)] - us[max(k - 1, 0)]) / 2)) \
                & (bz < S['floor'][k] + .006)
            if sel.any():
                inner_s[k], outer_s[k] = bs[sel].min(), bs[sel].max()
        ok = ~np.isnan(inner_s)
        inner_s = np.interp(us, us[ok], inner_s[ok])
        outer_s = np.interp(us, us[ok], outer_s[ok])
        # Bottom-band samples are uneven; a smoothed outline keeps the plate edge a clean curve.
        for arr in (inner_s, outer_s):
            for _ in range(P['plateSmooth']):
                arr[1:-1] = .25 * arr[:-2] + .5 * arr[1:-1] + .25 * arr[2:]
        mid = (inner_s + outer_s) / 2
        inner_s, outer_s = mid + (inner_s - mid) * P['plateWidth'], mid + (outer_s - mid) * P['plateWidth']
        # The plate stops short of the toe and heel tips so it tucks under the upper; the outline's end normals point
        # sideways, so a tuck along them could not pull the ends back.
        keep = [k for k in range(len(us)) if outer_s[k] - inner_s[k] > .004
                and S['u0'] + P['plateTuck'] < us[k] < S['u1'] - P['plateTuckToe']]
        # The ends close round in plan: cut at its last station the plate stood out under the toe as a flat ledge. The
        # width tapers over the end stations, which keeps the inner/outer pairing the fill below relies on.
        ue, uh, rr = us[keep[-1]], us[keep[0]], P['plateEndR']
        rt = P['plateEndRToe']
        for k in keep:
            x = max((us[k] - (ue - rt)) / rt, ((uh + rr) - us[k]) / rr, 0.0)
            f = math.sqrt(max(.06, 1 - x * x))
            m = (inner_s[k] + outer_s[k]) / 2
            inner_s[k], outer_s[k] = m + (inner_s[k] - m) * f, m + (outer_s[k] - m) * f
        outline = [(us[k], inner_s[k], S['floor'][k]) for k in keep] + \
                  [(us[k], outer_s[k], S['floor'][k]) for k in reversed(keep)]
        n = len(outline)
        # Around the toe the outline turns through a few stations only; relaxing it there as a closed curve keeps the
        # turn round, where the raw taper bent sharply and the upper hung over the bend as a dark notch.
        ring_us = np.array([o[0] for o in outline])
        ring_ss = np.array([o[1] for o in outline])
        near_tip = ring_us > ue - P['plateTipRelax']
        # Taubin steps (shrink, then grow back) so relaxing does not pull the plate's end back from the toe tip.
        for factor in (.5, -.53) * 8:
            lu = (np.roll(ring_us, 1) + np.roll(ring_us, -1)) / 2 - ring_us
            ls = (np.roll(ring_ss, 1) + np.roll(ring_ss, -1)) / 2 - ring_ss
            ring_us = np.where(near_tip, ring_us + factor * lu, ring_us)
            ring_ss = np.where(near_tip, ring_ss + factor * ls, ring_ss)
        outline = [(a, b, c) for a, b, (_, _, c) in zip(ring_us, ring_ss, outline)]
        pts = np.array([(a, b) for a, b, _ in outline])
        normals = []
        for i in range(n):
            d = pts[(i + 1) % n] - pts[i - 1]
            nn = np.array([d[1], -d[0]])
            nn /= max(np.linalg.norm(nn), 1e-9)
            normals.append(nn)
        # The outline runs heel-to-toe on the inner side and back on the outer side; outward is away from its centre.
        mid = pts.mean(0)
        normals = [nn if np.dot(nn, pts[i] - mid) > 0 else -nn for i, nn in enumerate(normals)]
        top, rim, bottom = [], [], []
        span = S['u1'] - S['u0']
        for (uu, ss, fl), nn in zip(outline, normals):
            # The plate rises under the arch, leaving the gap between heel and forefoot studs every boot shows.
            t = (uu - S['u0']) / span
            arch = P['archLift'] * smooth01(.3, .4, t) * (1 - smooth01(.5, .6, t))
            # The edge tucks under the upper at the toe and heel; flared there it stood out as a stub.
            body = smooth01(.0, .08, t) * smooth01(.0, .08, 1 - t)
            flare = P['plateFlare'] * body
            def at(offset, zz):
                return foot.world(uu + nn[0] * offset, ss + nn[1] * offset, zz)
            tuck = P['plateTuck'] * (1 - body) * (t < .5)
            # At the toe the plate's edge wraps up round the nose as a bumper, flush with the upper, the way a moulded
            # sole cups the toe; ending flat under it left the upper hanging over as a beak.
            wrap = P['plateToeWrap'] * smooth01(.86, 1.0, t)
            top_co = at(-.002 - tuck, fl + .003 + wrap)
            rim_co = at(flare - tuck + .0006 * wrap / P['plateToeWrap'], fl - .0005 + arch * .5 + wrap * .6)
            top.append(self.vert(top_co, PLATE))
            rim.append(self.vert(rim_co, PLATE))
            bottom.append(self.vert(at(flare * .7 - tuck, fl - P['plateThickness'] + arch), PLATE))
        # Where the bumper wraps the nose, the upper's lowest band steps in just behind the bumper's edge, so the plate
        # is the outer surface there; with the two at the same place the upper either hung over it as a lip or showed
        # through it.
        axis_u = S['u1'] - .04
        for v in [v for v in self.bm.verts if v.co.x * sx > 0 and round(v[self.part]) == UPPER]:
            rel = v.co - foot.origin
            uu, ss = rel.dot(foot.fwd), rel.dot(foot.lat)
            t = (uu - S['u0']) / span
            w = P['plateToeWrap'] * smooth01(.86, 1.0, t)
            if w <= 0:
                continue
            edge = float(np.interp(uu, us, S['floor'])) - .0005 + w * .6
            # Up to the bumper's inner top ring the upper stays inside the plate, so the visible join is the plate's own
            # smooth edge and not the upper's coarse rows crossing it.
            crest = float(np.interp(uu, us, S['floor'])) + .003 + w
            if v.co.z > crest + P['plateToeFade']:
                continue
            c = float(np.interp(uu, us, S['centre']))
            d = Vector((uu - axis_u, ss - c))
            if d.length < 1e-6:
                continue
            # The fade spans more than one row of the toe's sections, or the step shows as teeth along the bumper.
            k = 1 - smooth01(crest, crest + P['plateToeFade'], v.co.z)
            d2 = d.normalized() * max(d.length - P['plateToeInset'] * k, 0.0)
            v.co = foot.world(axis_u + d2.x, c + d2.y, v.co.z)
        for ring_a, ring_b in ((top, rim), (rim, bottom)):
            for i in range(n):
                self.face((ring_a[i], ring_a[(i + 1) % n], ring_b[(i + 1) % n], ring_b[i]))
        # Both faces are closed so the boot's only boundary is the collar lining, which is what hides the skin. They
        # are bridged station by station through a middle column: a free fill made needles along the whole sole.
        h = n // 2 - 1
        for ring in (bottom, top):
            mids = {i: self.vert(ring[i].co.lerp(ring[n - 1 - i].co, .5), PLATE) for i in range(1, h)}
            self.face((ring[0], ring[1], mids[1]))
            self.face((ring[0], mids[1], ring[n - 2]))
            self.face((ring[0], ring[n - 2], ring[n - 1]))
            for i in range(1, h - 1):
                self.face((ring[i], ring[i + 1], mids[i + 1], mids[i]))
                self.face((mids[i], mids[i + 1], ring[n - 2 - i], ring[n - 1 - i]))
            self.face((ring[h - 1], ring[h], mids[h - 1]))
            self.face((mids[h - 1], ring[h], ring[h + 1]))
            self.face((mids[h - 1], ring[h + 1], ring[h + 2]))
        S['plateInner'], S['plateOuter'] = inner_s, outer_s

    def studs(self, sx):
        """Conical studs whose tips all sit exactly on the ground plane: the runtime's ground socket is their centre."""
        P, S = self.P, self.sides[sx]
        foot, us = S['foot'], S['us']
        seg = P['studSegments']
        for frac, side, inset in P['studLayout']:
            uu = S['u0'] + (S['u1'] - S['u0']) * frac
            k = int(np.argmin(np.abs(us - uu)))
            edge = S['plateInner'][k] if side < 0 else S['plateOuter'][k]
            ss = S['centre'][k] if side == 0 else edge - side * inset
            if side != 0 and (S['plateOuter'][k] - S['plateInner'][k]) < 2 * inset + .004:
                continue
            ztop = S['floor'][k] - P['plateThickness'] + .0005
            centre = foot.world(us[k], ss, 0)
            top = [self.vert(centre + Vector((math.cos(2 * math.pi * i / seg) * P['studTopRadius'],
                                               math.sin(2 * math.pi * i / seg) * P['studTopRadius'], ztop)), STUD)
                   for i in range(seg)]
            tip = [self.vert(centre + Vector((math.cos(2 * math.pi * i / seg) * P['studTipRadius'],
                                               math.sin(2 * math.pi * i / seg) * P['studTipRadius'], 0)), STUD)
                   for i in range(seg)]
            cap = self.vert(centre, STUD)
            self.face(top[::-1])
            for i in range(seg):
                j = (i + 1) % seg
                self.face((top[i], top[j], tip[j], tip[i]))
                self.face((tip[i], tip[j], cap))

    # ------------------------------------------------------------------ throat
    def surface(self):
        self.bm.normal_update()
        return BVHTree.FromBMesh(self.bm)

    def drop(self, bvh, co):
        hit = bvh.ray_cast(co + UP * .3, -UP, .6)
        if hit[0] is None:
            return None, None
        # Faces are only oriented at the end of the build; a ray from above must always offset upward.
        return hit[0], (hit[1] if hit[1].z >= 0 else -hit[1])

    def tongue(self, sx):
        """A padded tongue along the instep, from inside the opening toward the vamp."""
        P, S = self.P, self.sides[sx]
        foot = S['foot']
        bvh = self.surface()
        ua = S['openingFrontU'] - P['tongueInside']
        ub = ua + P['tongueLength']
        nu, ns = 16, 7
        # Rows crowd toward the free end, whose rounded corners and curl need them; the tucked front end is flat.
        ts = [(i / (nu - 1)) ** 1.7 for i in range(nu)]
        self.bm.faces.ensure_lookup_table()

        def on_upper(co):
            loc, normal, index, _ = bvh.ray_cast(co + UP * .3, -UP, .6)
            if loc is None or round(self.bm.faces[index].verts[0][self.part]) != UPPER:
                return None, None
            return loc, (normal if normal.z >= 0 else -normal)

        base, norms = [], []
        for i in range(nu):
            t = ts[i]
            uu = ua + (ub - ua) * t
            k = int(np.argmin(np.abs(S['us'] - uu)))
            width = P['tongueWidth'][0] + (P['tongueWidth'][1] - P['tongueWidth'][0]) * t
            # The free end has rounded corners; a square end read as a cardboard tab standing in the collar.
            rc = P['tongueCorner']
            d = max(0.0, rc - t * (ub - ua)) / rc
            width *= max(.35, math.sqrt(max(0.0, 1 - d * d)))
            row, nrow = [], []
            for j in range(ns):
                ss = S['centre'][k] + width * (j / (ns - 1) - .5)
                hit, normal = on_upper(foot.world(uu, ss, 0))
                # Inside the opening the tongue leans on the front of the ankle and rises with it, standing proud of
                # the throat; left free, its end stuck out as a blade.
                inside = smooth01(0, 1, (S['openingFrontU'] - uu) / P['tongueInside'])
                guide = foot.world(uu, ss, (hit.z if hit is not None and inside == 0 else S['openingFrontZ'])
                                   + P['tongueRise'] * inside)
                best, bn, reach = None, UP, -1.0
                if self.skin is not None:
                    near, n2, _, _ = self.skin.find_nearest(guide)
                    if near is not None:
                        best, bn, reach = near + n2 * P['sockClear'], n2, P['sockClear']
                # Over the instep the upper stands farther off the foot than the sock line; the tongue takes whichever
                # lies outermost, so the upper never pokes through it where the two meet.
                if hit is not None and hit.z > S['floor'][k] + .02:
                    d = reach
                    if self.skin is not None:
                        near, n2, _, _ = self.skin.find_nearest(hit)
                        d = (hit - near).dot(n2) if near is not None else reach + 1
                    if best is None or d > reach:
                        best, bn = hit, normal
                if best is None:
                    best = guide
                row.append(best); nrow.append(bn)
            base.append(row); norms.append(nrow)
        # Where the tongue leaves the upper for the sock line the two surfaces meet at an angle; relaxing the grid
        # along its length rounds that kink into the arch a padded tongue makes.
        for _ in range(P['tongueSmooth']):
            nb = [r[:] for r in base]
            for i in range(1, nu - 1):
                for j in range(ns):
                    nb[i][j] = (base[i - 1][j] + base[i][j] * 2 + base[i + 1][j]) / 4
            base = nb
        grid_top, grid_bottom = [], []
        for i in range(nu):
            t = ts[i]
            lift = P['tongueLift'] * (1 - smooth01(0, .3, t))
            # The padded top curls back off the ankle, the way foam under knit springs away from the leg.
            lift += P['tongueCurl'] * (1 - smooth01(0, .18, t)) ** 2
            row_t, row_b = [], []
            for j in range(ns):
                hit, normal = base[i][j], norms[i][j]
                # Padded: full thickness down the middle, thinning to the edges.
                pad = 1 - (2 * j / (ns - 1) - 1) ** 2 * .4
                # The front end slips under the vamp instead of ending on top of it as a visible slab.
                tuck = smooth01(.8, 1.0, t)
                pad *= 1 - tuck
                sink = -normal * .0025 * tuck
                row_t.append(self.vert(hit + normal * (P['tongueThickness'] * pad + .0006 + lift) + sink, TONGUE))
                row_b.append(self.vert(hit + normal * (.0004 + lift) + sink, TONGUE))
            grid_top.append(row_t); grid_bottom.append(row_b)
        for g in (grid_top, grid_bottom):
            for i in range(nu - 1):
                for j in range(ns - 1):
                    self.face((g[i][j], g[i][j + 1], g[i + 1][j + 1], g[i + 1][j]))
        rim = [(i, 0) for i in range(nu)] + [(nu - 1, j) for j in range(1, ns)] + \
              [(i, ns - 1) for i in range(nu - 2, -1, -1)] + [(0, j) for j in range(ns - 2, 0, -1)]
        for (ia, ja), (ib, jb) in zip(rim, rim[1:] + rim[:1]):
            self.face((grid_top[ia][ja], grid_top[ib][jb], grid_bottom[ib][jb], grid_bottom[ia][ja]))
        S['tongue'] = (ua, ub)

    def laces(self, sx):
        """Criss-cross laces between two eyelet rows, each crossing laid over the one before it."""
        P, S = self.P, self.sides[sx]
        foot = S['foot']
        bvh = self.surface()
        ua, ub = S['tongue']
        rows = P['laceRows']
        eyelets = []
        for i in range(rows):
            t = i / (rows - 1)
            uu = ua + P['laceStart'] + (ub - ua - P['laceStart'] - P['laceEnd']) * t
            k = int(np.argmin(np.abs(S['us'] - uu)))
            width = P['tongueWidth'][0] + (P['tongueWidth'][1] - P['tongueWidth'][0]) * ((uu - ua) / (ub - ua))
            half = width / 2 + P['eyeletOutset']
            eyelets.append((foot.world(uu, S['centre'][k] - half, 0), foot.world(uu, S['centre'][k] + half, 0)))
        segments = [(eyelets[i][0], eyelets[i + 1][1], 0, i) for i in range(rows - 1)] + \
                   [(eyelets[i][1], eyelets[i + 1][0], 1, i) for i in range(rows - 1)] + \
                   [(eyelets[0][0], eyelets[0][1], 2, 0), (eyelets[-1][0], eyelets[-1][1], 0, rows - 1)]
        S['eyelets'] = []
        # Hand-laced crossings never repeat exactly: each run sags, arches and slides a little on its own, and the
        # top rows sit looser. A fixed seed keeps the pack reproducible.
        rng = np.random.default_rng(P['laceSeed'] + (1 if sx > 0 else 2))
        for a, b, layer, row in segments:
            sag = float(rng.normal(0, P['laceJitter'])) * foot.fwd
            loose = (1 - row / (rows - 1)) ** 2
            arch_k = float(rng.uniform(.5, 1.6)) + P['laceLoose'] * loose
            samples = []
            for i in range(P['laceSamples']):
                t = i / (P['laceSamples'] - 1)
                hit, normal = self.drop(bvh, a.lerp(b, t) + sag * math.sin(math.pi * t))
                # A ray that falls through the opening lands on the insole; such a lace would hang into the boot. The
                # test is against the floor under the sample: a fixed height dropped every row over the low vamp.
                if hit is None or hit.z < self.floor_at(sx, hit) + .02:
                    break
                arch = math.sin(math.pi * t) * P['laceArch'] * arch_k
                samples.append((hit + normal * (P['laceLift'] + layer * P['laceThickness'] * .9 + arch), normal))
            if len(samples) < 2:
                continue
            for (p0, _), (p1, _) in ((samples[0], samples[1]), (samples[-1], samples[-2])):
                S['eyelets'].append(list(p0[:]))
            # A lace dives into its eyelet; ending on the surface left a square stub of tape at every hole.
            for i in (0, -1):
                p, n = samples[i]
                samples[i] = (p - n * (P['laceLift'] + layer * P['laceThickness'] * .9 + P['laceThickness']), n)
            self.strip(samples)
        self.bow(sx, bvh, eyelets[0])

    def floor_at(self, sx, co):
        S = self.sides[sx]
        uu = (co - S['foot'].origin).dot(S['foot'].fwd)
        return float(np.interp(uu, S['us'], S['floor']))

    def strip(self, samples, closed=False, width=None, thickness=None, part=LACE):
        """Sweep flat tape along (point, surface normal) samples."""
        P = self.P
        n = len(samples)
        sections = []
        for i, (p, normal) in enumerate(samples):
            nxt = samples[(i + 1) % n][0] if closed or i + 1 < n else p
            prv = samples[(i - 1) % n][0] if closed or i > 0 else p
            tangent = (nxt - prv).normalized()
            side = normal.cross(tangent).normalized()
            w, h = (width or P['laceWidth']) / 2, (thickness or P['laceThickness']) / 2
            sections.append([self.vert(p + side * sw * w + normal * sh * h, part)
                             for sw, sh in ((-1, -1), (1, -1), (1, 1), (-1, 1))])
        pairs = list(zip(sections, sections[1:])) + ([(sections[-1], sections[0])] if closed else [])
        for s0, s1 in pairs:
            for j in range(4):
                self.face((s0[j], s0[(j + 1) % 4], s1[(j + 1) % 4], s1[j]))
        if not closed:
            self.face(sections[0][::-1])
            self.face(sections[-1])

    def bow(self, sx, bvh, top_pair):
        """A tied bow over the top crossing: a knot wrapped round the crossing, two flattened loops and two tails, all
        lying on the boot. Upright loops read as a figure eight standing on the instep, and stiff tails as rods."""
        P, S = self.P, self.sides[sx]
        foot = S['foot']
        centre, normal = self.drop(bvh, top_pair[0].lerp(top_pair[1], .5))
        if centre is None:
            return
        # The throat is steep where the tongue rises; leaning toward world up keeps the bow on the instep.
        normal = (normal + UP).normalized()
        thick = P['laceThickness']
        base = P['laceLift'] + 2 * thick
        side = (foot.lat - normal * foot.lat.dot(normal)).normalized()
        fwd = normal.cross(side).normalized()
        if fwd.dot(foot.fwd) < 0:
            fwd = -fwd
        knot = centre + normal * (base + P['bowKnot'])
        # The knot is tape wrapped round the crossing: a short band whose axis runs across the instep.
        ring = []
        for i in range(10):
            a = 2 * math.pi * i / 10
            radial = normal * math.cos(a) + fwd * math.sin(a)
            ring.append((knot + radial * P['bowKnot'], radial))
        self.strip(ring, closed=True)

        def lay(points, lift_of):
            out = []
            for i, p in enumerate(points):
                hit, n = self.drop(bvh, p)
                if hit is None or hit.z < self.floor_at(sx, hit) + .02:
                    break
                n = (n + normal * .5).normalized()
                out.append((hit + n * lift_of(i / max(len(points) - 1, 1)), n))
            return out

        sgn_lat = 1 if sx > 0 else -1
        for (length, width, angle), sgn in zip(P['bowLoops'], (1, -1)):
            ang = math.radians(angle)
            d = (side * sgn * sgn_lat * math.cos(ang) - fwd * math.sin(ang)).normalized()
            perp = normal.cross(d).normalized()
            pts, along = [], []
            for i in range(P['bowSamples']):
                a = 2 * math.pi * i / P['bowSamples']
                t = (1 - math.cos(a)) / 2
                # A tape loop is flattened: wide where it leaves the knot, narrowing a little before it turns.
                pts.append(knot + d * (length * t) + perp * (width / 2 * math.sin(a) * (1 - .3 * t)))
                along.append(t)
            hits = lay(pts, lambda u: 0.0)
            if len(hits) != len(pts):
                continue
            # Loops stand off the boot at the knot and settle onto it toward their far end.
            loop = [(p + n * (thick * (1 + 2.5 * (1 - t) ** 2)), n) for (p, n), t in zip(hits, along)]
            self.strip(loop, closed=True)
        for (length, angle), sgn in zip(P['bowTails'], (1, -1)):
            ang = math.radians(angle)
            d = (fwd * math.cos(ang) + side * sgn * sgn_lat * math.sin(ang)).normalized()
            perp = normal.cross(d).normalized()
            # Tails fall from the knot and drape over the vamp with a slight S; a straight line read as a rod.
            pts = [knot + d * (length * i / 9) + perp * (.003 * math.sin(math.pi * i / 9) * sgn) for i in range(10)]
            tail = lay(pts, lambda u: P['laceLift'] + thick * (2.5 - 1.6 * u))
            if len(tail) > 1:
                self.strip(tail)

    # ------------------------------------------------------------------ skinning
    def weights(self, skin_points, skin_weights, group_index):
        """Every boot vertex takes the weights of the nearest foot skin vertex on its own side."""
        for sx in self.sides:
            ids = [i for i, p in enumerate(skin_points) if p[0] * sx > 0]
            kd = KDTree(len(ids))
            for i, vid in enumerate(ids):
                kd.insert(skin_points[vid], i)
            kd.balance()
            for v in self.bm.verts:
                if v.co.x * sx <= 0:
                    continue
                _, i, _ = kd.find(v.co)
                # A boot moves with the foot: the heel cup and collar stand off the leg, and the shin weights of the
                # nearest skin folded the heel whenever the ankle flexed. Only foot and toe weights are kept.
                kept = {n: w for n, w in skin_weights[ids[i]].items()
                        if n.startswith(('foot.', 'toe.')) and n in group_index and w > 0}
                if not kept:
                    kept = {f"foot.{'L' if sx > 0 else 'R'}": 1.0}
                total = sum(kept.values())
                for name, w in kept.items():
                    v[self.deform][group_index[name]] = w / total


def build(P, skin_points, skin_weights, group_index, collar_z, clear_upper, skin_bvh=None):
    """Both boots in one bmesh (the runtime reads the boots as one primitive) plus a report of what was built."""
    b = Builder(P)
    b.collar_z = collar_z
    b.skin = skin_bvh
    pts = np.array(skin_points)
    for sx in (1, -1):
        # Slices reach well above the collar so the cut crosses upright walls; cutting near the tube's closed top
        # zigzagged across nearly parallel faces and left a ragged edge.
        side = pts[(pts[:, 0] * sx > 0) & (pts[:, 2] < collar_z + P['legAbove'] + .01)]
        b.upper(sx, side, collar_z)
    # Only the upper is pushed off the skin: the parts laid on it afterwards follow it, and the plate and studs sit
    # below the bare sole by construction.
    clear_upper(b.bm)
    for sx in (1, -1):
        b.heel_cup(sx, pts[pts[:, 0] * sx > 0])
    b.collar(collar_z)
    for sx in (1, -1):
        b.plate(sx)
        b.studs(sx)
        b.tongue(sx)
        b.laces(sx)
    b.weights(skin_points, skin_weights, group_index)
    bmesh.ops.recalc_face_normals(b.bm, faces=b.bm.faces[:])
    b.bm.normal_update()
    report = {'eyelets': [e for sx in b.sides for e in b.sides[sx]['eyelets']],
              'lengthM': float(b.sides[1]['u1'] - b.sides[1]['u0']),
              'maxHalfWidthM': float(b.sides[1]['half'].max()),
              'partVertices': {name: sum(1 for v in b.bm.verts if round(v[b.part]) == i)
                               for i, name in enumerate(('upper', 'plate', 'stud', 'tongue', 'lace', 'lining', 'tab'))}}
    return b.bm, report
