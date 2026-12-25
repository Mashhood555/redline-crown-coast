import bpy
from mathutils import Vector
P = lambda *a: print("INSPECT", *a)
dg = bpy.context.evaluated_depsgraph_get()
rows = []
base_total = eval_total = 0
mn = Vector((1e9, 1e9, 1e9))
mx = Vector((-1e9, -1e9, -1e9))
for o in bpy.data.objects:
    if o.type != 'MESH':
        continue
    base = sum(len(p.vertices) - 2 for p in o.data.polygons)
    eo = o.evaluated_get(dg)
    m = eo.to_mesh()
    ev = sum(len(p.vertices) - 2 for p in m.polygons)
    dim = tuple(round(v, 2) for v in eo.dimensions)
    for c in eo.bound_box:
        w = eo.matrix_world @ Vector(c)
        mn = Vector((min(mn[i], w[i]) for i in range(3)))
        mx = Vector((max(mx[i], w[i]) for i in range(3)))
    eo.to_mesh_clear()
    base_total += base
    eval_total += ev
    loc = tuple(round(v, 2) for v in o.matrix_world.translation)
    rows.append((ev, o.name, base, [md.type for md in o.modifiers], o.parent.name if o.parent else '-', loc, dim))
rows.sort(reverse=True)
P("EVAL_TOTAL", eval_total, "BASE_TOTAL", base_total)
P("CAR_BBOX_SIZE", tuple(round(v, 2) for v in (mx - mn)))
P("UNIT_SCALE", bpy.context.scene.unit_settings.scale_length)
for r in rows[:32]:
    P("MESH", r)
for o in bpy.data.objects:
    if o.type != 'MESH':
        P("NONMESH", o.type, o.name, o.parent.name if o.parent else '-', tuple(round(v, 2) for v in o.matrix_world.translation))
for a in bpy.data.armatures:
    for b in a.bones:
        P("BONE", b.name, b.parent.name if b.parent else '-')
P("ACTIONS", [a.name for a in bpy.data.actions])
P("MATERIALS", len(bpy.data.materials))
for i in bpy.data.images:
    P("IMAGE", i.name, tuple(i.size), i.source)
