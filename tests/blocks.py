# Run through Blender in the background after exporting the blocks.
import bpy as b
from mathutils import Vector
from pathlib import Path
from math import isclose
folder=Path(__file__).resolve().parents[1]/'models'/'blocks'
files=list(folder.glob('*/*.blend'))
assert len(files)==1
for file in files:
    b.ops.wm.open_mainfile(filepath=str(file))
    scene=b.context.scene
    assert scene.name==file.stem and not any(o.type in ('LIGHT','CAMERA') for o in scene.objects)
    def obj(prefix):
        return next(o for o in scene.objects if o.name.startswith(prefix))
    if file.parent.name=='Tethers':
        scene.frame_set(1)
        assert scene['line_mm']==(8 if file.stem.endswith('8') else 24)
        assert scene['quick_release']==file.stem.startswith('TowPoint')
        assert (scene['rear_port_m']==.5)==(not file.stem.startswith('Guide'))
        assert scene['drum']==file.stem.startswith('Winch')
        center=obj('Azimuth').matrix_world.translation
        assert abs(center.x)+abs(center.y)<.0001, center
        scene.frame_set(121)
        assert isclose(obj('Azimuth').rotation_euler.z,6.2831853,abs_tol=.0001)
        if file.stem.startswith('TowPoint'):
            plug=obj('Plug ferrule')
            p=plug.location.y
            scene.frame_set(147)
            assert plug.location.y<p-.04
        if file.stem.startswith('Guide'):
            scene.frame_set(141)
            assert obj('Keeper   /').rotation_euler.y < -1.5
        if file.stem.startswith('Winch'):
            assert not any(o.name.startswith('Plug') for o in scene.objects)
            assert len(obj('Wound line').data.splines[0].points)>900
    elif file.parent.name=='Orbital':
        assert file.stem=='SystemProjector' and scene['footprint_m']==1.5
        assert scene['map_diameter_m']==1.8 and scene['height_m']==.75
        assert obj('Emitter').location.z>.74
        assert not any(o.name.startswith('Forecast') for o in scene.objects)
        corners=[o.matrix_world@Vector(p) for o in scene.objects for p in o.bound_box]
        assert all(abs(p.x)<=.751 and abs(p.y)<=.751 and -.001<=p.z<=.751 for p in corners)
    else:
        assert scene['stock_cargo']==file.stem.startswith('Compact')
        crew=file.stem.startswith('Walkthrough')
        radius,z=(1.25,-.875) if crew else (.75,-.75)
        sockets=[o for o in scene.objects if o.name.startswith('SmallConveyor_')]
        assert len(sockets)==4
        panels=[o for o in scene.objects if o.name.startswith('Side service port' if crew else 'Small rear network port')]
        assert len(panels)==4
        for frame in ([1,25,55,85,109] if file.stem.endswith('Telescoping') else [1,25]):
            scene.frame_set(frame)
            for name,d in [('Left',(-1,0,0)),('Right',(1,0,0)),('Top',(0,1,0)),('Bottom',(0,-1,0))]:
                socket=scene.objects['SmallConveyor_'+name+'_01']
                target=Vector(d)*radius+Vector((0,0,z))
                assert (socket.matrix_world.translation-target).length<1e-5
                assert (socket.matrix_world.to_scale()-Vector((.50,.50,.05))).length<1e-5
                assert (socket.matrix_world.to_quaternion()@Vector((0,0,-1))-Vector(d)).length<1e-5
                assert socket['dummy_type']=='29d45e5b-2ddf-4ba5-9031-885260550947'
                assert min((p.matrix_world@(sum((Vector(c) for c in p.bound_box),Vector())/8)-target).length for p in panels)<.01
        pin=obj('Iris pin')
        scene.frame_set(1)
        opening=pin.rotation_euler.z
        scene.frame_set(25)
        assert opening-pin.rotation_euler.z>1
        rods=[o for o in scene.objects if o.name.startswith('Rod end')]
        if file.stem.endswith('Fixed'):
            assert not rods and scene.frame_end==25
        else:
            assert len(rods)==4 and scene.frame_end==109
            base=[o.location.z for o in rods]
            for frame,stroke in [(55,1),(85,2),(109,2),(25,0)]:
                scene.frame_set(frame)
                assert all(abs(o.location.z-z-stroke)<.001 for o,z in zip(rods,base))
    print('PASS',file.stem)
print('1/1 block reload checks passed.')
