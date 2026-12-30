"""Geometry helpers for the stadium kit: primitives with physically scaled UVs, merged per piece."""

import math

import bmesh
import bpy
from mathutils import Matrix, Vector


class MeshBuilder:
    """Accumulates primitives into one bmesh; material slots are by kit material id."""

    def __init__(self, name):
        self.name = name
        self.bm = bmesh.new()
        self.uv = self.bm.loops.layers.uv.new("UVMap")
        self.materials = []

    def _mat_index(self, mid):
        if mid not in self.materials:
            self.materials.append(mid)
        return self.materials.index(mid)

    def _box_uv(self, faces, tile):
        # World-scale box projection: one texture repeat per `tile` metres on every face.
        for f in faces:
            f.normal_update()
            n = f.normal
            ax = max(range(3), key=lambda i: abs(n[i]))
            for loop in f.loops:
                co = loop.vert.co
                u, v = [(co.y, co.z), (co.x, co.z), (co.x, co.y)][ax]
                loop[self.uv].uv = (u / tile, v / tile)

    def box(self, center, size, mat, tile=1.0, rot=None):
        m = Matrix.Translation(Vector(center))
        if rot is not None:
            m = m @ rot.to_4x4()
        m = m @ Matrix.Diagonal((size[0], size[1], size[2], 1.0))
        res = bmesh.ops.create_cube(self.bm, size=1.0, matrix=m)
        faces = list({f for v in res["verts"] for f in v.link_faces})
        idx = self._mat_index(mat)
        for f in faces:
            f.material_index = idx
        bmesh.ops.recalc_face_normals(self.bm, faces=faces)
        self._box_uv(faces, tile)
        return faces

    def tube(self, p0, p1, radius, mat, sides=8, tile=1.0, caps=True):
        p0, p1 = Vector(p0), Vector(p1)
        axis = p1 - p0
        length = axis.length
        if length < 1e-6:
            return []
        z = axis.normalized()
        helper = Vector((0, 0, 1)) if abs(z.z) < 0.9 else Vector((1, 0, 0))
        x = helper.cross(z).normalized()
        y = z.cross(x)
        rings = []
        for end in (p0, p1):
            ring = []
            for i in range(sides):
                a = 2 * math.pi * i / sides
                ring.append(self.bm.verts.new(end + (x * math.cos(a) + y * math.sin(a)) * radius))
            rings.append(ring)
        idx = self._mat_index(mat)
        faces = []
        circumference = 2 * math.pi * radius
        for i in range(sides):
            j = (i + 1) % sides
            f = self.bm.faces.new((rings[0][i], rings[0][j], rings[1][j], rings[1][i]))
            f.material_index = idx
            f.smooth = True
            u0 = i / sides * circumference / tile
            u1 = (i + 1) / sides * circumference / tile
            for loop, (u, v) in zip(f.loops, ((u0, 0), (u1, 0), (u1, length / tile), (u0, length / tile))):
                loop[self.uv].uv = (u, v)
            faces.append(f)
        if caps:
            for ring, rev in ((rings[0], True), (rings[1], False)):
                f = self.bm.faces.new(list(reversed(ring)) if rev else ring)
                f.material_index = idx
                faces.append(f)
                self._box_uv([f], tile)
        return faces

    def sweep(self, path, profile, mat, normal=(0, 0, 1), bend_radius=0.0, bend_segments=4, tile=1.0, caps=True):
        """Sweep a closed 2D profile along a polyline: mitred corners, or bent ones when `bend_radius` > 0.

        Built frames and bent tubes are one continuous member in reality; joining primitives that intersect is what
        makes a frame read as a toy. `profile` is (across, out-of-plane) pairs; `normal` fixes the profile's second
        axis at the start and is carried along by parallel transport, so a planar path keeps its orientation.
        """
        pts = [Vector(p) for p in path]
        if bend_radius > 0.0 and len(pts) > 2:
            pts = _fillet(pts, bend_radius, bend_segments)
        tangents = [(pts[i + 1] - pts[i]).normalized() for i in range(len(pts) - 1)]
        side = Vector(normal).cross(tangents[0])
        if side.length < 1e-6:
            side = Vector((1, 0, 0)).cross(tangents[0])
        side.normalize()
        idx = self._mat_index(mat)
        rings = []
        for i, p in enumerate(pts):
            t_in = tangents[max(0, i - 1)]
            t_out = tangents[min(len(tangents) - 1, i)]
            if i > 0 and i < len(pts) - 1:
                side = _transport(side, t_in, t_out)
            bis = (t_in + t_out).normalized()
            x = (side - bis * side.dot(bis)).normalized()
            y = bis.cross(x)
            turn = t_in.angle(t_out) if i not in (0, len(pts) - 1) else 0.0
            stretch = 1.0 / max(math.cos(turn / 2), 0.2)
            bend = (t_out - t_in)
            bend = (bend - bis * bend.dot(bis)).normalized() if bend.length > 1e-6 else None
            ring = []
            for u, v in profile:
                o = x * u + y * v
                if bend is not None:
                    # A mitre plane cuts the member obliquely: offsets along the bend grow by 1/cos(turn/2).
                    o = o + bend * o.dot(bend) * (stretch - 1.0)
                ring.append(self.bm.verts.new(p + o))
            rings.append(ring)
        perim = [0.0]
        for k in range(len(profile)):
            a, b = Vector(profile[k]), Vector(profile[(k + 1) % len(profile)])
            perim.append(perim[-1] + (b - a).length)
        dist = [0.0]
        for i in range(1, len(pts)):
            dist.append(dist[-1] + (pts[i] - pts[i - 1]).length)
        faces = []
        n = len(profile)
        for i in range(len(pts) - 1):
            for k in range(n):
                j = (k + 1) % n
                f = self.bm.faces.new((rings[i][k], rings[i][j], rings[i + 1][j], rings[i + 1][k]))
                f.material_index = idx
                f.smooth = True
                for loop, (u, v) in zip(f.loops, ((perim[k], dist[i]), (perim[k + 1], dist[i]),
                                                   (perim[k + 1], dist[i + 1]), (perim[k], dist[i + 1]))):
                    loop[self.uv].uv = (u / tile, v / tile)
                faces.append(f)
        if caps:
            for ring, rev in ((rings[0], True), (rings[-1], False)):
                f = self.bm.faces.new(list(reversed(ring)) if rev else ring)
                f.material_index = idx
                faces.append(f)
                self._box_uv([f], tile)
        bmesh.ops.recalc_face_normals(self.bm, faces=faces)
        return faces

    def quad(self, corners, mat, uv_rect=None, tile=1.0, double=False):
        vs = [self.bm.verts.new(Vector(c)) for c in corners]
        f = self.bm.faces.new(vs)
        f.material_index = self._mat_index(mat)
        if uv_rect is None:
            self._box_uv([f], tile)
        else:
            for loop, uv in zip(f.loops, uv_rect):
                loop[self.uv].uv = uv
        out = [f]
        if double:
            vs2 = [self.bm.verts.new(Vector(c)) for c in reversed(corners)]
            g = self.bm.faces.new(vs2)
            g.material_index = f.material_index
            for loop, uv in zip(g.loops, list(reversed(uv_rect)) if uv_rect else [(0, 0)] * 4):
                loop[self.uv].uv = uv
            out.append(g)
        return out

    def tri(self, corners, mat, tile=1.0):
        vs = [self.bm.verts.new(Vector(c)) for c in corners]
        f = self.bm.faces.new(vs)
        f.material_index = self._mat_index(mat)
        self._box_uv([f], tile)
        return [f]

    def grid(self, origin, du, dv, nu, nv, mat, uv_scale=(1.0, 1.0)):
        """Planar grid with UV 0..uv_scale; used where vertices must move at runtime (net, flag)."""
        origin, du, dv = Vector(origin), Vector(du), Vector(dv)
        verts = [[self.bm.verts.new(origin + du * (i / nu) + dv * (j / nv)) for i in range(nu + 1)] for j in range(nv + 1)]
        idx = self._mat_index(mat)
        for j in range(nv):
            for i in range(nu):
                f = self.bm.faces.new((verts[j][i], verts[j][i + 1], verts[j + 1][i + 1], verts[j + 1][i]))
                f.material_index = idx
                for loop, (a, b) in zip(f.loops, ((i, j), (i + 1, j), (i + 1, j + 1), (i, j + 1))):
                    loop[self.uv].uv = (a / nu * uv_scale[0], b / nv * uv_scale[1])
        return verts

    def merge_object(self, obj):
        """Bake an evaluated object (modifiers applied) into this builder, keeping its UVs and materials."""
        dg = bpy.context.evaluated_depsgraph_get()
        ev = obj.evaluated_get(dg)
        me = ev.to_mesh()
        me.transform(obj.matrix_world)
        offset = len(self.bm.verts)
        remap = [self._mat_index(s.material["fe_material"] if s.material and "fe_material" in s.material else "painted_steel") for s in obj.material_slots] or [self._mat_index("painted_steel")]
        tmp = bmesh.new()
        tmp.from_mesh(me)
        src_uv = tmp.loops.layers.uv.active
        vmap = [self.bm.verts.new(v.co) for v in tmp.verts]
        for f in tmp.faces:
            nf = self.bm.faces.new([vmap[v.index] for v in f.verts])
            nf.material_index = remap[min(f.material_index, len(remap) - 1)]
            nf.smooth = f.smooth
            for l_new, l_old in zip(nf.loops, f.loops):
                l_new[self.uv].uv = l_old[src_uv].uv if src_uv else (0, 0)
        tmp.free()
        ev.to_mesh_clear()
        return offset

    def build(self, materials_by_id, collection=None):
        me = bpy.data.meshes.new(self.name)
        bmesh.ops.remove_doubles(self.bm, verts=self.bm.verts, dist=1e-5)
        self.bm.to_mesh(me)
        self.bm.free()
        for mid in self.materials:
            me.materials.append(materials_by_id[mid])
        obj = bpy.data.objects.new(self.name, me)
        (collection or bpy.context.scene.collection).objects.link(obj)
        return obj


def ellipse_profile(across, depth, sides):
    return [(across / 2 * math.cos(2 * math.pi * k / sides), depth / 2 * math.sin(2 * math.pi * k / sides))
            for k in range(sides)]


def rounded_rect_profile(across, depth, radius, corner_segments):
    """Rectangular section with rounded corners, as rolled steel sections are; counter-clockwise."""
    hx, hy, r = across / 2, depth / 2, min(radius, across / 2, depth / 2)
    if corner_segments == 0:
        return [(hx, hy), (-hx, hy), (-hx, -hy), (hx, -hy)]
    pts = []
    for cx, cy, a0 in ((hx - r, hy - r, 0.0), (-hx + r, hy - r, 90.0), (-hx + r, -hy + r, 180.0),
                       (hx - r, -hy + r, 270.0)):
        for s in range(corner_segments + 1):
            a = math.radians(a0 + 90.0 * s / corner_segments)
            pts.append((cx + r * math.cos(a), cy + r * math.sin(a)))
    return pts


def _transport(side, t_in, t_out):
    axis = t_in.cross(t_out)
    if axis.length < 1e-9:
        return side
    return Matrix.Rotation(t_in.angle(t_out), 3, axis.normalized()) @ side


def _fillet(pts, radius, segments):
    """Replace each interior corner with a circular arc of `radius`, clamped so neighbouring arcs never overlap."""
    out = [pts[0]]
    for i in range(1, len(pts) - 1):
        a, b, c = pts[i - 1], pts[i], pts[i + 1]
        d0, d1 = (a - b).normalized(), (c - b).normalized()
        turn = math.pi - d0.angle(d1)
        if turn < 1e-3:
            out.append(b)
            continue
        cut = min(radius * math.tan(turn / 2), (a - b).length * 0.45, (c - b).length * 0.45)
        p0, p1 = b + d0 * cut, b + d1 * cut
        # Quadratic Bezier through the corner: tangent to both legs, close to a circular arc for these turns.
        for s in range(segments + 1):
            t = s / segments
            out.append(p0 * (1 - t) ** 2 + b * 2 * t * (1 - t) + p1 * t ** 2)
    out.append(pts[-1])
    return out


def shade_auto_smooth(obj, angle_deg=35.0):
    # Hard creases on architecture, soft tubes and shells; the operator writes sharp edges into the mesh,
    # which the glTF exporter turns into split normals.
    bpy.ops.object.select_all(action="DESELECT")
    obj.select_set(True)
    bpy.context.view_layer.objects.active = obj
    bpy.ops.object.shade_smooth_by_angle(angle=math.radians(angle_deg))
