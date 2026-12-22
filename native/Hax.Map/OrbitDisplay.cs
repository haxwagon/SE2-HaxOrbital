using Hax.Orbits;

namespace Hax.Map;

public enum Focus { Planet, Vehicle }
public readonly record struct Pixel(double X, double Y);
public readonly record struct Marker(Pixel Point, double Seconds);
public sealed record Track(Pixel Center, double PlanetPixels, Pixel Vehicle,
    IReadOnlyList<Pixel> Path, Marker? Periapsis, Marker? Apoapsis, Marker? Impact, ProjectedTrack Projection);
public sealed record Instruments(OrbitElements Elements, double Altitude, double Speed,
    double PeriapsisAltitude, double? ApoapsisAltitude, Vector3d Gravity, double? TimeToImpact);
public sealed record DisplayFrame(Instruments? Hud, Track? Map, string Model, string? Error = null);

/// <summary>Prediction only. The camera moves independently of the measured state.</summary>
public sealed class OrbitDisplay
{
    public bool ShowHud { get; set; }
    public bool ShowMap { get; set; }
    public Focus CenterOn { get; private set; }
    public Pixel Offset { get; private set; }
    public double Zoom { get; private set; } = 1;
    private const string Model = "Inverse square · spherical terrain envelope · coast prediction";

    public OrbitCamera Camera { get; private set; }
    // A planet's gravitational parameter alone does not mean the ship is
    // accelerating. Only show a hypothetical coast if the pilot requests it.
    public SpatialTrack? ShipPath(Planet planet,OrbitState state,bool gravityActive,bool preview,double? handoff=null)
    {
        if(!gravityActive && (!preview || state.Velocity.Length<=.01))return null;
        if(!planet.IsValid || !state.IsFinite || state.Position.Length<=planet.Radius)return null;
        var horizon=Math.Min(86400,planet.Analyze(state).Period??1800);
        if(handoff is {} exit)horizon=Math.Min(horizon,exit);
        return Sample(planet,state,1,horizon).Map?.Projection.Space;
    }
    public TargetArc? PredictTarget(Planet primary,MapPin target)
    {
        if(!primary.IsValid || target.TrackId==0 || target.Kind==PinKind.Base ||
            target.Velocity is not {IsFinite:true,Length:>.01} v || !target.Position.IsFinite ||
            target.Position.Length<=primary.Radius)return null;
        var state=new OrbitState(target.Position,v);
        try
        {
            double horizon=Math.Min(86400,primary.Analyze(state).Period??1800);
            var track=Sample(primary,state,1,horizon).Map?.Projection.Space;
            return track==null?null:new(target.TrackId,track.Coast.Select(p=>p.State.Position).ToArray());
        }
        catch(ArgumentException){return null;}
    }
    public void Rotate(double yaw, double tilt) => Camera = Camera.Turn(yaw,tilt);
    public void ResetView()
    {
        Camera=default;
        Zoom=1;
        Center(Focus.Planet);
    }

    public void Center(Focus focus)
    {
        CenterOn = focus;
        Offset = default;
    }

    public void Pan(double x, double y)
    {
        if (!double.IsFinite(Offset.X + x) || !double.IsFinite(Offset.Y + y))
            throw new ArgumentException("Invalid pan");
        Offset = new(Offset.X + x, Offset.Y + y);
    }

    public void Magnify(double factor)
    {
        if (!double.IsFinite(factor) || factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
        Zoom = Math.Clamp(Zoom * factor, .05, 100);
    }

    public DisplayFrame Sample(Hax.Asteroids.OrbitalWorld world, int bodyId,
        double pixelsPerMetre, double horizon)
    {
        if (!ShowHud && !ShowMap) return new(null,null,Model);
        if (world.Mode != Hax.Asteroids.OrbitalMode.Running)
            return new(null,null,Model,world.Issue ?? world.Mode.ToString());
        if (world.HasBelt)
        {
            var tracks = world.Tracks().ToArray();
            var target = tracks.SingleOrDefault(t => t.Id == bodyId);
            if (target.Id == 0) return new(null,null,Model,"Undiscovered or unavailable");
            var pins = tracks.Where(t => t.Id != bodyId).Select(TrackPin).ToArray();
            var sample = Sample(world.Planet,target.State,pixelsPerMetre,horizon,target.Radius,pins);
            return sample with { Model=sample.Model + (target.Live ? " · Beacon" : $" · Estimate aged {target.Age:F1} s") };
        }
        return SampleBody(world.Planet,world.Bodies,bodyId,pixelsPerMetre,horizon,world);
    }

    private static MapPin TrackPin(Hax.Asteroids.RockTrack track) =>
        new(track.Live ? PinKind.Beacon : PinKind.Asteroid,
            track.Live ? $"Beacon {track.Id}" : $"Estimate {track.Id} · {track.Age:F1} s",track.State.Position);

    public DisplayFrame SampleShip(Hax.Asteroids.OrbitalWorld world, OrbitState ship, double radius,
        double pixelsPerMetre, double horizon, int? targetId, out Encounter? pass)
    {
        pass = null;
        var pins = new List<MapPin>();
        if (ShowMap)
            foreach (var track in world.Tracks())
            {
                pins.Add(TrackPin(track));
                if (track.Id != targetId) continue;
                try
                {
                    var meeting = Rendezvous.Closest(world.Planet,ship,radius,track,horizon);
                    pass = meeting;
                    pins.Add(new(PinKind.ShipPass,"Ship at pass",meeting.Ship.Position,meeting.Seconds));
                    pins.Add(new(PinKind.RockPass,"Rock at pass",meeting.Rock.Position,meeting.Seconds));
                }
                catch (ArgumentException) { return new(null,null,Model,"Invalid encounter prediction"); }
            }
        return Sample(world.Planet,ship,pixelsPerMetre,horizon,radius,pins);
    }

    /// <summary>Select a body on each sample so a tug or collision immediately changes the prediction.</summary>
    public DisplayFrame Sample(Hax.Asteroids.AsteroidField field, int bodyId,
        double pixelsPerMetre, double horizon) =>
        SampleBody(field.Planet,field.Bodies,bodyId,pixelsPerMetre,horizon);

    private DisplayFrame SampleBody(Planet planet, IReadOnlyList<Hax.Asteroids.Body> bodies,
        int bodyId, double pixelsPerMetre, double horizon, Hax.Asteroids.OrbitalWorld? world = null)
    {
        if (!ShowHud && !ShowMap) return new(null, null, Model);
        foreach (var body in bodies)
        {
            if (body.Id != bodyId) continue;
            if (body.Impacted) return new(null, null, Model, "Surface contact");
            var pins=new List<MapPin>();
            if (ShowMap)
            {
                foreach(var other in bodies)
                {
                    if(other.Impacted)continue;
                    if(other.Id!=bodyId)
                        pins.Add(new(other.Kind==Hax.Asteroids.BodyKind.Ship?PinKind.Ship:PinKind.Asteroid,
                            $"{other.Kind} {other.Id}",other.State.Position));
                    if(world?.Assembly(other.Id) is { } site)
                        foreach(var part in site.Grids)
                            if(world.Locate(other.Id,part.Grid) is { } pose)
                                pins.Add(new(PinKind.Base,$"Base {part.Grid:N}",pose.Motion.Position));
                }
            }
            return Sample(planet,body.State,pixelsPerMetre,horizon,body.Radius,pins);
        }
        return new(null,null,Model,"Body unavailable");
    }

    public DisplayFrame Sample(Planet planet, OrbitState ship, double pixelsPerMetre, double horizon,
                               double bodyRadius = 0, IReadOnlyList<MapPin>? markers = null)
    {
        if (!ShowHud && !ShowMap) return new(null, null, Model);
        Instruments? hud = null;
        try
        {
            var orbit = planet.Analyze(ship);
            if (ShowHud)
            {
                var impact = planet.FirstContact(ship,bodyRadius)?.Seconds;
                // A finite body may touch terrain before its center reaches periapsis.
                var shown = orbit with
                {
                    WillImpact = impact.HasValue,
                    TimeToPeriapsis = orbit.TimeToPeriapsis >= impact ? null : orbit.TimeToPeriapsis,
                    TimeToApoapsis = orbit.TimeToApoapsis >= impact ? null : orbit.TimeToApoapsis
                };
                hud = new(shown,ship.Position.Length-planet.Radius,ship.Velocity.Length,
                    orbit.Periapsis-planet.Radius,orbit.Apoapsis-planet.Radius,planet.Gravity(ship.Position),impact);
            }
            if (!ShowMap) return new(hud, null, Model);
            double scale = pixelsPerMetre * Zoom;
            if (!double.IsFinite(scale) || scale <= 0) throw new ArgumentException("Invalid map scale");
            var track = planet.Predict(ship, horizon, 360, bodyRadius);

            var last = track[^1];
            var pins = new List<MapPin> { new(PinKind.Target,"Target",ship.Position) };
            void Apsis(PinKind kind,string label,double? seconds)
            {
                if(seconds is double t && t<=last.Seconds && !(last.Impact && t>=last.Seconds))
                    pins.Add(new(kind,label,planet.Propagate(ship,t).Position,t));
            }
            Apsis(PinKind.Periapsis,"PE",orbit.TimeToPeriapsis);
            Apsis(PinKind.Apoapsis,"AP",orbit.TimeToApoapsis);
            if(last.Impact) pins.Add(new(PinKind.Contact,"Contact",last.State.Position,last.Seconds));
            AddNodes(planet,ship,track,pins);
            if(markers!=null)
                foreach(var m in markers)
                {
                    if(m.Kind is not (PinKind.Base or PinKind.Asteroid or PinKind.Ship or PinKind.Waypoint
                        or PinKind.Beacon or PinKind.ShipPass or PinKind.RockPass)
                       || !m.Position.IsFinite || string.IsNullOrWhiteSpace(m.Label))
                        throw new ArgumentException("Invalid map marker.");
                    pins.Add(m);
                }
            var space=new SpatialTrack(planet,ship,bodyRadius,Array.AsReadOnly(track),pins.AsReadOnly());
            return new(hud,Project(space,pixelsPerMetre),Model);
        }
        catch (ArgumentException e) { return new(hud, null, Model, e.Message); }
    }

    // First reachable crossings of the fixed XY reference plane. Refine a
    // bracket on the actual coast instead of placing a pin on a straight chord.
    private static void AddNodes(Planet planet, OrbitState ship, PathPoint[] track, List<MapPin> pins)
    {
        var normal=Vector3d.Cross(ship.Position,ship.Velocity);
        if (double.Hypot(normal.X,normal.Y)<=.001*normal.Length) return;
        bool foundUp=false, foundDown=false;
        for(int i=1;i<track.Length;i++)
        {
            var left=track[i-1];
            var right=track[i];
            double a=left.State.Position.Z, b=right.State.Position.Z;
            bool up=a<=0 && b>0, down=a>=0 && b<0;
            if(!(up && !foundUp || down && !foundDown)) continue;
            double low=left.Seconds, high=right.Seconds;
            if(a==0)high=low;
            for(int k=0;k<36 && high>low;k++)
            {
                double mid=(low+high)*.5;
                if((planet.Propagate(ship,mid).Position.Z>0)==up) high=mid;
                else low=mid;
            }
            var point=planet.Propagate(ship,high);
            pins.Add(new(up?PinKind.Ascending:PinKind.Descending,up?"AN":"DN",point.Position,high));
            if(up)foundUp=true;
            else foundDown=true;
            if(foundUp && foundDown)break;
        }
    }

    // Dragging the camera reuses a frozen sample. A new flight sample always rebuilds the prediction.
    public Track Project(SpatialTrack space,double pixelsPerMetre)
    {
        double scale=pixelsPerMetre*Zoom;
        var origin=CenterOn==Focus.Vehicle?space.State.Position:Vector3d.Zero;
        var project=Camera.Projector(origin,Offset,scale,space.Planet.Radius);
        var coast=space.Coast.Select(p=>project(p.State.Position)).ToArray();
        var pins=space.Pins.Select(p=>project(p.Position)).ToArray();
        Marker? Find(PinKind kind)
        {
            for(int i=0;i<pins.Length;i++)
                if(space.Pins[i].Kind==kind && space.Pins[i].Seconds is double seconds)
                    return new(pins[i].Point,seconds);
            return null;
        }
        return new(project(default).Point,space.Planet.Radius*scale,project(space.State.Position).Point,
            Array.AsReadOnly(coast.Select(p=>p.Point).ToArray()),Find(PinKind.Periapsis),Find(PinKind.Apoapsis),
            Find(PinKind.Contact),new(space,Array.AsReadOnly(coast),Array.AsReadOnly(pins)));
    }
}
