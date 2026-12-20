using Keen.VRage.Core;
using Keen.VRage.Library.Mathematics;
using Hax.Map;
using N=System.Numerics.Vector3;
using Mat=System.Numerics.Matrix4x4;

namespace HaxOrbital.Game;

internal sealed partial class Instruments
{
    static readonly string[] Models=["SystemProjector"];
    InspectionModel? model;
    int modelIndex=-1;
    WorldTransform? pinned;

    void NextModel(int direction)
    {
        modelIndex=((modelIndex<0 && direction<0?0:modelIndex)+direction+Models.Length)%Models.Length;
        pinned=null;model=null;refresh=0;
        try
        {
            model=new InspectionModel(Models[modelIndex]);
            Notice($"Visual test · {Models[modelIndex]}");
        }
        catch(InvalidDataException e){Notice($"Model unavailable · {e.Message}");}
    }

    void DrawModel(WorldTransform camera)
    {
        if(model==null)return;
        var pose=pinned??camera;
        var origin=Local(pose,new(0,-1.07,-3.6));
        var axisX=Local(pose,new(1,0,0))-pose.Position;
        var axisY=Local(pose,new(0,1,0))-pose.Position;
        var axisZ=Local(pose,new(0,0,1))-pose.Position;
        Vector3D At(N p)=>origin+axisX*p.X+axisY*p.Y+axisZ*p.Z;
        var orient=Mat.CreateRotationZ(.31f)*Mat.CreateRotationX(-1.39f);
        var frame=model.Frame;
        if((camera.Position-origin).Length()<40)
        {
            foreach(var part in model.Parts)
            {
                var m=InspectionModel.Transform(part,frame)*orient;
                foreach(ref readonly var face in part.Faces.AsSpan())
                {
                    var a=At(N.Transform(face.A,m));
                    var b=At(N.Transform(face.B,m));
                    var c=At(N.Transform(face.C,m));
                    // Some source panels are single-sided. Wind each toward the viewer.
                    if(Vector3D.Dot(Vector3D.Cross(b-a,c-a),camera.Position-a)<0)(b,c)=(c,b);
                    mesh!.AddTriangle(a,b,c,new ColorSRGB(face.R,face.G,face.BColor),true);
                }
            }
            {
                long now=Environment.TickCount64;
                if(now>=refresh){refresh=now+200;Measure(camera);}
                if(drawing!=null)Project(pose,0,camera.Position,
                    v=>At(N.Transform(new N((float)v.X,-(float)v.Z,.75f+(float)v.Y),orient)));
            }
        }
        const string action="Q  Lines";
        mesh!.AddText(Local(camera,new(0,.39,-1)),
            $"{Models[modelIndex]}   ·   Visual only   ·   Left Alt + F  Next    Ctrl+P  {(pinned.HasValue?"Unpin":"Pin")}    {action}    Ctrl+X  Close",
            Color(HoloInk.Orbit),.59f);
    }
}
