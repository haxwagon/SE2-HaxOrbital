using Hax.Orbits;

namespace Hax.Asteroids;

public readonly record struct Sighting(int Id, double Seconds, OrbitState State, double Radius);
public readonly record struct AntennaSignal(Guid Grid, bool Powered, bool Broadcasting,
    bool Authorized, bool InRange);
public readonly record struct RockTrack(int Id, OrbitState State, double Radius, double Age, bool Live);

public sealed partial class OrbitalWorld
{
    // Signal evidence lasts one simulation tick. A save contains only observations.
    private readonly Dictionary<int,Guid> signals = new();

    private bool ValidSightings(Sighting[] observations)
    {
        if (observations == null || observations.Length > field!.Bodies.Count) return false;
        HashSet<int> seen = [];
        return observations.All(s => s.Id > 0 && s.Id <= field.Bodies.Count && seen.Add(s.Id) &&
            s.Seconds >= 0 && s.Seconds <= field.Time && s.State.IsFinite &&
            s.Radius is >= .1 and <= 10000 && double.IsFinite(s.State.Position.Length) &&
            s.State.Position.Length > Planet.Radius + s.Radius);
    }

    // Call only for a verified sensor or visual detection in the current world.
    public bool Discover(RockIdentity rock, bool detected)
    {
        if (belt == null || !detected || rock.Population != population || Mode != OrbitalMode.Running)
            return false;
        var body = Bodies.SingleOrDefault(b => b.Id == rock.Id);
        if (body.Id == 0 || body.Inactive) return false;
        var observation = new Sighting(body.Id,Time,body.State,body.Radius);
        belt = belt with { Sightings = belt.Sightings.Where(s => s.Id != body.Id)
            .Append(observation).OrderBy(s => s.Id).ToArray() };
        return true;
    }

    // The adapter resolves the antenna to its current load-bearing grid. Never
    // follow a detached transmitter or trust a grid name from an old checkpoint.
    public bool Receive(RockIdentity rock, AntennaSignal signal)
    {
        if (rock.Population != population || belt == null) return false;
        signals.Remove(rock.Id);
        if (!signal.Powered || !signal.Broadcasting || !signal.Authorized || !signal.InRange ||
            !assemblies.TryGetValue(rock.Id,out var a) || !a.Grids.Any(g => g.Grid == signal.Grid) ||
            !Discover(rock,true)) return false;
        signals[rock.Id] = signal.Grid;
        return true;
    }

    public IEnumerable<RockTrack> Tracks()
    {
        if (belt == null || Mode != OrbitalMode.Running) yield break;
        foreach (var s in belt.Sightings)
        {
            double age = Time-s.Seconds;
            bool live = age == 0 && signals.TryGetValue(s.Id,out var grid) &&
                assemblies.TryGetValue(s.Id,out var a) && a.Grids.Any(g => g.Grid == grid);
            OrbitState state;
            try
            {
                if (Planet.FirstContact(s.State,s.Radius)?.Seconds <= age) continue;
                state = age == 0 ? s.State : Planet.Propagate(s.State,age);
            }
            catch (ArgumentException) { continue; }
            yield return new(s.Id,state,s.Radius,age,live);
        }
    }
}
