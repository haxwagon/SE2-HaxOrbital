namespace Hax.Orbits;

// The adapter must issue a new object on body replacement, split or merge.
// A grid name or a potentially recycled entity number is insufficient.
public sealed class ShipLifetime(Guid grid = default)
{
    public Guid Grid { get; } = grid;
}

/// <summary>One synchronized observation from the owner simulation, in planet-relative axes.</summary>
public readonly record struct ShipSample(ShipLifetime Ship, long Tick, OrbitState State,
    Vector3d MeasuredGravity, bool Dynamic, bool FreeOfConstraints, bool ControlVerified, FlightGate Gate);

/// <summary>Transient opt-in for one body. Never serializes or sets position or velocity.</summary>
public sealed class ShipFlight(Planet planet)
{
    private ShipLifetime? armed;
    private long lastTick = -1;
    public Guid? Grid => armed?.Grid;
    public bool Armed => armed != null;
    public void Disarm() => armed = null;

    private FlightCommand Check(ShipSample sample)
    {
        if (sample.Ship == null || sample.Tick < 0 || !sample.Dynamic ||
            !sample.FreeOfConstraints || !sample.ControlVerified)
            return new(FlightStatus.Unverified);
        return sample.Gate.Evaluate(planet,sample.State,sample.MeasuredGravity);
    }

    // Selection only. The first possible correction is on a subsequent simulation step.
    public FlightStatus Arm(ShipSample sample)
    {
        Disarm();
        if (sample.Tick < lastTick) return FlightStatus.InvalidSample;
        var command = Check(sample);
        if (command.Status == FlightStatus.Ready)
        {
            armed = sample.Ship;
            lastTick = sample.Tick;
        }
        return command.Status;
    }

    public FlightCommand Take(ShipSample live)
    {
        if (armed == null) return new(FlightStatus.Disabled);
        if (live.Ship != armed || live.Tick < lastTick)
        {
            Disarm();
            return new(FlightStatus.Unverified);
        }
        if (live.Tick == lastTick) return new(FlightStatus.Disabled);
        lastTick = live.Tick;
        var next = Check(live);
        if (next.Status != FlightStatus.Ready) Disarm();
        return next;
    }
}
