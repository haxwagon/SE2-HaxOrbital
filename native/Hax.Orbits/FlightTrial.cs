namespace Hax.Orbits;

// The prediction stops before terrain or the surface transition. Force continues
// through the stock cutoff. Its strength does not depend on grid size.
public readonly record struct FlightRange(double Reference, double Hills, double SurfaceG,
    double Influence, double Extent, double GravityScale=1)
{
    // SE2 reports generator and CustomGravity values before Havok scales
    // acceleration. The center-of-mass impulse itself is never scaled by Havok.
    public Planet Model => new(SurfaceG*GravityScale*Reference*Reference, Hills);
    public Vector3d Stock(Vector3d generatorSum)=>generatorSum*GravityScale;
    public double Full => Reference + Math.Min(Reference*.05, Math.Max(0, Influence-Reference)*.5);
    public double Boundary => Math.Max(Hills, Full) + Extent + 100;
    public bool Valid => GravityScale > 0 && SurfaceG > 0 && Reference > 0 && Hills >= Reference && Influence > 0 && Extent >= 0 &&
        double.IsFinite(Influence) && double.IsFinite(Boundary) && Model.IsValid;

    public double Weight(double radius)
    {
        if(radius<=Reference)return 0;
        if(radius>=Full)return 1;
        double t=(radius-Reference)/(Full-Reference);
        return t*t*(3-2*t);
    }

    public bool Clear(OrbitState state, double seconds)
    {
        if (!Valid || !state.IsFinite || !(seconds > 0 && seconds <= .1) ||
            state.Position.Length <= Boundary) return false;
        // Include inward curvature, even for a very short skim along the boundary.
        var end = state.Position + state.Velocity * seconds;
        return Sweep.Sphere(state.Position, end, Boundary + Model.Mu/(Boundary*Boundary)*seconds*seconds) == null;
    }

    public FlightGuide Describe(OrbitState state)
    {
        if (!Valid || !state.IsFinite || state.Position.Length <= Hills)
            throw new ArgumentException("Outside the flight model");
        var elements = Model.Analyze(state);
        double r = state.Position.Length;
        double radial = Vector3d.Dot(state.Velocity, elements.Radial);
        double tangent = (state.Velocity - radial*elements.Radial).Length;
        double circular = Model.CircularSpeed(r);
        double change = circular - tangent;
        return new(elements, r-Reference, r-Boundary, radial, tangent, circular,
            Math.Sqrt(radial*radial + change*change),
            (Model with {Radius=Boundary}).FirstContact(state)?.Seconds);
    }
}

// All sources share stationary world axes. Changing which body labels the map
// must never flip the direction of a ship's acceleration at a sphere boundary.
public readonly record struct GravitySource(Vector3d Center, FlightRange Range);

// Retail 4.1.1.97 ApplyThrust zeros each velocity component below 5 mm/s.
// Preserve weak gravity when starting from rest without amplifying the force.
public sealed class GravityImpulse
{
    const double MinSpeed=.005;
    Vector3d pending;
    long last;
    public Vector3d Step(long tick,long interval,Vector3d velocity,Vector3d deltaV)
    {
        if(tick-last!=interval)pending=default;
        last=tick;
        var v=deltaV+pending;
        static double Release(double speed,double change)=>
            Math.Abs(speed)<MinSpeed && Math.Abs(speed+change)<MinSpeed*1.01 ? 0 : change;
        var applied=new Vector3d(Release(velocity.X,v.X),Release(velocity.Y,v.Y),Release(velocity.Z,v.Z));
        pending=v-applied;
        return applied;
    }
}

public readonly record struct GravityField(int Primary, Vector3d Acceleration, double Weight)
{
    public static GravityField At(ReadOnlySpan<GravitySource> sources, Vector3d position)
    {
        int primary=-1;
        double strongest=0, weight=1;
        Vector3d sum=default;
        for(int i=0;i<sources.Length;i++)
        {
            var source=sources[i];
            var delta=source.Center-position;
            double r=delta.Length;
            if(!source.Range.Valid || !double.IsFinite(r) || r<=0)return new(-1,default,0);
            double g=source.Range.Model.Mu/(r*r);
            if(g>strongest){strongest=g;primary=i;}
            weight=Math.Min(weight,source.Range.Weight(r));
            sum+=delta*(g/r);
        }
        return new(primary,sum,primary<0?0:weight);
    }

    // Only compensate a confirmed stock planet field. Leave independent
    // gravity generators, stale samples and unsupported scenes untouched.
    public bool TryCorrection(Vector3d measured, Vector3d natural, out Vector3d extra)
    {
        extra=default;
        if(Primary<0 || !Acceleration.IsFinite || !measured.IsFinite || !natural.IsFinite ||
           !(Weight>0 && Weight<=1) || (measured-natural).Length>.05)return false;
        extra=(Acceleration-measured)*Weight;
        return extra.IsFinite;
    }
}

public readonly record struct FlightGuide(OrbitElements Elements, double Altitude, double Clearance,
    double RadialSpeed, double TangentialSpeed, double CircularSpeed, double CircularDeltaV, double? Handoff);

// A measurement window is invalidated by thrust or missing steps. Restart only
// on a free coast that remains clear of the surface transition.
public sealed class FlightRecorder
{
    CoastMonitor? coast;
    double time;
    int frames;
    public CoastReport? Report => coast?.Report;
    public double Seconds => time;
    public void Reset()
    {
        coast = null;
        time = 0;
        frames = 0;
    }
    public void Step(FlightRange range, OrbitState state, double seconds, bool burning)
    {
        if (burning || !range.Clear(state,seconds)) { Reset(); return; }
        if (coast == null)
        {
            var elements = range.Model.Analyze(state);
            if (elements.IsBound && elements.Periapsis > range.Boundary)
                coast = new CoastMonitor(range.Model,state);
            return;
        }
        time += seconds;
        // A 2 Hz observation is sufficient for stock planets and avoids a
        // Kepler propagation every physics step.
        if (++frames < 30) return;
        frames = 0;
        try { coast.Observe(time,state.Position); }
        catch (ArgumentException) { Reset(); }
    }
}
