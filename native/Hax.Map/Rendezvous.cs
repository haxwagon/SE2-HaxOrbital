using Hax.Orbits;
using Hax.Asteroids;

namespace Hax.Map;

public readonly record struct Encounter(double Seconds, OrbitState Ship, OrbitState Rock)
{
    public double Distance => (Ship.Position-Rock.Position).Length;
    public double RelativeSpeed => (Ship.Velocity-Rock.Velocity).Length;
}

public static class Rendezvous
{
    // Best sampled coast pass within a finite window, refined in time. It is
    // possible for two paths to cross at entirely different times.
    public static Encounter Closest(Planet planet, OrbitState ship, double shipRadius,
        RockTrack target, double horizon)
    {
        if (!(horizon > 0 && double.IsFinite(horizon))) throw new ArgumentOutOfRangeException(nameof(horizon));
        var end = Math.Min(horizon,Math.Min(planet.FirstContact(ship,shipRadius)?.Seconds ?? horizon,
            planet.FirstContact(target.State,target.Radius)?.Seconds ?? horizon));
        Encounter At(double t) => new(t,planet.Propagate(ship,t),planet.Propagate(target.State,t));
        var best = At(0);
        double previous = double.PositiveInfinity;
        double current = best.Distance;
        const int samples = 512;
        double step = end/samples;
        for (int i=1; i<=samples; i++)
        {
            var next = At(i*step);
            if (next.Distance < best.Distance) best = next;
            if (i>1 && current < previous && current <= next.Distance)
            {
                double a=(i-2)*step, b=i*step;
                for(int k=0;k<42;k++)
                {
                    double delta=(b-a)/3;
                    if(At(a+delta).Distance < At(b-delta).Distance) b-=delta;
                    else a+=delta;
                }
                var pass=At((a+b)*.5);
                if(pass.Distance < best.Distance) best=pass;
            }
            previous=current;
            current=next.Distance;
        }
        return best;
    }
}
