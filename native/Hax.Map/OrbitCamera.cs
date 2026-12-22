using Hax.Orbits;

namespace Hax.Map;

public enum PinKind { Target, Periapsis, Apoapsis, Contact, Ascending, Descending, Ship, Asteroid, Base, Waypoint,
    Beacon, ShipPass, RockPass, Signal, Character, Cargo }
public readonly record struct MapPin(PinKind Kind, string Label, Vector3d Position, double? Seconds = null,
    long TrackId=0, Vector3d? Velocity=null,double BodyRadius=0, ShipAxes? Axes=null);
public readonly record struct ScreenPoint(Pixel Point, double Depth, bool BehindPlanet);
public readonly record struct ShipAxes(Vector3d Forward,Vector3d Up)
{
    public static ShipAxes World=>new(new(0,1,0),new(0,0,1));
    public bool Valid=>Forward.IsFinite && Up.IsFinite && Vector3d.Cross(Forward,Up).Length>.001;
}

/// <summary>Orthographic orbit camera. Distances and depth in metres, angles in radians.</summary>
public readonly record struct OrbitCamera(double Yaw, double Tilt,double Roll=0)
{
    public static OrbitCamera AlongVelocity(ShipAxes ship,Vector3d? velocity)
    {
        if(!ship.Valid)ship=ShipAxes.World;
        // The projection's positive depth axis points back at the viewer.
        var back=-(velocity is {IsFinite:true,Length:>.01} v?v:ship.Forward).Normalized();
        var right=Vector3d.Cross(ship.Up,back);
        // Flying straight up/down makes projected cockpit up undefined.
        // In that case put the cockpit's right side on screen right.
        if(right.Length<.001){
            var lateral=Vector3d.Cross(ship.Forward,ship.Up);
            right=lateral-back*Vector3d.Dot(lateral,back);
        }
        right=right.Normalized();
        double yaw=Math.Atan2(back.X,-back.Y);
        double tilt=Math.Atan2(double.Hypot(back.X,back.Y),back.Z);
        var (s,c)=Math.SinCos(yaw);
        var basisX=new Vector3d(c,s,0);
        var basisY=Vector3d.Cross(back,basisX);
        return new(yaw,tilt,Math.Atan2(Vector3d.Dot(right,basisY),Vector3d.Dot(right,basisX)));
    }
    public OrbitCamera Turn(double yaw, double tilt)
    {
        if (!double.IsFinite(Yaw+yaw) || !double.IsFinite(Tilt+tilt))
            throw new ArgumentException("Invalid camera angle.");
        return new(Math.IEEERemainder(Yaw+yaw, Math.Tau), Math.IEEERemainder(Tilt+tilt, Math.Tau),Roll);
    }

    public Func<Vector3d, ScreenPoint> Projector(Vector3d focus, Pixel offset, double scale, double radius)
    {
        if (!(scale > 0 && radius > 0 && double.IsFinite(scale*radius)))
            throw new ArgumentException("Invalid map scale.");
        var (s,c) = Math.SinCos(Yaw);
        var (u,v) = Math.SinCos(Tilt);
        var (sr,cr)=Math.SinCos(Roll);
        var x = new Vector3d(c,s,0);
        var y = new Vector3d(-s*v,c*v,u);
        var right=x*cr+y*sr;
        var up=y*cr-x*sr;
        var front = new Vector3d(s*u,-c*u,v);
        return p =>
        {
            var relative=p-focus;
            var point=new Pixel(offset.X+Vector3d.Dot(relative,right)*scale,
                                offset.Y-Vector3d.Dot(relative,up)*scale);
            double depth=Vector3d.Dot(p,front);
            if (!double.IsFinite(point.X) || !double.IsFinite(point.Y) || !double.IsFinite(depth))
                throw new ArgumentException("Projection outside display range.");
            double projectedRadius=double.Hypot(Vector3d.Dot(p,right),Vector3d.Dot(p,up));
            bool hidden=projectedRadius<radius && depth<Math.Sqrt((radius-projectedRadius)*(radius+projectedRadius))-1e-7;
            return new(point,depth,hidden);
        };
    }
}

/// <summary>Unflattened, synchronized coordinates in the fixed planet's inertial frame.</summary>
public sealed record SpatialTrack(Planet Planet, OrbitState State, double BodyRadius,
    IReadOnlyList<PathPoint> Coast, IReadOnlyList<MapPin> Pins);

public sealed record ProjectedTrack(SpatialTrack Space, IReadOnlyList<ScreenPoint> Coast,
    IReadOnlyList<ScreenPoint> Pins);
