"""Stadium kit pieces. Blender metres, Z up, every piece faces the pitch along +Y.

Each builder takes `lod` (0 = full, 1 = reduced, 2 = distant) and returns a MeshBuilder; the runtime assembles
stands, roofs and terraces from these pieces (StadiumLayout), so dimensions here are real construction sizes.
"""

import math

from mathutils import Matrix, Vector

from kit_geo import MeshBuilder, ellipse_profile, rounded_rect_profile

DARK = "painted_steel:charcoal"
WHITE = "painted_steel:white"
CLUB = "painted_steel:club_primary"


def _sides(lod, near=10, mid=6, far=4):
    return (near, mid, far)[lod]


# ---- seat -------------------------------------------------------------------------------------------


def _seat_profile():
    # Side profile of the shell centreline (y, z): lip, pan, lumbar curve, backrest.
    pts = [(0.205, 0.405), (0.19, 0.425), (0.12, 0.432), (0.0, 0.425), (-0.12, 0.428), (-0.18, 0.445),
           (-0.205, 0.49), (-0.22, 0.56), (-0.24, 0.66), (-0.26, 0.76), (-0.265, 0.80)]
    return pts


def seat(lod=0, tint="seat_plastic:club"):
    """Moulded bucket seat on a riser bracket; 0.50 m pitch along the row, origin on the tread floor."""
    import bmesh
    import bpy

    b = MeshBuilder("seat")
    prof = _seat_profile()
    if lod == 2:
        b.quad([(-0.22, 0.2, 0.42), (0.22, 0.2, 0.42), (0.22, -0.18, 0.43), (-0.22, -0.18, 0.43)], tint, tile=0.5)
        b.quad([(-0.22, -0.2, 0.45), (0.22, -0.2, 0.45), (0.22, -0.265, 0.80), (-0.22, -0.265, 0.80)], tint, tile=0.5)
        return b
    nu = 8 if lod == 0 else 4
    if lod == 1:
        prof = prof[::2] + [prof[-1]]
    half_w = 0.22
    shell = bmesh.new()
    uv = shell.loops.layers.uv.new("UVMap")
    rows = []
    for (y, z) in prof:
        row = []
        for i in range(nu + 1):
            t = -1 + 2 * i / nu
            x = t * half_w * (0.94 if z > 0.5 else 1.0)
            # Raised pan sides and a backrest that wraps forward hold the sitter: the silhouette that reads
            # as a modern stadium seat rather than a bench.
            cup = 0.018 * t * t if z < 0.47 else 0.0
            wrap = 0.035 * t * t if z >= 0.47 else 0.0
            row.append(shell.verts.new((x, y + wrap, z + cup)))
        rows.append(row)
    for j in range(len(rows) - 1):
        for i in range(nu):
            f = shell.faces.new((rows[j][i], rows[j][i + 1], rows[j + 1][i + 1], rows[j + 1][i]))
            f.smooth = True
            for loop in f.loops:
                loop[uv].uv = (loop.vert.co.x / 0.5, (loop.vert.co.z - loop.vert.co.y) / 0.5)
    me = bpy.data.meshes.new("seat_shell")
    shell.to_mesh(me)
    shell.free()
    me.materials.append(bpy.data.materials.get("kit." + tint) or _placeholder(tint))
    obj = bpy.data.objects.new("seat_shell", me)
    bpy.context.scene.collection.objects.link(obj)
    # A real shell has thickness and rounded rims; Solidify + one subdivision gives both without hand topology.
    sol = obj.modifiers.new("solid", "SOLIDIFY")
    sol.thickness = 0.007
    sol.offset = -1.0
    if lod == 0:
        sub = obj.modifiers.new("sub", "SUBSURF")
        sub.levels = 1
        sub.render_levels = 1
    b.merge_object(obj)
    bpy.data.objects.remove(obj)
    # Bracket: the shell sits on a steel arm bolted to the riser, so it never floats over the concrete.
    s = _sides(lod, 8, 5, 4)
    b.box((0, -0.16, 0.20), (0.06, 0.05, 0.40), DARK, tile=0.5)
    b.tube((0, -0.16, 0.40), (0, 0.10, 0.418), 0.018, DARK, sides=s)
    if lod == 0:
        b.box((0, -0.16, 0.01), (0.14, 0.10, 0.02), DARK, tile=0.5)
    return b


def _placeholder(mid):
    import bpy

    m = bpy.data.materials.new("kit." + mid)
    m["fe_material"] = mid
    return m


# ---- railings ---------------------------------------------------------------------------------------


def railing(lod=0, glass=False, length=2.0, height=1.1):
    """One bay of front/aisle railing; posts at x=0 only so bays chain without doubled posts."""
    b = MeshBuilder("railing_glass" if glass else "railing")
    s = _sides(lod, 10, 6, 4)
    b.tube((0, 0, 0), (0, 0, height), 0.024, "galvanized", sides=s)
    b.tube((0, 0, height), (length, 0, height), 0.024, "galvanized", sides=s, caps=False)
    if glass:
        b.box((length / 2, 0.0, height * 0.48), (length - 0.1, 0.012, height * 0.86), "glass", tile=2.0)
    else:
        b.tube((0, 0, height * 0.5), (length, 0, height * 0.5), 0.016, "galvanized", sides=s, caps=False)
        if lod == 0:
            b.box((0, 0, 0.005), (0.12, 0.12, 0.01), "galvanized", tile=0.5)
    return b


# ---- perimeter advertising --------------------------------------------------------------------------


# Perimeter LED cabinet, after stadium perimeter products: a 1600 x 900 mm screen at 10 mm pitch in a cabinet about
# 110 mm deep, a soft pad on top against player impact and a rear bracket that sets the lean.
CABINET_W = 1.6
SCREEN_H = 0.9
CABINET_RAIL = 0.03  # black bezel rail above and below the screen
CABINET_DEPTH = 0.11
BEZEL_DEPTH = 0.02
SCREEN_RECESS = 0.008  # behind the bezel front, and 12 mm proud of the body, so no two faces are coplanar
CABINET_LEAN_DEG = 10.0
CABINET_FOOT_Z = 0.02  # rubber feet lift the cabinet off wet grass

# Screen channels: the runtime picks the content stream per channel (0 perimeter, 1 tier fascia, 2 scoreboard).
CHANNEL_PERIMETER, CHANNEL_FASCIA, CHANNEL_SCOREBOARD = 0, 1, 2


def _bezel_screen(b, width, screen_h, rail, depth_back, channel, lod):
    """Body, top and bottom bezel rails and the recessed screen of a front-facing LED unit, built upright with the
    screen's bottom-left corner at the origin plane z = rail. Sides carry no rail: neighbouring units butt together
    and the joint is drawn filtered by the shader, a hairline geometry cannot hold without shimmering."""
    body_front = -BEZEL_DEPTH
    b.box((width / 2, (body_front - depth_back) / 2, (screen_h + 2 * rail) / 2),
          (width, depth_back + body_front, screen_h + 2 * rail), DARK, tile=1.0)
    railed = lod < 1
    if railed:
        # A millimetre inside the body's outline, or the two boxes weld into edges with four faces.
        for z in ((rail + 0.001) / 2, screen_h + 1.5 * rail - 0.0005):
            b.box((width / 2, body_front / 2, z), (width, BEZEL_DEPTH, rail - 0.001), DARK, tile=1.0)
    # Without rails the 8 mm recess is under a pixel and the dark body already reads as the bezel.
    y = -SCREEN_RECESS if railed else body_front + 0.004
    b.quad([(0, y, rail), (width, y, rail), (width, y, rail + screen_h), (0, y, rail + screen_h)],
           "led_screen", uv_rect=[(0, 0), (1, 0), (1, 1), (0, 1)])
    b.screens = [(width, screen_h, channel)]


def _fitting(b, lo, hi, material, buried, tile=0.5):
    """A box without the face that rests on what it is fixed to; `buried` is that face as (axis, 0 low or 1 high)."""
    faces = {(0, 0): (0, 4, 6, 2), (0, 1): (1, 3, 7, 5), (1, 0): (0, 1, 5, 4),
             (1, 1): (2, 6, 7, 3), (2, 0): (0, 2, 3, 1), (2, 1): (4, 5, 7, 6)}
    points = [tuple((hi if k >> axis & 1 else lo)[axis] for axis in range(3)) for k in range(8)]
    for face, corners in faces.items():
        if face not in buried:
            b.quad([points[k] for k in corners], material, tile=tile)


def adboard(lod=0):
    """One perimeter LED cabinet; the layout lays them end to end. Origin at the front-bottom-left, facing +Y."""
    import bmesh

    b = MeshBuilder("adboard")
    _bezel_screen(b, CABINET_W, SCREEN_H, CABINET_RAIL, CABINET_DEPTH, CHANNEL_PERIMETER, lod)
    top = SCREEN_H + 2 * CABINET_RAIL
    if lod == 0:
        # Rear service door and the cabinet's edge frame, what tells one cabinet from the next behind the run.
        y = -CABINET_DEPTH - 0.004
        # The door stands 4 mm proud of its gap, so the gap is one unbroken ring from any distance.
        for (x0, x1, z0, z1), material, out in (((0.0, 0.012, 0.01, top - 0.01), "shadow_gap", 0.0),
                                                ((0.5, 1.1, 0.2, 0.62), "shadow_gap", 0.0),
                                                ((0.514, 1.086, 0.214, 0.606), DARK, 0.004)):
            b.quad([(x1, y - out, z0), (x0, y - out, z0), (x0, y - out, z1), (x1, y - out, z1)], material)
        _fitting(b, (1.022, y - 0.018, 0.365), (1.046, y - 0.004, 0.455), "galvanized", {(1, 1)})
        # Compact service-door hinge knuckles along the left edge so the door reads as real hinged hardware.
        for zh in (0.28, 0.54):
            b.quad([(0.514, y - 0.010, zh - 0.018), (0.498, y - 0.010, zh - 0.018),
                    (0.498, y - 0.010, zh + 0.018), (0.514, y - 0.010, zh + 0.018)], "galvanized")
    if lod < 2:
        # Soft pad: a foam bolster wider than the cabinet so a sliding player meets foam, not the bezel edge.
        profile = rounded_rect_profile(0.13, 0.06, 0.025, 1 if lod == 0 else 0)
        b.sweep([(0.0, -CABINET_DEPTH / 2 + 0.005, top + 0.03), (CABINET_W, -CABINET_DEPTH / 2 + 0.005, top + 0.03)],
                profile, "rubber_floor", normal=(0, 0, 1), tile=0.5)
    # Positive about +X takes the top away from the pitch, so the screen faces the sky and the stands' cameras.
    lean = Matrix.Rotation(math.radians(CABINET_LEAN_DEG), 4, "X")
    bmesh.ops.transform(b.bm, matrix=Matrix.Translation((0, 0, CABINET_FOOT_Z)) @ lean, verts=b.bm.verts[:])
    if lod < 2:
        # Folding A-frame rear support bracket: angled square tube + horizontal lower tie-bar + upper mounting clevis.
        back = lean @ Vector((0, -CABINET_DEPTH, top * 0.85))
        back_low = lean @ Vector((0, -CABINET_DEPTH, 0.06))
        leg = rounded_rect_profile(0.04, 0.04, 0.004, 0)
        tie = rounded_rect_profile(0.032, 0.026, 0.003, 0)
        for x in (0.25, CABINET_W - 0.25):
            # Both ends are buried, in the case and in the foot, so the tube needs no caps.
            hip = Vector((x, back.y + 0.04, back.z + CABINET_FOOT_Z))
            foot = Vector((x, -0.6, 0.012))
            b.sweep([tuple(hip), tuple(foot)], leg, DARK, normal=(1, 0, 0), tile=0.5, caps=False)
            if lod == 0:
                # Horizontal lower A-frame tie-bar tying the rear foot firmly back to the cabinet base.
                b.sweep([(x, back_low.y + 0.02, 0.026), (x, -0.58, 0.024)], tie, DARK, normal=(0, 0, 1), tile=0.5, caps=False)
                # Upper mounting bracket clevis anchoring the angled strut to the rear panel (omit buried back & bottom faces -> exact 150 tris).
                _fitting(b, (x - 0.038, back.y - 0.042, back.z + CABINET_FOOT_Z - 0.055),
                         (x + 0.038, back.y + 0.015, back.z + CABINET_FOOT_Z + 0.045), DARK, {(1, 1), (2, 0), (2, 1)})
                _fitting(b, (x - 0.06, -0.7, 0.0), (x + 0.06, -0.5, 0.012), "rubber_floor", {(2, 0)})
    return b


def led_ribbon(lod=0, length=10.0, height=0.8):
    """Tier-front LED fascia on the balcony edge between tiers; content continues from module to module."""
    b = MeshBuilder("led_ribbon")
    rail = 0.025
    screen_h = height - 2 * rail
    # The far end and the back are against the next module and inside the concrete, so they go first.
    buried = {(1, 0)} if lod == 1 else {(1, 0), (0, 0), (0, 1)} if lod == 2 else set()
    _fitting(b, (0.0, -0.3, 0.0), (length, -BEZEL_DEPTH, height), DARK, buried)
    # Across the ground a rail is under a pixel and breaks into dashes against the screen, so the quad covers the
    # whole face and its v runs past the screen: the shader draws the bezel there, as dark as it is wide.
    y, over = -BEZEL_DEPTH + 0.004, rail / screen_h
    b.quad([(0, y, 0), (length, y, 0), (length, y, height), (0, y, height)], "led_screen",
           uv_rect=[(0, -over), (1, -over), (1, 1 + over), (0, 1 + over)])
    b.screens = [(length, screen_h, CHANNEL_FASCIA)]
    return b


def _lamp(b, centre, frame, lod, yoke_height=0.0):
    """One sports floodlight: housing, galvanized mounting yoke, bezel collar, cooling fins, and emissive lens (+Y)."""
    c = Vector(centre)
    # Each lens is also a runtime light: its position and aim go to kit.json as an emitter.
    if not hasattr(b, "emitters"):
        b.emitters = []
    aim = (frame @ Vector((0, 1, 0))).normalized()
    b.emitters.append({"position": [round(x, 4) for x in c + frame @ Vector((0, 0.17, 0))],
                       "direction": [round(x, 4) for x in aim]})
    b.box(tuple(c), (0.62, 0.30, 0.52), DARK, tile=0.5, rot=frame)
    # Metallic galvanized bezel hood collar around the front reflector lens so pods read clearly in daytime.
    if lod <= 1:
        b.box(tuple(c + frame @ Vector((0, 0.155, 0))), (0.64, 0.03, 0.54), "galvanized", tile=0.5, rot=frame)
    # Outward +Y winding: cross(+X, -Z) = +Y so lenses face the pitch instead of back-face culling into the box.
    lens = [Vector(p) for p in ((-0.28, 0.174, 0.23), (0.28, 0.174, 0.23), (0.28, 0.174, -0.23), (-0.28, 0.174, -0.23))]
    b.quad([tuple(c + frame @ p) for p in lens], "lamp_lens", uv_rect=[(0, 0), (1, 0), (1, 1), (0, 1)])
    if lod == 0:
        if yoke_height > 0.0:
            # Galvanized U-yoke arms tying the luminaire housing cleanly up into the gantry beam.
            for sx in (-0.33, 0.33):
                b.box((c.x + sx, c.y, c.z + yoke_height * 0.5), (0.04, 0.06, yoke_height), "galvanized", tile=0.5)
            b.box((c.x, c.y + 0.18, c.z + yoke_height), (0.70, 0.40, 0.045), "galvanized", tile=0.5)
        for k in range(5):
            x = -0.24 + k * 0.12
            b.box(tuple(c + frame @ Vector((x, -0.21, 0.0))), (0.02, 0.12, 0.44), DARK, tile=0.5, rot=frame)


def floodlight_tower(lod=0, height=42.0, cols=6, rows=4):
    """Corner lattice mast for clubs without a lit roof; the head tilts 28 degrees down towards the pitch."""
    b = MeshBuilder("floodlight_tower")
    base, top = 2.6, 1.1
    s = _sides(lod, 8, 5, 4)
    levels = int(height / (2.5 if lod == 0 else 5.0))

    def corner(k, z):
        w = base + (top - base) * z / height
        sx = (-1, 1, 1, -1)[k]
        sy = (-1, -1, 1, 1)[k]
        return Vector((sx * w / 2, sy * w / 2, z))

    for k in range(4):
        b.tube(tuple(corner(k, 0)), tuple(corner(k, height)), 0.09, "galvanized", sides=s)
    if lod < 2:
        for i in range(levels):
            z0 = height * i / levels
            z1 = height * (i + 1) / levels
            for k in range(4):
                n = (k + 1) % 4
                b.tube(tuple(corner(k, z1)), tuple(corner(n, z1)), 0.04, "galvanized", sides=max(4, s - 2), caps=False)
                a, c = (corner(k, z0), corner(n, z1)) if i % 2 == 0 else (corner(n, z0), corner(k, z1))
                b.tube(tuple(a), tuple(c), 0.035, "galvanized", sides=max(4, s - 2), caps=False)
    b.box((0, 0, 0.6), (base + 1.2, base + 1.2, 1.2), "concrete", tile=2.0)
    # Head frame: its own coordinate frame so lamps aim along the tilted +Y.
    tilt = Matrix.Rotation(math.radians(-28), 3, "X")
    head_c = Vector((0, 0.8, height + 2.2))
    w, h = cols * 0.8, rows * 0.7
    for (x0, z0, x1, z1) in ((-w / 2, -h / 2, w / 2, -h / 2), (-w / 2, h / 2, w / 2, h / 2),
                             (-w / 2, -h / 2, -w / 2, h / 2), (w / 2, -h / 2, w / 2, h / 2)):
        p0 = head_c + tilt @ Vector((x0, -0.3, z0))
        p1 = head_c + tilt @ Vector((x1, -0.3, z1))
        b.tube(tuple(p0), tuple(p1), 0.07, "galvanized", sides=s)
    for r in range(rows):
        for c in range(cols):
            local = Vector((-w / 2 + 0.4 + c * 0.8, 0.0, -h / 2 + 0.35 + r * 0.7))
            _lamp(b, tuple(head_c + tilt @ local), tilt, lod)
    if lod == 0:
        b.box(tuple(head_c + Vector((0, -1.4, -h / 2 - 0.6))), (w + 0.8, 1.6, 0.08), "galvanized", tile=1.0)
    return b


def roof_light_bar(lod=0, length=10.0, lamps=8):
    """Roof-edge lighting gantry for big stadiums: a catwalk with lamps aimed 35 degrees down."""
    b = MeshBuilder("roof_light_bar")
    s = _sides(lod, 8, 5, 4)
    b.tube((0, 0, 0), (length, 0, 0), 0.08, "galvanized", sides=s)
    b.tube((0, -0.8, 0), (length, -0.8, 0), 0.06, "galvanized", sides=s)
    # Grating is matt and dark from below; a solid galvanised plate mirrors the turf as a green stripe.
    b.box((length / 2, -0.4, -0.05), (length, 0.8, 0.04), DARK, tile=1.0)
    # StadiumLayout orients roof_light_bar so local -Y faces the pitch (+Y faces into the stand):
    # aim lamps 35 deg down towards the pitch (-Y) on the front gantry edge so lenses & bezels face the field.
    tilt = Matrix.Rotation(math.radians(180), 3, "Z") @ Matrix.Rotation(math.radians(-35), 3, "X")
    for i in range(lamps):
        _lamp(b, (length * (i + 0.5) / lamps, -0.35, -0.35), tilt, lod, yoke_height=0.35)
    return b


# ---- roof -----------------------------------------------------------------------------------------


def roof_truss(lod=0, span=30.0, root_depth=4.0, tip_depth=1.2):
    """Cantilever Warren truss from the back of the stand (y=0) towards the pitch (+Y); top chord at z=0."""
    b = MeshBuilder(f"roof_truss_{int(span)}")
    s = _sides(lod, 10, 6, 4)
    panels = max(4, int(span / (2.5 if lod == 0 else 5.0)))

    def top(t):
        return Vector((0, span * t, 0.02 * span * t))

    def bottom(t):
        d = root_depth + (tip_depth - root_depth) * t
        return Vector((0, span * t, -d))

    b.tube(tuple(top(0)), tuple(top(1)), 0.22, CLUB, sides=s)
    b.tube(tuple(bottom(0)), tuple(bottom(1)), 0.18, CLUB, sides=s)
    for i in range(panels + 1):
        t = i / panels
        b.tube(tuple(top(t)), tuple(bottom(t)), 0.08, WHITE, sides=max(4, s - 2), caps=False)
        if i < panels:
            t1 = (i + 1) / panels
            a, c = (top(t), bottom(t1)) if i % 2 == 0 else (bottom(t), top(t1))
            b.tube(tuple(a), tuple(c), 0.09, WHITE, sides=max(4, s - 2), caps=False)
    # Back-stay mast: the cantilever is held by a tie from a mast above the stand's back wall.
    mast_top = Vector((0, 0.0, 9.0))
    b.tube((0, 0, -root_depth), tuple(mast_top), 0.3, CLUB, sides=s)
    b.tube(tuple(mast_top), tuple(top(0.55)), 0.06, "galvanized", sides=max(4, s - 2), caps=False)
    b.tube(tuple(mast_top), (0, -8.0, -root_depth - 6.0), 0.06, "galvanized", sides=max(4, s - 2), caps=False)
    return b


# ---- pitch furniture ------------------------------------------------------------------------------


GOAL_W, GOAL_H = 7.32, 2.44
# As thick as the painted line is wide (Law 1), so the foot covers the line edge to edge.
GOAL_FACE, GOAL_DEPTH = 0.12, 0.12
# The match engine stops the ball on a box this deep, so the net must be that box or shots pass through what is drawn.
GOAL_NET_DEPTH = 2.0
GOAL_NET_TOP = GOAL_H + 0.03
GOAL_NET_LOW = 0.045
# How far the top rear line hangs at its middle between the two poles.
GOAL_LINE_SAG = 0.07
GOAL_POLE = (GOAL_W / 2 + 0.80, -GOAL_NET_DEPTH - 1.35)
GOAL_POLE_HEIGHT = 2.95
GOAL_POLE_R = 0.038
GOAL_CORD_R = 0.006
GOAL_RAIL_R = 0.025
# How far the free edges give between their fixed ends: the roof's sides sink, the rear corners bow towards the bar.
GOAL_EDGE_SAG = 0.08
GOAL_CORNER_BOW = 0.07


def _goal_xc():
    return GOAL_W / 2 + GOAL_FACE / 2


# The net is clipped to the middle of each post's back, not to the edge of the opening.
GOAL_NET_HALF = GOAL_W / 2 + GOAL_FACE / 2


def _rear_line_z(x):
    """Height of the cord that carries the net's top rear edge, tensioned between its two corners."""
    return GOAL_NET_TOP - GOAL_LINE_SAG * (1.0 - (x / GOAL_NET_HALF) ** 2)


def goal(lod=0):
    """Stadium goal, 7.32 x 2.44 m inside. Origin at the goal-line centre, net behind (-Y).

    Posts and crossbar are one mitred member of 120 mm round section, socketed into the ground. Two
    free-standing poles behind the goal pull the net's rear corners out with long cords, and a low white tube holds
    the hem down, so nothing but net stands between the bar and the ground. goal_net() hangs from the same lines.
    """
    b = MeshBuilder("goal")
    xc, zc = _goal_xc(), GOAL_H + GOAL_FACE / 2
    b.sweep([(-xc, 0, -0.03), (-xc, 0, zc), (xc, 0, zc), (xc, 0, -0.03)],
            ellipse_profile(GOAL_FACE, GOAL_DEPTH, (32, 16, 8)[lod]), WHITE, normal=(0, 1, 0))
    px, py = GOAL_POLE
    for s in (-1, 1):
        b.tube((s * px, py, -0.03), (s * px, py, GOAL_POLE_HEIGHT), GOAL_POLE_R, DARK, sides=(16, 8, 5)[lod])
    b.sweep([(-GOAL_NET_HALF, -GOAL_DEPTH / 2, GOAL_RAIL_R), (-GOAL_NET_HALF, -GOAL_NET_DEPTH, GOAL_RAIL_R),
             (GOAL_NET_HALF, -GOAL_NET_DEPTH, GOAL_RAIL_R), (GOAL_NET_HALF, -GOAL_DEPTH / 2, GOAL_RAIL_R)],
            ellipse_profile(2 * GOAL_RAIL_R, 2 * GOAL_RAIL_R, (12, 6, 4)[lod]), WHITE,
            bend_radius=0.10 if lod == 0 else 0.0, bend_segments=5)
    if lod == 2:
        return b
    cord_sides = (6, 4)[lod]
    corner = GOAL_NET_HALF
    # Top rear cord, in short chords so its sag is a curve.
    chords = (16, 8)[lod]
    xs = [corner * (2 * k / chords - 1) for k in range(chords + 1)]
    b.sweep([(x, -GOAL_NET_DEPTH, _rear_line_z(x)) for x in xs], ellipse_profile(2 * GOAL_CORD_R, 2 * GOAL_CORD_R, cord_sides),
            WHITE)
    for s in (-1, 1):
        rear = (s * corner, -GOAL_NET_DEPTH, GOAL_NET_TOP)
        pole = (s * (px - GOAL_POLE_R), py + GOAL_POLE_R, GOAL_POLE_HEIGHT - 0.10)
        b.tube(rear, pole, GOAL_CORD_R, WHITE, sides=cord_sides, caps=False)
    if lod == 0:
        # Net channel let into the back of the frame, where the clips slide.
        channel = rounded_rect_profile(0.018, 0.010, 0.002, 0)
        ch_y = -GOAL_DEPTH / 2 - 0.003
        b.sweep([(-xc, ch_y, 0.06), (-xc, ch_y, zc - 0.02), (xc, ch_y, zc - 0.02), (xc, ch_y, 0.06)], channel, DARK,
                normal=(0, 1, 0))
        # Lock clip hooks strictly to 240 mm multiples (every 2nd 120 mm net mesh intersection) starting at GOAL_NET_LOW.
        for x in (-xc, xc):
            for k in range(1, 10):
                b.box((x, ch_y - 0.008, GOAL_NET_LOW + 0.24 * k), (0.014, 0.018, 0.020), DARK)
        for k in range(-15, 16, 2):
            b.box((k * 0.24, ch_y - 0.008, zc - 0.015), (0.020, 0.018, 0.014), DARK)
        for s in (-1, 1):
            # Exact elliptical 45-degree mitred weld seam bead hugging the 360-degree post-crossbar intersection:
            # strictly convex positive bead (+0.0002..+0.0020) so it never cuts inside the cylinder or forms a V-pinch.
            wr = GOAL_FACE / 2
            n_w = 24
            mat_w = b._mat_index(WHITE)
            w_norm = Vector((-s, 0.0, 1.0)).normalized()
            w_rings = []
            for d_off, r_off in ((-0.0055, 0.0002), (0.0, 0.0020), (0.0055, 0.0002)):
                rr = wr + r_off
                ring = []
                for i in range(n_w):
                    ang = 2.0 * math.pi * i / n_w
                    pt = Vector((s * xc + s * rr * math.cos(ang), rr * math.sin(ang), zc + rr * math.cos(ang))) + w_norm * d_off
                    ring.append(b.bm.verts.new(pt))
                w_rings.append(ring)
            for rk in range(len(w_rings) - 1):
                for i in range(n_w):
                    j = (i + 1) % n_w
                    f = b.bm.faces.new((w_rings[rk][i], w_rings[rk][j], w_rings[rk + 1][j], w_rings[rk + 1][i]))
                    f.material_index = mat_w
                    f.smooth = True
            # Visible welded ground-rail sleeve collar & hinge bracket where the 50 mm rail joins each post foot.
            b.tube((s * GOAL_NET_HALF, -GOAL_DEPTH / 2 + 0.006, GOAL_RAIL_R),
                   (s * GOAL_NET_HALF, -GOAL_DEPTH / 2 - 0.056, GOAL_RAIL_R),
                   GOAL_RAIL_R + 0.011, WHITE, sides=14, caps=True)
            b.tube((s * GOAL_NET_HALF, -GOAL_DEPTH / 2 - 0.052, GOAL_RAIL_R),
                   (s * GOAL_NET_HALF, -GOAL_DEPTH / 2 - 0.064, GOAL_RAIL_R),
                   GOAL_RAIL_R + 0.005, DARK, sides=12, caps=True)
            # Net hem attachment clips locked to exact 120 mm net cord intersections along each side ground rail.
            net_front = -GOAL_DEPTH / 2 - 0.005
            for k_clip in (3, 8, 13):
                ry = net_front - 0.12 * k_clip
                b.box((s * GOAL_NET_HALF, ry, GOAL_RAIL_R + 0.016), (0.030, 0.018, 0.022), DARK)
            # Ground sockets end level with the turf, with a crisp chamfered dark steel socket cup round the foot.
            b.sweep([(s * xc, 0, -0.03), (s * xc, 0, 0.009)], ellipse_profile(GOAL_FACE + 0.018, GOAL_DEPTH + 0.018, 24),
                    DARK, normal=(0, 1, 0))
            b.tube((s * px, py, -0.03), (s * px, py, 0.016), GOAL_POLE_R + 0.018, DARK, sides=16)
            # Domed cap, clamp band, tension-cord eyelet ring, and hand-height cleat on each free-standing net pole.
            b.tube((s * px, py, GOAL_POLE_HEIGHT), (s * px, py, GOAL_POLE_HEIGHT + 0.018), GOAL_POLE_R * 0.72, DARK, sides=16)
            b.tube((s * px, py, GOAL_POLE_HEIGHT - 0.128), (s * px, py, GOAL_POLE_HEIGHT - 0.072), GOAL_POLE_R + 0.008,
                   DARK, sides=16)
            # Protruding forged eyelet lug where the white top tension cord hooks onto the pole clamp.
            b.tube((s * (px - GOAL_POLE_R - 0.002), py + GOAL_POLE_R * 0.4, GOAL_POLE_HEIGHT - 0.10),
                   (s * (px - GOAL_POLE_R - 0.026), py + GOAL_POLE_R + 0.014, GOAL_POLE_HEIGHT - 0.10),
                   0.011, DARK, sides=10, caps=True)
            b.box((s * (px - GOAL_POLE_R - 0.012), py, 1.25), (0.024, 0.022, 0.12), DARK)
            b.tube((s * (px - GOAL_POLE_R - 0.004), py + 0.012, 1.25), (s * (px - GOAL_POLE_R - 0.004), py + 0.012, GOAL_POLE_HEIGHT - 0.10),
                   GOAL_CORD_R * 0.8, WHITE, sides=5, caps=False)
    return b


def _net_panel(b, corner, du, dv, nu, nv, sag, uv_size):
    """A net panel spanned by du, dv from corner, displaced by sag(u, v) -> vector; UVs snap cleanly to whole 120 mm
    cells (centered on border cords at 0.125 + 0.25*k) so perimeter ropes never sprout dangling cut-wire stubs."""
    corner, du, dv = Vector(corner), Vector(du), Vector(dv)
    cell_uv = 0.12 / uv_size  # 0.25 UV units per 120 mm net square
    u_cells = max(1, round(du.length / 0.12))
    v_cells = max(1, round(dv.length / 0.12))
    u_span = u_cells * cell_uv
    v_span = v_cells * cell_uv
    uv_off = 0.5 * cell_uv  # places a knot/cord squarely on u=0, u=1, v=0, v=1 borders
    rows = []
    for j in range(nv + 1):
        v = j / nv
        row = []
        for i in range(nu + 1):
            u = i / nu
            p = corner + du * u + dv * v + sag(u, v)
            row.append((b.bm.verts.new(p), (uv_off + u * u_span, uv_off + v * v_span)))
        rows.append(row)
    idx = b._mat_index("net")
    for j in range(nv):
        for i in range(nu):
            quad = (rows[j][i], rows[j][i + 1], rows[j + 1][i + 1], rows[j + 1][i])
            f = b.bm.faces.new([q[0] for q in quad])
            f.material_index = idx
            f.smooth = True
            for loop, (_v, uv) in zip(f.loops, quad):
                loop[b.uv].uv = uv


def goal_net(lod=0):
    """The net as hung on a stadium goal: a box with a slack roof, a back that bellies out and pools at the hem.

    This is the rest shape the runtime cloth returns to, so a flat taut grid here would read as a fence in play.
    """
    b = MeshBuilder("goal_net")
    tile = 0.48
    xi = GOAL_NET_HALF
    step = (0.12, 0.3, 0.6)[lod]
    top, low = GOAL_NET_TOP, GOAL_NET_LOW
    # Pull front edge cleanly into the rear dark clip channel behind the posts/crossbar (no corner air gap).
    front = -GOAL_DEPTH / 2 - 0.005
    depth = -GOAL_NET_DEPTH - front
    height = top - low
    # Panels that share an edge share its divisions, so the runtime welds them into one cloth.
    across, along, up = (max(2, round(length / step)) for length in (2 * xi, -depth, height))
    bell = lambda t: math.sin(math.pi * t)
    line_drop = lambda u: _rear_line_z(xi * (2 * u - 1)) - top

    def ripple(u, v, seed):
        # Hand-hung nets are never uniform: low, fixed ripples keep the cords from reading as a welded grid.
        return 0.012 * bell(u) * bell(v) * (math.sin(7.3 * u + 2.1 * v + seed) + 0.6 * math.sin(3.1 * v - 4.7 * u + 2 * seed))

    def roof_sag(u, v):
        # Gently soften rear top corners inward slightly so vertical seams drape smoothly into the tension cords.
        corner_soft = -0.025 * (v ** 3) * (abs(2 * u - 1) ** 5)
        return Vector((corner_soft * (1 if u > 0.5 else -1), 0,
                       line_drop(u) * v - (GOAL_EDGE_SAG + 0.05 * bell(u) ** 0.7) * bell(v) + ripple(u, v, 0.4)))

    _net_panel(b, (-xi, front, top), (2 * xi, 0, 0), (0, depth, 0), across, along, roof_sag, tile)

    def back_sag(u, v):
        # The cloth is cut longer than the drop: its weight gathers low down and pushes the back outwards.
        # Bottom rear corners fillet smoothly onto the 0.10 m bend radius of the ground rail (zero corner air gap).
        w = bell(u) ** 0.5 * math.sin(math.pi * v ** 0.75) ** 0.9
        bow = GOAL_CORNER_BOW * bell(v) * abs(2 * u - 1) ** 6
        edge_factor = abs(2 * u - 1) ** 14
        rail_fillet_y = 0.068 * (1.0 - v) ** 3 * edge_factor
        corner_soft_x = -(0.025 * (v ** 3) * (abs(2 * u - 1) ** 5) + 0.042 * (1.0 - v) ** 3 * edge_factor) * (1 if u > 0.5 else -1)
        return Vector((corner_soft_x, bow + rail_fillet_y - 0.13 * w + ripple(u, v, 1.3), line_drop(u) * v - 0.05 * w))

    _net_panel(b, (-xi, -GOAL_NET_DEPTH, low), (2 * xi, 0, 0), (0, 0, height), across, up, back_sag, tile)
    for s in (-1, 1):
        def side_sag(u, v, s=s):
            rail_fillet_y = 0.068 * (1.0 - v) ** 3 * (u ** 10)
            # Depth exponent u**3 matches roof_sag(0|1, v) = v**3 along the top-side seam to machine precision.
            corner_soft_x = -(0.025 * (v ** 3) * (u ** 3) + 0.042 * (1.0 - v) ** 3 * (u ** 10)) * s
            return Vector((s * (0.06 * bell(u) * bell(v ** 0.8) + ripple(u, v, 2.2 + s)) + corner_soft_x,
                           GOAL_CORNER_BOW * bell(v) * u ** 3 + rail_fillet_y, -GOAL_EDGE_SAG * bell(u) * v ** 2))

        _net_panel(b, (s * xi, front, low), (0, depth, 0), (0, 0, height), along, up, side_sag, tile)
    return b


# Corner flag (Law 1: at least 1.5 m, no point): a flexible post in a turf spring-socket, a rounded rubber cap, and a
# 45 by 35 cm woven cloth held on the post by a sleeve. The runtime bends the post and waves the cloth.
FLAG_HEIGHT = 1.55
FLAG_POST_RADIUS = 0.015
FLAG_CLOTH = (0.45, 0.35)
# Cloth grid per LOD: fine enough near for two travelling waves across its length while keeping LOD0 < 700 tris.
FLAG_GRID = ((14, 8), (5, 3), (2, 1))
FLAG_POST_RINGS = (5, 2, 1)


def _lathe(b, profile, material, sides=16, cap_top=False):
    """Smooth revolved surface around the Z axis from [(z, r), ...]."""
    mat = b._mat_index(material)
    rings = []
    for z, r in profile:
        ring = [b.bm.verts.new((r * math.cos(2.0 * math.pi * i / sides),
                                r * math.sin(2.0 * math.pi * i / sides), z)) for i in range(sides)]
        rings.append(ring)
    for k in range(len(rings) - 1):
        r0, r1 = rings[k], rings[k + 1]
        for i in range(sides):
            j = (i + 1) % sides
            f = b.bm.faces.new((r0[i], r0[j], r1[j], r1[i]))
            f.material_index = mat
            f.smooth = True
    if cap_top:
        top = rings[-1]
        center = b.bm.verts.new((0.0, 0.0, profile[-1][0] + 0.002))
        for i in range(sides):
            j = (i + 1) % sides
            f = b.bm.faces.new((top[i], top[j], center))
            f.material_index = mat
            f.smooth = True


def corner_flag(lod=0):
    b = MeshBuilder("corner_flag")
    sides = _sides(lod, 12, 6, 4)
    length, drop = FLAG_CLOTH
    # Low-profile 20-sided flush turf socket flange with smooth bevel lip gripping the pole (zero stair-steps or faceting).
    if lod == 0:
        _lathe(b, [
            (-0.012, 0.0265),
            (0.004, 0.0258),
            (0.012, 0.0225),
            (0.017, 0.0172),
            (0.014, FLAG_POST_RADIUS + 0.0005),
        ], "flag_socket", sides=20)
    else:
        b.tube((0, 0, -0.01), (0, 0, 0.018), 0.024, "flag_socket", sides=sides)
    # Stacked rings, so the runtime bend curves the post instead of tilting a rigid rod.
    rings = FLAG_POST_RINGS[lod]
    base_z = 0.014 if lod == 0 else 0.018
    for k in range(rings):
        z0 = base_z + (FLAG_HEIGHT - base_z) * k / rings
        z1 = base_z + (FLAG_HEIGHT - base_z) * (k + 1) / rings
        b.tube((0, 0, z0), (0, 0, z1), FLAG_POST_RADIUS, "flag_post", sides=sides, caps=lod > 0 and k == rings - 1)
    if lod == 0:
        # Clean blunt rounded rubber safety cap (wider than sleeve, Law 1 non-pointed top).
        _lathe(b, [
            (FLAG_HEIGHT - 0.002, FLAG_POST_RADIUS + 0.0045),
            (FLAG_HEIGHT + 0.004, 0.0222),
            (FLAG_HEIGHT + 0.018, 0.0218),
            (FLAG_HEIGHT + 0.027, 0.0168),
            (FLAG_HEIGHT + 0.031, 0.0085),
        ], "flag_cap", sides=14, cap_top=True)
        # Sewn cloth pole sleeve with clean tucked top and bottom hem collars hugging the post.
        _lathe(b, [
            (FLAG_HEIGHT - drop - 0.003, FLAG_POST_RADIUS + 0.0008),
            (FLAG_HEIGHT - drop + 0.003, FLAG_POST_RADIUS + 0.0042),
            (FLAG_HEIGHT - 0.002, FLAG_POST_RADIUS + 0.0042),
        ], "flag_sleeve", sides=12)
    elif lod == 1:
        b.tube((0, 0, FLAG_HEIGHT), (0, 0, FLAG_HEIGHT + 0.03), 0.021, "flag_cap", sides=sides)
        b.tube((0, 0, FLAG_HEIGHT - drop), (0, 0, FLAG_HEIGHT), FLAG_POST_RADIUS + 0.004, "flag_sleeve", sides=sides,
               caps=False)
    nu, nv = FLAG_GRID[lod]
    b.grid((0, FLAG_POST_RADIUS + 0.0035, FLAG_HEIGHT), (0.0, length, 0.0), (0, 0, -drop), nu, nv, "flag_cloth")
    return b


# Dugout bucket, from the rolled thigh lip to the rounded sport headrest: y, z, raised side bolster, half-width factor,
# corner rounding fall, cushion padding depth. Smoothly contoured so seats never look hexagonal or paper-thin.
DUGOUT_SHELL = (
    (0.255, 0.405, 0.00, 0.92, 0.014, 1.15),
    (0.220, 0.445, 0.02, 0.98, 0.006, 1.25),
    (0.145, 0.448, 0.04, 1.00, 0.000, 1.15),
    (-0.085, 0.432, 0.065, 1.00, 0.000, 1.05),
    (-0.168, 0.525, 0.092, 0.97, 0.000, 1.05),
    (-0.218, 0.865, 0.072, 0.94, 0.018, 1.05),
    (-0.192, 1.005, 0.030, 0.84, 0.025, 1.90),
    (-0.205, 1.110, 0.014, 0.74, 0.042, 1.85),
    (-0.232, 1.168, 0.004, 0.58, 0.055, 1.45),
)
DUGOUT_PAD = 0.048


def _bucket(b, x, y, half, lod):
    """One moulded sport-bucket shell: rolled thigh bolster, sculpted side bolsters, smoothly rounded club headrest."""
    import bmesh

    # 7 cross-stations on LOD0 round the headrest arch & seat bolsters smoothly without boxy polygonal chords.
    stations = ((-1.0, -0.84, -0.52, 0.0, 0.52, 0.84, 1.0), (-1.0, -0.6, 0.6, 1.0), (-1.0, 1.0))[lod]
    section = tuple(DUGOUT_SHELL[k] for k in (0, 1, 3, 4, 5, 6, 7, 8)) if lod == 0 else tuple(DUGOUT_SHELL[k] for k in (0, 3, 4, 6, 8))
    body = b._mat_index("seat_plastic:charcoal")
    roll = b._mat_index("seat_plastic:club")

    def surface(inset):
        rows = []
        for py, pz, curl, width, fall, pad in section:
            # The far level merges the row into one strip, which must not inherit one seat's taper.
            width = width if lod < 2 else 1.0
            upright = min(max((pz - 0.43) / 0.2, 0.0), 1.0)
            row = []
            for t in stations:
                # Smooth cosine arch across the upper headrest & bolster curve so there is zero flat middle panel.
                bend = t * t if lod < 2 else 0.0
                crown_lift = (0.012 * (1.0 - t * t)) if (lod == 0 and pz > 0.95) else 0.0
                lift, depth = curl * bend, inset * pad
                row.append(b.bm.verts.new((x + t * half * width,
                                           y + py + lift * upright - depth * (0.3 + 0.7 * upright),
                                           pz + lift * (1.0 - upright) + crown_lift - fall * bend - depth * (1.0 - 0.7 * upright))))
            rows.append(row)
        return rows

    def face(verts, material):
        f = b.bm.faces.new(verts)
        f.material_index = material
        f.smooth = True
        for loop in f.loops:
            loop[b.uv].uv = (loop.vert.co.x / 0.5, (loop.vert.co.z - loop.vert.co.y) / 0.5)
        return f

    faces = []
    front = surface(0.0)
    for j in range(len(front) - 1):
        # Match the exact ~80% charcoal / ~20% club headrest split across LOD0, LOD1, and LOD2 (zero LOD color pop!).
        is_head_roll = (j >= len(front) - 3) if lod == 0 else (j == len(front) - 2)
        material = roll if is_head_roll else body
        for i in range(len(stations) - 1):
            faces.append(face((front[j][i], front[j][i + 1], front[j + 1][i + 1], front[j + 1][i]), material))
    if lod == 0:
        # Clean closed rear backing shell using only outer-edge columns so hidden back quads stay light & manifold.
        back_stations = (-1.0, 1.0)
        back = []
        for py, pz, curl, width, fall, pad in section:
            upright = min(max((pz - 0.43) / 0.2, 0.0), 1.0)
            row = []
            for t in back_stations:
                lift, depth = curl, DUGOUT_PAD * pad
                row.append(b.bm.verts.new((x + t * half * width,
                                           y + py + lift * upright - depth * (0.3 + 0.7 * upright),
                                           pz + lift * (1.0 - upright) - fall - depth * (1.0 - 0.7 * upright))))
            back.append(row)
        for j in range(len(back) - 1):
            faces.append(face((back[j][1], back[j][0], back[j + 1][0], back[j + 1][1]), body))
            faces.append(face((front[j][0], back[j][0], back[j + 1][0], front[j + 1][0]), body))
            faces.append(face((back[j][1], front[j][len(stations) - 1], front[j + 1][len(stations) - 1], back[j + 1][1]), body))
        # Close top head-roll cap and bottom front-lip cap cleanly and watertight across 7 stations.
        b_top_l, b_top_r = back[-1][0], back[-1][1]
        b_bot_l, b_bot_r = back[0][0], back[0][1]
        mid_i = len(stations) // 2
        for i in range(len(stations) - 1):
            if i < mid_i - 1:
                faces.append(face((front[-1][i], front[-1][i + 1], b_top_l), body))
                faces.append(face((front[0][i + 1], front[0][i], b_bot_l), body))
            elif i == mid_i - 1:
                faces.append(face((front[-1][i], front[-1][i + 1], b_top_r, b_top_l), body))
                faces.append(face((front[0][i + 1], front[0][i], b_bot_l, b_bot_r), body))
            else:
                faces.append(face((front[-1][i], front[-1][i + 1], b_top_r), body))
                faces.append(face((front[0][i + 1], front[0][i], b_bot_r), body))
    bmesh.ops.recalc_face_normals(b.bm, faces=faces)


def dugout(lod=0, length=7.0, seats=12):
    """Team shelter, open to the pitch (+Y): framed rear wall bending over into the canopy, bucket seats on a beam."""
    b = MeshBuilder("dugout")
    back, front, eaves, crown = -1.7, 0.1, 1.45, 2.25
    # Concrete plinth curb + inset non-slip dark rubber walkway decking at EVERY LOD (eliminates LOD2 white floor pop!).
    b.box((length / 2, -0.9, 0.05), (length + 0.2, 2.0, 0.1), "concrete", tile=2.0)
    b.quad([(0.06, -1.76, 0.102), (length - 0.06, -1.76, 0.102),
            (length - 0.06, -0.04, 0.102), (0.06, -0.04, 0.102)], "rubber_floor", tile=0.75)
    segs = (10, 6, 4)[lod]
    # Upright behind the seats, level over the touchline side: smooth 10-segment curve eliminates canopy kinks.
    section = [(back, 0.1)]
    for i in range(segs + 1):
        a = math.pi * 0.5 * i / segs
        section.append((back + (front - back) * (1 - math.cos(a)), eaves + (crown - eaves) * math.sin(a)))
    for (y0, z0), (y1, z1) in zip(section, section[1:]):
        b.quad([(0, y0, z0), (length, y0, z0), (length, y1, z1), (0, y1, z1)], "polycarbonate", double=True, tile=1.0)
    # The middle arches may disappear far away, but never move between levels.
    frames = (4, 4, 2)[lod]
    member = rounded_rect_profile(0.06, 0.07, 0.008, 0)
    for i in range(frames):
        x = length * i / (frames - 1)
        # Arches terminate cleanly inside the flush front fascia drip rail.
        b.sweep([(x, min(y, front - 0.01), z) for y, z in section], member, DARK, normal=(1, 0, 0), tile=0.5)
    # Side screens stop short of the front so players can step out sideways past them.
    screen_front = -0.62
    edge = [(y, z) for y, z in section if y < screen_front]
    (y0, z0), (y1, z1) = next(pair for pair in zip(section, section[1:]) if pair[1][0] >= screen_front)
    screen_top = z0 + (z1 - z0) * (screen_front - y0) / (y1 - y0)
    edge += [(screen_front, screen_top), (screen_front, 0.1)]
    for x in (0.0, length):
        b.quad([(x, y, z) for y, z in edge], "polycarbonate", double=True, tile=1.0)
    # The kick panel hides ankles and cables; top horizontal transom rail frames the rear polycarbonate glazing cleanly.
    b.box((length / 2, back + 0.045, 0.33), (length - 0.02, 0.03, 0.44), DARK, tile=0.5)
    if lod < 2:
        _fitting(b, (0.03, back + 0.01, 0.535), (length - 0.03, back + 0.07, 0.575), DARK, {(0, 0), (0, 1)})
    # Sleek front canopy drip fascia flush with outer end frames (no overhanging plank, present at EVERY LOD so glass
    # never floats without a structural edge member).
    b.box((length / 2, front - 0.01, crown - 0.002), (length + 0.06, 0.045, 0.072), DARK, tile=0.5)
    # Front vertical side-screen posts present at EVERY LOD so polycarbonate side edges never float unframed.
    for side in (0.0, length):
        b.box((side, screen_front, (0.095 + screen_top) / 2), (0.05, 0.05, screen_top - 0.095), DARK, tile=0.5)
    if lod < 2:
        # Elevated tubular steel foot rail terminating cleanly INTO the two outer pedestal risers (zero overhanging ends!).
        b.tube((0.39, -0.68, 0.195), (length - 0.39, -0.68, 0.195), 0.022, DARK, sides=8 if lod == 0 else 6, caps=False)
    if lod == 0:
        for side in (0.0, length):
            # Side-screen bottom glazing channel + flush concrete-curb anchor plate (cleanly inside curb, never straddling).
            _fitting(b, (side - 0.0275, back, 0.10), (side + 0.0275, screen_front, 0.125), DARK, {(2, 0)})
            _fitting(b, (side - 0.048, screen_front - 0.048, 0.10), (side + 0.048, screen_front + 0.048, 0.116), DARK, {(2, 0)})
        # Mid-canopy longitudinal steel glazing purlin tying all 4 curved arches structurally (flush with outer frames).
        mid_y, mid_z = section[len(section) // 2]
        _fitting(b, (0.03, mid_y - 0.020, mid_z - 0.020), (length - 0.03, mid_y + 0.020, mid_z + 0.020), DARK, {(0, 0), (0, 1)})
        # Bolted steel anchor base plates under all 4 rear frame uprights.
        for i in range(frames):
            x = length * i / (frames - 1)
            _fitting(b, (x - 0.055, back - 0.055, 0.10), (x + 0.055, back + 0.055, 0.116), DARK, {(2, 0)})
    b.box((length / 2, -1.2, 0.38), (length - 0.3, 0.12, 0.08), DARK, tile=0.5)
    if lod < 2:
        for i in range(4):
            x = 0.4 + (length - 0.8) * i / 3
            b.box((x, -1.2, 0.22), (0.08, 0.16, 0.25), DARK, tile=0.5)
            if lod == 0:
                # Angled riser bracket + saddle clamp connecting each pedestal cleanly to the tubular foot rail.
                b.sweep([(x, -1.14, 0.14), (x, -0.68, 0.175)], rounded_rect_profile(0.036, 0.026, 0.003, 0),
                        DARK, normal=(1, 0, 0), tile=0.5, caps=False)
                _fitting(b, (x - 0.07, -1.30, 0.10), (x + 0.07, -1.10, 0.116), DARK, {(2, 0)})
    count = 1 if lod == 2 else seats
    pitch = (length - 0.2) / count
    for i in range(count):
        sx = 0.1 + pitch * (i + 0.5)
        if lod == 0:
            # Dedicated compact steel under-seat mounting bracket connecting each bucket pan onto the beam.
            _fitting(b, (sx - 0.035, -1.26, 0.398), (sx + 0.035, -1.06, 0.433), DARK, {(2, 0), (2, 1)})
        _bucket(b, sx, -1.2, (pitch - 0.07) / 2, lod)
    return b


def tunnel(lod=0, length=8.0):
    """Telescopic players' tunnel: steel hoops under a polycarbonate skin, open towards the pitch (+Y)."""
    b = MeshBuilder("tunnel")
    hoops = 6 if lod == 0 else 3
    segs = 12 if lod == 0 else 5
    width, height = 3.0, 2.6
    arc = [(math.cos(math.pi * i / segs) * width / 2, height - 0.6 + math.sin(math.pi * i / segs) * 0.6) for i in range(segs + 1)]
    profile = [(width / 2, 0.0)] + arc + [(-width / 2, 0.0)]
    for k in range(len(profile) - 1):
        (x0, z0), (x1, z1) = profile[k], profile[k + 1]
        b.quad([(x0, 0, z0), (x0, length, z0), (x1, length, z1), (x1, 0, z1)], "polycarbonate", double=True, tile=1.0)
    for i in range(hoops + 1):
        y = length * i / hoops
        for k in range(len(profile) - 1):
            (x0, z0), (x1, z1) = profile[k], profile[k + 1]
            b.tube((x0, y, z0), (x1, y, z1), 0.04, CLUB, sides=_sides(lod, 6, 4, 4), caps=False)
    b.box((0, length / 2, 0.01), (width, length, 0.02), "rubber_floor", tile=1.0)
    return b


def camera_gantry(lod=0):
    b = MeshBuilder("camera_gantry")
    b.box((0, 0, 0), (4.0, 2.2, 0.12), "galvanized", tile=1.0)
    for x in (-2.0, 2.0):
        b.tube((x, -1.1, 0), (x, -1.1, -3.0), 0.06, "galvanized", sides=_sides(lod, 6, 4, 4))
    for x in (-2.0, 0.0):
        r = railing(lod, length=2.0)
        _graft(b, r, Matrix.Translation((x, 1.1, 0.06)))
    for x in (-1.0, 0.8):
        b.box((x, 0.3, 0.85), (0.45, 0.7, 0.4), DARK, tile=0.5)
        b.tube((x, 0.3, 0.06), (x, 0.3, 0.65), 0.04, DARK, sides=_sides(lod, 6, 4, 4))
    return b


def scoreboard(lod=0, width=16.0, height=7.0):
    b = MeshBuilder("scoreboard")
    frame = 0.3
    screen_h = height - 0.6
    # Cabinet extends y = -1.175..-0.025 so rear galvanized ribs at y = -1.20..-1.175 sit cleanly proud (zero z-fighting).
    b.box((0, -0.60, height / 2), (width + 2 * frame, 1.15, height + 0.6), DARK, tile=1.0)
    z0, z1 = 0.3, 0.3 + screen_h
    # The side bars stop a millimetre short of the outline, or their corners weld to the top and bottom bars'.
    side = frame - 0.001
    for (cx, cz, sx, sz) in ((0, z0 - frame / 2, width + 2 * frame, frame), (0, z1 + frame / 2, width + 2 * frame, frame),
                             (-width / 2 - side / 2, (z0 + z1) / 2, side, screen_h),
                             (width / 2 + side / 2, (z0 + z1) / 2, side, screen_h)):
        if lod == 0:
            b.box((cx, -0.012, cz), (sx, 0.024, sz), DARK, tile=1.0)
        elif lod == 1:
            # Past 40 m only the frame's face shows; past 110 m the dark case round the screen is the frame.
            x0, x1, low, high = cx - sx / 2, cx + sx / 2, cz - sz / 2, cz + sz / 2
            b.quad([(x0, -0.004, low), (x1, -0.004, low), (x1, -0.004, high), (x0, -0.004, high)], DARK)
    y = -SCREEN_RECESS
    b.quad([(-width / 2, y, z0), (width / 2, y, z0), (width / 2, y, z1), (-width / 2, y, z1)],
           "led_screen", uv_rect=[(0, 0), (1, 0), (1, 1), (0, 1)])
    b.screens = [(width, screen_h, CHANNEL_SCOREBOARD)]
    # The spreader beam meets the trusses' bottom chords wherever they cross it; two posts carry the case from it.
    case_top = height + 0.3
    half = width / 2 + frame
    _fitting(b, (-half, -0.69, case_top + 0.25), (half, -0.53, case_top + 0.35), "galvanized",
             {(0, 0), (0, 1)} if lod == 2 else set())
    for x in (-width / 3, width / 3):
        # Past the near level a post's ends are out of sight, in the case and the beam.
        _fitting(b, (x - 0.08, -0.69, case_top), (x + 0.08, -0.53, case_top + 0.25), "galvanized",
                 {(2, 0), (2, 1)} if lod else set())
        if lod == 0:
            # Bolted hanger base flange plate + V-brace galvanized sway struts bracing the screen cleanly to the spreader beam.
            _fitting(b, (x - 0.18, -0.78, case_top), (x + 0.18, -0.44, case_top + 0.03), "galvanized", {(2, 0)})
            b.tube((x, -0.61, case_top + 0.04), (x - 0.85, -0.61, case_top + 0.27), 0.042, "galvanized", sides=6, caps=False)
            b.tube((x, -0.61, case_top + 0.04), (x + 0.85, -0.61, case_top + 0.27), 0.042, "galvanized", sides=6, caps=False)
    if lod == 0:
        # Rear structural steel perimeter frame + vertical/horizontal stiffeners cleanly proud of cabinet rear (-1.20..-1.175).
        # Perimeter frame ties all vertical and horizontal stiffening ribs structurally to the outer case edges.
        _fitting(b, (-half + 0.08, -1.20, 0.08), (-half + 0.22, -1.175, case_top - 0.08), "galvanized", {(1, 1)})
        _fitting(b, (half - 0.22, -1.20, 0.08), (half - 0.08, -1.175, case_top - 0.08), "galvanized", {(1, 1)})
        _fitting(b, (-half + 0.22, -1.196, 0.08), (half - 0.22, -1.175, 0.22), "galvanized", {(1, 1)})
        _fitting(b, (-half + 0.22, -1.196, case_top - 0.22), (half - 0.22, -1.175, case_top - 0.08), "galvanized", {(1, 1)})
        for rx in (-width * 0.42, -width * 0.21, 0.0, width * 0.21, width * 0.42):
            _fitting(b, (rx - 0.06, -1.20, 0.22), (rx + 0.06, -1.175, case_top - 0.22), "galvanized", {(1, 1)})
        for rz in (height * 0.30, height * 0.70):
            _fitting(b, (-half + 0.22, -1.196, rz - 0.06), (half - 0.22, -1.175, rz + 0.06), "galvanized", {(1, 1)})
    return b


def facade(lod=0, kind="fins", width=10.0, height=5.0):
    """Exterior skin module stacked by the layout. `fins` reads as a modern arena, `panels` as a club ground."""
    b = MeshBuilder(f"facade_{kind}")
    s = _sides(lod, 8, 5, 4)
    b.box((0, -0.1, height / 2), (0.5, 0.5, height), "concrete", tile=2.0)
    b.box((width / 2, 0.15, height - 0.15), (width, 0.3, 0.3), "concrete", tile=2.0)
    if kind == "fins":
        # Opaque reflective curtain wall: see-through glass showed the raw stand structure from aerial cameras.
        b.box((width / 2, 0.3, height / 2), (width, 0.05, height), "curtain_glass", tile=2.0)
        n = int(width / 0.5) if lod == 0 else int(width / 1.0)
        for i in range(n):
            x = width * (i + 0.5) / n
            twist = Matrix.Rotation(math.radians(15 * math.sin(i * 0.45)), 3, "Z")
            b.box((x, -0.45, height / 2), (0.08, 0.6, height), WHITE, tile=1.0, rot=twist)
    else:
        for i in range(4):
            x = width * (i + 0.5) / 4
            b.box((x, 0.0, height / 2), (width / 4 - 0.03, 0.22, height - 0.04), "concrete", tile=2.0)
        if lod == 0:
            b.box((width / 2, -0.12, 2.3), (1.6, 0.05, 1.2), "glass", tile=1.0)
    return b


def vomitory(lod=0, width=2.4, depth=4.0, height=2.1):
    """Portal cut into a stand: side walls, lintel, end wall with framed double-door, baseplated guard; origin at opening floor."""
    b = MeshBuilder("vomitory")
    # The stand's steps run on underneath and cannot be cut, so the passage turns at a wall before the first.
    recess = 0.78
    cap = 0.3
    outer = width / 2 + 0.3
    if lod == 2:
        b.box((0, -depth / 2, (height + cap) / 2), (2 * outer, depth, height + cap), "concrete", tile=2.0)
        b.quad([(-0.9, 0.01, 0.0), (0.9, 0.01, 0.0), (0.9, 0.01, 1.95), (-0.9, 0.01, 1.95)], DARK)
        return b
    for x in (-width / 2 - 0.15, width / 2 + 0.15):
        if lod == 0:
            # Side walls meet floor (z=0) and coping underside (z=height), so hidden top/bottom caps are omitted.
            _fitting(b, (x - 0.15, -depth, 0.0), (x + 0.15, 0.0, height), "concrete", {(2, 0), (2, 1)}, tile=2.0)
        else:
            b.box((x, -depth / 2, height / 2), (0.3, depth, height), "concrete", tile=2.0)
    # The lintel's coping overhangs the walls a centimetre; flush, their edges weld into edges with four faces.
    b.box((0, -depth / 2, height + cap / 2), (2 * outer + 0.02, depth, cap), "concrete", tile=2.0)
    wall = -recess + 0.04
    b.quad([(-width / 2, wall, 0.0), (width / 2, wall, 0.0), (width / 2, wall, height), (-width / 2, wall, height)],
           "concrete", tile=2.0)
    b.quad([(-width / 2, -recess, 0.04), (width / 2, -recess, 0.04), (width / 2, 0, 0.04), (-width / 2, 0, 0.04)],
           "rubber_floor")
    door = -recess + 0.048
    if lod == 0:
        # Metallic perimeter steel doorframe/jamb (70 mm reveal around left, top, right) + recessed 30 mm center astragal
        # meeting stile behind paired double-leaf doors so frame and center seam read crisply in Cycles and WebGPU.
        b.quad([(-0.82, wall + 0.004, 0.04), (0.82, wall + 0.004, 0.04),
                (0.82, wall + 0.004, 1.92), (-0.82, wall + 0.004, 1.92)], "galvanized")
        # Paired double-leaf steel concourse doors separated by the 30 mm recessed center meeting stile.
        b.quad([(-0.75, door, 0.04), (-0.015, door, 0.04), (-0.015, door, 1.85), (-0.75, door, 1.85)], DARK,
               uv_rect=[(0, 0), (0.49, 0), (0.49, 1), (0, 1)])
        b.quad([(0.015, door, 0.04), (0.75, door, 0.04), (0.75, door, 1.85), (0.015, door, 1.85)], DARK,
               uv_rect=[(0.51, 0), (1, 0), (1, 1), (0.51, 1)])
        # Paired brushed steel kickplates + paired panic push-bars with angled end-mounting brackets per leaf.
        for lx0, lx1 in ((-0.73, -0.03), (0.03, 0.73)):
            b.quad([(lx0, door + 0.006, 0.05), (lx1, door + 0.006, 0.05),
                    (lx1, door + 0.006, 0.27), (lx0, door + 0.006, 0.27)], "galvanized")
        bar_y = door + 0.046
        for bx0, bx1 in ((-0.67, -0.065), (0.065, 0.67)):
            b.quad([(bx0, bar_y, 1.00), (bx1, bar_y, 1.00), (bx1, bar_y, 1.055), (bx0, bar_y, 1.055)], "galvanized")
            b.quad([(bx0, door + 0.004, 1.055), (bx1, door + 0.004, 1.055),
                    (bx1, bar_y, 1.055), (bx0, bar_y, 1.055)], "galvanized")
            # End-mounting return brackets anchoring each panic bar cleanly into its door leaf.
            b.tri([(bx0, door + 0.002, 0.99), (bx0, bar_y, 1.00), (bx0, bar_y, 1.055)], DARK)
            b.tri([(bx1, bar_y, 1.00), (bx1, door + 0.002, 0.99), (bx1, bar_y, 1.055)], DARK)
        # The floor stands proud of the gangway: without its nosing the mouth floats over a slit of sunlit concrete.
        b.quad([(-width / 2, 0.0, 0.0), (width / 2, 0.0, 0.0), (width / 2, 0.0, 0.04), (-width / 2, 0.0, 0.04)],
               "galvanized")
        # A guard on the three open edges with tapered galvanized steel baseplate collars anchored onto the coping.
        z, x1 = height + cap, outer - 0.1
        corners = ((-x1, -depth + 0.1), (-x1, -0.1), (x1, -0.1), (x1, -depth + 0.1))
        for x, y in corners:
            b.tube((x, y, z), (x, y, z + 1.075), 0.024, "galvanized", sides=3, caps=False)
            # Bolted square flange collar tapering from 116 mm base to 52 mm post weld (8 tris per collar, zero holes).
            r0, r1, h_fl = 0.058, 0.026, 0.024
            bot = [(x - r0, y - r0, z), (x + r0, y - r0, z), (x + r0, y + r0, z), (x - r0, y + r0, z)]
            top = [(x - r1, y - r1, z + h_fl), (x + r1, y - r1, z + h_fl),
                   (x + r1, y + r1, z + h_fl), (x - r1, y + r1, z + h_fl)]
            for k in range(4):
                kn = (k + 1) % 4
                b.quad([bot[k], bot[kn], top[kn], top[k]], "galvanized")
        for rise, radius in ((1.05, 0.024), (0.55, 0.016)):
            for (ax, ay), (bx, by) in zip(corners, corners[1:]):
                b.tube((ax, ay, z + rise), (bx, by, z + rise), radius, "galvanized", sides=3, caps=False)
    else:
        b.quad([(-0.75, door, 0.04), (0.75, door, 0.04), (0.75, door, 1.85), (-0.75, door, 1.85)], DARK,
               uv_rect=[(0, 0), (1, 0), (1, 1), (0, 1)])
        # The guard over the mouth is the part a lens across the ground still resolves.
        z, x1 = height + cap, outer - 0.1
        for x in (-x1, x1):
            b.tube((x, -0.1, z), (x, -0.1, z + 1.05), 0.024, "galvanized", sides=3, caps=False)
        b.tube((-x1, -0.1, z + 1.05), (x1, -0.1, z + 1.05), 0.024, "galvanized", sides=3, caps=False)
    return b


def _graft(dst, src, matrix):
    """Copy another builder's geometry into `dst` under `matrix`, keeping material ids and UVs."""
    vmap = {}
    for v in src.bm.verts:
        vmap[v] = dst.bm.verts.new(matrix @ v.co)
    for f in src.bm.faces:
        nf = dst.bm.faces.new([vmap[v] for v in f.verts])
        nf.material_index = dst._mat_index(src.materials[f.material_index])
        nf.smooth = f.smooth
        for ln, lo in zip(nf.loops, f.loops):
            ln[dst.uv].uv = lo[src.uv].uv
    src.bm.free()


PIECES = {
    "seat": seat,
    "railing": railing,
    "railing_glass": lambda lod=0: railing(lod, glass=True),
    "adboard": adboard,
    "led_ribbon": led_ribbon,
    "floodlight_tower": floodlight_tower,
    "roof_light_bar": roof_light_bar,
    "roof_truss_20": lambda lod=0: roof_truss(lod, 20.0, 3.0, 1.0),
    "roof_truss_30": lambda lod=0: roof_truss(lod, 30.0, 4.0, 1.2),
    "roof_truss_40": lambda lod=0: roof_truss(lod, 40.0, 5.0, 1.4),
    "goal": goal,
    "goal_net": goal_net,
    "corner_flag": corner_flag,
    "dugout": dugout,
    "tunnel": tunnel,
    "camera_gantry": camera_gantry,
    "scoreboard": scoreboard,
    "facade_fins": lambda lod=0: facade(lod, "fins"),
    "facade_panels": lambda lod=0: facade(lod, "panels"),
    "vomitory": vomitory,
}
