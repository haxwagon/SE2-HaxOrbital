namespace Hax.Orbits;

/// <summary>Requested limit for the whole flight envelope, in m/s. The adapter must
/// independently verify the effective limit for ships, EVA and moving assemblies.</summary>
public readonly record struct OrbitalSpeed(double Stock, double Requested)
{
    public static OrbitalSpeed For(Planet planet, double stock)
    {
        if (!double.IsFinite(stock) || stock <= 0) throw new ArgumentOutOfRangeException(nameof(stock));
        double target = Math.Ceiling(1.10 * Math.Sqrt(2) * planet.CircularSpeed(planet.Radius));
        if (!double.IsFinite(target)) throw new ArgumentException("Invalid speed envelope.");
        return new(stock, Math.Max(stock, target));
    }

    public bool Verified(double effective) => double.IsFinite(effective) && effective >= Requested;
}

/// <summary>Measure the inward component of gravity independently of the chosen prediction model.</summary>
public readonly record struct GravitySample(double Radius, double InwardAcceleration, Vector3d Residual)
{
    public double InferredMu => InwardAcceleration * Radius * Radius;

    public static GravitySample Measure(Vector3d position, Vector3d observedGravity)
    {
        var radial = position.Normalized();
        double inward = -Vector3d.Dot(radial, observedGravity);
        var sample = new GravitySample(position.Length, inward, observedGravity + inward*radial);
        if (!double.IsFinite(sample.InferredMu) || !sample.Residual.IsFinite)
            throw new ArgumentException("Invalid measured gravity.");
        return sample;
    }
}

public enum FlightStatus
{
    Disabled, Unverified, InvalidSample, Contact, SpeedLimited, CorrectionLimited, Ready
}

public readonly record struct FlightCommand(FlightStatus Status, Vector3d ExtraAcceleration = default);

/// <summary>
/// An adapter may request a gravity correction for a verified opt-in test body. SE2 retains
/// integration ownership. StockGravity must exclude controllable thrust, drag and contact forces.
/// </summary>
public readonly record struct FlightGate(bool OptedIn, bool VerifiedAuthoritativeStep,
    bool InTestRange, bool DampenersOff, double SpeedLimit, double MaxCorrection)
{
    public FlightCommand Evaluate(Planet planet, OrbitState state, Vector3d stockGravity)
    {
        if (!OptedIn) return new(FlightStatus.Disabled);
        if (!VerifiedAuthoritativeStep || !InTestRange || !DampenersOff) return new(FlightStatus.Unverified);
        if (!planet.IsValid || !state.IsFinite || !stockGravity.IsFinite ||
            !double.IsFinite(SpeedLimit) || SpeedLimit <= 0 ||
            !double.IsFinite(MaxCorrection) || MaxCorrection < 0)
            return new(FlightStatus.InvalidSample);
        if (state.Position.Length <= planet.Radius) return new(FlightStatus.Contact);
        try
        {
            // Check the peak speed before contact or PE, including a future inbound leg.
            var elements = planet.Analyze(state);
            double closest = elements.IsBound || elements.TimeToPeriapsis.HasValue
                ? Math.Max(planet.Radius, elements.Periapsis) : state.Position.Length;
            double peakSquared = state.Velocity.LengthSquared +
                2 * planet.Mu * Math.Max(0, 1 / closest - 1 / state.Position.Length);
            if (!double.IsFinite(peakSquared) || Math.Sqrt(peakSquared) > SpeedLimit)
                return new(FlightStatus.SpeedLimited);

            var delta = planet.Gravity(state.Position) - stockGravity;
            if (!double.IsFinite(delta.Length)) return new(FlightStatus.InvalidSample);
            if (delta.Length > MaxCorrection) return new(FlightStatus.CorrectionLimited);
            return new(FlightStatus.Ready, delta);
        }
        catch (ArgumentException) { return new(FlightStatus.InvalidSample); }
    }
}

public readonly record struct CoastReport(int Revolutions, double MinRadius, double MaxRadius,
    double? LastPeriod, double MaxRelativePeriodError, double MaxRelativeRadialError,
    double RelativePeError, double RelativeApError)
{
    public bool MeetsTarget => Revolutions >= 2 && MaxRelativePeriodError < 0.01
        && MaxRelativeRadialError < 0.01 && RelativePeError < 0.01 && RelativeApError < 0.01;
}

/// <summary>One uninterrupted, timestamped coast. Start a new monitor after a burn or discontinuity.</summary>
public sealed class CoastMonitor
{
    private readonly Planet planet;
    private readonly OrbitState initial;
    private readonly Vector3d normal;
    private readonly double period, pe, ap;
    private double lastTime, angle, lastCrossing, min, max, periodError, radialError;
    private Vector3d previous;
    private int revolutions;
    private double? lastPeriod;

    public CoastMonitor(Planet planet, OrbitState initial)
    {
        var elements = planet.Analyze(initial);
        if (elements.WillImpact || elements.Period is not double duration)
            throw new ArgumentException("Coast measurement needs a clear bound orbit.");
        this.planet = planet;
        this.initial = initial;
        previous = initial.Position;
        normal = Vector3d.Cross(initial.Position, initial.Velocity).Normalized();
        min = max = previous.Length;
        period = duration;
        pe = elements.Periapsis;
        ap = elements.Apoapsis!.Value;
    }

    public CoastReport Report => new(revolutions, min, max, lastPeriod, periodError, radialError,
        Math.Abs(min/pe - 1), Math.Abs(max/ap - 1));

    public void Observe(double elapsedSeconds, Vector3d position)
    {
        double distance = position.Length;
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds <= lastTime ||
            elapsedSeconds - lastTime > period / 8 || !double.IsFinite(distance) || distance <= planet.Radius)
            throw new ArgumentException("Invalid, interrupted or insufficiently sampled coast.");

        double step = Math.Atan2(Vector3d.Dot(normal, Vector3d.Cross(previous, position)),
            Vector3d.Dot(previous, position));
        if (!double.IsFinite(step) || step <= 0 || step > Math.PI/2)
            throw new ArgumentException("Coast reversed, stopped or advanced too far between samples.");
        double predicted = planet.Propagate(initial, elapsedSeconds).Position.Length;
        radialError = Math.Max(radialError, Math.Abs(distance/predicted - 1));
        min = Math.Min(min, distance);
        max = Math.Max(max, distance);
        if (angle + step >= Math.Tau)
        {
            double crossing = lastTime + (elapsedSeconds - lastTime) * ((Math.Tau - angle) / step);
            lastPeriod = crossing - lastCrossing;
            periodError = Math.Max(periodError, Math.Abs(lastPeriod.Value/period - 1));
            lastCrossing = crossing;
            revolutions++;
            angle -= Math.Tau;
        }
        angle += step;
        lastTime = elapsedSeconds;
        previous = position;
    }
}
