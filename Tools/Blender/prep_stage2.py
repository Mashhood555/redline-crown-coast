# REDLINE vehicle prep, stage 2.
# In:  SourceAssets/Blender/aventador_stage1.blend
# Out: SourceAssets/Blender/aventador_stage2.blend + SourceAssets/Exports/s2_check.png
# Car faces -Y in Blender. Left = +X, right = -X.
import bpy, math, os, unicodedata
import numpy as np
from mathutils import Matrix, Vector
from mathutils.kdtree import KDTree

P = lambda *a: print("PREP", *a)
R = lambda v, n=3: tuple(round(float(x), n) for x in v)
OBJ = bpy.data.objects
col = bpy.context.scene.collection

def tris(me):
    return sum(len(p.vertices) - 2 for p in me.polygons)

def bbox(o):
    a = np.array([v.co for v in o.data.vertices])
    return Vector(a.min(0)), Vector(a.max(0))

def centre(o):
    a, b = bbox(o)
    return (a + b) / 2

meshes = [o for o in OBJ if o.type == 'MESH']
for o in list(OBJ):                      # preview camera/target left by stage 1
    if o.type != 'MESH':
        OBJ.remove(o, do_unlink=True)
for o in meshes:                         # joined parts must not share mesh data
    if o.data.users > 1:
        o.data = o.data.copy()

# ---------- 1. straighten the car ----------
def verts(names, cap=2500):
    out = [v.co.copy() for n in names if n in OBJ for v in OBJ[n].data.vertices]
    return out[::max(1, len(out) // cap)]

def tree(pts):
    kd = KDTree(len(pts))
    for i, p in enumerate(pts):
        kd.insert(p, i)
    kd.balance()
    return kd

def mirror(p, yaw, off):
    n = Vector((math.cos(yaw), math.sin(yaw), 0))
    return p - 2 * (p - Vector((off, 0, 0))).dot(n) * n

def fit(pts):
    kd = tree(pts)
    def err(a, d):
        return float(np.mean([min(kd.find(mirror(p, a, d))[2], 0.05) for p in pts]))
    a = d = 0.0
    for ra, rd in ((math.radians(4), 0.10), (math.radians(0.6), 0.02), (math.radians(0.1), 0.004)):
        a, d = min(((a + i * ra / 6, d + j * rd / 6) for i in range(-6, 7) for j in range(-6, 7)),
                   key=lambda t: err(*t))
    return a, d, err(a, d)

TYRES = ('pneu1.000', 'pneu1.001', 'pneu1.002', 'pneu1.003')

def wheel_yaw():
    c = sorted((centre(OBJ[n]) for n in TYRES), key=lambda v: v.y)
    f, r = (c[0] + c[1]) / 2, (c[2] + c[3]) / 2
    return math.degrees(math.atan2(f.x - r.x, r.y - f.y))

BODY = ['car', 'ailearriere', 'grilles', 'phares', 'pharearriere', 'parbrise']
yaw, off, e = fit(verts(BODY))
P("YAW wheels", round(wheel_yaw(), 2), "body", round(math.degrees(yaw), 2),
  "offset_mm", round(off * 1000), "fit_mm", round(e * 1000, 1))
M = Matrix.Rotation(-yaw, 4, 'Z') @ Matrix.Translation((-off, 0, 0))
for o in meshes:
    o.data.transform(M)
P("YAW after wheels", round(wheel_yaw(), 2))

# ---------- 2. door fit ----------
kd = tree(verts(['Plane.030'], 10**9))
gap = [kd.find(mirror(p, 0, 0))[2] * 1000 for p in verts(['Plane.000'])]
P("DOOR_GAP_MM median", round(float(np.median(gap)), 1), "p95", round(float(np.percentile(gap, 95)), 1))

# ---------- 3. flat materials ----------
# name: (group, colour, metallic, roughness, alpha, emission strength)
MATS = {
    'Car_Paint':        ('Body',     (0.48, 0.02, 0.01), 0.50, 0.25, 1.0, 0),
    'Gloss_Black':      ('Body',     (0.01, 0.01, 0.01), 0.0,  0.15, 1.0, 0),
    'Matte_Black':      ('Body',     (0.02, 0.02, 0.02), 0.0,  0.75, 1.0, 0),
    'Grille':           ('Body',     (0.02, 0.02, 0.02), 0.6,  0.45, 1.0, 0),
    'Chrome':           ('Body',     (0.75, 0.75, 0.75), 1.0,  0.12, 1.0, 0),
    'Tyre':             ('Wheel',    (0.01, 0.01, 0.01), 0.0,  0.92, 1.0, 0),
    'Rim':              ('Wheel',    (0.30, 0.31, 0.33), 0.9,  0.30, 1.0, 0),
    'Brake_Disc':       ('Wheel',    (0.16, 0.16, 0.16), 0.64, 0.33, 1.0, 0),
    'Caliper':          ('Wheel',    (0.80, 0.30, 0.02), 0.3,  0.35, 1.0, 0),
    'Interior_Black':   ('Interior', (0.02, 0.02, 0.02), 0.0,  0.65, 1.0, 0),
    'Interior_Fabric':  ('Interior', (0.03, 0.03, 0.03), 0.0,  0.90, 1.0, 0),
    'Interior_Red':     ('Interior', (0.45, 0.01, 0.01), 0.0,  0.40, 1.0, 0),
    'Gauge_Face':       ('Interior', (0.05, 0.05, 0.05), 0.0,  0.50, 1.0, 0),
    'Screen':           ('Interior', (0.10, 0.25, 0.40), 0.0,  0.20, 1.0, 1),
    'Glass':            ('Glass',    (0.03, 0.03, 0.03), 0.0,  0.05, 0.3, 0),
    'Light_Lens':       ('Glass',    (0.80, 0.80, 0.80), 0.0,  0.05, 0.3, 0),
    'Light_Front':      ('Lights',   (1.00, 0.97, 0.90), 0.0,  0.30, 1.0, 2),
    'Light_Rear':       ('Lights',   (0.80, 0.01, 0.01), 0.0,  0.30, 1.0, 1),
    'Light_Indicator':  ('Lights',   (0.90, 0.35, 0.02), 0.0,  0.40, 1.0, 0),
    'Light_Housing':    ('Lights',   (0.05, 0.05, 0.05), 0.5,  0.35, 1.0, 0),
}
MAP = {
    'carpaint BABY BLUE': 'Car_Paint', 'Material.005': 'Car_Paint', 'plastique': 'Gloss_Black',
    'Metal noire': 'Matte_Black', 'grille': 'Grille', 'chrome': 'Chrome', 'retro': 'Chrome',
    'logo': 'Chrome', 'etiquette': 'Matte_Black', 'Pneu': 'Tyre', 'jante': 'Rim',
    'disque': 'Brake_Disc', 'DISQUE': 'Brake_Disc', 'etrier': 'Caliper',
    'plastique.001': 'Interior_Black', 'plastique.002': 'Interior_Black',
    'plastiquenoir': 'Interior_Black', 'siege': 'Interior_Fabric', 'ceinture': 'Interior_Fabric',
    'tapis': 'Interior_Fabric', 'rougeplastique': 'Interior_Red', 'compteur': 'Gauge_Face',
    'Material.008': 'Screen', '\u00e9cran': 'Screen', 'Vitre': 'Glass', 'vitre.001': 'Glass',
    'noirvitre': 'Glass', 'vitrephare': 'Light_Lens', 'vitrephare.001': 'Light_Lens',
    'phareavant': 'Light_Lens', 'light': 'Light_Front', 'backlight': 'Light_Rear',
    'clignotant': 'Light_Indicator', 'pharearriere': 'Light_Housing',
    'pharearriere.001': 'Light_Housing', 'pharearriere.002': 'Light_Housing',
}

def source_colour(m):
    # colour of the first shader node with a plain (unlinked) colour, for the report
    for n in (m.node_tree.nodes if m.node_tree else []):
        if n.type.startswith('BSDF') or n.type == 'EMISSION':
            s = n.inputs.get('Color') or n.inputs.get('Base Color')
            if s and not s.is_linked:
                return n.type, R(s.default_value[:3], 2)
    return 'none', ()

use = {}
for o in meshes:
    cnt = {}
    for p in o.data.polygons:
        cnt[p.material_index] = cnt.get(p.material_index, 0) + len(p.vertices) - 2
    for i, n in cnt.items():
        m = o.material_slots[i].material if i < len(o.material_slots) else None
        use.setdefault(unicodedata.normalize('NFC', m.name) if m else 'NO_MATERIAL', []).append((n, o.name))
for m in list(bpy.data.materials):
    k = unicodedata.normalize('NFC', m.name)
    if k in use:
        P("MAT", k, "->", 'DELETED' if k == 'holdout' else MAP.get(k, 'UNMAPPED'),
          *source_colour(m), sorted(use[k], reverse=True)[:4])
if 'NO_MATERIAL' in use:
    P("MAT NO_MATERIAL -> UNMAPPED", use['NO_MATERIAL'])

new = {}
for n, (g, c, met, rough, alpha, emi) in MATS.items():
    m = bpy.data.materials.new("RL_" + n)
    m.use_nodes = True
    b = next(x for x in m.node_tree.nodes if x.type == 'BSDF_PRINCIPLED')
    b.inputs['Base Color'].default_value = (*c, 1)
    b.inputs['Metallic'].default_value = met
    b.inputs['Roughness'].default_value = rough
    b.inputs['Alpha'].default_value = alpha
    if emi:
        b.inputs['Emission Color'].default_value = (*c, 1)
        b.inputs['Emission Strength'].default_value = emi
    m.diffuse_color = (*c, alpha)
    m.metallic, m.roughness = met, rough
    new[n] = m

import bmesh
def drop_faces(o, test):
    bm = bmesh.new()
    bm.from_mesh(o.data)
    bad = [f for f in bm.faces if test(f)]
    if bad:
        bmesh.ops.delete(bm, geom=bad, context='FACES')
    bm.to_mesh(o.data)
    bm.free()
    return len(bad)

for o in meshes:
    names = [unicodedata.normalize('NFC', s.material.name) if s.material else '' for s in o.material_slots]
    hold = {i for i, n in enumerate(names) if n == 'holdout'}
    if hold:
        P("holdout faces removed", o.name, drop_faces(o, lambda f: f.material_index in hold))
    idx = [p.material_index for p in o.data.polygons]
    want = [MAP.get(n, 'Matte_Black') for n in names] or ['Matte_Black']
    uniq = list(dict.fromkeys(want))
    o.data.materials.clear()
    for n in uniq:
        o.data.materials.append(new[n])
    for p, i in zip(o.data.polygons, idx):
        p.material_index = uniq.index(want[min(i, len(want) - 1)])
for o in [o for o in meshes if not o.data.polygons]:
    P("dropped empty", o.name)
    meshes.remove(o)
    OBJ.remove(o, do_unlink=True)

# ---------- 4. trim triangles ----------
CAPS = {'grilles': 20000, 'Plane.000': 11000, 'Plane.030': 11000, 'ailearriere': 9000,
        'retro': 4000, 'tuyeau.001': 4000, 'plastique': 15000}
for n, cap in CAPS.items():
    if n not in OBJ:
        continue
    o = OBJ[n]
    before = tris(o.data)
    if n == 'grilles':                   # unwelded edges stopped stage 1 from reducing it
        bm = bmesh.new()
        bm.from_mesh(o.data)
        bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=0.0002)
        bm.to_mesh(o.data)
        bm.free()
    k = tris(o.data)
    if k > cap:
        d = o.modifiers.new("Dec", 'DECIMATE')
        d.ratio = cap / k
        d.use_collapse_triangulate = True
        dg = bpy.context.evaluated_depsgraph_get()
        me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), depsgraph=dg)
        o.modifiers.remove(d)
        o.data = me
    P("TRIM", n, before, "->", tris(o.data))

# ---------- 5. hierarchy ----------
def empty(name, loc=(0, 0, 0), parent=None):
    o = OBJ.new(name, None)
    o.empty_display_size = 0.2
    o.location = loc
    col.objects.link(o)
    o.parent = parent
    return o

def join(objs, name, parent, pivot=Vector((0, 0, 0))):
    # geometry is in world space here; pivot is a world position
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    if len(objs) > 1:
        bpy.ops.object.join()
    o = objs[0]
    o.name = o.data.name = name
    bpy.ops.object.material_slot_remove_unused()
    o.data.transform(Matrix.Translation(-pivot))
    o.parent = parent
    par = parent.location if parent.parent else Vector((0, 0, 0))
    o.location = pivot - par
    return o

root = empty("Aventador")
left = set(meshes)
info = {}
for n in TYRES:
    c = centre(OBJ[n])
    info[('F' if c.y < 0 else 'R') + ('L' if c.x > 0 else 'R')] = c
parts = {k: [] for k in info}
for o in meshes:
    a, b = bbox(o)
    c, size = (a + b) / 2, max(b - a)
    k = min(info, key=lambda k: (info[k] - c).length)
    d = c - info[k]
    if size < 0.76 and abs(d.x) < 0.3 and math.hypot(d.y, d.z) < 0.25:
        parts[k].append(o)
final = []
for k in ('FL', 'FR', 'RL', 'RR'):
    P("WHEEL", k, "centre", R(info[k]), "parts", sorted(o.name for o in parts[k]))
    left -= set(parts[k])
    w = empty("Wheel_" + k, info[k], root)
    cal = [o for o in parts[k] if any(s.material == new['Caliper'] for s in o.material_slots)]
    spin = [o for o in parts[k] if o not in cal]
    final.append(join(spin, "Wheel_%s_Spin" % k, w, info[k]))
    if cal:
        final.append(join(cal, "Wheel_%s_Caliper" % k, w, info[k]))
P("TRACK front", round(info['FL'].x - info['FR'].x, 3), "rear", round(info['RL'].x - info['RR'].x, 3),
  "WHEELBASE", round((info['RL'].y + info['RR'].y - info['FL'].y - info['FR'].y) / 2, 3))

for n, name in (('Plane.030', 'Door_L'), ('Plane.000', 'Door_R')):
    o = OBJ[n]
    a, b = bbox(o)
    hinge = Vector(((a.x + b.x) / 2, a.y, (a.z + b.z) / 2))
    left.discard(o)
    final.append(join([o], name, root, hinge))
    P("DOOR", name, "hinge", R(hinge))

# steering wheel: list its loose pieces so the rim can be split from the dash next
steer = [o for o in left if o.name.startswith('volant')]
left -= set(steer)
for o in steer:
    P("STEER", o.name, tris(o.data), "min", R(bbox(o)[0]), "max", R(bbox(o)[1]))
sw = join(steer, "SteeringWheel", root)
final.append(sw)
bm = bmesh.new()
bm.from_mesh(sw.data)
seen, isl = set(), []
for v in bm.verts:
    if v in seen:
        continue
    seen.add(v)
    st, comp = [v], []
    while st:
        x = st.pop()
        comp.append(x)
        for ed in x.link_edges:
            y = ed.other_vert(x)
            if y not in seen:
                seen.add(y)
                st.append(y)
    a = np.array([x.co for x in comp])
    f = {g for x in comp for g in x.link_faces}
    isl.append((sum(len(g.verts) - 2 for g in f), R((a.min(0) + a.max(0)) / 2), R(a.max(0) - a.min(0)),
                sorted({sw.data.materials[g.material_index].name[3:] for g in f})))
bm.free()
isl.sort(key=lambda r: -r[0])
P("STEER_PIECES", len(isl))
for r in isl[:14]:
    P("PIECE", *r)

# everything else: one object per group
rest = join(sorted(left, key=lambda o: o.name), "Rest", root)
for g in ('Body', 'Interior', 'Glass', 'Lights'):
    o = rest.copy()
    o.data = rest.data.copy()
    col.objects.link(o)
    ok = {i for i, m in enumerate(o.data.materials)
          if (MATS[m.name[3:]][0] if MATS[m.name[3:]][0] != 'Wheel' else 'Body') == g}
    drop_faces(o, lambda f: f.material_index not in ok)
    if o.data.polygons:
        final.append(join([o], g, root))
    else:
        OBJ.remove(o, do_unlink=True)
OBJ.remove(rest, do_unlink=True)

# driver's eye: behind the steering wheel, below the roof
sc_ = centre(sw)
eye = Vector((sc_.x, sc_.y + 0.55, 0.97))
empty("CockpitCam", eye, root)
P("COCKPIT eye", R(eye), "steering centre", R(sc_))
for o in final:
    P("OUT", o.name, tris(o.data), [m.name[3:] for m in o.data.materials])
P("TOTAL_TRIS", sum(tris(o.data) for o in final), "OBJECTS", len(final))

for m in list(bpy.data.materials):
    if not m.users:
        bpy.data.materials.remove(m)
bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath("SourceAssets/Blender/aventador_stage2.blend"))
P("SAVED aventador_stage2.blend")

# ---------- 6. preview sheet (not saved in the .blend) ----------
sc = bpy.context.scene
sc.render.engine = 'BLENDER_WORKBENCH'
sc.display.shading.light = 'STUDIO'
sc.display.shading.color_type = 'MATERIAL'
sc.display.shading.show_cavity = True
sc.render.film_transparent = False
if sc.world is None:
    sc.world = bpy.data.worlds.new("Prev")
sc.world.color = (0.25, 0.25, 0.25)
W, H = 900, 620
sc.render.resolution_x, sc.render.resolution_y, sc.render.resolution_percentage = W, H, 100
sc.render.image_settings.file_format = 'PNG'
cd = bpy.data.cameras.new("Prev")
cam = OBJ.new("Prev", cd)
col.objects.link(cam)
sc.camera = cam
out = os.path.abspath("SourceAssets/Exports")
mid = Vector((0, 0, 0.55))
s = Vector(sc_)
views = [("front_left", (5, -6.5, 2.4), mid, None, 40), ("rear_right", (-5, 6.5, 2.4), mid, None, 40),
         ("left", (14, 0, 0.6), mid, 5.4, 0), ("top", (0, 0, 15), mid, 5.4, 0),
         ("cockpit", eye, eye + Vector((0, -1, -0.2)), None, 20),
         ("steering", s + Vector((0.25, 0.8, 0.35)), s, None, 40)]
tiles = []
for name, loc, at, scale, lens in views:
    cam.location = loc
    look = Vector(at) - Vector(loc)
    cam.rotation_euler = (0, 0, 0) if name == "top" else look.to_track_quat('-Z', 'Y').to_euler()
    cd.type = 'ORTHO' if scale else 'PERSP'
    cd.clip_start = 0.02
    if scale:
        cd.ortho_scale = scale * (1.45 if name == "top" else 1)
    else:
        cd.lens = lens
    for o in final:
        o.hide_render = (name == "steering" and o != sw) or (name == "cockpit" and o.name == "Glass")
    path = os.path.join(out, "_tile_" + name + ".png")
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)
    im = bpy.data.images.load(path)
    tiles.append(np.array(im.pixels[:], dtype=np.float32).reshape(H, W, 4))
    os.remove(path)
sheet = np.vstack([np.hstack(tiles[i:i + 2]) for i in (4, 2, 0)])
sheet[..., 3] = 1
img = bpy.data.images.new("sheet", W * 2, H * 3)
img.pixels = sheet.ravel()
img.filepath_raw = os.path.join(out, "s2_check.png")
img.file_format = 'PNG'
img.save()
P("SAVED s2_check.png")
