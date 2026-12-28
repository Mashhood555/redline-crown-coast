# REDLINE: lighter copy of the player car for race rivals and police.
# In:  SourceAssets/Blender/aventador_stage3.blend
# Out: SourceAssets/Exports/Aventador_Rival.fbx and rival_check.png
# Contents: Chassis_LOD0/1/2, Wheel_XX (empty) with Wheel_XX_LOD0/1/2, PoliceBar.
# Same axes, size and wheel positions as Aventador.fbx, so the player's vehicle rig fits.
import bpy, bmesh, math, os
import numpy as np
from mathutils import Matrix, Vector

P = lambda *a: print("RIVAL", *a)
OBJ, MAT = bpy.data.objects, bpy.data.materials
col = bpy.context.scene.collection
BUDGET = {"Chassis": (60000, 16000, 3500), "Wheel": (3000, 900, 220)}
tris = lambda o: sum(len(p.vertices) - 2 for p in o.data.polygons)

def pick(objs):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]

def merged(names, name, origin):
    # copies of the named objects as one mesh, in world space relative to origin
    out = []
    for n in names:
        s = OBJ[n]
        o = s.copy(); o.data = s.data.copy(); o.parent = None
        o.data.transform(Matrix.Translation(-origin) @ s.matrix_world); o.matrix_world = Matrix()
        col.objects.link(o); out.append(o)
    pick(out)
    if len(out) > 1:
        bpy.ops.object.join()
    out[0].name = out[0].data.name = name
    return out[0]

def reduce(o, target):
    bm = bmesh.new(); bm.from_mesh(o.data)
    bmesh.ops.remove_doubles(bm, verts=bm.verts, dist=0.0004)
    # tiny loose parts (screws, badges) cost triangles and are not visible at a distance
    if target < 20000:
        seen, bad = set(), []
        for f in bm.faces:
            if f in seen: continue
            st, comp = [f], []; seen.add(f)
            while st:
                g = st.pop(); comp.append(g)
                for e in g.edges:
                    for h in e.link_faces:
                        if h not in seen: seen.add(h); st.append(h)
            c = np.array([v.co for g in comp for v in g.verts]); size = (c.max(0) - c.min(0)).max()
            if size < (0.05 if target > 5000 else 0.14): bad += comp
        if len(bad) < len(bm.faces): bmesh.ops.delete(bm, geom=bad, context='FACES')
    bm.to_mesh(o.data); bm.free()
    for _ in range(3):
        k = tris(o)
        if k <= target * 1.08: break
        m = o.modifiers.new("Dec", 'DECIMATE'); m.ratio = target / k; m.use_collapse_triangulate = True
        dg = bpy.context.evaluated_depsgraph_get(); me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), depsgraph=dg)
        o.modifiers.remove(m); old = o.data; o.data = me; bpy.data.meshes.remove(old); o.data.name = o.name
    pick([o]); bpy.ops.object.material_slot_remove_unused()

bpy.context.view_layer.update()
# doors get their own paint, so the police car can have coloured doors
door = MAT["RL_Car_Paint"].copy(); door.name = "RL_Car_Paint_Door"
for n in ("Door_L", "Door_R"):
    for i, m in enumerate(OBJ[n].data.materials):
        if m == MAT["RL_Car_Paint"]: OBJ[n].data.materials[i] = door

source = list(OBJ); keep = []
zero = Vector((0, 0, 0))
body = [n for n in ("Body", "Door_L", "Door_R", "Glass", "Lights", "Interior", "SteeringWheel") if n in OBJ]
for i, t in enumerate(BUDGET["Chassis"]):
    names = [n for n in body if not (i == 2 and n in ("Interior", "SteeringWheel"))]
    o = merged(names, "Chassis_LOD%d" % i, zero); reduce(o, t); keep.append(o); P(o.name, tris(o), "tris")
wheels = []
for k in ("FL", "FR", "RL", "RR"):
    c = OBJ["Wheel_" + k].matrix_world.translation.copy()
    parts = [n for n in ("Wheel_%s_Spin" % k,) if n in OBJ]
    lod = []
    for i, t in enumerate(BUDGET["Wheel"]):
        o = merged(parts, "W_%s_LOD%d" % (k, i), c); reduce(o, t); lod.append(o)
    wheels.append((k, c, lod)); P("Wheel", k, [tris(o) for o in lod], "at", [round(v, 3) for v in c])

roof = max(v.co.z for v in keep[0].data.vertices if abs(v.co.x) < 0.25)
top = [v.co.y for v in keep[0].data.vertices if v.co.z > roof - 0.02]
ry = (min(top) + max(top)) / 2
def flat(name, c, e=0):
    m = MAT.new(name); m.use_nodes = True; b = next(n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED')
    b.inputs['Base Color'].default_value = (*c, 1); m.diffuse_color = (*c, 1); return m
bm = bmesh.new(); mats = [flat("RL_Police_Base", (.02, .02, .02)), flat("RL_Police_Red", (.8, .02, .02)), flat("RL_Police_Blue", (.02, .08, .9))]
def box(c, d, mi):
    r = bmesh.ops.create_cube(bm, size=1, matrix=Matrix.Translation(c) @ Matrix.Diagonal((*d, 1)))
    for f in {f for v in r['verts'] for f in v.link_faces}: f.material_index = mi
z = roof - 0.01
box((0, ry, z + .02), (1.12, .26, .05), 0); box((.29, ry, z + .085), (.50, .22, .09), 1); box((-.29, ry, z + .085), (.50, .22, .09), 2); box((0, ry, z + .08), (.07, .22, .08), 0)
me = bpy.data.meshes.new("PoliceBar"); bm.to_mesh(me); bm.free()
for m in mats: me.materials.append(m)
bar = OBJ.new("PoliceBar", me); col.objects.link(bar); keep.append(bar)

for o in source:
    OBJ.remove(o, do_unlink=True)
root = OBJ.new("Aventador_Rival", None); col.objects.link(root)
for o in keep: o.parent = root
for k, c, lod in wheels:
    e = OBJ.new("Wheel_" + k, None); col.objects.link(e); e.parent = root; e.location = c
    for i, o in enumerate(lod):
        o.parent = e; o.name = "Wheel_%s_LOD%d" % (k, i)
bpy.context.view_layer.update()
ms = [o for o in OBJ if o.type == 'MESH']

# export with the same axis conversion as prep_stage3.py
from io_scene_fbx import export_fbx_bin
def turn(m):
    for o in OBJ:
        if o.type == 'MESH': o.data.transform(m)
        o.location = m @ o.location
    bpy.context.view_layer.update()
yup = Matrix.Rotation(math.radians(-90), 4, 'X')
out = os.path.abspath("SourceAssets/Exports"); fbx = os.path.join(out, "Aventador_Rival.fbx")
turn(yup); plain = export_fbx_bin.save
def as_is(op, ctx, **kw):
    kw["global_matrix"] = Matrix(); return plain(op, ctx, **kw)
export_fbx_bin.save = as_is
bpy.ops.export_scene.fbx(filepath=fbx, object_types={'EMPTY', 'MESH'}, axis_forward='-Z', axis_up='Y', apply_scale_options='FBX_SCALE_ALL',
                         bake_space_transform=False, mesh_smooth_type='FACE', use_mesh_modifiers=False, add_leaf_bones=False, bake_anim=False, path_mode='STRIP')
export_fbx_bin.save = plain; turn(yup.inverted())
P("FBX", round(os.path.getsize(fbx) / 1e6, 1), "MB, LOD totals", [sum(tris(o) for o in ms if o.name.endswith("LOD%d" % i)) for i in range(3)])

# preview: rival colour, police livery, and the two lighter versions
sc = bpy.context.scene; sc.render.engine = 'BLENDER_WORKBENCH'; sc.display.shading.light = 'STUDIO'; sc.display.shading.color_type = 'MATERIAL'; sc.display.shading.show_cavity = True
if sc.world is None: sc.world = bpy.data.worlds.new("Prev")
sc.world.color = (.25, .25, .25); W, H = 900, 520
sc.render.resolution_x, sc.render.resolution_y, sc.render.resolution_percentage = W, H, 100; sc.render.image_settings.file_format = 'PNG'
cam = OBJ.new("Prev", bpy.data.cameras.new("Prev")); col.objects.link(cam); sc.camera = cam; cam.data.lens = 50
cam.location = (4.6, -5.6, 1.9); cam.rotation_euler = (Vector((0, 0, .5)) - cam.location).to_track_quat('-Z', 'Y').to_euler(); tiles = []
for name, lod, paint, doors, police in (("rival", 0, (.03, .10, .45), (.03, .10, .45), False), ("police", 0, (.85, .86, .88), (.02, .09, .32), True), ("lod1", 1, (.75, .35, .02), (.75, .35, .02), False), ("lod2", 2, (.75, .35, .02), (.75, .35, .02), False)):
    MAT["RL_Car_Paint"].diffuse_color = (*paint, 1); door.diffuse_color = (*doors, 1)
    for o in ms: o.hide_render = (o == bar and not police) or (o != bar and not o.name.endswith("LOD%d" % lod))
    p = os.path.join(out, "_r_%s.png" % name); sc.render.filepath = p; bpy.ops.render.render(write_still=True)
    im = bpy.data.images.load(p); tiles.append(np.array(im.pixels[:], dtype=np.float32).reshape(H, W, 4)); os.remove(p)
sheet = np.vstack([np.hstack(tiles[2:]), np.hstack(tiles[:2])]); sheet[..., 3] = 1
img = bpy.data.images.new("sheet", W * 2, H * 2); img.pixels = sheet.ravel(); img.filepath_raw = os.path.join(out, "rival_check.png"); img.file_format = 'PNG'; img.save()
P("DONE")
