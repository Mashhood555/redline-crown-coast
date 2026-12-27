"""REDLINE: Crown Coast world kit. Original buildings, plants and props, modelled by code.

Writes to the output folder: Models/*.fbx, Textures/*.png, kit.json (materials + sizes).
Every model: metres, origin at ground centre, front faces +Z in Unity, _LOD0/_LOD1 meshes.
Blender --background --factory-startup --python Tools/World/build_world_kit.py -- <output folder>
"""
import bpy, json, math, os, struct, sys, zlib
import numpy as np
from mathutils import Matrix, Vector

rng = np.random.default_rng(42)
N = 512
MATS, SIZES = {}, {}


# ------------------------------------------------------------------ textures
def png(path, a):
    a = (np.clip(a, 0, 1) * 255 + 0.5).astype(np.uint8)[::-1]
    h, w, c = a.shape
    raw = np.hstack([np.zeros((h, 1), np.uint8), a.reshape(h, -1)]).tobytes()
    chunk = lambda t, d: struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d))
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, {3: 2, 4: 6}[c], 0, 0, 0))
                + chunk(b"IDAT", zlib.compress(raw, 6)) + chunk(b"IEND", b""))


def noise(n, base, octaves=4, seed=0):
    r = np.random.default_rng(seed); out = np.zeros((n, n)); amp = 1
    for o in range(octaves):
        c = base * 2 ** o; g = r.random((c, c)); f = np.arange(n) * c / n; i = f.astype(int); t = f - i; t = t * t * (3 - 2 * t)
        a = g[i % c] * (1 - t)[:, None] + g[(i + 1) % c] * t[:, None]
        out += amp * (a[:, i % c] * (1 - t) + a[:, (i + 1) % c] * t); amp *= 0.5
    return (out - out.min()) / (out.max() - out.min())


def tex(name, col, smooth, metal, height, alpha=None, bump=2.0):
    """Saves colour, normal and mask (R metallic, A smoothness) maps."""
    h = np.broadcast_to(height, col.shape[:2]).astype(float)
    dx = (np.roll(h, -1, 1) - np.roll(h, 1, 1)) * bump; dy = (np.roll(h, -1, 0) - np.roll(h, 1, 0)) * bump
    n = np.stack([-dx, -dy, np.ones_like(h)], -1); n /= np.linalg.norm(n, axis=-1, keepdims=True)
    c = col if alpha is None else np.dstack([col, alpha])
    png(os.path.join(TEX, name + "_color.png"), c)
    png(os.path.join(TEX, name + "_normal.png"), n * 0.5 + 0.5)
    m = np.zeros(h.shape + (4,)); m[..., 0] = m[..., 1] = m[..., 2] = metal; m[..., 3] = smooth
    png(os.path.join(TEX, name + "_mask.png"), m)


def rgb(*c):
    return np.array(c, float)


def make_textures():
    y, x = np.mgrid[0:N, 0:N] / N
    fine, big = noise(N, 32, 4, 1), noise(N, 4, 5, 2)
    # 4 bays x 4 floors on every facade tile (12 m x 13.2 m)
    bx, by = (x * 4) % 1, (y * 4) % 1
    cell = (x * 4).astype(int) + 4 * (y * 4).astype(int)
    inside = lambda a, b, c, d: (bx > a) & (bx < b) & (by > c) & (by < d)
    var = np.random.default_rng(3).random(16)[cell]
    # glass tower
    px = (x * 8) % 1; pane = np.random.default_rng(4).random(32)[(x * 8).astype(int) + 8 * (y * 4).astype(int)]
    frame = (px < 0.045) | (px > 0.955) | (by < 0.03) | (by > 0.97); band = by < 0.22
    col = rgb(.16, .27, .34) * (0.75 + 0.5 * pane)[..., None] + rgb(.05, .07, .08) * by[..., None]
    col = np.where(band[..., None], rgb(.10, .15, .19), col); col = np.where(frame[..., None], rgb(.55, .58, .60), col)
    tex("facade_glass", col, np.where(frame, .55, np.where(band, .75, .93)), np.where(frame, .8, .35), np.where(frame, 1, .4))
    # office: concrete bands with ribbon windows
    win = (by > .30) & (by < .80); mull = (np.abs(((x * 8) % 1) - .5) > .46) & win
    col = rgb(.72, .70, .66) * (.86 + .2 * fine)[..., None]
    col = np.where(win[..., None], rgb(.10, .15, .19) * (.7 + .8 * pane)[..., None], col); col = np.where(mull[..., None], rgb(.35, .36, .37), col)
    tex("facade_office", col, np.where(win & ~mull, .92, .2), 0, np.where(win, .2, 1))
    # mediterranean stucco: tinted per material, so walls stay near white
    w = inside(.30, .70, .22, .80); fr = inside(.27, .73, .19, .83) & ~w
    sh = (inside(.09, .27, .20, .82) | inside(.73, .91, .20, .82)); sill = inside(.05, .95, .13, .17)
    col = np.ones((N, N, 3)) * (.90 + .1 * fine - .10 * big)[..., None]
    col = np.where(w[..., None], rgb(.10, .14, .17) * (.7 + .9 * var)[..., None], col); col = np.where(fr[..., None], rgb(.93, .92, .88), col)
    slat = .8 + .2 * ((y * 4 * 22) % 1 > .4)
    col = np.where(sh[..., None], rgb(.20, .36, .38) * slat[..., None], col); col = np.where(sill[..., None], rgb(.80, .77, .70), col)
    cross = w & ((np.abs(bx - .5) < .014) | (np.abs(by - .55) < .010)); col = np.where(cross[..., None], rgb(.9, .9, .87), col)
    tex("facade_med", col, np.where(w & ~cross, .9, .12), 0, np.where(w, .1, np.where(sh | sill | fr, 1, .75)))
    # shop fronts: 4 bays, one 4 m floor
    aw = np.array([[.70, .16, .12], [.12, .34, .42], [.84, .62, .20], [.16, .40, .26]])[(x * 4).astype(int)]
    glass = (bx > .07) & (bx < .93) & (y > .10) & (y < .66); door = glass & (np.abs(bx - .72) < .11)
    col = rgb(.62, .59, .54) * (.85 + .2 * fine)[..., None]
    col = np.where(glass[..., None], rgb(.13, .17, .19) + rgb(.30, .24, .13) * (big * (y < .5))[..., None], col)
    col = np.where((door & (np.abs(np.abs(bx - .72) - .10) < .012))[..., None], rgb(.7, .7, .7), col)
    st = (y > .66) & (y < .80) & (bx > .04) & (bx < .96); stripe = ((x * 4 * 9) % 1) > .5
    col = np.where(st[..., None], np.where(stripe[..., None], aw, .92), col); sg = (y > .83) & (y < .95) & (bx > .08) & (bx < .92)
    col = np.where(sg[..., None], aw * .75, col)
    tex("facade_shop", col, np.where(glass, .9, .2), 0, np.where(glass, .1, np.where(st, 1, .6)))
    # corrugated metal, tinted per material
    wave = .5 + .5 * np.sin(x * 2 * np.pi * 24); seam = (np.abs(((y * 3) % 1) - .5) > .485)
    col = np.ones((N, N, 3)) * (.80 + .14 * wave - .22 * big * noise(N, 8, 3, 6) - .25 * seam)[..., None]
    tex("metal_corrugated", col, .42 - .15 * big, .25, wave, bump=1.2)
    # roof tiles, roof gravel, paving, plain plaster, rock, bark
    u, v = x * 10, y * 8; row = v.astype(int); arc = np.abs(np.sin(np.pi * u)); lip = v % 1
    tone = np.random.default_rng(8).random((8, 10))[row, u.astype(int)]
    col = rgb(.62, .27, .15) * (.65 + .35 * arc)[..., None] * (.75 + .4 * tone)[..., None] * (.65 + .35 * np.minimum(1, lip * 5))[..., None]
    tex("roof_tile", col, .15, 0, arc * .7 + lip * .5, bump=3)
    col = rgb(.50, .49, .47) * (.75 + .45 * noise(N, 64, 3, 9))[..., None]; tex("roof_flat", col, .1, 0, fine)
    gx, gy = (x * 8) % 1, (y * 8) % 1; gap = (gx < .03) | (gy < .03)
    t2 = np.random.default_rng(10).random((8, 8))[(y * 8).astype(int), (x * 8).astype(int)]
    col = rgb(.60, .57, .52) * (.80 + .16 * t2 + .16 * fine)[..., None]; col = np.where(gap[..., None], rgb(.36, .34, .31), col)
    tex("paving", col, .18, 0, np.where(gap, 0, .8 + .2 * fine))
    r1 = np.abs(noise(N, 5, 6, 12) - .5) * 2
    tex("rock", rgb(.47, .44, .39) * (.55 + .6 * noise(N, 6, 6, 11))[..., None] * (.88 + .12 * np.minimum(1, r1 * 6))[..., None], .12, 0, noise(N, 6, 6, 11), bump=5)
    ring = np.abs(np.sin(y * np.pi * 10 + 1.5 * noise(N, 4, 3, 14)))
    tex("bark_palm", rgb(.42, .33, .24) * (.55 + .5 * ring)[..., None] * (.8 + .3 * fine)[..., None], .08, 0, ring, bump=3)
    st = noise(N, 6, 4, 15)[:, (np.arange(N) * 5) % N]
    tex("bark", rgb(.34, .26, .20) * (.45 + .8 * st)[..., None], .08, 0, st, bump=4)
    # leaves: drawn as many small strokes on a transparent card
    leaves("leaf_broad", 430, (.030, .0125), [(.17, .27, .09), (.27, .37, .13), (.12, .21, .07)], .47, 20)
    leaves("leaf_olive", 620, (.026, .0065), [(.30, .36, .22), (.40, .46, .31), (.22, .29, .16)], .47, 21)
    leaves("leaf_pine", 1500, (.050, .0028), [(.20, .33, .14), (.27, .41, .18), (.14, .25, .11)], .47, 22)
    frond()


def stroke(col, alp, cx, cy, ang, L, W, c):
    r = int((L + .01) * N) + 2; i, j = int(cy * N), int(cx * N)
    a, b, e, f = max(i - r, 0), min(i + r, N), max(j - r, 0), min(j + r, N)
    if a >= b or e >= f:
        return
    yy, xx = np.mgrid[a:b, e:f] / N; dx, dy = xx - cx, yy - cy
    u = dx * math.cos(ang) + dy * math.sin(ang); v = -dx * math.sin(ang) + dy * math.cos(ang)
    m = (u / L) ** 2 + (v / (W * (1.05 - .5 * u / L))) ** 2 < 1
    col[a:b, e:f][m] = np.array(c) * (1.12 - .25 * (np.abs(v[m]) < W * .15) + .15 * u[m] / L)[:, None]; alp[a:b, e:f][m] = 1


def leaves(name, count, size, tones, radius, seed):
    r = np.random.default_rng(seed); col = np.ones((N, N, 3)) * np.array(tones[2]); alp = np.zeros((N, N))
    for k in range(count):
        q = radius * r.random() ** .55; t = r.random() * 2 * np.pi; wob = 1 - .22 * abs(math.sin(2.5 * t + 1))
        shade = .55 + .6 * k / count
        stroke(col, alp, .5 + q * wob * math.cos(t), .5 + q * wob * math.sin(t), t + r.normal() * .9, size[0] * r.uniform(.7, 1.25), size[1], np.array(tones[r.integers(3)]) * shade)
    tex(name, col, .22, 0, alp * .5, alp)


def frond():
    r = np.random.default_rng(30); col = np.ones((N, N, 3)) * np.array((.17, .25, .08)); alp = np.zeros((N, N))
    for k in range(46):
        v = .03 + .93 * k / 46; ln = .43 * math.sin(math.pi * min(1, .16 + .86 * (1 - v)) ** .8) ** .7
        for s in (-1, 1):
            a = math.pi / 2 - s * (1.02 - .45 * v) + r.normal() * .05
            stroke(col, alp, .5 + math.cos(a) * ln * .5, v + math.sin(a) * ln * .5, a, ln * .52, .0085, np.array((.24, .34, .11)) * r.uniform(.75, 1.2))
    m = np.abs(np.arange(N) / N - .5) < .009; col[:, m] = (.42, .42, .20); alp[:int(N * .97), m] = 1
    tex("leaf_palm", col, .3, 0, alp * .5, alp)


# ------------------------------------------------------------------ materials
def mat(name, t=None, color=(1, 1, 1), smooth=.2, metal=0., clip=False, emit=None):
    if name not in MATS:
        MATS[name] = dict(texture=t, color=list(color), smoothness=smooth, metallic=metal, alphaClip=clip, doubleSided=clip, emission=list(emit) if emit else None)
        m = bpy.data.materials.new("WK_" + name); m.use_nodes = True; nt = m.node_tree
        b = next(n for n in nt.nodes if n.type == "BSDF_PRINCIPLED")
        b.inputs["Base Color"].default_value = (*color, 1); b.inputs["Roughness"].default_value = 1 - smooth; b.inputs["Metallic"].default_value = metal
        if t:
            im = nt.nodes.new("ShaderNodeTexImage"); im.image = bpy.data.images.load(os.path.join(TEX, t + "_color.png"), check_existing=True)
            mx = nt.nodes.new("ShaderNodeVectorMath"); mx.operation = "MULTIPLY"; mx.inputs[1].default_value = color
            nt.links.new(im.outputs[0], mx.inputs[0]); nt.links.new(mx.outputs[0], b.inputs["Base Color"])
            k = nt.nodes.new("ShaderNodeTexImage"); k.image = bpy.data.images.load(os.path.join(TEX, t + "_mask.png"), check_existing=True); k.image.colorspace_settings.name = "Non-Color"
            inv = nt.nodes.new("ShaderNodeMath"); inv.operation = "SUBTRACT"; inv.inputs[0].default_value = 1
            nt.links.new(k.outputs[1], inv.inputs[1]); nt.links.new(inv.outputs[0], b.inputs["Roughness"])
            if clip:
                g = nt.nodes.new("ShaderNodeMath"); g.operation = "GREATER_THAN"; g.inputs[1].default_value = .4
                nt.links.new(im.outputs[1], g.inputs[0]); nt.links.new(g.outputs[0], b.inputs["Alpha"])
        if emit:
            b.inputs["Emission Color"].default_value = (*emit, 1); b.inputs["Emission Strength"].default_value = 1
    return name


# ------------------------------------------------------------------ mesh builder
class Shape:
    def __init__(s):
        s.v, s.f, s.uv, s.m, s.n = [], [], [], [], []

    def quad(s, pts, uv, m, n=None):
        k = len(s.v); s.v += [tuple(p) for p in pts]; s.f.append(tuple(range(k, k + len(pts)))); s.uv += uv; s.m.append(m)
        if n is None:
            a = np.cross(np.subtract(pts[1], pts[0]), np.subtract(pts[-1], pts[0])); n = [a / (np.linalg.norm(a) + 1e-9)] * len(pts)
        s.n += [tuple(q) for q in n]

    def box(s, c, d, m, top=None, tile=(12, 13.2), bottom=False, rot=0., v0=0.):
        """c: centre of the base, d: width (x), depth (y), height."""
        (x, y, z), (w, l, h) = c, d; R = Matrix.Rotation(rot, 3, "Z")
        P = lambda a, b, e: tuple(Vector((x, y, z)) + R @ Vector((a * w / 2, b * l / 2, e * h)))
        for (a, b), ln in ((((-1, -1), (1, -1)), w), (((1, -1), (1, 1)), l), (((1, 1), (-1, 1)), w), (((-1, 1), (-1, -1)), l)):
            u, t = ln / tile[0], h / tile[1]
            s.quad([P(*a, 0), P(*b, 0), P(*b, 1), P(*a, 1)], [(0, v0), (u, v0), (u, v0 + t), (0, v0 + t)], m)
        t = 6.0
        s.quad([P(-1, -1, 1), P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1)], [(0, 0), (w / t, 0), (w / t, l / t), (0, l / t)], top or m)
        if bottom:
            s.quad([P(-1, 1, 0), P(1, 1, 0), P(1, -1, 0), P(-1, -1, 0)], [(0, 0), (w / t, 0), (w / t, l / t), (0, l / t)], top or m)

    def tube(s, path, radii, sides, m, uvh=2.0, cap=True):
        rings = []; L = 0
        for i, (p, r) in enumerate(zip(path, radii)):
            d = Vector(path[min(i + 1, len(path) - 1)]) - Vector(path[max(i - 1, 0)]); q = d.to_track_quat("Z", "Y").to_matrix()
            if i: L += (Vector(p) - Vector(path[i - 1])).length
            rings.append(([Vector(p) + q @ Vector((math.cos(2 * math.pi * k / sides) * r, math.sin(2 * math.pi * k / sides) * r, 0)) for k in range(sides)],
                          [q @ Vector((math.cos(2 * math.pi * k / sides), math.sin(2 * math.pi * k / sides), 0)) for k in range(sides)], L / uvh))
        for (a, na, la), (b, nb, lb) in zip(rings, rings[1:]):
            for k in range(sides):
                j = (k + 1) % sides
                s.quad([a[k], a[j], b[j], b[k]], [(k / sides, la), ((k + 1) / sides, la), ((k + 1) / sides, lb), (k / sides, lb)], m, [na[k], na[j], nb[j], nb[k]])
        if cap:
            s.quad(rings[-1][0], [(.5 + .5 * math.cos(2 * math.pi * k / sides), .5 + .5 * math.sin(2 * math.pi * k / sides)) for k in range(sides)], m)

    def obj(s, name):
        me = bpy.data.meshes.new(name); me.from_pydata(s.v, [], s.f)
        for m in dict.fromkeys(s.m):
            me.materials.append(bpy.data.materials["WK_" + m])
        idx = {m: i for i, m in enumerate(dict.fromkeys(s.m))}
        me.polygons.foreach_set("material_index", [idx[m] for m in s.m]); me.polygons.foreach_set("use_smooth", [True] * len(s.f))
        uv = me.uv_layers.new(name="UVMap"); uv.data.foreach_set("uv", [c for t in s.uv for c in t])
        me.normals_split_custom_set([Vector(n).normalized() for n in s.n]); me.update()
        o = bpy.data.objects.new(name, me); bpy.context.scene.collection.objects.link(o)
        return o


def emit_model(name, lods, kind):
    objs = [s.obj("%s_LOD%d" % (name, i)) for i, s in enumerate(lods)]
    a = np.array(lods[0].v); lo, hi = a.min(0), a.max(0)
    tr = [sum(len(f) - 2 for f in s.f) for s in lods]
    SIZES[name] = dict(kind=kind, width=round(float(hi[0] - lo[0]), 2), depth=round(float(hi[1] - lo[1]), 2), height=round(float(hi[2]), 2), triangles=tr)
    bpy.ops.object.select_all(action="DESELECT")
    for o in objs: o.select_set(True)
    bpy.ops.export_scene.fbx(filepath=os.path.join(MOD, name + ".fbx"), use_selection=True, object_types={"MESH"}, axis_forward="-Z", axis_up="Y",
                             apply_scale_options="FBX_SCALE_ALL", bake_space_transform=True, mesh_smooth_type="OFF", bake_anim=False, path_mode="STRIP")
    for o in objs[1:]:
        o.hide_render = True
    return objs[0]


# ------------------------------------------------------------------ buildings
def roof_bits(s, w, d, z, seed, metal="Metal_Light"):
    r = np.random.default_rng(seed)
    t = .35
    for c, q in (((0, -d / 2 + t / 2), (w, t)), ((0, d / 2 - t / 2), (w, t)), ((-w / 2 + t / 2, 0), (t, d - 2 * t)), ((w / 2 - t / 2, 0), (t, d - 2 * t))):
        s.box((c[0], c[1], z), (q[0], q[1], 1.0), "Plaster")
    for _ in range(r.integers(2, 5)):
        bw, bd, bh = r.uniform(1.6, 4), r.uniform(1.6, 3.4), r.uniform(1.1, 2.4)
        s.box((r.uniform(-.5, .5) * (w - bw - 2), r.uniform(-.5, .5) * (d - bd - 2), z), (bw, bd, bh), metal, metal)


def tower(name, w, d, floors, facade, setbacks, podium, seed, crown=None):
    F = 3.3; out = []
    for lod in range(2):
        s = Shape(); s.box((0, 0, -3), (w + podium, d + podium, 3), "Plaster")
        s.box((0, 0, 0), (w + podium, d + podium, 4), "Shop", "Roof_Flat", (12, 4))
        s.box((0, 0, 4), (w + podium, d + podium, F), facade, "Roof_Flat"); z, a, b = 4 + F, w, d
        for k, (share, shrink) in enumerate(setbacks):
            h = round(floors * share) * F; s.box((0, 0, z), (a, b, h), facade, "Roof_Flat"); z += h
            if k < len(setbacks) - 1:
                if lod == 0: s.box((0, 0, z), (a, b, .5), "Plaster", "Roof_Flat")
                a, b = a - shrink, b - shrink
        if lod == 0:
            roof_bits(s, a, b, z, seed)
            for i in range(int(w // 6)):
                s.box((-w / 2 + 3 + i * 6, -(d + podium) / 2 - .5, 3.6), (3.4, 1.4, .18), "Metal_Dark", bottom=True)
            if crown == "fins":
                for i in (-1, 1): s.box((i * (a / 2 - .4), 0, z), (.5, b, 7), "Metal_Light")
            if crown == "mast":
                s.tube([(0, 0, z), (0, 0, z + 9), (0, 0, z + 18)], [.45, .25, .08], 6, "Metal_Light")
        out.append(s)
    return emit_model(name, out, "building")


def med(name, w, d, floors, wall, seed, roof="hip", balcony=True, shop=True):
    F = 3.3; out = []
    for lod in range(2):
        s = Shape(); s.box((0, 0, -3), (w, d, 3), "Plaster"); z = 0
        if shop: s.box((0, 0, 0), (w, d, 4), "Shop", "Roof_Flat", (12, 4)); z = 4
        s.box((0, 0, z), (w, d, floors * F), wall, "Roof_Flat"); top = z + floors * F
        if lod == 0 and balcony:
            for f in range(floors):
                for i in range(int(w // 6)):
                    if (i + f + seed) % 3 == 0: continue
                    x = -w / 2 + 3 + i * 6 - (w % 6) * 0; y = -d / 2 - .6; q = z + f * F + .1
                    s.box((x, y, q), (3.6, 1.2, .16), "Plaster", bottom=True)
                    for a in ((0, -.57, 3.6, .05), (-1.77, 0, .05, 1.2), (1.77, 0, .05, 1.2)):
                        s.box((x + a[0], y + a[1], q + .95), (a[2], a[3], .07), "Metal_Dark")
                        n = int(max(a[2], a[3]) / .45)
                        for k in range(n + 1):
                            t = (k / n - .5) * .98 if n else 0
                            s.box((x + a[0] + (t * a[2] if a[2] > .1 else 0), y + a[1] + (t * a[3] if a[3] > .1 else 0), q + .16), (.035, .035, .8), "Metal_Dark")
        if roof == "hip":
            e = .7; W, D = w / 2 + e, d / 2 + e; rh = min(w, d) * .22; g = max(0, W - D) if W > D else 0; gy = max(0, D - W) if D > W else 0
            s.box((0, 0, top - .12), (w + 2 * e, d + 2 * e, .14), "Plaster", bottom=True); t0 = top + .02
            A, B, C, E = (-W, -D, t0), (W, -D, t0), (W, D, t0), (-W, D, t0); r1, r2 = (-g, -gy, t0 + rh), (g, gy, t0 + rh)
            sl = math.hypot(min(W, D), rh) / 4
            if W >= D: faces = [(A, B, r2, r1), (C, E, r1, r2), (B, C, r2), (E, A, r1)]
            else: faces = [(B, C, r2, r1), (E, A, r1, r2), (A, B, r1), (C, E, r2)]
            for q in faces:
                L = np.linalg.norm(np.subtract(q[1], q[0])) / 5
                s.quad(q, [(0, 0), (L, 0), (L * .7, sl), (L * .3, sl)] if len(q) == 4 else [(0, 0), (L, 0), (L / 2, sl)], "Roof_Tile")
            if lod == 0:
                s.box((w * .28, d * .1, top), (1.1, .9, rh + 1.0), "Plaster")
        elif lod == 0:
            roof_bits(s, w, d, top, seed)
        out.append(s)
    return emit_model(name, out, "building")


def warehouse(name, w, d, h, wall):
    out = []
    for lod in range(2):
        s = Shape(); s.box((0, 0, -3), (w, d, 3), "Plaster"); s.box((0, 0, 0), (w, d, .9), "Plaster"); s.box((0, 0, .9), (w, d, h - .9), wall, wall, (8, 6))
        r = w * .13; e = .5
        for a in (-1, 1):
            p = [(a * (w / 2 + e), -d / 2 - e, h - .1), (a * (w / 2 + e), d / 2 + e, h - .1), (0, d / 2 + e, h + r), (0, -d / 2 - e, h + r)]
            s.quad(p if a > 0 else p[::-1], [(0, 0), (d / 8, 0), (d / 8, w / 12), (0, w / 12)] if a > 0 else [(0, w / 12), (d / 8, w / 12), (d / 8, 0), (0, 0)], "Metal_Roof")
        for y, k in ((-d / 2, 1), (d / 2, -1)):
            t = [(-k * w / 2, y, h), (k * w / 2, y, h), (0, y, h + r)]; s.quad(t, [(0, 0), (w / 8, 0), (w / 16, r / 6)], wall)
        n = max(2, int(w // 11))
        for i in range(n):
            x = (i + .5 - n / 2) * w / n
            s.box((x, -d / 2 - .06, 0), (4.6, .25, 5), "Metal_Dark", tile=(8, 6))
            if lod == 0: s.box((x, -d / 2 - .9, 5.3), (5.6, 1.9, .2), "Metal_Light", bottom=True); s.box((x + 3.3, -d / 2 - .12, 0), (.3, .4, 1.1), "Yellow")
        if lod == 0:
            for i in range(int(d // 14)):
                s.box((0, -d / 2 + 8 + i * 14, h + r - .4), (1.6, 1.6, 1.5), "Metal_Light")
        out.append(s)
    return emit_model(name, out, "building")


# ------------------------------------------------------------------ plants
def card(s, c, n, size, m, spin, normal):
    n = Vector(n).normalized(); q = n.to_track_quat("Z", "Y").to_matrix() @ Matrix.Rotation(spin, 3, "Z"); h = size / 2
    p = [Vector(c) + q @ Vector(v) for v in ((-h, -h, 0), (h, -h, 0), (h, h, 0), (-h, h, 0))]
    s.quad(p, [(0, 0), (1, 0), (1, 1), (0, 1)], m, [normal(v) for v in p])


def crown(s, centre, radii, count, size, m, r, shell=.62):
    C = Vector(centre)
    nf = lambda v: ((v.x - C.x) / radii[0], (v.y - C.y) / radii[1], (v.z - C.z) / radii[2] + .35)
    for _ in range(count):
        d = Vector(r.normal(size=3)).normalized(); k = r.uniform(shell, .95); p = C + Vector((d.x * radii[0], d.y * radii[1], d.z * radii[2])) * k
        card(s, p, d * 1.1 + Vector(r.normal(size=3)) * .35, size * r.uniform(.8, 1.2), m, r.uniform(0, 6.28), nf)


def tree(name, height, seed, leaf, bark, blobs, trunk, cards, size):
    out = []
    for lod in range(2):
        r = np.random.default_rng(seed); s = Shape(); bend = r.normal(size=2) * height * .03
        top = height * trunk; path = [(bend[0] * t * t, bend[1] * t * t, -.6 + t * (top + .6)) for t in (np.linspace(0, 1, 5) if lod == 0 else (0, 1))]
        rad = np.linspace(height * .026, height * .012, len(path)); s.tube(path, rad, 7 if lod == 0 else 4, bark, 2, False)
        end = Vector(path[-1])
        for (bx, by, bz), rr, share in blobs:
            c = (bx * height + bend[0], by * height + bend[1], bz * height)
            if lod == 0 and (bx or by):
                s.tube([end - Vector((0, 0, height * .1)), Vector(c) - Vector((0, 0, rr[2] * height * .4))], [height * .012, height * .006], 5, bark, 2, False)
            n = int(cards * share) if lod == 0 else max(3, int(cards * share * .32))
            crown(s, c, [q * height for q in rr], n, size * (1 if lod == 0 else 1.65), leaf, r)
        out.append(s)
    return emit_model(name, out, "tree")


def palm(name, height, seed, lean):
    out = []
    for lod in range(2):
        r = np.random.default_rng(seed); s = Shape(); ts = np.linspace(0, 1, 8 if lod == 0 else 3)
        path = [(lean * t ** 1.8, .15 * lean * t, -.6 + t * (height + .6)) for t in ts]; s.tube(path, .23 - .09 * ts + .10 * (ts < .08), 8 if lod == 0 else 5, "Bark_Palm", 2.4)
        top = Vector(path[-1]); cnt = 22 if lod == 0 else 12; seg = 5 if lod == 0 else 3
        for i in range(cnt):
            a = i * 2.399 + r.normal() * .15; up = 1.05 - 1.35 * (i / cnt) + r.normal() * .06; L = r.uniform(2.9, 3.6) * (1 - .15 * (i < 4)); wd = 1.45 * (1 if lod == 0 else 1.35)
            H = Vector((math.cos(a), math.sin(a), 0)); side = Vector((-H.y, H.x, 0)); p = top.copy(); prev = None
            for k in range(seg + 1):
                t = k / seg; ang = up - 1.75 * t ** 1.25; drop = Vector((0, 0, -.16 * wd)); row = (p + side * wd / 2 + drop, p.copy(), p - side * wd / 2 + drop, t)
                if prev:
                    for x0, x1, u0, u1 in ((0, 1, 0, .5), (1, 2, .5, 1)):
                        nn = (H * .5 * math.sin(max(0, -ang)) + Vector((0, 0, 1))).normalized() + H * .25
                        s.quad([prev[x0], prev[x1], row[x1], row[x0]], [(u0, prev[3]), (u1, prev[3]), (u1, t), (u0, t)], "Leaf_Palm", [nn] * 4)
                prev = row; p = p + (H * math.cos(ang) + Vector((0, 0, math.sin(ang)))) * L / seg
        out.append(s)
    return emit_model(name, out, "tree")


def rock(name, size, seed):
    import bmesh
    out = []
    for sub in (3, 1):
        r = np.random.default_rng(seed); bm = bmesh.new(); bmesh.ops.create_icosphere(bm, subdivisions=sub, radius=1); D = r.normal(size=(7, 3)); D /= np.linalg.norm(D, axis=1)[:, None]; cut = r.uniform(.55, .9, 7)
        s = Shape()
        for v in bm.verts:
            c = np.array(v.co)
            for d, k in zip(D, cut):
                e = c @ d - k
                if e > 0: c = c - d * e * .9
            c = c * (1 + .10 * math.sin(3.1 * c[0] + seed) * math.cos(2.7 * c[1]) + .05 * math.sin(7 * c[2] + 5 * c[0]))
            v.co = Vector(c * size) + Vector((0, 0, size[2] * .35))
        for f in bm.faces:
            p = [v.co.copy() for v in f.verts]; n = f.normal; ax = max(range(3), key=lambda i: abs((p[1] - p[0]).cross(p[2] - p[0])[i])); u, w = [(1, 2), (0, 2), (0, 1)][ax]
            s.quad(p, [(q[u] / 3, q[w] / 3) for q in p], "Rock")
        bm.free(); out.append(s)
    return emit_model(name, out, "rock")


# ------------------------------------------------------------------ props
def props():
    def one(name, fn, kind="prop"):
        out = []
        for lod in range(2):
            s = Shape(); fn(s, lod); out.append(s)
        return emit_model(name, out, kind)

    def lamp(s, lod):
        k = 8 if lod == 0 else 4
        s.tube([(0, 0, -.5), (0, 0, 7.2), (0, -.5, 8.0), (0, -1.9, 8.3)], [.10, .07, .055, .05], k, "Metal_Dark"); s.box((0, -2.2, 8.22), (.34, 1.0, .14), "Metal_Dark", bottom=True); s.box((0, -2.2, 8.19), (.26, .8, .03), "Lamp", bottom=True)
        if lod == 0: s.tube([(0, 0, -.2), (0, 0, .7)], [.17, .15], 8, "Metal_Dark")

    def billboard(s, lod):
        for x in (-3.2, 3.2): s.tube([(x, 0, -1), (x, 0, 5)], [.18, .16], 8 if lod == 0 else 4, "Metal_Dark")
        s.box((0, 0, 4), (11, .5, 5), "Metal_Dark"); s.quad([(-5.3, -.27, 4.2), (5.3, -.27, 4.2), (5.3, -.27, 8.8), (-5.3, -.27, 8.8)], [(0, 0), (1, 0), (1, 1), (0, 1)], "Billboard")
        if lod == 0:
            for x in (-3, 0, 3): s.box((x, -1.1, 3.7), (.12, 1.7, .08), "Metal_Dark", bottom=True); s.box((x, -1.95, 3.7), (.5, .3, .22), "Lamp", bottom=True)

    def chevron(s, lod):
        s.box((0, 0, -.4), (.09, .09, 1.6), "Metal_Light"); s.box((0, -.05, .75), (1.5, .05, .75), "Yellow")
        for x in (-.45, .05, .55):
            for a in (-1, 1): s.quad([(x - .16, -.08, 1.125), (x + .02, -.08, 1.125), (x - .16, -.08, 1.125 + a * .33), (x - .34, -.08, 1.125 + a * .33)][::(1 if a > 0 else -1)], [(0, 0)] * 4, "Black")

    def bench(s, lod):
        s.box((0, 0, .42), (1.8, .5, .07), "Wood", bottom=True); s.box((0, .24, .55), (1.8, .06, .4), "Wood")
        for x in (-.75, .75): s.box((x, 0, 0), (.08, .45, .45), "Metal_Dark")

    def container(tint):
        def f(s, lod):
            s.box((0, 0, .02), (2.44, 12.2, 2.57), tint, tint, (4.8, 3)); 
            if lod == 0:
                for x in (-1.19, 1.19):
                    for y in (-6.07, 6.07): s.box((x, y, 0), (.14, .14, 2.62), tint)
                for x in (-.7, -.25, .25, .7): s.box((x, -6.14, .15), (.05, .06, 2.3), "Metal_Light")
        return f

    def tank(s, lod):
        k = 20 if lod == 0 else 10; s.tube([(0, 0, -2), (0, 0, 9.5), (0, 0, 10.8)], [7, 7, 1.0], k, "White_Metal", 6)
        if lod == 0:
            for z in (3.2, 6.4, 9.4): s.tube([(0, 0, z), (0, 0, z + .15)], [7.08, 7.08], k, "Metal_Dark", 6, False)
            s.box((0, -7.4, 0), (.7, .5, 10), "Metal_Dark")

    def crane(s, lod):
        H, G = 34, 24
        for x in (-9, 9):
            for y in (-G / 2, G / 2): s.box((x, y, 0), (1.3, 1.3, H), "Crane"); s.box((x, y, 0), (2.6, 4.2, 1.8), "Metal_Dark")
            s.box((x, 0, H - 1.6), (1.2, G, 1.6), "Crane", bottom=True); s.box((x, 0, 13), (.9, G, 1.0), "Crane", bottom=True)
        for y in (-G / 2, G / 2): s.box((0, y, H - 1.2), (19, 1.0, 1.2), "Crane", bottom=True)
        for x in (-2.4, 2.4): s.box((x, -13, H), (1.0, 74, 1.9), "Crane", bottom=True)
        s.box((0, 14, H + 1.9), (6, 9, 4), "White_Metal"); s.tube([(0, G / 2 - 3, H), (0, G / 2 - 6, H + 17)], [.7, .4], 6, "Crane")
        for y, a in ((-46, 1), (20, 1)): s.tube([(0, G / 2 - 6, H + 17), (0, y, H + 1.8)], [.14, .14], 5, "Metal_Dark")
        s.box((0, -26, H - 1.2), (4.5, 5, 1.3), "Metal_Light", bottom=True); s.box((0, -26, 20), (2.6, 12, .8), "Yellow", bottom=True)
        for x in (-1, 1): s.box((x, -26, 20.8), (.08, .08, H - 22), "Metal_Dark")

    def chimney(s, lod):
        s.tube([(0, 0, -2), (0, 0, 40)], [2.6, 1.6], 16 if lod == 0 else 8, "White_Metal", 6)
        for z in (31, 36): q = 2.6 - (z + 2) / 42; s.tube([(0, 0, z), (0, 0, z + 2.4)], [q + .05, q - .01], 16 if lod == 0 else 8, "Red", 6, False)

    def shelter(s, lod):
        for x in (-1.9, 1.9): s.box((x, .55, 0), (.1, .1, 2.5), "Metal_Dark")
        s.box((0, 0, 2.5), (4.4, 1.7, .12), "Metal_Dark", bottom=True); s.box((0, .6, .3), (3.7, .04, 2.0), "Glass_Clear"); s.box((0, .25, .45), (3, .4, .07), "Wood", bottom=True)

    def wall(s, lod):
        s.box((0, 0, -1.5), (8, .45, 2.4), "Stone", "Stone", (3, 3))

    o = [one("Street_Lamp", lamp), one("Billboard", billboard), one("Chevron_Sign", chevron), one("Bench", bench), one("Bus_Shelter", shelter), one("Stone_Wall", wall),
         one("Storage_Tank", tank, "industrial"), one("Harbour_Crane", crane, "industrial"), one("Chimney", chimney, "industrial")]
    o += [one("Container_" + n, container("Container_" + n), "industrial") for n in ("Red", "Blue", "Green", "Orange", "Grey")]
    return o


def billboard_texture():
    """Original artwork: sunset, sea and the game's name in block letters."""
    H, W = 256, 512; y, x = np.mgrid[0:H, 0:W] / H; t = y[..., None]
    col = rgb(.95, .45, .25) * (1 - t) + rgb(.18, .20, .42) * t; sun = np.hypot(x - 1.5, y - .42) < .20; col = np.where(sun[..., None], rgb(1, .86, .45), col)
    col = np.where((y < .30)[..., None], rgb(.06, .32, .42) + rgb(.35, .25, .12) * ((np.sin(y * 160) > .55) & (np.abs(x - 1.5) < .3))[..., None], col)
    font = {"R": "1110 1001 1110 1010 1001", "E": "1111 1000 1110 1000 1111", "D": "1110 1001 1001 1001 1110", "L": "1000 1000 1000 1000 1111", "I": "111 010 010 010 111", "N": "1001 1101 1011 1001 1001",
            "C": "0111 1000 1000 1000 0111", "O": "0110 1001 1001 1001 0110", "W": "10001 10001 10101 11011 10001", "A": "0110 1001 1111 1001 1001", "S": "0111 1000 0110 0001 1110", "T": "111 010 010 010 010"}
    def text(word, x0, y0, p):
        for ch in word:
            rows = font.get(ch, "00 00 00 00 00").split()
            for i, row in enumerate(rows):
                for j, b in enumerate(row):
                    if b == "1": col[y0 - (i + 1) * p:y0 - i * p, x0 + j * p:x0 + (j + 1) * p] = 1
            x0 += (len(rows[0]) + 1) * p
    text("REDLINE", 36, 200, 10); text("CROWN COAST", 38, 122, 5)
    tex("billboard", np.array(col), .3, 0, 0)


def build(out):
    global TEX, MOD
    TEX, MOD = os.path.join(out, "Textures"), os.path.join(out, "Models"); os.makedirs(TEX, exist_ok=True); os.makedirs(MOD, exist_ok=True)
    for o in list(bpy.data.objects): bpy.data.objects.remove(o, do_unlink=True)
    make_textures(); billboard_texture()
    for n, t in (("Glass_Blue", (1, 1, 1)), ("Glass_Green", (.85, 1.1, .95)), ("Glass_Bronze", (1.5, 1.12, .85))): mat(n, "facade_glass", t, .9, .3)
    mat("Office", "facade_office"); mat("Office_Warm", "facade_office", (1.0, .90, .76)); mat("Shop", "facade_shop")
    for n, t in (("White", (.95, .94, .90)), ("Cream", (.95, .84, .64)), ("Terracotta", (.86, .52, .36)), ("Sand", (.88, .74, .55)), ("Sky", (.66, .78, .84))): mat("Stucco_" + n, "facade_med", t)
    mat("Roof_Tile", "roof_tile"); mat("Roof_Flat", "roof_flat"); mat("Paving", "paving"); mat("Rock", "rock"); mat("Stone", "rock", (1.25, 1.15, 1.0)); mat("Plaster", "roof_flat", (1.35, 1.32, 1.25))
    for n, t in (("Red", (.62, .12, .09)), ("Blue", (.09, .22, .42)), ("Green", (.12, .34, .22)), ("Orange", (.80, .34, .07)), ("Grey", (.55, .57, .58))): mat("Container_" + n, "metal_corrugated", t, .4, .2)
    mat("Siding_Grey", "metal_corrugated", (.66, .69, .70)); mat("Siding_Blue", "metal_corrugated", (.30, .42, .52)); mat("Siding_Rust", "metal_corrugated", (.58, .38, .27)); mat("Metal_Roof", "metal_corrugated", (.50, .52, .54))
    mat("White_Metal", None, (.80, .80, .77), .45); mat("Metal_Light", None, (.55, .57, .58), .5, .6); mat("Metal_Dark", None, (.07, .075, .08), .45, .5); mat("Black", None, (.02, .02, .02), .3)
    mat("Yellow", None, (.85, .60, .04), .4); mat("Red", None, (.65, .06, .04), .4); mat("Crane", None, (.78, .20, .06), .4); mat("Wood", None, (.33, .20, .11), .25)
    mat("Lamp", None, (1, .93, .78), .3, 0, False, (1, .85, .6)); mat("Glass_Clear", None, (.55, .68, .70), .92, 0); mat("Billboard", "billboard")
    mat("Bark", "bark"); mat("Bark_Palm", "bark_palm"); mat("Leaf_Palm", "leaf_palm", clip=True)
    mat("Leaf_Broad", "leaf_broad", clip=True); mat("Leaf_Olive", "leaf_olive", clip=True); mat("Leaf_Pine", "leaf_pine", clip=True); mat("Leaf_Cypress", "leaf_pine", (.95, 1.05, .8), clip=True)
    B = [tower("Tower_A", 30, 30, 30, "Glass_Blue", [(.55, 6), (.3, 6), (.15, 0)], 9, 1, "mast"), tower("Tower_B", 36, 24, 24, "Glass_Green", [(.8, 6), (.2, 0)], 6, 2, "fins"),
         tower("Tower_C", 27, 27, 20, "Glass_Bronze", [(1, 0)], 9, 3, "fins"), tower("Tower_D", 33, 24, 16, "Office", [(.7, 6), (.3, 0)], 6, 4), tower("Office_A", 36, 24, 7, "Office_Warm", [(1, 0)], 0, 5), tower("Office_B", 30, 21, 9, "Glass_Blue", [(.7, 6), (.3, 0)], 3, 6),
         tower("Office_C", 24, 24, 5, "Office", [(1, 0)], 3, 7),
         med("Hotel", 42, 18, 7, "Stucco_White", 1, "flat"), med("Apartment_A", 24, 15, 4, "Stucco_Cream", 2), med("Apartment_B", 18, 15, 3, "Stucco_Terracotta", 3), med("Apartment_C", 30, 15, 5, "Stucco_Sand", 4, "flat"),
         med("Apartment_D", 21, 15, 4, "Stucco_Sky", 5), med("Villa_A", 15, 12, 2, "Stucco_White", 6, shop=False), med("Villa_B", 12, 12, 1, "Stucco_Cream", 7, shop=False), med("Villa_C", 18, 12, 2, "Stucco_Terracotta", 8, shop=False),
         warehouse("Warehouse_A", 44, 30, 11, "Siding_Grey"), warehouse("Warehouse_B", 34, 46, 9, "Siding_Blue"), warehouse("Warehouse_C", 26, 22, 8, "Siding_Rust")]
    V = [palm("Palm_A", 8.5, 1, .9), palm("Palm_B", 11, 2, -1.6), palm("Palm_C", 6, 3, .3),
         tree("Pine_A", 13, 4, "Leaf_Pine", "Bark", [((0, 0, .80), (.27, .27, .11), .55), ((.15, .07, .70), (.17, .17, .08), .22), ((-.13, -.10, .73), (.17, .17, .08), .23)], .74, 95, 2.9),
         tree("Pine_B", 16, 5, "Leaf_Pine", "Bark", [((0, 0, .36), (.19, .19, .10), .34), ((0, 0, .56), (.145, .145, .11), .30), ((0, 0, .74), (.10, .10, .10), .22), ((0, 0, .90), (.045, .045, .09), .14)], .88, 105, 2.7),
         tree("Cypress", 11, 6, "Leaf_Cypress", "Bark", [((0, 0, .17), (.085, .085, .15), .24), ((0, 0, .36), (.095, .095, .17), .28), ((0, 0, .57), (.080, .080, .17), .24), ((0, 0, .76), (.055, .055, .15), .15), ((0, 0, .91), (.025, .025, .10), .09)], .6, 150, 1.45),
         tree("Olive", 5.5, 7, "Leaf_Olive", "Bark", [((0, 0, .70), (.34, .34, .22), .5), ((.24, .12, .60), (.22, .22, .17), .25), ((-.20, -.17, .62), (.22, .22, .17), .25)], .45, 80, 1.6),
         tree("Oak", 10, 8, "Leaf_Broad", "Bark", [((0, 0, .68), (.30, .30, .26), .5), ((.22, .10, .55), (.20, .20, .17), .25), ((-.18, -.19, .58), (.21, .21, .18), .25)], .45, 110, 2.6),
         tree("Bush_A", 1.7, 9, "Leaf_Broad", "Bark", [((0, 0, .42), (.62, .55, .46), 1)], .2, 22, 1.0), tree("Bush_B", 1.3, 10, "Leaf_Olive", "Bark", [((0, 0, .42), (.75, .60, .50), 1)], .2, 20, .9),
         rock("Rock_A", (1.6, 1.3, 1.1), 1), rock("Rock_B", (3.2, 2.4, 2.2), 2), rock("Rock_C", (5.5, 4.2, 4.4), 3)]
    Pp = props()
    with open(os.path.join(out, "kit.json"), "w") as f:
        json.dump(dict(materials=[dict(name="WK_" + k, **v) for k, v in MATS.items()], models=[dict(name=k, **v) for k, v in SIZES.items()]), f, indent=1)
    for k, v in SIZES.items(): print("KIT %-18s %-10s %5.1f x %5.1f x %5.1f m  tris %s" % (k, v["kind"], v["width"], v["depth"], v["height"], v["triangles"]))
    print("KIT DONE", len(SIZES), "models", len(MATS), "materials")
    return B, V, Pp


if __name__ == "__main__":
    args = sys.argv[sys.argv.index("--") + 1:] if "--" in sys.argv else sys.argv[1:]
    build(args[0] if args else "CrownCoast/Assets/World/Kit")
