import bpy
from mathutils import Vector,Matrix
from pathlib import Path
scene=bpy.context.scene
cam=scene.camera
cam.data.lens=55
scene.cycles.samples=6
scene.render.resolution_x=750
scene.render.resolution_y=490
for label,pos in [('front',(0,0,500)),('bottom',(-358,-147,309)),('rear',(237,144,-420))]:
    w=Vector(pos).normalized();u=Vector((0,1,0)).cross(w).normalized()
    cam.rotation_euler=Matrix([u,w.cross(u),w]).transposed().to_euler()
    cam.location=pos;scene.render.filepath=str(Path(__file__).resolve().parent/(label+'.png'))
    bpy.ops.render.render(write_still=True)
