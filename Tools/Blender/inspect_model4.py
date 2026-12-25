import bpy, os
P = lambda *a: print("INSPECT", *a)
r3 = lambda v: tuple(round(x, 3) for x in v)
out = os.path.abspath("SourceAssets/Exports")
arm = bpy.data.objects['Armature']
P("ARM", arm.data.pose_position, "rot", r3(arm.rotation_euler), "scale", r3(arm.scale),
  "anim", arm.animation_data is not None)
if arm.animation_data:
    P("DRIVERS", [d.data_path for d in arm.animation_data.drivers])
for pb in arm.pose.bones:
    b = pb.bone
    P("PBONE", pb.name, "parent", pb.parent.name if pb.parent else '-',
      "head", r3(b.head_local), "tail", r3(b.tail_local), pb.rotation_mode,
      "quat", r3(pb.rotation_quaternion), "eul", r3(pb.rotation_euler),
      "loc", r3(pb.location), "scl", r3(pb.scale), "cons", [c.type for c in pb.constraints])
for o in bpy.data.objects:
    if o.type == 'MESH' and (o.parent and o.parent.name == 'Armature' or o.name.startswith('Plane.0') and o.name in ('Plane.000', 'Plane.030')):
        sk = [k.name for k in o.data.shape_keys.key_blocks] if o.data.shape_keys else []
        P("CHILD", o.name, o.parent_type, o.parent_bone or '-', "rot", r3(o.rotation_euler),
          "scl", r3(o.scale), "vgroups", [g.name for g in o.vertex_groups][:6],
          "mods", [m.type for m in o.modifiers], "cons", [c.type for c in o.constraints],
          "shapekeys", sk)

arm.data.pose_position = 'REST'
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
cd.type = 'ORTHO'
cd.ortho_scale = 15
for name, loc in {"side_rest": (24, -2.4, 1.0), "top_rest": (0.1, -3.4, 25)}.items():
    cam.location = loc
    bpy.context.view_layer.update()
    sc.render.filepath = os.path.join(out, "preview_" + name + ".png")
    bpy.ops.render.render(write_still=True)
    P("RENDERED", name)
