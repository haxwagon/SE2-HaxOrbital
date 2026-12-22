using Hax.Orbits;

namespace Hax.Asteroids;

// Persistent identities come from the save adapter. Runtime handles and filenames
// cannot identify a checkpoint after a rename, rollback or Save As.
public readonly record struct OrbitKey(Guid World, Guid Checkpoint, Guid Primary)
{
    public bool Valid => World != Guid.Empty && Checkpoint != Guid.Empty && Primary != Guid.Empty;
}

public readonly record struct Population(uint Seed, int Count, double FirstRadius,
    double Spacing, double Radius, double Density, double Margin);

// Planet-relative bounds, expanded by the caller for motion during the survey.
// Exclude ships, protected terrain and objects that remain active across a swap.
public readonly record struct Exclusion(Vector3d Center, double Radius);
public readonly record struct RockIdentity(Guid Population, int Id);
public sealed record Survey(OrbitKey Key, bool Complete, Exclusion[] Protected, RockIdentity[] Live)
{
    public RockAssembly[] Assemblies { get; init; } = [];
    public BeltSurvey? Belt { get; init; }
}

public enum OrbitalMode { Observing, AwaitingSurvey, Running, Blocked, Ended }
public enum SurveyResult
{
    Ready, WrongState, Incomplete, WrongCheckpoint, InvalidGeometry, UnsafePath,
    OwnershipConflict, InvalidPopulation, PositionOccupied, AssemblyMismatch,
    OccupiedAssembly, SpeedLimited, StockMismatch, BeltTooCrowded
}

internal sealed record OrbitRecord(int Version, OrbitKey Key, Guid Population, FieldSnapshot Field,
    RockAssembly[] Assemblies, BeltRecord? Belt = null, HomeOrbit[]? Homes = null);

/// <summary>Single-owner offline world. Never adopts a stock entity or writes a game transform.</summary>
public sealed partial class OrbitalWorld : IDisposable
{
    internal const int Version = 2;
    private AsteroidField? field;
    private readonly ShipFlight flight;
    private bool enabled = true;
    public bool FlightArmed => flight.Armed;
    private Guid population;
    public OrbitKey Key { get; }
    public Planet Planet { get; }
    public OrbitalMode Mode { get; private set; }
    public string? Issue { get; private set; }
    public Guid PopulationId => population;
    public double Time => this.field?.Time ?? 0;
    public IReadOnlyList<Body> Bodies => Mode != OrbitalMode.Running ? Array.Empty<Body>() :
        homes==null ? this.field!.Bodies : this.field!.Bodies.Where(b=>!b.Removed).ToArray();
    public bool HasRecord => this.field != null && Mode != OrbitalMode.Ended;
    public int? TugTarget => this.field?.TugTarget;

    internal OrbitalWorld(OrbitKey key, Planet planet, OrbitRecord? saved, string? error)
    {
        Key = key;
        Planet = planet;
        flight = new(planet);
        if (error == null && (!key.Valid || !planet.IsValid)) error = "World identity or primary is unavailable.";
        if (error != null) { Block(error); return; }
        if (saved == null) { Mode = OrbitalMode.Observing; return; }
        if (saved.Version != (saved.Homes!=null?4:saved.Belt == null ? Version : 3) || saved.Key != key || saved.Population == Guid.Empty ||
            saved.Field?.Bodies == null || saved.Field.Bodies.Any(b => b.Kind != BodyKind.Asteroid))
        {
            Block("Orbital record does not match this checkpoint or format.");
            return;
        }
        try
        {
            field = AsteroidField.Restore(planet, saved.Field);
            population = saved.Population;
            homes=saved.Homes;
            if(!RestoreBelt(saved.Belt) || !RestoreAssemblies(saved.Assemblies) || !ValidHomes())
            {
                Block("Inconsistent asteroid storage or base attachment state.");
                return;
            }
            Mode = OrbitalMode.AwaitingSurvey;
        }
        catch (ArgumentException) { Block("Invalid saved planet, time or asteroid state."); }
    }

    private void Block(string reason)
    {
        field = null;
        belt = null;
        homes=null;
        assemblies.Clear();
        Mode = OrbitalMode.Blocked;
        Issue = reason;
    }

    private SurveyResult Check(Survey survey)
    {
        if (survey == null || !survey.Complete || survey.Live == null || survey.Protected == null)
            return SurveyResult.Incomplete;
        if (survey.Key != Key) return SurveyResult.WrongCheckpoint;
        if (survey.Protected.Any(x => !double.IsFinite(x.Center.Length) ||
            !double.IsFinite(x.Radius) || x.Radius < 0)) return SurveyResult.InvalidGeometry;
        return SurveyResult.Ready;
    }

    // Only explicit installation can create a population. Check the entire circular
    // path analytically, including points on the far side of the primary.
    public SurveyResult Install(Population plan, Survey survey)
    {
        if (!enabled || Mode != OrbitalMode.Observing) return SurveyResult.WrongState;
        var result = Check(survey);
        if (result != SurveyResult.Ready) return result;
        if (survey.Belt != null) return SurveyResult.InvalidPopulation;
        if (survey.Live.Length != 0 || survey.Assemblies is not {Length:0}) return SurveyResult.OwnershipConflict;
        if (!double.IsFinite(plan.Margin) || plan.Margin < 0 ||
            !(plan.FirstRadius > Planet.Radius + plan.Radius + plan.Margin) ||
            !(plan.Spacing > 2*plan.Radius + plan.Margin)) return SurveyResult.InvalidPopulation;
        AsteroidField candidate;
        try
        {
            candidate = AsteroidField.Seed(Planet,plan.Seed,plan.Count,plan.FirstRadius,
                plan.Spacing,plan.Radius,plan.Density);
            foreach (var rock in candidate.Bodies)
            {
                var orbit = Planet.Analyze(rock.State);
                if (orbit.Kind != OrbitKind.Circular || orbit.WillImpact)
                    return SurveyResult.InvalidPopulation;
                if (!ClearRing(rock, survey.Protected, plan.Margin)) return SurveyResult.UnsafePath;
            }
        }
        catch (ArgumentException) { return SurveyResult.InvalidPopulation; }
        field = candidate;
        population = Guid.NewGuid();
        Mode = OrbitalMode.Running;
        return SurveyResult.Ready;
    }

    // Reconcile once with the complete inventory. A missing streamed-out object
    // never authorizes spawning a replacement. Resolved impacts have no live body.
    public SurveyResult Resume(Survey survey)
    {
        if (!enabled || Mode != OrbitalMode.AwaitingSurvey) return SurveyResult.WrongState;
        var result = VerifyMembers(survey);
        if (result != SurveyResult.Ready) return result;
        if (belt != null)
        {
            result = VerifyBelt(survey, true);
            if (result != SurveyResult.Ready) return result;
        }
        foreach (var rock in field!.Bodies.Where(b => !b.Inactive))
            foreach (var item in survey.Protected)
                if (!((rock.State.Position - item.Center).Length > rock.Radius + item.Radius))
                    return SurveyResult.PositionOccupied;
        if (belt != null) belt = belt with { StockHidden = true };
        signals.Clear();
        Mode = OrbitalMode.Running;
        return SurveyResult.Ready;
    }

    private SurveyResult VerifyMembers(Survey survey)
    {
        var result = Check(survey);
        if (result != SurveyResult.Ready) return result;
        var live = field!.Bodies.Where(b => !b.Inactive).ToArray();
        var expected = live.Select(b => new RockIdentity(population,b.Id)).ToHashSet();
        if (expected.Count != survey.Live.Length || !expected.SetEquals(survey.Live))
            return SurveyResult.OwnershipConflict;
        if(!MatchesAssemblies(survey.Assemblies)) return SurveyResult.AssemblyMismatch;
        return SurveyResult.Ready;
    }

    internal OrbitRecord Capture(Guid next)
    {
        if (!HasRecord || next == Guid.Empty || next == Key.Checkpoint)
            throw new InvalidOperationException("A saved population and a new checkpoint are required.");
        return new(homes!=null?4:belt == null ? Version : 3,Key with { Checkpoint = next },population,field!.Capture(),
            assemblies.Values.Select(a=>a.Copy()).ToArray(),belt,homes);
    }

    public FlightStatus ArmShip(ShipSample sample)
    {
        if (!enabled || Mode is OrbitalMode.Blocked or OrbitalMode.Ended)
            return FlightStatus.Disabled;
        if (StockHidden && !OrbitalSpeed.For(Planet,belt!.StockLimit).Verified(sample.Gate.SpeedLimit))
        {
            flight.Disarm();
            return FlightStatus.SpeedLimited;
        }
        if(Mode==OrbitalMode.AwaitingSurvey ||
            (assemblies.Count!=0 && sample.Ship?.Grid==Guid.Empty) ||
            assemblies.Values.Any(a=>a.Grids.Any(g=>g.Grid==sample.Ship?.Grid)))
        {
            flight.Disarm();
            return FlightStatus.Unverified;
        }
        return flight.Arm(sample);
    }

    public void DisarmShip() => flight.Disarm();
    public FlightCommand TakeFlight(ShipSample live)
    {
        if (flight.Armed && StockHidden && !OrbitalSpeed.For(Planet,belt!.StockLimit).Verified(live.Gate.SpeedLimit))
        {
            flight.Disarm();
            return new(FlightStatus.SpeedLimited);
        }
        return flight.Take(live);
    }

    public void Enable()
    {
        ObjectDisposedException.ThrowIf(Mode == OrbitalMode.Ended,this);
        enabled = true;
    }

    public void Pause()
    {
        enabled = false;
        DisarmShip();
        if (Mode != OrbitalMode.Running) return;
        DetachTug();
        Mode = OrbitalMode.AwaitingSurvey;
    }

    public bool AttachTug(int id, double limit) => Mode == OrbitalMode.Running && field!.AttachTug(id,limit);
    public void DetachTug() => field?.DetachTug();
    public IReadOnlyList<Contact> Step(double seconds, Vector3d force = default)
    {
        if (Mode != OrbitalMode.Running) throw new InvalidOperationException("Orbital simulation inactive.");
        var start=field!.Time;
        var events=field.Step(seconds,force);
        signals.Clear();
        AdvanceAssemblies(start,events);
        return events;
    }

    public void Dispose()
    {
        Pause();
        field = null;
        belt = null;
        assemblies.Clear();
        Mode = OrbitalMode.Ended;
    }
}
