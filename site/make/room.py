# Builds the room in Blender 3.6 and calculates its light. Everything is in the units and axes of three.js: y is up, the screen looks at +z.
# blender -b -P room.py -- <folder for the results> <wide|phone> [look | bake]
import bpy, bmesh, sys, os, math, random
import numpy as np
from mathutils import Matrix, Vector, noise
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__))); from keys import ROWS
out, layout, what = (sys.argv[sys.argv.index('--') + 1:] + ['bake'])[:3]; phone = layout == 'phone'; os.makedirs(out, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True); scene = bpy.context.scene; random.seed(7)
UP = Matrix(((1, 0, 0, 0), (0, 0, -1, 0), (0, 1, 0, 0), (0, 0, 0, 1))) # from three.js to Blender
T = lambda x=0, y=0, z=0: Matrix.Translation((x, y, z)); RX, RY, RZ = (lambda a: Matrix.Rotation(a, 4, 'X')), (lambda a: Matrix.Rotation(a, 4, 'Y')), (lambda a: Matrix.Rotation(a, 4, 'Z'))
FLAT = RX(-math.pi / 2) # lays down what was drawn standing up

# name: colour that the light sees when it bounces. scene.js has the real materials.
COL = dict(wall='#c9bfb6', oak='#c28d58', cream='#f4e8d8', shell='#1b1c20', glass='#0a0a0c', steel='#b9bcc2', keys='#eadbc8', case='#f2e7d8', dark='#1a1b1e', felt='#274a42', white='#f6efe6', leaf='#1f5a35', stem='#5b6b38', bud='#d2552f',
    glaze='#eadfce', soil='#2f1f17', mug='#17695c', coffee='#2a130a', book0='#f2b52c', book1='#1f4fc4', book2='#fbf1e2', spine='#c8a878', pages='#eee2cc', lamp='#f5b81f', lampin='#fff3dc', bulb='#ffffff', paper='#f5ecdd', art1='#4a6a55', art2='#e0b040',
    phone='#e9d8c4', cable='#e4552f', cover='#3b151b')
def lin(h): c = [int(h[i:i + 2], 16) / 255 for i in (1, 3, 5)]; return [x / 12.92 if x <= .04045 else ((x + .055) / 1.055) ** 2.4 for x in c]
mats = {}
def mat(n):
    if n not in mats:
        m = mats[n] = bpy.data.materials.new(n); m.use_nodes = True; b = m.node_tree.nodes['Principled BSDF']; b.inputs['Base Color'].default_value = (*lin(COL[n]), 1); b.inputs['Roughness'].default_value = .7; b.inputs['Specular'].default_value = 0; m.use_backface_culling = False
    return mats[n]
parts = {'things': [], 'desk': [], 'wall': []}
def put(bm, m, at=Matrix(), group='things', uv=None, angle=38):
    'Turns a bmesh into a part. uv(position, normal) gives the place in the picture of the material.'
    bm.normal_update(); layer = bm.loops.layers.uv.verify() if 'uv' not in bm.loops.layers.uv else bm.loops.layers.uv['uv']
    if uv:
        for f in bm.faces:
            for l in f.loops: l[layer].uv = uv(l.vert.co, f.normal)
    me = bpy.data.meshes.new(m); bm.to_mesh(me); bm.free(); me.uv_layers[0].name = 'uv'
    for p in me.polygons: p.use_smooth = True
    me.use_auto_smooth = True; me.auto_smooth_angle = math.radians(angle); me.materials.append(mat(m)); o = bpy.data.objects.new(m, me); scene.collection.objects.link(o); o.matrix_world = UP @ at
    w = o.modifiers.new('n', 'WEIGHTED_NORMAL'); w.keep_sharp = True; parts[group].append(o); return o
def bevel(bm, edges, r, seg=3): bmesh.ops.bevel(bm, geom=list(edges), offset=r, segments=seg, profile=.5, affect='EDGES', clamp_overlap=True)
def rbox(w, h, d, r=.02, seg=3):
    bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1); bmesh.ops.scale(bm, vec=(w, h, d), verts=bm.verts); bevel(bm, bm.edges, min(r, w / 2.05, h / 2.05, d / 2.05), seg); return bm
def outline(w, h, r, n=8): return [(sx * (w / 2 - r) + r * math.cos(a), sy * (h / 2 - r) + r * math.sin(a)) for sx, sy, s in ((1, 1, 0), (-1, 1, 1), (-1, -1, 2), (1, -1, 3)) for a in [(s + i / n) * math.pi / 2 for i in range(n + 1)]]
def plate(w, h, d, R, r=.01, n=8, seg=3): # rounded corners seen from the front, and soft edges
    bm = bmesh.new(); f = bm.faces.new([bm.verts.new((x, y, d / 2)) for x, y in outline(w, h, R, n)]); back = bmesh.ops.extrude_face_region(bm, geom=[f])['geom']; vs = [v for v in back if isinstance(v, bmesh.types.BMVert)]
    bmesh.ops.translate(bm, vec=(0, 0, -d), verts=vs); bmesh.ops.recalc_face_normals(bm, faces=bm.faces); bevel(bm, [e for e in bm.edges if abs(e.verts[0].co.z - e.verts[1].co.z) < 1e-6], r, seg); return bm
def sheet(w, h, R=0, n=8): # a flat picture, uv from 0 to 1
    bm = bmesh.new(); bm.faces.new([bm.verts.new((x, y, 0)) for x, y in (outline(w, h, R, n) if R else [(w / 2, h / 2), (-w / 2, h / 2), (-w / 2, -h / 2), (w / 2, -h / 2)])]); return bm, (lambda p, _: (p.x / w + .5, p.y / h + .5))
def lathe(pts, n=64, uv=False):
    bm = bmesh.new(); rings = [[bm.verts.new((0, y, 0))] if r < 1e-6 else [bm.verts.new((r * math.cos(i / n * math.tau), y, r * math.sin(i / n * math.tau))) for i in range(n)] for r, y in pts]; L = bm.loops.layers.uv.new('uv'); s = 0
    for k, (a, b) in enumerate(zip(rings, rings[1:])):
        s1 = s + math.dist(pts[k], pts[k + 1])
        for i in range(n):
            j = (i + 1) % n; q = [(a[i % len(a)], i, s), (b[i % len(b)], i, s1), (b[j % len(b)], i + 1, s1), (a[j % len(a)], i + 1, s)]; q = [x for m, x in enumerate(q) if x[0] not in [y[0] for y in q[:m]]]
            f = bm.faces.new([x[0] for x in q])
            for l, x in zip(f.loops, q): l[L].uv = (x[1] / n * 2, x[2] * 1.2)
        s = s1
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces); return bm
def smooth(pts, n=8): # a soft line through the points
    p = [Vector(x) for x in pts]; p = [p[0] * 2 - p[1]] + p + [p[-1] * 2 - p[-2]]; r = []
    for i in range(1, len(p) - 2):
        for k in range(n): t = k / n; a, b, c, d = p[i - 1:i + 3]; r.append(.5 * ((2 * b) + (c - a) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (3 * b - a - 3 * c + d) * t ** 3))
    return r + [p[-2]]
def tube(pts, r, n=10, flat=1):
    pts = [Vector(p) for p in pts]; bm = bmesh.new(); u = None; rings = []
    for i, p in enumerate(pts):
        t = (pts[min(i + 1, len(pts) - 1)] - pts[max(i - 1, 0)]).normalized(); u = (t.orthogonal() if u is None else u - t * u.dot(t)).normalized(); v = t.cross(u); R = r(i / (len(pts) - 1)) if callable(r) else r
        rings.append([bm.verts.new(p + (u * math.cos(a) + v * math.sin(a) * flat) * R) for a in [k / n * math.tau for k in range(n)]])
    for a, b in zip(rings, rings[1:]):
        for k in range(n): bm.faces.new((a[k], a[(k + 1) % n], b[(k + 1) % n], b[k]))
    bm.faces.new(rings[0][::-1]); bm.faces.new(rings[-1]); bmesh.ops.recalc_face_normals(bm, faces=bm.faces); return bm
def helix(a, b, r, turns, n=12): a, b = Vector(a), Vector(b); t = (b - a).normalized(); u = t.orthogonal().normalized(); v = t.cross(u); return [a.lerp(b, i / (turns * n)) + (u * math.cos(i / n * math.tau) + v * math.sin(i / n * math.tau)) * r for i in range(turns * n + 1)]

# ---- wall and desk
WALL = (-7, 7, -7, 14) if phone else (-12, 12, -5, 10); bm = bmesh.new(); bm.faces.new([bm.verts.new((x, y, -1.5)) for x, y in ((WALL[0], WALL[2]), (WALL[1], WALL[2]), (WALL[1], WALL[3]), (WALL[0], WALL[3]))]); put(bm, 'wall', group='wall', uv=lambda p, n: (p.x / 2.6, p.y / 2.6))
def wood(k=4.4, along='x'): return lambda p, n: ((p.z if abs(n.y) > .7 else p.y) / k + .31, p.x / k) if along == 'x' else ((p.x if abs(n.z) > .5 else p.z) / k + .13, p.y / k)
z0, z1 = (-1.4, 4.9) if phone else (-1.4, 1.72)
put(rbox(9.8, .15, z1 - z0, .028, 4), 'oak', T(0, -.075, (z0 + z1) / 2), 'desk', wood())
for x in (-4.45, 4.45):
    for z in (z0 + .35, z1 - .35): put(rbox(.14, 3.9, .14, .03), 'cream', T(x, -2.1, z), 'desk')
    put(rbox(.12, .12, z1 - z0 - .8, .03), 'cream', T(x, -.22, (z0 + z1) / 2), 'desk')

# ---- monitor. The screen itself is drawn by scene.js at z = -.548
W, H, CY = 3.84, 2.16, 1.62
put(plate(W + .085, H + .085, .05, .06, .012), 'shell', T(0, CY, -.584)); put(plate(W + .06, H + .06, .01, .05, .003), 'glass', T(0, CY, -.5565)); put(plate(2.5, 1.35, .09, .2, .04), 'shell', T(0, CY, -.64))
put(plate(.46, 1.3, .055, .05, .012), 'steel', T(0, .67, -.76) @ RX(-.06)); put(plate(.62, .5, .07, .08, .02), 'steel', T(0, 1.4, -.71)); put(plate(1.45, .92, .036, .16, .009, 12), 'steel', T(0, .018, -.62) @ FLAT)

# ---- mat and keyboard
put(plate(4.1, 1.25, .022, .09, .006), 'felt', T(.25, .011, .98) @ FLAT, uv=lambda p, n: (p.x / 1.1, p.y / 1.1))
KB = T(-.25, .075, 1) @ RY(.02) @ RX(.06); U = .1285
put(plate(16 * U + .1, 5 * U + .1, .085, .055, .014), 'case', KB @ FLAT); put(rbox(16 * U + .012, .02, 5 * U + .012, .003, 1), 'dark', KB @ T(0, .0365, 0))
for r, row in enumerate(ROWS):
    x = 0
    for label, w, c in row:
        cx, cz = (x + w / 2 - 8) * U, (r - 2) * U; lift, tilt = [(.014, .10), (.006, .05), (0, 0), (.002, -.05), (.004, -.08)][r]; bm = bmesh.new(); loops = []
        for inset, y in ((.004, 0), (.007, .022), (.016, .064), (.021, .0705), (.028, .0725), (.040, .0695)):
            loops.append([bm.verts.new((a, y + lift + (-b * tilt if y > .05 else 0) , b)) for a, b in outline(w * U - inset * 2, U - inset * 2, .014 if y < .05 else .019, 3)])
        for a, b in zip(loops, loops[1:]):
            for k in range(len(a)): bm.faces.new((a[k], a[(k + 1) % len(a)], b[(k + 1) % len(a)], b[k]))
        m = bm.verts.new((0, .0665 + lift, 0)); [bm.faces.new((loops[-1][k], loops[-1][(k + 1) % len(loops[-1])], m)) for k in range(len(loops[-1]))]; bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
        put(bm, 'keys', KB @ T(cx, .046, cz), uv=lambda p, n, cx=cx, cz=cz: ((p.x + cx) / U / 16 + .5, .5 - (p.z + cz) / U / 5), angle=60); x += w
put(tube(smooth([(.35, .07, .68), (.42, .05, .5), (.8, .037, .2), (1.05, .016, -.3), (1.0, .016, -.9), (.85, .016, -1.25), (.8, -.2, -1.46)]), .016), 'cable')

# ---- mouse
def hull(u, a):
    e = max(0, 1 - abs(u) ** 2.7); wd = .19 * e ** .42 * (1 - .05 * math.exp(-((u + .05) / .5) ** 2)); ht = .15 * e ** .5 * (.90 + .14 * u - .06 * u * u); x = math.cos(a); return Vector((math.copysign(abs(x) ** .8, x) * wd, max(0, math.sin(a)) ** .72 * ht, u * .345))
bm = bmesh.new(); N, K = 44, 40; rows = [[bm.verts.new(hull(-math.cos(i / N * math.pi), j / K * math.pi)) for j in range(K + 1)] for i in range(N + 1)]
for a, b in zip(rows, rows[1:]):
    for j in range(K): bm.faces.new((a[j], a[j + 1], b[j + 1], b[j]))
bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=1e-5); bm.normal_update()
if sum(f.normal.y * f.calc_area() for f in bm.faces) < 0: bmesh.ops.reverse_faces(bm, faces=bm.faces)
MO = T(1.45, .026, 1.0) @ RY(-.12); put(bm, 'white', MO, angle=50)
for line in ([hull(-.985 + .985 * i / 30, math.pi / 2) for i in range(31)], [hull(0, (.10 + .80 * i / 40) * math.pi) for i in range(41)]): put(tube(line, .0048, 6), 'dark', MO)
put(rbox(.045, .02, .15, .009), 'dark', MO @ T(0, .105, -.185) @ RX(-.30)); put(lathe([(0, -.014), (.036, -.014), (.042, -.008), (.042, .008), (.036, .014), (0, .014)], 28), 'cable', MO @ T(0, .103, -.185) @ RZ(math.pi / 2))

# ---- phone on a stand
P = T(2.66, 0, .25) @ RY(-.36); F = P @ T(0, .715, 0) @ RX(-.24)
put(plate(.655, 1.35, .062, .1, .016, 10), 'shell', F); bm, uv = sheet(.612, 1.306, .08, 10); put(bm, 'phone', F @ T(0, 0, .0315), uv=uv); put(lathe([(0, .0005), (.013, 0)], 20), 'glass', F @ T(0, .61, .032) @ RX(math.pi / 2))
put(plate(.5, .52, .035, .1, .008), 'steel', P @ T(0, .018, -.05) @ FLAT); put(plate(.2, .82, .03, .03, .008), 'steel', P @ T(0, .4, -.145) @ RX(-.24)); put(rbox(.3, .025, .13, .01), 'steel', P @ T(0, .036, .165)); put(rbox(.3, .07, .02, .009), 'steel', P @ T(0, .06, .222))

# ---- mug
put(lathe([(0, 0), (.165, 0), (.185, .008), (.2, .03), (.228, .2), (.23, .43), (.227, .447), (.219, .452), (.211, .447), (.208, .43), (.206, .2), (.18, .05), (0, .04)], 72), 'mug', T(-1.98, .001, 1.05)); put(lathe([(.2065, .3795), (.196, .377), (0, .377)], 48), 'coffee', T(-1.98, 0, 1.05))
put(tube(smooth([(.215, .365, 0), (.3, .375, 0), (.372, .33, 0), (.385, .24, 0), (.345, .15, 0), (.27, .1, 0), (.205, .095, 0)], 6), .03, 14, 1.35), 'mug', T(-1.98, 0, 1.05) @ RY(.5))

# ---- books, their backs to the front
B = T(-3.02, 0, .12); y = 0
for i, (w, h, d, x, a) in enumerate([(1.2, .175, .82, 0, .10), (1.08, .135, .78, .03, .02), (.98, .19, .72, -.01, .17)]):
    M = B @ T(x, y, 0) @ RY(a); t = .016
    for yy in (t / 2, h - t / 2): put(rbox(w, t, d, .006, 2), 'book%d' % i, M @ T(0, yy, 0))
    put(rbox(w - .05, h - 2 * t, d - .06, .003, 1), 'pages', M @ T(0, h / 2, -.005), uv=lambda p, n: (p.x + p.z, p.y * 5))
    bm = bmesh.new(); g = [[bm.verts.new((sx * w / 2, h * k / 10, d / 2 - .012 + .034 * math.sin(k / 10 * math.pi) ** .6)) for k in range(11)] for sx in (-1, 1)]
    for k in range(10): bm.faces.new((g[0][k], g[1][k], g[1][k + 1], g[0][k + 1]))
    put(bm, 'spine', M, uv=lambda p, n, i=i, w=w, h=h: (p.x / w + .5, 1 - (i + 1 - p.y / h * .98 - .01) / 3), angle=80); y += h + .001

# ---- plant
PO = B @ T(0, y, -.02)
put(lathe([(0, 0), (.2, 0), (.225, .008), (.285, .05), (.29, .062), (.28, .064), (.225, .03), (0, .028)], 56), 'glaze', PO); PO = PO @ T(0, .028, 0)
put(lathe([(0, 0), (.185, 0), (.2, .012), (.215, .07), (.262, .38), (.283, .39), (.288, .405), (.288, .455), (.28, .466), (.262, .466), (.254, .455), (.25, .36), (0, .36)], 64), 'glaze', PO)
bm = lathe([(.25, 0), (.2, .012), (.14, .02), (.08, .024), (.04, .026), (0, .026)], 40)
for v in bm.verts: v.co.y += noise.noise(v.co * 22) * .014
put(bm, 'soil', PO @ T(0, .405, 0), angle=30)
def leaf(L, W, a0, droop, seed):
    bm = bmesh.new(); nu, nv = 14, 8; p = Vector((0, 0, 0)); g = []; tex = bm.loops.layers.uv.new('uv'); at = {}
    for i in range(nu + 1):
        t = i / nu; a = a0 - droop * t ** 1.3; dr = Vector((0, math.sin(a), math.cos(a))); up = Vector((0, math.cos(a), -math.sin(a))); w = W * max(0, math.sin(math.pi * min(1, t) ** .82)) ** .72 * (1 - .12 * t) if 0 < i < nu else .002; line = []
        for j in range(nv + 1):
            s = j / nv * 2 - 1; v = bm.verts.new(p + Vector((s * w, 0, 0)) + up * (abs(s) ** 1.4 * w * .34 + math.sin(t * 8 + seed + s * 1.5) * .012 * abs(s))); at[v] = (.5 + s * .49, t); line.append(v)
        g.append(line); p = p + dr * (L / nu)
    for a, b in zip(g, g[1:]):
        for j in range(nv):
            f = bm.faces.new((a[j], b[j], b[j + 1], a[j + 1]))
            for l in f.loops: l[tex].uv = at[l.vert]
    bm.normal_update()
    if sum(f.normal.y * f.calc_area() for f in bm.faces) < 0: bmesh.ops.reverse_faces(bm, faces=bm.faces)
    return bm
k = 0
for (bx, bz), lean, height, count, a00 in [((.03, -.03), (.06, -.10), 1.26, 10, .3), ((-.09, .05), (-.26, .05), .94, 8, 2.2), ((.09, .06), (.26, .10), .74, 6, 4.4)]:
    line = smooth([(bx, .39, bz), (bx + lean[0] * .3, .39 + height * .4, bz + lean[1] * .3), (bx + lean[0], .39 + height, bz + lean[1])], 12); put(tube(line, lambda t: .021 - .010 * t, 10), 'stem', PO)
    for i in range(count):
        t = .2 + .78 * i / (count - 1); q = line[round(t * (len(line) - 1))]; az = a00 + i * 2.4 + random.uniform(-.2, .2); rise = .25 + .75 * t + random.uniform(-.12, .12); big = (.56 + .20 * math.sin(t * math.pi)) * random.uniform(.92, 1.06)
        if math.cos(az) < -.75: rise += .35 # not into the wall
        M = PO @ T(*q) @ RY(az); a = Vector((0, 0, 0)); b = Vector((0, .07 * math.sin(rise + .3), .085)); put(tube([a, (a + b) / 2 + Vector((0, -.004, 0)), b], .0085, 8), 'stem', M); put(leaf(big, big * .235, rise, random.uniform(.75, 1.25), k), 'leaf', M @ T(*b), angle=80); k += 1
    end = line[-1]; put(tube([end, end + Vector((.01, .09, 0)), end + Vector((.03, .2, .01))], lambda t: .017 * (1 - t) + .002, 8), 'bud', PO)

# ---- lamp
X = T(2.05, 0, -.98) @ Matrix.Scale(1.42, 4) if phone else T(3.5, 0, -.35)
put(lathe([(0, 0), (.33, 0), (.345, .01), (.345, .04), (.33, .052), (.06, .06), (.05, .075), (.05, .13), (.04, .14), (0, .14)], 64), 'lamp', X)
S0, S1, S2 = Vector((0, .12, 0)), Vector((.24, 1.5, 0)), Vector((-.72, 2.42 if phone else 2.3, .22)) # foot, elbow, head
for z in (-.032, .032):
    o = Vector((0, 0, z)); put(tube([S0 + o, S1 + o], .0125, 10), 'lamp', X); d = (S2 - S1).normalized(); put(tube([S1 - d * .16 + o, S2 + o], .0125, 10), 'lamp', X)
def disc(p, r, d, m): put(lathe([(0, -d / 2), (r - .006, -d / 2), (r, -d / 2 + .006), (r, d / 2 - .006), (r - .006, d / 2), (0, d / 2)], 32), m, X @ T(*p) @ RX(math.pi / 2))
disc(S0, .04, .1, 'steel'); disc(S1, .048, .1, 'steel'); disc(S2, .034, .1, 'steel')
for z in (-.06, .06):
    o = Vector((0, 0, z)); a, b = S0.lerp(S1, .1) + o + Vector((-.012, 0, 0)), S0.lerp(S1, .42) + o + Vector((-.012, 0, 0)); disc(a, .012, .05, 'steel'); disc(b, .012, .05, 'steel'); put(tube(helix(a, b, .019, 14), .006, 6), 'steel', X); put(tube([b, S0.lerp(S1, .6) + o], .004, 6), 'steel', X)
HD = X @ T(*S2) @ RZ(-.42) @ RX(-.24) @ Matrix.Scale(.8 if phone else 1, 4)
put(lathe([(0, .10), (.055, .10), (.07, .09), (.075, .06), (.078, -.07), (.10, -.10), (.17, -.155), (.255, -.26), (.315, -.385), (.327, -.40), (.329, -.408), (.322, -.41)], 72), 'lamp', HD); put(lathe([(.322, -.41), (.313, -.402), (.305, -.385), (.245, -.262), (.163, -.165), (.09, -.112), (.05, -.105), (0, -.105)], 72), 'lampin', HD)
put(lathe([(0, -.35), (.05, -.343), (.085, -.315), (.098, -.275), (.085, -.235), (.05, -.19), (.04, -.15), (.04, -.11)], 40), 'bulb', HD); BULB = HD @ Vector((0, -.29, 0)); put(lathe([(0, .13), (.02, .128), (.022, .12), (.022, .1)], 20), 'steel', HD)
if not phone: put(tube(smooth([(3.5, .02, -.66), (3.45, .012, -.85), (3.7, .012, -1.1), (3.6, .012, -1.3), (3.6, -.3, -1.46)]), .012), 'dark')

# ---- pictures on the wall
for cx, cy, w, h, art, m in [(-3.2, 2.62, 1.2, 1.56, 'art1', 'oak'), (3.35, 3.2, 1.42, 1.02, 'art2', 'white')]:
    A = T(cx, cy, -1.5); b, d = .055, .085; bm = bmesh.new(); o4 = [(1, 1), (-1, 1), (-1, -1), (1, -1)]; ou = [bm.verts.new((x * w / 2, y * h / 2, d)) for x, y in o4]; inn = [bm.verts.new((x * (w / 2 - b), y * (h / 2 - b), d)) for x, y in o4]
    fs = [bm.faces.new((ou[i], ou[(i + 1) % 4], inn[(i + 1) % 4], inn[i])) for i in range(4)]; vs = [v for v in bmesh.ops.extrude_face_region(bm, geom=fs)['geom'] if isinstance(v, bmesh.types.BMVert)]; bmesh.ops.translate(bm, vec=(0, 0, -d + .002), verts=vs)
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces); bevel(bm, [e for e in bm.edges if len(e.link_faces) == 2 and e.calc_face_angle(0) > .5 and max(v.co.z for v in e.verts) > d - .001], .006, 2); put(bm, m, A, uv=lambda p, n, w=w, h=h: (p.x / 4 if abs(p.x) > w / 2 - .06 else p.y / 4, p.y / 4 if abs(p.x) > w / 2 - .06 else p.x / 4))
    bm, uv = sheet(w - b * 2, h - b * 2); put(bm, 'paper', A @ T(0, 0, .035)); bm, uv = sheet(w - b * 2 - .2, h - b * 2 - .2); put(bm, art, A @ T(0, 0, .038), uv=uv)

# ---- notebook and pen
if not phone:
    NB = T(-3.22, 0, 1.2) @ RY(.2); put(plate(.92, .64, .012, .03, .004), 'cover', NB @ T(0, .006, 0) @ FLAT); put(plate(.9, .62, .042, .03, .004), 'pages', NB @ T(0, .033, 0) @ FLAT, uv=lambda p, n: (p.x + p.y, p.z * 6)); put(plate(.92, .64, .012, .03, .004), 'cover', NB @ T(0, .06, 0) @ FLAT); put(rbox(.018, .073, .645, .004), 'lamp', NB @ T(.36, .034, 0))
    PN = NB @ T(-.02, .087, .02) @ RY(.5) @ RZ(math.pi / 2); put(lathe([(0, -.33), (.004, -.33), (.008, -.3), (.02, -.25), (.021, .27), (.018, .29), (.0, .292)], 24), 'lamp', PN); put(lathe([(.0215, .05), (.0215, .062), (.02, .063)], 24), 'steel', PN); put(rbox(.008, .2, .012, .003), 'steel', PN @ T(.026, .16, 0))

# ---- one mesh for each group, with a second map for the light
groups = {}
for g, objs in parts.items():
    deps = bpy.context.evaluated_depsgraph_get(); done = []
    for o in objs: me = bpy.data.meshes.new_from_object(o.evaluated_get(deps), preserve_all_data_layers=True, depsgraph=deps); me.transform(o.matrix_world); n = bpy.data.objects.new(g, me); scene.collection.objects.link(n); done.append(n)
    for o in objs: bpy.data.objects.remove(o)
    bpy.ops.object.select_all(action='DESELECT'); [o.select_set(True) for o in done]; bpy.context.view_layer.objects.active = done[0]
    if len(done) > 1: bpy.ops.object.join()
    o = groups[g] = bpy.context.view_layer.objects.active; o.name = g; me = o.data; lm = me.uv_layers.new(name='light'); me.uv_layers.active = lm; lm.active_render = True
    if g == 'wall':
        for l in me.loops: v = me.vertices[l.vertex_index].co; lm.data[l.index].uv = ((v.x - WALL[0]) / (WALL[1] - WALL[0]), (v.z - WALL[2]) / (WALL[3] - WALL[2]))
    else:
        bpy.ops.object.mode_set(mode='EDIT'); bpy.ops.mesh.select_all(action='SELECT'); bpy.ops.uv.smart_project(angle_limit=math.radians(62), island_margin=0, area_weight=.3)
        bpy.ops.uv.select_all(action='SELECT'); bpy.ops.uv.average_islands_scale()
        bpy.ops.uv.pack_islands(rotate=True, margin=.0018)
        bpy.ops.object.mode_set(mode='OBJECT')
    print('PART', g, sum(len(p.vertices) - 2 for p in o.data.polygons), 'triangles')
bpy.ops.object.select_all(action='SELECT'); bpy.ops.export_scene.gltf(filepath=os.path.join(out, 'room.glb'), export_format='GLB', use_selection=True, export_texcoords=True, export_normals=True, export_materials='EXPORT', export_image_format='NONE', export_yup=True)

# ---- light, in four layers that light.py mixes
def light(kind, name, at, look=None, **k):
    d = bpy.data.lights.new(name, kind); [setattr(d, a, b) for a, b in k.items()]; o = bpy.data.objects.new(name, d); scene.collection.objects.link(o); at = (UP @ Vector((*at, 1))).xyz; o.location = at
    if look: o.rotation_euler = ((UP @ Vector((*look, 1))).xyz - at).to_track_quat('-Z', 'Y').to_euler()
    return o
SUN, AIM = Vector((-5.2, 5.6, 5.4)), Vector((.2, 1.1, -.8)); lights = dict(
    sun=[light('SUN', 'sun', SUN, AIM, energy=math.pi, angle=math.radians(.9))], sky=[light('AREA', 'sky', (-6.5, 5.5, 6), (0, .8, 0), energy=900, shape='RECTANGLE', size=5, size_y=4)],
    lamp=[light('POINT', 'lamp', BULB, energy=60, shadow_soft_size=.07)], glow=[light('AREA', 'glow', (0, CY, -.53), (0, CY, 2), energy=40, shape='RECTANGLE', size=W, size_y=H)])
gobo = [] # a window and a tree that only the sun sees
def shade(bm, at): me = bpy.data.meshes.new('shade'); bm.to_mesh(me); o = bpy.data.objects.new('shade', me); scene.collection.objects.link(o); o.matrix_world = at; o.visible_camera = o.visible_diffuse = o.visible_glossy = False; gobo.append(o)
q = ((UP @ Vector((*AIM, 1))).xyz - (UP @ Vector((*SUN, 1))).xyz).to_track_quat('-Z', 'Y').to_matrix().to_4x4(); base = (UP @ Vector((*SUN.lerp(AIM, .3), 1))).xyz
for a, c, x, y_ in [(14, 4, 0, 4.05), (14, 4, 0, -4.35), (4, 14, -5.1, 0), (4, 14, 5.1, 0), (.13, 6, -1.03, 0), (.13, 6, 1.03, 0), (8, .11, 0, .1)]: bm = bmesh.new(); bmesh.ops.create_cube(bm, size=1); bmesh.ops.scale(bm, vec=(a, c, .05), verts=bm.verts); shade(bm, Matrix.Translation(base) @ q @ T(x, y_, 0))
far = Matrix.Translation((UP @ Vector((*SUN.lerp(AIM, -.75), 1))).xyz) @ q
for i in range(70):
    bx, by = random.gauss(2.35, .8), random.gauss(1.35, .55); bm, _ = sheet(1, 1); [v.co.__setitem__(slice(0, 3), c) for v, c in zip(bm.verts, [(0, .30, 0), (-.085, .02, 0), (0, -.26, 0), (.085, .02, 0)])]; shade(bm, far @ T(bx, by, random.uniform(-1, 1)) @ RZ(random.uniform(0, 6.3)) @ RX(random.uniform(-.8, .8)))
scene.world = bpy.data.worlds.new('w'); scene.world.use_nodes = True; bg = scene.world.node_tree.nodes['Background']; bg.inputs[0].default_value = (1, 1, 1, 1)
def only(*names):
    for n, l in lights.items(): [setattr(x, 'hide_render', n not in names) for x in l]
    bg.inputs[1].default_value = .55 if 'sky' in names else 0; [setattr(o, 'hide_render', 'sun' not in names) for o in gobo]; mats['bulb'].node_tree.nodes['Principled BSDF'].inputs['Alpha'].default_value = 0 if 'lamp' in names else 1
scene.render.engine = 'CYCLES'; scene.cycles.sample_clamp_indirect = 1.5; cy = bpy.context.preferences.addons['cycles'].preferences; cy.compute_device_type = 'OPTIX'; cy.get_devices(); [setattr(d, 'use', d.type == 'OPTIX') for d in cy.devices]; scene.cycles.device = 'GPU'; scene.cycles.max_bounces = 6; scene.cycles.diffuse_bounces = 5; scene.view_settings.view_transform = 'Standard'

if what == 'look':
    cam = bpy.data.cameras.new('c'); cam.sensor_fit = 'VERTICAL'; cam.angle = math.radians(30); c = bpy.data.objects.new('c', cam); scene.collection.objects.link(c); scene.camera = c; scene.cycles.samples = 48; scene.cycles.use_denoising = True; scene.render.resolution_x, scene.render.resolution_y = 1600, 900
    only('sun', 'sky'); bm, _ = sheet(W, H); o = put(bm, 'dark', T(0, CY, -.548))
    for i, (p, a) in enumerate([((0, 1.9, 9.7), (0, 1.55, 0)), ((-2.6, 1.8, 4.6), (-2.7, .95, .2)), ((.6, 1.6, 3.6), (.5, .1, 1)), ((3.1, 1.9, 4.6), (3, 1.2, 0))]):
        at = (UP @ Vector((*p, 1))).xyz; c.location = at; c.rotation_euler = ((UP @ Vector((*a, 1))).xyz - at).to_track_quat('-Z', 'Y').to_euler(); scene.render.filepath = os.path.join(out, 'look%d.png' % i); bpy.ops.render.render(write_still=True)
else:
    scene.cycles.use_denoising = False; b = scene.render.bake; b.use_pass_direct = b.use_pass_indirect = True; b.use_pass_color = False; b.margin = 12; b.margin_type = 'EXTEND'
    size = dict(wall=(1536, 2304) if phone else (3072, 1920), desk=(2048, 2048) if phone else (2048, 1024), things=(2048, 2048))
    scene.use_nodes = True; tree = scene.node_tree; tree.nodes.clear(); ni, nd, nc = tree.nodes.new('CompositorNodeImage'), tree.nodes.new('CompositorNodeDenoise'), tree.nodes.new('CompositorNodeComposite'); nd.use_hdr = True; tree.links.new(ni.outputs[0], nd.inputs[0]); tree.links.new(nd.outputs[0], nc.inputs[0]); scene.render.image_settings.file_format = 'OPEN_EXR'; scene.render.image_settings.color_depth = '16'
    for g, o in groups.items():
        for n in lights:
            im = bpy.data.images.new(g + n, *size[g], alpha=False, float_buffer=True); im.colorspace_settings.name = 'Non-Color'
            for m in o.data.materials: t = m.node_tree.nodes.get('bake') or m.node_tree.nodes.new('ShaderNodeTexImage'); t.name = 'bake'; t.image = im; m.node_tree.nodes.active = t
            only(n); scene.cycles.samples = 1400 if n == 'lamp' else 256 if g == 'wall' else 384; bpy.ops.object.select_all(action='DESELECT'); o.select_set(True); bpy.context.view_layer.objects.active = o; bpy.ops.object.bake(type='DIFFUSE'); print('BAKED', g, n, flush=True)
            ni.image = im; scene.render.resolution_x, scene.render.resolution_y = size[g]; scene.render.resolution_percentage = 100; f = os.path.join(out, 'tmp.exr'); scene.render.filepath = f; bpy.ops.render.render(write_still=True); r = bpy.data.images.load(f, check_existing=False); r.colorspace_settings.name = 'Non-Color'
            a = np.empty(size[g][0] * size[g][1] * 4, dtype=np.float32); r.pixels.foreach_get(a); np.save(os.path.join(out, g + '-' + n + '.npy'), a.reshape(size[g][1], size[g][0], 4)[::-1, :, :3].astype(np.float16)); bpy.data.images.remove(r); bpy.data.images.remove(im)
