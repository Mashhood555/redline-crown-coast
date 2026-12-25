import bpy, os
P = lambda *a: print("INSPECT", *a)
out = os.path.abspath("SourceAssets/Exports")
os.makedirs(out, exist_ok=True)

users = {}
for o in bpy.data.objects:
    if o.type == 'MESH':
        for s in o.material_slots:
            if s.material:
                users.setdefault(s.material.name, set()).add(o.name)

def val(p, name):
    s = p.inputs.get(name)
    if s is None:
        return None
    if s.is_linked:
        return "LINKED"
    v = s.default_value
    try:
        return tuple(round(x, 2) for x in v)
    except TypeError:
        return round(v, 2)

for m in bpy.data.materials:
    if not m.node_tree:
        P("MAT", m.name, "NO_NODES", "diffuse", tuple(round(x, 2) for x in m.diffuse_color))
        continue
    p = next((n for n in m.node_tree.nodes if n.type == 'BSDF_PRINCIPLED'), None)
    types = sorted({n.type for n in m.node_tree.nodes} - {'OUTPUT_MATERIAL'})
    objs = sorted(users.get(m.name, []))[:3]
    if p:
        P("MAT", m.name, "base", val(p, 'Base Color'), "met", val(p, 'Metallic'),
          "rough", val(p, 'Roughness'), "alpha", val(p, 'Alpha'), "used", objs)
    else:
        P("MAT", m.name, "NO_PRINCIPLED", types, "used", objs)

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
tgt.location = (0.1, -2.4, 0.9)
c = cam.constraints.new('TRACK_TO')
c.target = tgt
c.track_axis = 'TRACK_NEGATIVE_Z'
c.up_axis = 'UP_Y'
views = {
    "side":    ((24, -2.4, 1.0), 'ORTHO', 15),
    "top":     ((0.1, -3.4, 25), 'ORTHO', 15),
    "front34": ((12, -18, 5), 'PERSP', None),
}
for name, (loc, kind, scale) in views.items():
    cam.location = loc
    cd.type = kind
    if scale:
        cd.ortho_scale = scale
    bpy.context.view_layer.update()
    sc.render.filepath = os.path.join(out, "preview_" + name + ".png")
    bpy.ops.render.render(write_still=True)
    P("RENDERED", sc.render.filepath)
