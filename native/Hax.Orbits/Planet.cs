namespace Hax.Orbits;

public enum OrbitKind { Circular, Elliptic, Parabolic, Hyperbolic, RadialBound, RadialEscape }

/// <summary>Radii are measured from the planet center. Times describe the ideal osculating conic.</summary>
public readonly record struct OrbitElements(OrbitKind Kind, double Eccentricity, double SpecificEnergy,
    double Periapsis, double? Apoapsis, double? Period, double? TimeToPeriapsis, double? TimeToApoapsis,
    bool WillImpact, Vector3d Radial, Vector3d Prograde)
{
    public bool IsBound => Period.HasValue;
    public Vector3d Retrograde => -Prograde;
}

public readonly record struct PathPoint(double Seconds, OrbitState State, bool Impact);

/// <summary>One stationary spherical terrain envelope (m) with gravitational parameter Mu (m³/s²).</summary>
public readonly record struct Planet(double Mu, double Radius)
{
    public bool IsValid => double.IsFinite(Mu) && Mu > 0 && double.IsFinite(Radius) && Radius > 0;

    public double CircularSpeed(double radius)
    {
        double v = Math.Sqrt(Mu / radius);
        if (!IsValid || !double.IsFinite(v) || v <= 0) throw new ArgumentException("Invalid planet or radius.");
        return v;
    }

    public Vector3d Gravity(Vector3d position)
    {
        double distance = position.Length;
        double speed = CircularSpeed(distance);
        var acceleration = -(position / distance) * (speed * speed / distance);
        if (!acceleration.IsFinite) throw new ArgumentException("Invalid gravitational acceleration.");
        return acceleration;
    }

    public OrbitElements Analyze(OrbitState state) => new Conic(this, state).Elements(Radius);

    public PathPoint? FirstContact(OrbitState state, double bodyRadius = 0)
    {
        if (bodyRadius < 0 || !double.IsFinite(bodyRadius + Radius))
            throw new ArgumentOutOfRangeException(nameof(bodyRadius));
        return new Conic(this,state).Contact(Radius + bodyRadius);
    }

    /// <summary>Ideal mathematical coast only. Use Predict for terrain clipping.</summary>
    public OrbitState Propagate(OrbitState state, double seconds) => new Conic(this, state).At(seconds);

    /// <summary>Includes both ends of the requested interval, stopping early on first contact.</summary>
    public PathPoint[] Predict(OrbitState state, double seconds, int segments = 180, double bodyRadius = 0)
    {
        if (segments is < 1 or > 16384) throw new ArgumentOutOfRangeException(nameof(segments));
        if (seconds < 0 || !double.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (bodyRadius < 0 || !double.IsFinite(bodyRadius + Radius))
            throw new ArgumentOutOfRangeException(nameof(bodyRadius));

        var conic = new Conic(this, state);
        var contact = conic.Contact(Radius + bodyRadius);
        bool impacted = contact is { } hit && hit.Seconds <= seconds;
        if (seconds == 0 || (impacted && contact!.Value.Seconds == 0))
            return [new(0, state, impacted)];
        if (impacted) seconds = contact!.Value.Seconds;

        var path = new PathPoint[segments + 1];
        path[0] = new(0, state, false);
        for (int i = 1; i < segments; i++)
        {
            double time = seconds * ((double)i / segments);
            path[i] = new(time, conic.At(time), false);
        }
        path[^1] = impacted ? contact!.Value : new(seconds, conic.At(seconds), false);
        return path;
    }
}
