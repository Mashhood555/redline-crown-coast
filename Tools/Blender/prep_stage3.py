# REDLINE vehicle prep, stage 3: final fixes + FBX export.
# In:  SourceAssets/Blender/aventador_stage2.blend
# Out: SourceAssets/Blender/aventador_stage3.blend, SourceAssets/Exports/Aventador.fbx, s3_check.png
# Blender: front = -Y, left = +X.  Unity: front = +Z, left = -X.
import bpy, bmesh, math, os
import numpy as np
from mathutils import Matrix, Vector
from mathutils.kdtree import KDTree

P = lambda *a: print("PREP", *a)
R = lambda v: tuple(round(float(x), 3) for x in v)
OBJ, MAT = bpy.data.objects, bpy.data.materials
col = bpy.context.scene.collection
root = OBJ["Aventador"]

def slot(o, mat):
    i = o.data.materials.find(mat.name)
    if i < 0:
        o.data.materials.append(mat)
        i = len(o.data.materials) - 1
    return i

def split(o, picked, name):
    # move the picked face indices of o into a new object
    n = o.copy()
    n.data = o.data.copy()
    n.name = n.data.name = name
    col.objects.link(n)
    for ob, keep in ((o, False), (n, True)):
        bm = bmesh.new()
        bm.from_mesh(ob.data)
        bad = [f for f in bm.faces if (f.index in picked) != keep]
        bmesh.ops.delete(bm, geom=bad, context='FACES')
        bm.to_mesh(ob.data)
        bm.free()
    return n

def join(objs):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]
    bpy.ops.object.join()

def tidy(o):
    bpy.ops.object.select_all(action='DESELECT')
    o.select_set(True)
    bpy.context.view_layer.objects.active = o
    bpy.ops.object.material_slot_remove_unused()

# ---------- 1. steering wheel: split from the gauges, pivot at its centre ----------
sw = OBJ["SteeringWheel"]
bm = bmesh.new()
bm.from_mesh(sw.data)
seen, wheel, nw, nd, pts = set(), set(), 0, 0, []
for f0 in bm.faces:
    if f0 in seen:
        continue
    seen.add(f0)
    st, comp = [f0], []
    while st:
        f = st.pop()
        comp.append(f)
        for v in f.verts:
            for g in v.link_faces:
                if g not in seen:
                    seen.add(g)
                    st.append(g)
    a = np.array([v.co for f in comp for v in f.verts])
    turns = a[:, 1].max() > -0.74      # wheel and hub reach towards the driver, gauges stop near -0.85
    if len(comp) > 250:
        P("PIECE", "WHEEL" if turns else "dash", "faces", len(comp), "min", R(a.min(0)), "max", R(a.max(0)))
    if turns:
        wheel |= {f.index for f in comp}
        if a[:, 1].min() > -0.80:      # rim and spokes only, so the column can't shift the pivot
            pts.append(a)
        nw += 1
    else:
        nd += 1
bm.free()
a = np.vstack(pts)
pivot = Vector((a.min(0) + a.max(0)) / 2)
P("STEERING wheel pieces", nw, "dash pieces", nd, "pivot", R(pivot), "size", R(a.max(0) - a.min(0)))
dash = sw
dash.name = dash.data.name = "Dash"
sw = split(dash, wheel, "SteeringWheel")
sw.data.transform(Matrix.Translation(-pivot))
sw.location = pivot
tidy(sw)
inter = OBJ["Interior"]
join([inter, dash])
inter.name = inter.data.name = "Interior"

# ---------- 2. right mirror takes the colours of the left one ----------
body = OBJ["Body"]
box = lambda c, s: s * c.x > 0.90 and -1.25 < c.y < -0.35 and c.z > 0.70
src = []
for o in (body, OBJ["Door_L"]):
    for p in o.data.polygons:
        c = p.center + o.location
        if box(c, 1):
            src.append((Vector((-c.x, c.y, c.z)), o.data.materials[p.material_index]))
n = 0
if src:
    kd = KDTree(len(src))
    for i, (c, m) in enumerate(src):
        kd.insert(c, i)
    kd.balance()
    for o in (body, OBJ["Door_R"]):
        for p in o.data.polygons:
            c = p.center + o.location
            if box(c, -1):
                m = src[kd.find(c)[1]][1]
                if o.data.materials[p.material_index] != m:
                    p.material_index = slot(o, m)
                    n += 1
P("MIRROR faces recoloured", n, "of source", len(src))

# ---------- 3. rear light lenses become red ----------
lens = MAT["RL_Light_Lens"]
red = lens.copy()
red.name = "RL_Light_Lens_Rear"
b = next(x for x in red.node_tree.nodes if x.type == 'BSDF_PRINCIPLED')
b.inputs['Base Color'].default_value = (0.7, 0.01, 0.01, 1)
b.inputs['Alpha'].default_value = 0.6
red.diffuse_color = (0.7, 0.01, 0.01, 0.6)
g = OBJ["Glass"]
i0, i1, n = g.data.materials.find(lens.name), slot(g, red), 0
for p in g.data.polygons:
    if p.material_index == i0 and p.center.y > 0:
        p.material_index = i1
        n += 1
P("REAR LENS faces", n)

# ---------- 4. dark panel behind the front intakes ----------
bm = bmesh.new()
for c, d in (((0, -1.80, 0.31), (1.44, 0.01, 0.38)),      # back
             ((0, -1.95, 0.125), (1.44, 0.30, 0.01))):    # floor
    bmesh.ops.create_cube(bm, size=1, matrix=Matrix.Translation(c) @ Matrix.Diagonal((*d, 1)))
me = bpy.data.meshes.new("IntakeBack")
bm.to_mesh(me)
bm.free()
me.materials.append(MAT["RL_Matte_Black"])
back = OBJ.new("IntakeBack", me)
col.objects.link(back)
back.parent = root
join([body, back])

# ---------- 5. save + export ----------
for o in OBJ:
    if o.type == 'MESH':
        tidy(o)
tris = lambda o: sum(len(p.vertices) - 2 for p in o.data.polygons)
ms = [o for o in OBJ if o.type == 'MESH']
P("TOTAL_TRIS", sum(map(tris, ms)), "OBJECTS", len(ms), "MATERIALS", len({m.name for o in ms for m in o.data.materials}))
for k in ("FL", "FR", "RL", "RR"):
    P("WHEEL", k, R(OBJ["Wheel_" + k].location))
bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath("SourceAssets/Blender/aventador_stage3.blend"))
out = os.path.abspath("SourceAssets/Exports")
fbx = os.path.join(out, "Aventador.fbx")
# Turn the scene into Y-up ourselves. Blender's own "apply transform" breaks the wheels,
# because they are meshes parented to empties.
from io_scene_fbx import export_fbx_bin

def turn(m):
    for o in OBJ:
        if o.type == 'MESH':
            o.data.transform(m)
        o.location = m @ o.location
    bpy.context.view_layer.update()

yup = Matrix.Rotation(math.radians(-90), 4, 'X')
turn(yup)
plain_save = export_fbx_bin.save
def save_as_is(op, context, **kw):
    kw["global_matrix"] = Matrix()
    return plain_save(op, context, **kw)
export_fbx_bin.save = save_as_is
bpy.ops.export_scene.fbx(filepath=fbx, use_selection=False, object_types={'EMPTY', 'MESH'},
                         axis_forward='-Z', axis_up='Y', apply_unit_scale=True,
                         apply_scale_options='FBX_SCALE_ALL', bake_space_transform=False,
                         mesh_smooth_type='FACE', use_mesh_modifiers=False,
                         add_leaf_bones=False, bake_anim=False, path_mode='STRIP')
export_fbx_bin.save = plain_save
turn(yup.inverted())

# read the FBX back and compare every mesh with the original
want = {o.name: (o.matrix_world @ Vector(o.bound_box[0]), o.matrix_world @ Vector(o.bound_box[6])) for o in ms}
own = {o: o.name for o in OBJ}
for o in own:
    o.name = "KEEP_" + own[o]
bpy.ops.import_scene.fbx(filepath=fbx)
bpy.context.view_layer.update()
fresh = [o for o in OBJ if o not in own]
worst = 0
for o in fresh:
    if o.type == 'MESH':
        c = [o.matrix_world @ v.co for v in o.data.vertices]
        lo = Vector(min(v[i] for v in c) for i in range(3))
        hi = Vector(max(v[i] for v in c) for i in range(3))
        worst = max(worst, (lo - want[o.name][0]).length, (hi - want[o.name][1]).length)
P("FBX CHECK meshes", sum(o.type == 'MESH' for o in fresh), "worst error mm", round(worst * 1000, 2))
for o in fresh:
    OBJ.remove(o, do_unlink=True)
for o, name in own.items():
    o.name = name
P("FBX", round(os.path.getsize(fbx) / 1e6, 1), "MB")

# ---------- 6. preview sheet (not saved in the .blend) ----------
sc = bpy.context.scene
sc.render.engine = 'BLENDER_WORKBENCH'
sc.display.shading.light = 'STUDIO'
sc.display.shading.color_type = 'MATERIAL'
sc.display.shading.show_cavity = True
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
cd.clip_start = 0.02
eye = OBJ["CockpitCam"].location.copy()
fwd = eye + Vector((0, -1, -0.2))
views = [("front", (0, -7, 0.9), (0, 0, 0.55), 80), ("rear", (0, 7, 1.0), (0, 0, 0.55), 80),
         ("front_right", (-3.2, -5.2, 1.5), (0, -0.4, 0.5), 55), ("intake", (1.1, -4.2, 0.6), (0.35, -2, 0.4), 60),
         ("cockpit", eye, fwd, 18), ("cockpit_turned", eye, fwd, 18)]
tiles = []
for name, loc, at, lens_mm in views:
    cam.location = loc
    cam.rotation_euler = (Vector(at) - Vector(loc)).to_track_quat('-Z', 'Y').to_euler()
    cd.lens = lens_mm
    g.hide_render = name.startswith("cockpit")
    sw.rotation_euler.y = math.radians(60) if name == "cockpit_turned" else 0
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
img.filepath_raw = os.path.join(out, "s3_check.png")
img.file_format = 'PNG'
img.save()
P("SAVED s3_check.png")
