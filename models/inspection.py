"""Bake original metre-scale models and rigid animation tracks for the SE2 visual test."""
from pathlib import Path
from struct import pack
from mathutils import Vector
import bpy, gzip, math

base=Path(__file__).resolve().parent
folder=base/'inspection'
folder.mkdir(exist_ok=True)
light=Vector((-.42,-.63,.8)).normalized()
def bake(path):
    bpy.ops.wm.open_mainfile(filepath=str(path))
    scene=bpy.context.scene
    end=1 if scene.name=='SystemProjector' else scene.frame_end
    frames=list(range(1,end+1,3))
    if end!=frames[-1]:frames.append(end)
    scene.frame_set(1)
    objects=[o for o in scene.objects if o.type in {'MESH','CURVE','FONT'} and not o.hide_render and not o.name.startswith(('Woven sleeve','Drum tracer'))]
    for o in objects:
        if o.type=='CURVE':
            if o.name.startswith('Core'):o.data.bevel_depth*=1.2
            o.data.bevel_resolution=0
            o.data.resolution_u=2
    bpy.context.view_layer.update()
    inverse=[o.matrix_world.inverted_safe() for o in objects]
    tracks=[bytearray() for o in objects]
    for frame in frames:
        scene.frame_set(frame)
        for o,inv,track in zip(objects,inverse,tracks):
            mat=o.matrix_world@inv
            q=mat.to_quaternion()
            track.extend(pack('<7f',*map(lambda x:round(x,5),(*mat.translation,q.x,q.y,q.z,q.w))))
    scene.frame_set(1)
    parts={}
    deps=bpy.context.evaluated_depsgraph_get()
    for o,track in zip(objects,tracks):
        src=o if o.type=='MESH' else o.evaluated_get(deps)
        geo=src.data if o.type=='MESH' else src.to_mesh()
        verts=[o.matrix_world@v.co for v in geo.vertices]
        mat=o.active_material
        color=mat.diffuse_color[:3] if mat else (.32,.42,.47)
        tris=parts.setdefault(bytes(track),bytearray())
        for tri in geo.loop_triangles:
            a,b,c=[verts[i] for i in tri.vertices]
            normal=(b-a).cross(c-a)
            if normal.length_squared<1e-17:continue
            normal.normalize()
            gain=.48+.52*max(0,normal.dot(light))
            if mat and mat.name.startswith('Status'):gain=1.5
            rgb=[min(255,int(255*(gain*x)**.455)) for x in color]
            tris.extend(pack('<9f3B',*a,*b,*c,*rgb))
        if o.type!='MESH':src.to_mesh_clear()
    count=sum(len(t)//39 for t in parts.values())
    assert 0<count<=110000 and len(parts)<1024,(path,count,len(parts))
    data=bytearray(pack('<4sii',b'HLI1',len(frames),len(parts)))
    for track,tris in parts.items():
        data.extend(track)
        data.extend(pack('<i',len(tris)//39))
        data.extend(tris)
    (folder/(path.stem+'.hli')).write_bytes(gzip.compress(data,compresslevel=4,mtime=0))
    print('BAKED',path.stem,len(parts),count,flush=True)

for path in sorted((base/'blocks').glob('*/*.blend')):bake(path)

