# Read-only check of aventador_stage1.blend: measures yaw and door fit, renders one sheet.
import bpy, math, os
import numpy as np
from mathutils import Vector
from mathutils.kdtree import KDTree

P = lambda *a: print("CHECK", *a)
OBJ = bpy.data.objects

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
    # reflect across the vertical plane through (off, 0), turned by yaw from +Y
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

# 1. yaw of the wheels and of the body
c = {}
for n in ('pneu1.000', 'pneu1.001', 'pneu1.002', 'pneu1.003'):
    b = np.array([v.co for v in OBJ[n].data.vertices])
    c[n] = (b.min(0) + b.max(0)) / 2
mid_r = (c['pneu1.000'] + c['pneu1.001']) / 2
mid_f = (c['pneu1.002'] + c['pneu1.003']) / 2
P("WHEEL_YAW_DEG", round(math.degrees(math.atan2(mid_f[0] - mid_r[0], mid_r[1] - mid_f[1])), 2))
body = ['car', 'ailearriere', 'grilles', 'phares', 'pharearriere', 'parbrise']
a, d, e = fit(verts(body))
P("BODY_YAW_DEG", round(math.degrees(a), 2), "offset_x_mm", round(d * 1000), "fit_mm", round(e * 1000, 1))

# 2. door fit: the mirrored right door should land on the left door
kd = tree(verts(['Plane.000'], 10**9))
dist = [kd.find(mirror(p, a, d))[2] * 1000 for p in verts(['Plane.030'])]
P("DOOR_GAP_MM median", round(float(np.median(dist)), 1), "worst", round(max(dist), 1))

# 3. six views on one sheet
sc = bpy.context.scene
sc.render.engine = 'BLENDER_WORKBENCH'
sc.display.shading.light = 'STUDIO'
sc.display.shading.color_type = 'MATERIAL'
sc.display.shading.show_cavity = True
W, H = 900, 620
sc.render.resolution_x, sc.render.resolution_y = W, H
sc.render.resolution_percentage = 100
sc.render.image_settings.file_format = 'PNG'
cd = bpy.data.cameras.new("ChkCam")
cam = OBJ.new("ChkCam", cd)
sc.collection.objects.link(cam)
sc.camera = cam
out = os.path.abspath("SourceAssets/Exports")
views = [("left", (14, 0, 0.6), 5.4), ("right", (-14, 0, 0.6), 5.4),
         ("top", (0, 0, 15), 5.4), ("front", (0, -14, 0.6), 3.2),
         ("front_left", (5, -6.5, 2.4), None), ("rear_right", (-5, 6.5, 2.4), None)]
tiles = []
for name, loc, scale in views:
    cam.location = loc
    look = Vector((0, 0, 0.55)) - Vector(loc)
    cam.rotation_euler = (0, 0, math.pi / 2) if name == "top" else look.to_track_quat('-Z', 'Y').to_euler()
    cd.type = 'ORTHO' if scale else 'PERSP'
    if scale:
        cd.ortho_scale = scale
    path = os.path.join(out, "_tile_" + name + ".png")
    sc.render.filepath = path
    bpy.ops.render.render(write_still=True)
    im = bpy.data.images.load(path)
    tiles.append(np.array(im.pixels[:], dtype=np.float32).reshape(H, W, 4))
    os.remove(path)
rows = [np.hstack(tiles[i:i + 2]) for i in (4, 2, 0)]  # image rows run bottom to top
sheet = np.vstack(rows)
img = bpy.data.images.new("sheet", W * 2, H * 3)
img.pixels = sheet.ravel()
img.filepath_raw = os.path.join(out, "s1_check.png")
img.file_format = 'PNG'
img.save()
P("SAVED s1_check.png")
