using Hax.Orbits;

namespace Hax.Map;

public enum PinKind { Target, Periapsis, Apoapsis, Contact, Ascending, Descending, Ship, Asteroid, Base, Waypoint,
    Beacon, ShipPass, RockPass }
public readonly record struct MapPin(PinKind Kind, string Label, Vector3d Position, double? Seconds = null,
    long TrackId=0, Vector3d? Velocity=null);
public readonly record struct ScreenPoint(Pixel Point, double Depth, bool BehindPlanet);

/// <summary>Orthographic orbit camera. Distances and depth in metres, angles in radians.</summary>
public readonly record struct OrbitCamera(double Yaw, double Tilt)
{
    public OrbitCamera Turn(double yaw, double tilt)
    {
        if (!double.IsFinite(Yaw+yaw) || !double.IsFinite(Tilt+tilt))
            throw new ArgumentException("Invalid camera angle.");
        return new(Math.IEEERemainder(Yaw+yaw, Math.Tau), Math.IEEERemainder(Tilt+tilt, Math.Tau));
    }

    public Func<Vector3d, ScreenPoint> Projector(Vector3d focus, Pixel offset, double scale, double radius)
    {
        if (!(scale > 0 && radius > 0 && double.IsFinite(scale*radius)))
            throw new ArgumentException("Invalid map scale.");
        var (s,c) = Math.SinCos(Yaw);
        var (u,v) = Math.SinCos(Tilt);
        var right = new Vector3d(c,s,0);
        var up = new Vector3d(-s*v,c*v,u);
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
