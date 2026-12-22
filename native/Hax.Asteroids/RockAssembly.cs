using Hax.Orbits;

namespace Hax.Asteroids;

/// <summary>Unit quaternion. Positive rotation follows the right-hand rule.</summary>
public readonly record struct Rotation(double X, double Y, double Z, double W)
{
    public static Rotation Identity => new(0,0,0,1);
    private Vector3d V => new(X,Y,Z);
    private double Norm2 => V.LengthSquared+W*W;
    internal bool Valid => Math.Abs(Norm2-1)<1e-9;
    public Vector3d Apply(Vector3d v)
    {
        var cross = 2*Vector3d.Cross(V,v);
        return v + W*cross + Vector3d.Cross(V,cross);
    }

    public static Rotation operator *(Rotation a, Rotation b)
    {
        var v = a.W*b.V + b.W*a.V + Vector3d.Cross(a.V,b.V);
        var w = a.W*b.W - Vector3d.Dot(a.V,b.V);
        var scale = 1/Math.Sqrt(v.LengthSquared + w*w);
        return new(v.X*scale,v.Y*scale,v.Z*scale,w*scale);
    }

    internal Rotation Inverse()=>new(-X,-Y,-Z,W);

    internal Rotation Advance(Vector3d omega, double seconds)
    {
        double speed=omega.Length;
        if (speed==0 || seconds==0) return this;
        var (s,c)=Math.SinCos(speed*seconds/2);
        var v=(omega/speed)*s;
        return new Rotation(v.X,v.Y,v.Z,c)*this;
    }
}

// The native snapshot owns all voxel content, block state and inventories. These
// references must point to the same edited storage and verified load-bearing joints.
public readonly record struct GridPart(Guid Grid, Guid Joint, long Topology, double Mass,
    double Radius, Vector3d LocalCenter, Rotation LocalOrientation);

public readonly record struct PartPose(OrbitState Motion, Rotation Orientation, Vector3d AngularVelocity);

/// <summary>Local coordinates use the persistent voxel origin, independent of the changing center of mass.</summary>
public sealed record RockAssembly(RockIdentity Rock, Guid VoxelStore, long VoxelRevision,
    long Revision, double RockMass, double RockRadius, Vector3d RockCenter,
    Rotation Orientation, Vector3d AngularVelocity, GridPart[] Grids)
{
    internal RockAssembly Copy() => this with { Grids=Grids.OrderBy(g=>g.Grid).ToArray() };

    internal bool Same(RockAssembly observed) =>
        observed.Grids!=null && observed with { Grids=Grids } == this &&
        Grids.SequenceEqual(observed.Grids.OrderBy(g=>g.Grid));

    internal bool Measure(out double mass, out Vector3d center, out double radius)
    {
        mass=RockMass; center=default; radius=RockRadius;
        if (VoxelStore==Guid.Empty || VoxelRevision<0 || Revision<=0 ||
            !(mass>=1 && mass<=1e12 && radius>=.1 && radius<=10000) ||
            !Orientation.Valid || !double.IsFinite(AngularVelocity.Length*10) ||
            !(RockCenter.Length<=RockRadius) || Grids==null) return false;
        var moment=RockCenter*RockMass;
        foreach(var grid in Grids)
        {
            if (grid.Grid==Guid.Empty || grid.Joint==Guid.Empty || grid.Topology<=0 ||
                !grid.LocalOrientation.Valid || !(grid.Mass>0 && grid.Radius>0)) return false;
            mass+=grid.Mass;
            moment+=grid.Mass*grid.LocalCenter;
        }
        center=moment/mass;
        // A sphere about the new COM must contain every part at every orientation.
        radius=RockRadius+center.Length;
        foreach(var grid in Grids)
            radius=Math.Max(radius,grid.Radius+(grid.LocalCenter-center).Length);
        return mass<=1e12 && center.IsFinite && radius<=10000;
    }
}

public sealed partial class OrbitalWorld
{
    private Dictionary<int,RockAssembly> assemblies = new();

    // Defensive copy. The caller cannot change a saved grid or its joint by editing this array.
    public RockAssembly? Assembly(int id) => assemblies.TryGetValue(id,out var a) ? a.Copy() : null;

    private bool UniqueMembers(IEnumerable<RockAssembly> records)
    {
        HashSet<Guid> stores=new(), grids=new(), joints=new();
        if (belt != null && homes==null)
            foreach (var source in belt.Sources)
            {
                stores.Add(source.Id);
                grids.UnionWith(source.Stations);
            }
        foreach(var a in records)
        {
            if(a.Rock.Population!=population || !stores.Add(a.VoxelStore)) return false;
            foreach(var part in a.Grids)
                if(!grids.Add(part.Grid) || !joints.Add(part.Joint)) return false;
        }
        return true;
    }

    private bool RestoreAssemblies(RockAssembly[] records)
    {
        if(records==null || records.Length>field!.Bodies.Count) return false;
        foreach(var a in records)
        {
            if(a==null || !a.Measure(out var mass,out _,out var radius)) return false;
            var body=field.Bodies.SingleOrDefault(b=>b.Id==a.Rock.Id);
            if(body.Id<=0 || body.Mass!=mass || body.Radius!=radius ||
               !assemblies.TryAdd(body.Id,a.Copy())) return false;
        }
        return UniqueMembers(assemblies.Values);
    }

    private bool MatchesAssemblies(RockAssembly[] observed)
    {
        if(observed==null) return false;
        var live=assemblies.Values.Where(a=>field!.Bodies.Any(b=>b.Id==a.Rock.Id && !b.Inactive));
        var expected=live.ToDictionary(a=>a.Rock.Id);
        if(expected.Count!=observed.Length) return false;
        foreach(var a in observed)
            if(a==null || !expected.Remove(a.Rock.Id,out var current) || !current.Same(a)) return false;
        return true;
    }

    // Called at an exclusive physics boundary after a measured mining, construction
    // or detachment change. A failed verification freezes the previous field.
    public bool UpdateAssembly(RockAssembly change, bool verified) =>
        UpdateAssembly(change,verified,null);

    public bool UpdateAssembly(RockAssembly change, bool verified,Mineral[]? remaining)
    {
        if (Mode!=OrbitalMode.Running) return false;
        bool Hold()
        {
            DisarmShip();
            DetachTug();
            Mode=OrbitalMode.AwaitingSurvey;
            return false;
        }
        if (!verified || change==null || change.Grids==null) return Hold();
        var a=change.Copy();
        var body=field!.Bodies.SingleOrDefault(b=>b.Id==a.Rock.Id);
        if(body.Id<=0 || body.Inactive || !a.Measure(out var mass,out var center,out var radius))
            return Hold();
        var previous=assemblies.GetValueOrDefault(body.Id);
        Vector3d oldCenter=default;
        if(previous!=null)
        {
            if(a.Revision==previous.Revision && previous.Same(a)) return true;
            if(a.VoxelStore!=previous.VoxelStore || a.Revision<=previous.Revision ||
               a.VoxelRevision<previous.VoxelRevision || a.Orientation!=previous.Orientation ||
               !previous.Measure(out _,out oldCenter,out _)) return Hold();
        }
        var proposed=new Dictionary<int,RockAssembly>(assemblies){[body.Id]=a};
        if(!UniqueMembers(proposed.Values)) return Hold();
        // A change in mass distribution changes the reference point. Preserve the
        // world position and instantaneous velocity of the rock's local origin.
        var shift=a.Orientation.Apply(center-oldCenter);
        var originVelocity=body.State.Velocity-Vector3d.Cross(previous?.AngularVelocity ?? default,
            a.Orientation.Apply(oldCenter));
        var motion=new OrbitState(body.State.Position+shift,
            originVelocity+Vector3d.Cross(a.AngularVelocity,a.Orientation.Apply(center)));
        var replacement=body with {Mass=mass,Radius=radius,State=motion};
        StockRock? revised=null;
        if(homes!=null && !TryUpdateSource(a,mass,center,radius,remaining,out revised))return Hold();
        if(!field.Replace(replacement)) return Hold();
        if(revised!=null)belt!.Sources[body.Id-1]=revised;
        assemblies=proposed;
        signals.Remove(body.Id);
        if(flight.Grid==Guid.Empty || a.Grids.Any(g=>g.Grid==flight.Grid)) DisarmShip();
        return true;
    }

    public PartPose? Locate(int id, Guid grid=default)
    {
        if(Mode!=OrbitalMode.Running || !assemblies.TryGetValue(id,out var a))return null;
        var body=field!.Bodies.Single(b=>b.Id==id);
        a.Measure(out _,out var center,out _);
        Vector3d local=default;
        var attitude=a.Orientation;
        if(grid!=Guid.Empty)
        {
            var part=a.Grids.SingleOrDefault(g=>g.Grid==grid);
            if(part.Grid==Guid.Empty)return null;
            local=part.LocalCenter;
            attitude*=part.LocalOrientation;
        }
        var offset=a.Orientation.Apply(local-center);
        var velocity=body.State.Velocity+Vector3d.Cross(a.AngularVelocity,offset);
        return new(new(body.State.Position+offset,velocity),attitude,a.AngularVelocity);
    }

    private void AdvanceAssemblies(double start, IReadOnlyList<Contact> events)
    {
        foreach(var (id,a) in assemblies)
        {
            var hit=events.FirstOrDefault(c=>c.Id==id && c.OtherId==null);
            var elapsed=(hit.Id==id ? hit.Time : field!.Time)-start;
            assemblies[id]=a with {
                Orientation=a.Orientation.Advance(a.AngularVelocity,elapsed),
                AngularVelocity=hit.Id==id ? default : a.AngularVelocity
            };
        }
    }
}
