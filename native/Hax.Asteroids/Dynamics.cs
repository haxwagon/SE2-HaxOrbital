using Hax.Orbits;

namespace Hax.Asteroids;

public sealed partial class AsteroidField
{
    public const double Restitution = 0.25;

    /// <summary>
    /// Advance this offline fixture only. Tug force is in newtons, fixed in inertial axes
    /// for this interval. Reject unresolved contact chains without committing a partial step.
    /// </summary>
    public IReadOnlyList<Contact> Step(double seconds, Vector3d tugForce = default)
    {
        if (!(seconds is > 0 and <= 10) || Time + seconds <= Time)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!double.IsFinite(tugForce.Length) ||
            (tugForce != default && (tug is not { } active || tugForce.Length > active.MaxForce)))
            throw new ArgumentException("Tug absent or requested force exceeds its rating.");

        var staged = (Body[])bodies.Clone();
        var contacts = new List<Contact>();
        int target = tug?.Index ?? -1;
        var acceleration = target < 0 ? default : tugForce / staged[target].Mass;
        // Keep the estimated curvature error a small fraction of the smallest collision radius.
        // Continuous sweeps below still cover arbitrarily long straight crossings within a drift.
        double bound = Planet.Mu / Planet.Radius / Planet.Radius + acceleration.Length;
        double dtLimit = Math.Sqrt(0.01 * staged.Min(b => b.Radius) / bound);
        double count = Math.Ceiling(seconds / dtLimit);
        if (!(count is > 0 and <= 4096))
            throw new ArgumentException("Reduce the interval for this gravity or force.");
        double dt = seconds / count;
        for (int i = 0; i < (int)count; i++)
        {
            Kick(staged, target, acceleration, dt/2);
            Drift(staged, Time + i*dt, dt, contacts);
            Kick(staged, target, acceleration, dt/2);
        }

        Validate(staged);
        staged.CopyTo(bodies, 0);
        Time += seconds;
        if (target >= 0 && bodies[target].Inactive) tug = null;
        return contacts;
    }

    private void Kick(Body[] staged, int target, Vector3d acceleration, double seconds)
    {
        for (int i = 0; i < staged.Length; i++)
        {
            var b = staged[i];
            if (b.Inactive) continue;
            var a = Planet.Gravity(b.State.Position);
            if (i == target) a += acceleration;
            staged[i] = b with { State = b.State.AfterDeltaV(a * seconds) };
        }
    }

    private void Drift(Body[] staged, double start, double duration, List<Contact> contacts)
    {
        double remaining = duration;
        while (remaining > 0)
        {
            // After an impulse every future crossing must be recomputed.
            double first = 1;
            int index = -1, other = -1;
            for (int i = 0; i < staged.Length; i++)
            {
                var a = staged[i];
                if (a.Inactive) continue;
                var p = a.State.Position;
                var v = a.State.Velocity;
                if (Sweep.Sphere(p, p + v*remaining, Planet.Radius + a.Radius) is { } ground && ground <= first)
                    (first, index, other) = (ground, i, -1);

                for (int j = i+1; j < staged.Length; j++)
                {
                    var b = staged[j];
                    if (b.Inactive) continue;
                    var relative = p - b.State.Position;
                    var speed = v - b.State.Velocity;
                    if (Vector3d.Dot(relative, speed) >= 0) continue;
                    if (Sweep.Sphere(relative, relative + speed*remaining, a.Radius + b.Radius) is { } f
                        && (f < first || (f == first && index < 0))
                        // A tangency has no closing normal speed and transfers no impulse.
                        && Vector3d.Dot(relative + speed*(remaining*f), speed)
                            < -1e-12 * speed.Length * (a.Radius + b.Radius))
                        (first, index, other) = (f, i, j);
                }
            }

            double travel = first * remaining;
            for (int i = 0; i < staged.Length; i++)
            {
                var b = staged[i];
                if (b.Inactive) continue;
                var state = b.State with { Position = b.State.Position + b.State.Velocity*travel };
                staged[i] = b with { State = state };
            }
            remaining -= travel;
            if (index < 0) return;
            if (contacts.Count >= 128)
                throw new InvalidOperationException("Contact budget exceeded. No changes committed.");
            double time = start + (duration - remaining);
            if (other < 0)
            {
                var b = staged[index];
                var normal = b.State.Position.Normalized();
                var center = normal * (Planet.Radius + b.Radius);
                contacts.Add(new(time, b.Id, null, normal*Planet.Radius, -b.State.Velocity*b.Mass,
                    Math.Max(0, -Vector3d.Dot(b.State.Velocity, normal)),.5*b.Mass*b.State.Velocity.LengthSquared));
                staged[index] = b with { State = new(center, default), Impacted = true };
            }
            else
            {
                var a = staged[index];
                var b = staged[other];
                var normal = (a.State.Position - b.State.Position).Normalized();
                double approach = -Vector3d.Dot(a.State.Velocity - b.State.Velocity, normal);
                if (approach <= 0)
                    throw new InvalidOperationException("Unresolved grazing contact. No changes committed.");
                var impulse = normal * ((1 + Restitution) * approach / (1/a.Mass + 1/b.Mass));
                staged[index] = a with { State = a.State.AfterDeltaV(impulse / a.Mass) };
                staged[other] = b with { State = b.State.AfterDeltaV(-impulse / b.Mass) };
                contacts.Add(new(time, a.Id, b.Id, a.State.Position - normal*a.Radius, impulse, approach,
                    .5*impulse.Length*approach*(1-Restitution)));
            }
        }
    }
}
