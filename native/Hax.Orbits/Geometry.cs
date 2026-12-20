namespace Hax.Orbits;

public readonly record struct Vector3d(double X, double Y, double Z)
{
    public static Vector3d Zero => default;
    public bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
    public double LengthSquared => Dot(this, this);
    public double Length => Math.Sqrt(LengthSquared);
    public Vector3d Normalized()
    {
        double length = Length;
        if (!double.IsFinite(length) || length <= 0)
            throw new ArgumentException("A direction requires a finite nonzero vector.");
        return this / length;
    }

    public static double Dot(Vector3d a, Vector3d b) => a.X*b.X + a.Y*b.Y + a.Z*b.Z;
    public static Vector3d Cross(Vector3d a, Vector3d b) =>
        new(a.Y*b.Z - a.Z*b.Y, a.Z*b.X - a.X*b.Z, a.X*b.Y - a.Y*b.X);
    public static Vector3d operator +(Vector3d a, Vector3d b) => new(a.X+b.X, a.Y+b.Y, a.Z+b.Z);
    public static Vector3d operator -(Vector3d a, Vector3d b) => new(a.X-b.X, a.Y-b.Y, a.Z-b.Z);
    public static Vector3d operator -(Vector3d v) => new(-v.X, -v.Y, -v.Z);
    public static Vector3d operator *(Vector3d v, double k) => new(v.X*k, v.Y*k, v.Z*k);
    public static Vector3d operator *(double k, Vector3d v) => v*k;
    public static Vector3d operator /(Vector3d v, double k) => new(v.X/k, v.Y/k, v.Z/k);
}

/// <summary>Position (m) and velocity (m/s) relative to a stationary planet in inertial axes.</summary>
public readonly record struct OrbitState(Vector3d Position, Vector3d Velocity)
{
    public bool IsFinite => Position.IsFinite && Velocity.IsFinite;

    public static OrbitState FromWorld(Vector3d position, Vector3d velocity, Vector3d planetCenter)
    {
        var state = new OrbitState(position - planetCenter, velocity);
        if (!state.IsFinite) throw new ArgumentException("Invalid world sample.");
        return state;
    }

    public OrbitState AfterDeltaV(Vector3d deltaV)
    {
        var result = this with { Velocity = Velocity + deltaV };
        if (!result.IsFinite) throw new ArgumentException("Invalid velocity change.");
        return result;
    }
}

public static class Sweep
{
    /// <summary>First contact along a relative straight segment, in [0,1]. Include both body radii.</summary>
    public static double? Sphere(Vector3d start, Vector3d end, double radius)
    {
        if (!double.IsFinite(radius) || radius < 0 || !double.IsFinite(start.LengthSquared)
            || !double.IsFinite(end.LengthSquared))
            throw new ArgumentException("Invalid sweep geometry.");

        double distance = start.Length;
        if (distance <= radius) return 0;
        var delta = end - start;
        double length = delta.Length;
        if (!double.IsFinite(length)) throw new ArgumentException("Sweep exceeds numerical range.");
        if (length == 0) return null;
        var direction = delta / length;
        double along = -Vector3d.Dot(start, direction);
        if (along <= 0) return null;
        // Perpendicular distance avoids subtracting nearly equal squares on very long tracks.
        double offset = Vector3d.Cross(start, direction).Length;
        if (offset > radius) return null;
        double halfChord = Math.Sqrt((radius - offset) * (radius + offset));
        double first = (distance - radius) * ((distance + radius) / (along + halfChord));
        return first <= length ? first / length : null;
    }
}
