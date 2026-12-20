using System.IO.Compression;
using System.Numerics;

namespace HaxOrbital;

// Files are baked from our Blender scenes by models/inspection.py. All distances are metres.
internal sealed class InspectionModel
{
    internal record struct Pose(Vector3 Position,Quaternion Rotation);
    internal record struct Face(Vector3 A,Vector3 B,Vector3 C,byte R,byte G,byte BColor);
    internal sealed record Part(Pose[] Poses,Face[] Faces);
    internal readonly Part[] Parts;
    internal readonly int Frames;
    long start,elapsed;
    public bool Playing {get;private set;}
    internal InspectionModel(string name)
    {
        using var resource=typeof(InspectionModel).Assembly.GetManifestResourceStream($"HaxOrbital.{name}.hli")
            ?? throw new InvalidDataException($"Missing inspection mesh {name}");
        using var stream=new GZipStream(resource,CompressionMode.Decompress);
        using var data=new BinaryReader(stream);
        if(data.ReadUInt32()!=0x31494c48)throw new InvalidDataException("Unknown inspection mesh");
        int Count(int low,int high)
        {
            int n=data.ReadInt32();
            return n>=low && n<=high?n:throw new InvalidDataException("Invalid mesh count");
        }
        Vector3 Point()=>new(data.ReadSingle(),data.ReadSingle(),data.ReadSingle());
        Frames=Count(1,90);
        Parts=new Part[Count(1,1024)];
        int budget=110000;
        for(int i=0;i<Parts.Length;i++)
        {
            var poses=new Pose[Frames];
            for(int f=0;f<Frames;f++)
            {
                var p=Point();
                var q=new Quaternion(Point(),data.ReadSingle());
                if(!(p.Length()<30 && Math.Abs(q.LengthSquared()-1)<.001))throw new InvalidDataException("Invalid mesh pose");
                poses[f]=new(p,Quaternion.Normalize(q));
            }
            var faces=new Face[Count(0,budget)];
            budget-=faces.Length;
            for(int j=0;j<faces.Length;j++)
            {
                var a=Point();var b=Point();var c=Point();
                if(!(a.Length()+b.Length()+c.Length()<40))throw new InvalidDataException("Invalid inspection mesh");
                faces[j]=new(a,b,c,data.ReadByte(),data.ReadByte(),data.ReadByte());
            }
            Parts[i]=new(poses,faces);
        }
        if(stream.ReadByte()!=-1 || budget==110000)throw new InvalidDataException("Unexpected mesh size");
    }

    public void Toggle()
    {
        if(Frames==1)return;
        var now=Environment.TickCount64;
        if(Playing)elapsed+=now-start;
        else start=now;
        Playing=!Playing;
    }

    internal float Frame
    {
        get
        {
            if(Frames==1)return 0;
            // One sample every three authored frames, play both directions at 24 fps.
            float last=Frames-1;
            float phase=(elapsed+(Playing?Environment.TickCount64-start:0))%((Frames-1)*250)/125f;
            return last-Math.Abs(last-phase);
        }
    }

    internal static Matrix4x4 Transform(Part part,float frame)
    {
        int i=(int)frame;
        var a=part.Poses[i];
        var b=part.Poses[Math.Min(i+1,part.Poses.Length-1)];
        return Matrix4x4.CreateFromQuaternion(Quaternion.Slerp(a.Rotation,b.Rotation,frame-i))*
               Matrix4x4.CreateTranslation(Vector3.Lerp(a.Position,b.Position,frame-i));
    }
}
