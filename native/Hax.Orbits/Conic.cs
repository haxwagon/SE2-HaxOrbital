namespace Hax.Orbits;

/// <summary>
/// Universal-variable Kepler solution. Scale length by initial radius and speed by circular speed.
/// The independent variable x is universal anomaly divided by sqrt(initial radius).
/// Time and radial distance then share one equation for all conics, including radial motion.
/// </summary>
internal readonly struct Conic
{
    private readonly OrbitState start;
    private readonly Vector3d radial, velocity;
    private readonly double radius, speed, timeUnit, beta, outward, eccentricity, periapsis;
    private readonly bool isRadial;
    private const double AngleTolerance = 1e-12;

    public Conic(Planet planet, OrbitState state)
    {
        start = state;
        radius = state.Position.Length;
        speed = planet.CircularSpeed(radius);
        timeUnit = radius / speed;
        radial = state.Position / radius;
        velocity = state.Velocity / speed;
        outward = Vector3d.Dot(radial, velocity);
        // beta = r0/a. Collapse roundoff at exactly escape speed, retaining nearby ellipses.
        beta = 2 - velocity.LengthSquared;
        if (Math.Abs(beta) < 1e-14) beta = 0;
        var h = Vector3d.Cross(radial, velocity);
        isRadial = h.Length < AngleTolerance;
        eccentricity = (Vector3d.Cross(velocity, h) - radial).Length;
        periapsis = radius * (h.LengthSquared / (1 + eccentricity));
        if (!double.IsFinite(timeUnit) || timeUnit <= 0 || !double.IsFinite(periapsis)
            || !double.IsFinite(eccentricity) || !double.IsFinite(beta * speed * speed)
            || !double.IsFinite(state.Velocity.LengthSquared)
            || (beta > 0 && (!double.IsFinite(Period * timeUnit) || !double.IsFinite(2*radius/beta))))
            throw new ArgumentException("Orbit outside the numerical range.");
    }

    private double Period => Math.Tau / (beta * Math.Sqrt(beta));
    private bool Circular => eccentricity < 1e-10;
    private OrbitKind Kind => isRadial ? beta > 0 ? OrbitKind.RadialBound : OrbitKind.RadialEscape
        : Circular ? OrbitKind.Circular
        : beta > 0 ? OrbitKind.Elliptic : beta == 0 ? OrbitKind.Parabolic : OrbitKind.Hyperbolic;

    // For a bound conic, e*cos(E) = 1-beta and e*sin(E) = outward*sqrt(beta).
    // Return the forward anomaly increment to the chosen turning point.
    private double? Apsis(bool apo)
    {
        if (beta > 0)
        {
            double scale = Math.Sqrt(beta);
            double angle = (apo ? Math.PI : 0) - Math.Atan2(outward*scale, 1 - beta);
            if (angle < 0) angle += Math.Tau;
            if (angle >= Math.Tau) angle = 0;
            return angle / scale;
        }
        if (apo || outward > 0) return null;
        if (beta == 0) return -outward;
        double k = Math.Sqrt(-beta);
        return Math.Asinh(-outward*k / eccentricity) / k;
    }

    private double? TimeTo(bool apo)
    {
        if (Circular || Apsis(apo) is not { } x) return null;
        return Evaluate(x).Time * timeUnit;
    }

    private bool Reaches(double surface) => radius <= surface ||
        (periapsis <= surface * (1 + 1e-14) && (beta > 0 || outward <= 0));

    public OrbitElements Elements(double surface) =>
        new(Kind, eccentricity, -beta * speed * speed / 2, periapsis,
            beta > 0 ? 2*radius/beta - periapsis : null, beta > 0 ? Period*timeUnit : null,
            TimeTo(false), TimeTo(true), Reaches(surface), radial,
            velocity.Length > 0 ? velocity.Normalized() : default);

    // First crossing in anomaly space, independent of map sampling density. Starting outside
    // means the path stays outside until the inbound leg even if it reaches AP first.
    public PathPoint? Contact(double surface)
    {
        if (radius <= surface) return new(0, start, true);
        if (!Reaches(surface) || Apsis(false) is not { } high) return null;
        double low = 0;
        for (int i = 0; i < 64; i++)
        {
            double mid = (low + high) * 0.5;
            if (Evaluate(mid).Distance * radius > surface) low = mid;
            else high = mid;
        }
        var end = Evaluate(high);
        return new(end.Time * timeUnit, ToState(end), true);
    }

    public OrbitState At(double seconds)
    {
        if (seconds < 0 || !double.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        double target = seconds / timeUnit;
        if (!double.IsFinite(target)) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (isRadial && Apsis(false) is { } pe && target >= Evaluate(pe).Time)
            throw new ArgumentException("Radial path reaches the point-mass singularity. Use Predict for clipping.");
        if (beta > 0) target = Math.IEEERemainder(target, Period);
        if (target == 0) return start;

        // d(time)/dx = distance > 0. Bracket the root, then safeguard Newton with bisection.
        double direction = Math.Sign(target);
        double low = 0, high = Math.Min(1, Math.Abs(target));
        for (int i = 0; direction * Evaluate(direction*high).Time < Math.Abs(target); i++)
        {
            if (i >= 128) throw new ArgumentException("Prediction interval exceeds solver limits.");
            high *= 2;
        }
        double x = high;
        for (int i = 0; i < 96; i++)
        {
            var point = Evaluate(direction * x);
            double error = direction * (point.Time - target);
            if (Math.Abs(error) <= Math.Abs(target)*2e-14 || low == high)
                return ToState(point);
            if (error < 0) low = x;
            else high = x;
            double next = x - error / point.Distance;
            x = next > low && next < high ? next : (low + high)*0.5;
        }
        throw new ArgumentException("Kepler iteration did not converge.");
    }

    private readonly record struct Sample(double Time, double Distance, double U1, double U2);

    private Sample Evaluate(double x)
    {
        double z = beta*x*x;
        double u1, u2, u3;
        if (Math.Abs(z) < 0.001)
        {
            // Series avoid cancellation as the orbit approaches parabolic or the step approaches zero.
            u2 = x*x * (0.5 - z*(1d/24 - z*(1d/720 - z*(1d/40320 - z/3628800))));
            u3 = x*x*x * (1d/6 - z*(1d/120 - z*(1d/5040 - z*(1d/362880 - z/39916800))));
            u1 = x - beta*u3;
        }
        else
        {
            double k = Math.Sqrt(Math.Abs(beta));
            double angle = x*k;
            u1 = (beta > 0 ? Math.Sin(angle) : Math.Sinh(angle)) / k;
            double half = (beta > 0 ? Math.Sin(angle/2) : Math.Sinh(angle/2)) / k;
            u2 = 2*half*half;
            u3 = (x - u1) / beta;
        }
        return new(x + outward*u2 + (1-beta)*u3, 1 + outward*u1 + (1-beta)*u2, u1, u2);
    }

    private OrbitState ToState(Sample point)
    {
        var position = (1-point.U2)*radial + (point.U1 + outward*point.U2)*velocity;
        var nextVelocity = velocity - (point.U1*radial + point.U2*velocity) / point.Distance;
        var result = new OrbitState(radius*position, speed*nextVelocity);
        if (point.Distance <= 0 || !result.IsFinite) throw new ArgumentException("Invalid propagated state.");
        return result;
    }
}
