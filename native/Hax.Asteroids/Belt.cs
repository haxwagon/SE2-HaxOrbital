using Hax.Orbits;

namespace Hax.Asteroids;

// Bounds includes the entire stationary assembly. Mass and minerals describe
// remaining voxels only. Revision includes changes to storage and attachments.
public readonly record struct Mineral(string Material, double Kilograms);
public sealed record StockRock(Guid Id, long Revision, Exclusion Bounds, Guid[] Stations,
    double Radius, double Mass, Mineral[] Minerals)
{
    internal StockRock Copy() => this with {
        Stations = Stations.Order().ToArray(),
        Minerals = Minerals.OrderBy(m => m.Material, StringComparer.Ordinal).ToArray()
    };
}

// The adapter checks occupants, external links and mission dependencies on the
// side going dormant. Protected volumes exclude both sides of this swap.
public sealed record BeltSurvey(StockRock[] Sources, bool CanSuspend, double EffectiveLimit,
    double FastestRemaining);
public readonly record struct BeltPlan(uint Seed, double BandWidth, double Margin, double StockLimit,
    double DragCeiling, double MaxTiltDegrees = 3);
internal sealed record BeltRecord(StockRock[] Sources, double StockLimit, bool StockHidden, Sighting[] Sightings);

public sealed partial class OrbitalWorld
{
    private BeltRecord? belt;
    public bool HasBelt => belt != null;
    public bool StockHidden => belt?.StockHidden == true;
    public double? RequestedLimit => belt == null ? null : StockHidden
        ? OrbitalSpeed.For(Planet,belt.StockLimit).Requested : belt.StockLimit;
    public StockRock? Source(int id) => belt != null && id > 0 && id <= belt.Sources.Length && homes?[id-1].Destroyed!=true
        ? belt.Sources[id-1].Copy() : null;
    // Desired activation set for the adapter. The stationary entities remain in storage.
    public IEnumerable<Guid> DormantStock => StockHidden && homes==null
        ? belt!.Sources.SelectMany(r => r.Stations.Prepend(r.Id)) : [];

    private static bool ValidSources(StockRock[] sources)
    {
        if (sources == null || sources.Length is < 1 or > AsteroidField.MaxBodies) return false;
        HashSet<Guid> ids = [Guid.Empty];
        foreach (var r in sources)
        {
            if (r == null || !ids.Add(r.Id) || r.Revision < 0 || r.Stations == null ||
                r.Stations.Any(id => !ids.Add(id)) || !(r.Mass is >= 1 and <= 1e12) ||
                !(r.Radius is >= .1 and <= 10000) || !(r.Bounds.Radius >= r.Radius) ||
                !double.IsFinite(r.Bounds.Center.Length + r.Bounds.Radius) ||
                r.Minerals == null || r.Minerals.Any(m => string.IsNullOrWhiteSpace(m.Material) ||
                    m.Material.Length > 128 || !(m.Kilograms > 0)) ||
                r.Minerals.Sum(m => m.Kilograms) > r.Mass ||
                r.Minerals.Select(m => m.Material).Distinct(StringComparer.OrdinalIgnoreCase).Count() != r.Minerals.Length)
                return false;
        }
        return true;
    }

    private bool RestoreBelt(BeltRecord? saved)
    {
        if (saved == null) return true;
        if (!ValidSources(saved.Sources) || field!.Bodies.Count != saved.Sources.Length ||
            field.Bodies.Where((b,i) => b.Id != i+1).Any() ||
            !ValidSightings(saved.Sightings)) return false;
        _ = OrbitalSpeed.For(Planet,saved.StockLimit);
        belt = saved;
        return true;
    }

    private static bool ClearRing(Body rock, Exclusion[] obstacles, double margin)
    {
        var normal = Vector3d.Cross(rock.State.Position,rock.State.Velocity).Normalized();
        foreach (var item in obstacles)
        {
            double height = Vector3d.Dot(item.Center,normal);
            double radial = (item.Center - normal*height).Length - rock.State.Position.Length;
            if (!(double.Hypot(height,radial) > item.Radius + rock.Radius + margin)) return false;
        }
        return true;
    }

    // Preserve number, sizes, bulk densities and ore budgets per radial band.
    // The entire conversion is staged before changing the active population.
    public SurveyResult InstallBelt(BeltPlan plan, Survey survey)
    {
        if (!enabled || Mode != OrbitalMode.Observing) return SurveyResult.WrongState;
        var result = Check(survey);
        if (result != SurveyResult.Ready) return result;
        if (survey.Live.Length != 0 || survey.Assemblies is not {Length:0}) return SurveyResult.OwnershipConflict;
        if (survey.Belt is not { } data || !ValidSources(data.Sources)) return SurveyResult.StockMismatch;
        if (!data.CanSuspend) return SurveyResult.OccupiedAssembly;
        if (!(plan.BandWidth > 0 && plan.Margin >= 0 && plan.DragCeiling >= 0 &&
              plan.MaxTiltDegrees is >= 0 and <= 10) ||
            !double.IsFinite(plan.BandWidth + plan.Margin + plan.DragCeiling)) return SurveyResult.InvalidPopulation;
        var sources = data.Sources.OrderBy(r => r.Bounds.Center.Length).ThenBy(r => r.Id)
            .Select(r => r.Copy()).ToArray();
        uint seed = plan.Seed;
        double RandomUnit() => (seed = unchecked(seed*1664525u + 1013904223u)) / 4294967296d;
        List<Body> staged = [];
        AsteroidField candidate;
        try
        {
            if (!OrbitalSpeed.For(Planet,plan.StockLimit).Verified(data.EffectiveLimit) ||
                !(data.FastestRemaining >= 0 && data.FastestRemaining <= data.EffectiveLimit))
                return SurveyResult.SpeedLimited;
            foreach (var source in sources)
            {
                double distance = source.Bounds.Center.Length;
                double bottom = Planet.Radius + Math.Floor((distance-Planet.Radius)/plan.BandWidth)*plan.BandWidth;
                double low = Math.Max(bottom,Planet.Radius+plan.DragCeiling) + source.Radius + plan.Margin;
                double high = bottom + plan.BandWidth - source.Radius - plan.Margin;
                if (!(high >= low)) return SurveyResult.BeltTooCrowded;
                bool placed = false;
                for (int attempt=0; attempt<128 && !placed; attempt++)
                {
                    double radius = attempt==0 ? Math.Clamp(distance,low,high) : low + RandomUnit()*(high-low);
                    if (staged.Any(b => Math.Abs(b.State.Position.Length-radius) <=
                            b.Radius + source.Radius + plan.Margin + 1e-6)) continue;
                    var (s,c) = Math.SinCos(RandomUnit()*Math.Tau);
                    var (sn,cn) = Math.SinCos(RandomUnit()*Math.Tau);
                    var (si,ci) = Math.SinCos(RandomUnit()*plan.MaxTiltDegrees*Math.PI/180);
                    var x = new Vector3d(cn,sn,0);
                    var y = new Vector3d(-sn*ci,cn*ci,si);
                    var state = new OrbitState((c*x+s*y)*radius,(c*y-s*x)*Planet.CircularSpeed(radius));
                    var rock = new Body(staged.Count+1,BodyKind.Asteroid,source.Mass,source.Radius,state);
                    if (Planet.Analyze(state) is not { Kind: OrbitKind.Circular, WillImpact:false } ||
                        !ClearRing(rock,survey.Protected,plan.Margin)) continue;
                    staged.Add(rock);
                    placed = true;
                }
                if (!placed) return SurveyResult.BeltTooCrowded;
            }
            candidate = new(Planet,staged);
        }
        catch (ArgumentException) { return SurveyResult.InvalidPopulation; }
        DisarmShip();
        field = candidate;
        population = Guid.NewGuid();
        belt = new(sources,plan.StockLimit,true,[]);
        Mode = OrbitalMode.Running;
        return SurveyResult.Ready;
    }

    private SurveyResult VerifyBelt(Survey survey, bool activating)
    {
        if(survey.Belt is not {} data || data.Sources==null)return SurveyResult.StockMismatch;
        int expected=belt!.Sources.Length-(homes?.Count(h=>h.Destroyed)??0);
        if(data.Sources.Length!=expected || expected>0 && !ValidSources(data.Sources))
            return SurveyResult.StockMismatch;
        if (activating != StockHidden && !data.CanSuspend) return SurveyResult.OccupiedAssembly;
        foreach (var saved in belt.Sources.Where((_,i)=>homes?[i].Destroyed!=true))
        {
            var live = data.Sources.SingleOrDefault(r => r.Id == saved.Id)?.Copy();
            if (live == null || live with { Stations=saved.Stations, Minerals=saved.Minerals } != saved ||
                !live.Stations.SequenceEqual(saved.Stations) || !live.Minerals.SequenceEqual(saved.Minerals))
                return SurveyResult.StockMismatch;
            if (!activating && survey.Protected.Any(p =>
                (p.Center-saved.Bounds.Center).Length <= p.Radius+saved.Bounds.Radius))
                return SurveyResult.PositionOccupied;
        }
        if (activating && (!OrbitalSpeed.For(Planet,belt.StockLimit).Verified(data.EffectiveLimit) ||
            !(data.FastestRemaining >= 0 && data.FastestRemaining <= data.EffectiveLimit) ||
            field!.Bodies.Any(b => b.State.Velocity.Length > data.EffectiveLimit)))
            return SurveyResult.SpeedLimited;
        if (!activating && !(data.FastestRemaining >= 0 && data.FastestRemaining <= belt.StockLimit))
            return SurveyResult.SpeedLimited;
        return SurveyResult.Ready;
    }

    public SurveyResult RestoreStock(Survey survey)
    {
        if (!StockHidden || Mode is not (OrbitalMode.Running or OrbitalMode.AwaitingSurvey))
            return SurveyResult.WrongState;
        var result = VerifyMembers(survey);
        if (result != SurveyResult.Ready) return result;
        result = VerifyBelt(survey,false);
        if (result != SurveyResult.Ready) return result;
        Pause();
        belt = belt! with { StockHidden=false };
        return SurveyResult.Ready;
    }
}
