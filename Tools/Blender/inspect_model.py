import bpy
rows = []
total = 0
for o in bpy.data.objects:
    if o.type == 'MESH':
        t = sum(len(p.vertices) - 2 for p in o.data.polygons)
        total += t
        rows.append((t, o.name, o.parent.name if o.parent else '-', len(o.modifiers)))
rows.sort(reverse=True)
print("TOTAL_TRIS", total, "MESH_OBJECTS", len(rows))
print("TOP 40 (tris, name, parent, modifiers):")
for r in rows[:40]:
    print(r)
keys = ('wheel', 'tire', 'tyre', 'rim', 'door', 'steer', 'motor', 'engine')
print("KEY PARTS:", sorted(o.name for o in bpy.data.objects if any(k in o.name.lower() for k in keys)))
