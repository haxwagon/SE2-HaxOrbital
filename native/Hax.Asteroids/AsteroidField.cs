using Hax.Orbits;

namespace Hax.Asteroids;

public enum BodyKind { Asteroid, Ship }

public readonly record struct Body(int Id, BodyKind Kind, double Mass, double Radius,
    OrbitState State, bool Impacted = false, bool Removed = false)
{
    public bool Inactive=>Impacted || Removed;
}

/// <summary>Time in simulated seconds. Null OtherId denotes absorption by the fixed planet.</summary>
public readonly record struct Contact(double Time, int Id, int? OtherId, Vector3d Position,
    Vector3d Impulse, double ApproachSpeed,double EnergyLostJoules=0);

public sealed record FieldSnapshot(int Version, Planet Planet, double Time, Body[] Bodies);

/// <summary>
/// Small offline fixture of hard spheres under one fixed central gravity source.
/// Collisions are frictionless and central. No self-gravity, voxel damage or game integration.
/// </summary>
public sealed partial class AsteroidField
{
    public const int MaxBodies = 512;
    public const int SaveVersion = 1;
    private readonly Body[] bodies;
    private (int Index, double MaxForce)? tug;

    public Planet Planet { get; }
    public IReadOnlyList<Body> Bodies { get; }
    public double Time { get; private set; }
    public int? TugTarget => tug is { } t ? bodies[t.Index].Id : null;

    public AsteroidField(Planet planet, IEnumerable<Body> initial)
    {
        ArgumentNullException.ThrowIfNull(initial);
        if (!planet.IsValid) throw new ArgumentException("Invalid planet.");
        Planet = planet;
        bodies = initial.Take(MaxBodies + 1).OrderBy(b => b.Id).ToArray();
        if (bodies.Length is 0 or > MaxBodies) throw new ArgumentException("Use 1 to 512 bodies.");
        Validate(bodies);
        Bodies = Array.AsReadOnly(bodies);
    }

    private void Validate(Body[] samples)
    {
        for (int i = 0; i < samples.Length; i++)
        {
            var b = samples[i];
            if (b.Id <= 0 || (i > 0 && b.Id == samples[i-1].Id) || !Enum.IsDefined(b.Kind) ||
                !(b.Mass is >= 1 and <= 1e12) || !(b.Radius is >= 0.1 and <= 10_000) ||
                !double.IsFinite(b.State.Position.Length) || !double.IsFinite(b.State.Velocity.Length))
                throw new ArgumentException("Invalid or duplicate body.");

            double clearance = b.State.Position.Length - (Planet.Radius + b.Radius);
            if(b.Removed)
            {
                if(b.Impacted || b.State.Velocity!=default)throw new ArgumentException("Invalid destroyed asteroid.");
                continue;
            }
            if (b.Impacted)
            {
                if (b.State.Velocity != default || Math.Abs(clearance) > 1e-5)
                    throw new ArgumentException("Inconsistent planetary impact.");
                continue;
            }
            if (clearance <= 0) throw new ArgumentException("Body inside the terrain envelope.");
            for (int j = 0; j < i; j++)
            {
                var a = samples[j];
                if (!a.Inactive && (b.State.Position - a.State.Position).Length < a.Radius + b.Radius - 1e-6)
                    throw new ArgumentException("Unresolved body overlap.");
            }
        }
    }

    public static AsteroidField Seed(Planet planet, uint seed, int count, double innerRadius,
        double spacing, double rockRadius, double density)
    {
        if (count is < 1 or > MaxBodies || !double.IsFinite(spacing) || spacing <= 2*rockRadius ||
            innerRadius <= planet.Radius + rockRadius)
            throw new ArgumentException("Rings must clear each other and the surface.");
        double mass = density * (4*Math.PI/3) * rockRadius * rockRadius * rockRadius;
        var rocks = new Body[count];
        for (int i = 0; i < count; i++)
        {
            // One circular orbit per nested shell. Inclination changes cannot remove radial clearance.
            seed = unchecked(seed*1664525u + 1013904223u);
            var (s, c) = Math.SinCos(Math.Tau * seed / 4294967296d);
            var (tilt, level) = Math.SinCos((i%5 - 2)*Math.PI/120);
            double r = innerRadius + i*spacing;
            var position = new Vector3d(c, s*level, s*tilt)*r;
            var velocity = new Vector3d(-s, c*level, c*tilt)*planet.CircularSpeed(r);
            rocks[i] = new(i+1, BodyKind.Asteroid, mass, rockRadius, new(position, velocity));
        }
        return new(planet, rocks);
    }

    public FieldSnapshot Capture() => new(SaveVersion, Planet, Time, (Body[])bodies.Clone());

    // Restore replaces the complete fixture. Tug attachment must be confirmed again by the caller.
    public static AsteroidField Restore(Planet expected, FieldSnapshot saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        if (saved.Version != SaveVersion || saved.Planet != expected ||
            !double.IsFinite(saved.Time) || saved.Time < 0)
            throw new ArgumentException("Incompatible fixture snapshot.");
        return new(expected, saved.Bodies) { Time = saved.Time };
    }

    internal void Retire(int id)
    {
        int index=Array.FindIndex(bodies,b=>b.Id==id);
        var b=bodies[index];
        bodies[index]=b with{Removed=true,Impacted=false,State=new(b.State.Position,default)};
        if(tug?.Index==index)DetachTug();
    }

    internal bool Replace(Body body,bool geometryChanged=true)
    {
        int i=Array.FindIndex(bodies,b=>b.Id==body.Id);
        if(i<0 || bodies[i].Inactive) return false;
        var staged=(Body[])bodies.Clone();
        staged[i]=body;
        try { Validate(staged); }
        catch(ArgumentException) { return false; }
        bodies[i]=body;
        if(geometryChanged && tug?.Index==i) DetachTug();
        return true;
    }

    public bool AttachTug(int targetId, double maxForce)
    {
        if (tug.HasValue || !(maxForce is > 0 and <= 1e12)) return false;
        int index = Array.FindIndex(bodies, b => b.Id == targetId && b.Kind == BodyKind.Asteroid && !b.Inactive);
        if (index < 0) return false;
        tug = (index, maxForce);
        return true;
    }

    public void DetachTug() => tug = null;
}
