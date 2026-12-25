import bpy, os
from mathutils import Matrix, Vector

P = lambda *a: print("PREP", *a)
r2 = lambda v: tuple(round(x, 2) for x in v)

# 1. rest pose + close the left door
arm = bpy.data.objects['Armature']
arm.data.pose_position = 'REST'
door = bpy.data.objects['Plane.000']
P("door rot before", r2(door.rotation_euler))
door.rotation_euler.z = 0.0
bpy.context.view_layer.update()

# 2. bake modifiers into plain meshes (engine is dropped)
REMOVE = {'moteur'}
keep = [o for o in bpy.data.objects if o.type == 'MESH' and o.name not in REMOVE]
dg = bpy.context.evaluated_depsgraph_get()
baked = {}
for o in keep:
    me = bpy.data.meshes.new_from_object(o.evaluated_get(dg), depsgraph=dg)
    baked[o] = (me, o.matrix_world.copy())

# 3. unparent, bake world transform into vertices
for o, (me, mw) in baked.items():
    for c in list(o.constraints):
        o.constraints.remove(c)
    o.modifiers.clear()
    o.parent = None
    o.rotation_mode = 'XYZ'
    o.location = (0, 0, 0)
    o.rotation_euler = (0, 0, 0)
    o.scale = (1, 1, 1)
    o.delta_location = (0, 0, 0)
    o.delta_rotation_euler = (0, 0, 0)
    o.delta_scale = (1, 1, 1)
    me.transform(mw)
    if mw.determinant() < 0:
        me.flip_normals()
    o.data = me
for o in list(bpy.data.objects):
    if o not in baked:
        P("removing", o.type, o.name)
        bpy.data.objects.remove(o, do_unlink=True)

def bbox(o):
    cs = [v.co for v in o.data.vertices]
    mn = Vector((min(c.x for c in cs), min(c.y for c in cs), min(c.z for c in cs)))
    mx = Vector((max(c.x for c in cs), max(c.y for c in cs), max(c.z for c in cs)))
    return mn, mx

# 4. rescale: real Aventador wheelbase is 2.70 m
tires = {o.name: bbox(o) for o in baked if o.name.startswith('pneu1')}
ctr = {n: (a + b) / 2 for n, (a, b) in tires.items()}
ys = sorted(c.y for c in ctr.values())
front_y = sum(ys[:2]) / 2
rear_y = sum(ys[2:]) / 2
wheelbase = abs(rear_y - front_y)
s = 2.70 / wheelbase
cx = sum(c.x for c in ctr.values()) / len(ctr)
cy = (front_y + rear_y) / 2
zmin = min(a.z for a, b in tires.values())
P("old wheelbase", round(wheelbase, 3), "scale", round(s, 4))
M = Matrix.Scale(s, 4) @ Matrix.Translation((-cx, -cy, -zmin))
for o in baked:
    o.data.transform(M)

# 5. decimate per object
def tris(me):
    return sum(len(p.vertices) - 2 for p in me.polygons)

CAPS = {'car': 50000, 'grilles': 12000, 'interior.001': 30000, 'volant': 20000,
        'phares': 10000, 'plastique': 20000, 'pharearriere': 8000, 'interior': 4000,
        'ailearriere': 11000, 'vitremoteur': 4000, 'backcontener': 5000,
        'Plane.000': 15000, 'Plane.030': 15000}
for n in ('Plane.025', 'Plane.026', 'Plane.031', 'Plane.038'):
    CAPS[n] = 7000
for n in ('Plane.024', 'Plane.032', 'Plane.034', 'Plane.037'):
    CAPS[n] = 2500
for i in range(4):
    CAPS['pneu1.00%d' % i] = 9000
    CAPS['BezierCircle.00%d' % i] = 1500
    CAPS['Circle.00%d' % i] = 3000
DEFAULT_CAP = 8000

for o in baked:
    n = tris(o.data)
    cap = CAPS.get(o.name, DEFAULT_CAP)
    if n > cap * 1.1:
        m = o.modifiers.new("Dec", 'DECIMATE')
        m.decimate_type = 'COLLAPSE'
        m.ratio = cap / n
        m.use_collapse_triangulate = True
        dg = bpy.context.evaluated_depsgraph_get()
        me2 = bpy.data.meshes.new_from_object(o.evaluated_get(dg), depsgraph=dg)
        o.modifiers.remove(m)
        o.data = me2

# drop empty meshes
for o in list(baked):
    if len(o.data.vertices) == 0:
        nm = o.name
        del baked[o]
        bpy.data.objects.remove(o, do_unlink=True)
        P("dropped empty", nm)

# 6. report
rows = sorted(((tris(o.data), o.name) for o in baked), reverse=True)
P("TOTAL_TRIS", sum(r[0] for r in rows), "OBJECTS", len(rows))
for r in rows[:20]:
    P("OBJ", r)
for n in sorted(tires):
    a, b = bbox(bpy.data.objects[n])
    P("WHEEL", n, "centre", r2((a + b) / 2), "diam", round(b.z - a.z, 3), "width", round(b.x - a.x, 3))
allmin = Vector((1e9,) * 3)
allmax = Vector((-1e9,) * 3)
for o in baked:
    a, b = bbox(o)
    allmin = Vector(min(allmin[i], a[i]) for i in range(3))
    allmax = Vector(max(allmax[i], b[i]) for i in range(3))
P("CAR_SIZE x/y/z", r2(allmax - allmin), "min", r2(allmin), "max", r2(allmax))

# 7. save + previews
os.makedirs("SourceAssets/Blender", exist_ok=True)
bpy.ops.wm.save_as_mainfile(filepath=os.path.abspath("SourceAssets/Blender/aventador_stage1.blend"))
out = os.path.abspath("SourceAssets/Exports")
sc = bpy.context.scene
sc.render.engine = 'BLENDER_WORKBENCH'
sc.display.shading.light = 'STUDIO'
sc.display.shading.color_type = 'MATERIAL'
sc.render.resolution_x = 1200
sc.render.resolution_y = 1200
cd = bpy.data.cameras.new("PrevCam")
cam = bpy.data.objects.new("PrevCam", cd)
sc.collection.objects.link(cam)
sc.camera = cam
tgt = bpy.data.objects.new("PrevTarget", None)
sc.collection.objects.link(tgt)
tgt.location = (0, 0, 0.6)
c = cam.constraints.new('TRACK_TO')
c.target = tgt
c.track_axis = 'TRACK_NEGATIVE_Z'
c.up_axis = 'UP_Y'
views = [("s1_left", (-14, 0, 0.6), 'ORTHO', 7),
         ("s1_top", (0, -0.5, 15), 'ORTHO', 7),
         ("s1_front34", (6.5, -8, 2.6), 'PERSP', None)]
for name, loc, kind, scale in views:
    cam.location = loc
    cd.type = kind
    if scale:
        cd.ortho_scale = scale
    bpy.context.view_layer.update()
    sc.render.filepath = os.path.join(out, name + ".png")
    bpy.ops.render.render(write_still=True)
    P("RENDERED", name)
