using Hax.Orbits;

var x = new Vector3d(1, 0, 0);
var y = new Vector3d(0, 1, 0);
var z = new Vector3d(0, 0, 1);
var planet = new Planet(1e10, 6_000);
var circle = new OrbitState(10_000*x, 1000*y);
double period = Math.Tau * 10;
var ellipse = circle.AfterDeltaV(y * 200);
int passed = 0, total = 0;
void Check(string name, Action test)
{
    total++;
    try { test(); passed++; Console.WriteLine($"PASS {name}"); }
    catch (Exception e) { Console.Error.WriteLine($"FAIL {name} {e}"); }
}
static void Assert(bool ok)
{
    if (!ok) throw new Exception("Assertion failed.");
}
static void Near(double actual, double expected, double tolerance = 1e-8)
{
    if (!(Math.Abs(actual - expected) <= tolerance))
        throw new Exception($"Expected {expected:R} ± {tolerance:R}, got {actual:R}");
}
static void Vector(Vector3d actual, Vector3d expected, double tolerance = 1e-8) =>
    Near((actual - expected).Length, 0, tolerance);
static void Reject(Action test)
{
    try { test(); }
    catch (ArgumentException) { return; }
    throw new Exception("Invalid input accepted.");
}

Check("planet-relative frame with large world origin", () =>
{
    var center = new Vector3d(1e12, -1e12, 1e12);
    var state = OrbitState.FromWorld(center + x*10000.125, y, center);
    Vector(state.Position, x*10000.125);
    Vector(planet.Gravity(circle.Position), -100*x);
    Near(planet.CircularSpeed(10_000), 1000);
    var gravity = GravitySample.Measure(circle.Position, -100*x + 4*z);
    Near(gravity.InferredMu, planet.Mu);
    Vector(gravity.Residual, 4*z);
});
Check("circular orbit, degenerate apsides and directions", () =>
{
    var e = planet.Analyze(circle);
    Assert(e.Kind == OrbitKind.Circular && !e.WillImpact && e.IsBound);
    Near(e.Eccentricity, 0);
    Near(e.Periapsis, 10_000);
    Near(e.Apoapsis!.Value, 10_000);
    Near(e.Period!.Value, period);
    Near(e.SpecificEnergy, -500000);
    Vector(e.Radial, x);
    Vector(e.Prograde, y);
    Vector(e.Retrograde, -y);
    Assert(e.TimeToPeriapsis == null && e.TimeToApoapsis == null);
    Assert(planet.Analyze(circle.AfterDeltaV(1e-9*x)).Kind == OrbitKind.Circular);
});
Check("inclined orbit turns through a quarter period and closes", () =>
{
    var tilted = circle with { Velocity = 600*y + 800*z };
    var path = planet.Predict(tilted, period, 4);
    Assert(path.Length == 5 && path.All(p => !p.Impact));
    Vector(path[1].State.Position, new(0, 6000, 8000));
    Vector(path[1].State.Velocity, -1000*x);
    Vector(path[4].State.Position, tilted.Position);
});
Check("tangential burns raise AP and lower PE", () =>
{
    var pro = planet.Analyze(ellipse);
    Assert(pro.Kind == OrbitKind.Elliptic);
    Near(pro.Periapsis, 10000);
    Near(pro.Eccentricity, 0.44);
    Near(pro.Apoapsis!.Value, 10000 * 1.44 / 0.56);
    Near(pro.TimeToApoapsis!.Value, pro.Period!.Value/2);
    Near(pro.TimeToPeriapsis!.Value, 0);
    var retro = planet.Analyze(circle.AfterDeltaV(-100*y));
    Near(retro.Apoapsis!.Value, 10000);
    Near(retro.Periapsis, 10000 * 0.81 / 1.19);
    Near(retro.TimeToApoapsis!.Value, 0);
    Near(retro.TimeToPeriapsis!.Value, retro.Period!.Value/2);
});
Check("time to either apsis from both sides of an ellipse", () =>
{
    var e = planet.Analyze(ellipse);
    foreach (double fraction in new[] { .05, .25, .67, .95 })
    {
        var sample = planet.Propagate(ellipse, fraction * e.Period!.Value);
        var result = planet.Analyze(sample);
        Near(result.TimeToPeriapsis!.Value, (1-fraction)*e.Period.Value);
        Near(result.TimeToApoapsis!.Value, ((1.5-fraction)%1)*e.Period.Value);
        Near(planet.Propagate(sample, result.TimeToApoapsis!.Value).Position.Length, e.Apoapsis!.Value);
    }
});
Check("escape has no finite period or AP", () =>
{
    foreach (double speed in new[] { Math.Sqrt(2)*1000, 1800d })
    {
        var escape = circle with { Velocity = speed*y };
        var e = planet.Analyze(escape);
        Assert(e.Kind == (speed == 1800 ? OrbitKind.Hyperbolic : OrbitKind.Parabolic));
        Assert(!e.IsBound && e.TimeToApoapsis == null && e.Apoapsis == null && !e.WillImpact);
        Near(e.Periapsis, 10000);
        var away = planet.Propagate(escape, 100);
        var incoming = away with { Velocity = -away.Velocity };
        Assert(planet.Analyze(away).TimeToPeriapsis == null);
        Near(planet.Analyze(incoming).TimeToPeriapsis!.Value, 100);
        Vector(planet.Propagate(incoming, 100).Position, escape.Position, 1e-6);
    }
});
Check("radial free fall and outbound escape", () =>
{
    var rest = circle with { Velocity = default };
    var radial = planet.Analyze(rest);
    Assert(radial.Kind == OrbitKind.RadialBound && radial.WillImpact);
    Vector(radial.Prograde, default);
    Near(radial.Periapsis, 0);
    Near(radial.Apoapsis!.Value, 10000);
    var hit = planet.Predict(rest, 100, 1)[^1];
    Assert(hit.Impact);
    Near(hit.State.Position.Length, planet.Radius);
    Near(hit.State.Velocity.Length, Math.Sqrt(2*planet.Mu*(1/planet.Radius - 1d/10000)));
    Reject(() => planet.Propagate(rest, 100));
    var fast = planet.Analyze(rest.AfterDeltaV(x*2000));
    Assert(fast.Kind == OrbitKind.RadialEscape && !fast.WillImpact && fast.TimeToPeriapsis == null);
    Assert(planet.Analyze(rest.AfterDeltaV(x*2000 + y*1e-10)).Kind == OrbitKind.RadialEscape);
});
Check("crossing between map samples, alternate body radius and short horizon", () =>
{
    var falling = circle.AfterDeltaV(-200*y);
    var e = planet.Analyze(falling);
    Assert(e.WillImpact);
    var hit = planet.Predict(falling, e.Period!.Value, 1)[^1];
    Assert(hit.Impact && hit.Seconds < e.TimeToPeriapsis);
    Near(hit.State.Position.Length, planet.Radius);
    Vector(planet.Propagate(falling, hit.Seconds).Position, hit.State.Position);
    var larger = planet.Predict(falling, e.Period.Value, 5, 100)[^1];
    Near(larger.State.Position.Length, planet.Radius + 100);
    Assert(larger.Seconds < hit.Seconds);
    Assert(!planet.Predict(falling, larger.Seconds, 2)[^1].Impact);
    var initial = planet.Predict(falling, 1, 2, 4000);
    Assert(initial.Length == 1 && initial[0].Seconds == 0 && initial[0].Impact);
});
Check("inbound and outbound escape with the same PE", () =>
{
    var inbound = circle with { Velocity = -2000*x + 500*y };
    var outbound = inbound with { Velocity = -inbound.Velocity };
    Assert(planet.Analyze(inbound).WillImpact && !planet.Analyze(outbound).WillImpact);
    var hit = planet.Predict(inbound, 20, 2)[^1];
    Assert(hit.Impact);
    Near(hit.State.Position.Length, 6000);
    Assert(!planet.Predict(outbound, 20, 2)[^1].Impact);
});
Check("swept contact includes high speed, tangent and initial overlap", () =>
{
    Near(Sweep.Sphere(-1e9*x, 1e9*x, 2)!.Value, 0.499999999, 1e-13);
    Near(Sweep.Sphere(-2*x+y, 2*x+y, 1)!.Value, 0.5);
    Near(Sweep.Sphere(x, x, 2)!.Value, 0);
    Assert(Sweep.Sphere(3*x, 3*x, 2) == null && Sweep.Sphere(3*x, 7*x, 2) == null);
    Assert(Sweep.Sphere(-2*x + y*1.1, 2*x + y*1.1, 1) == null);
});
Check("flight gates and gravity reconciliation", () =>
{
    var gate = new FlightGate(true, true, true, true, 2000, 120);
    var measured = -80*x + 5*y;
    var result = gate.Evaluate(planet, circle, measured);
    Assert(result.Status == FlightStatus.Ready);
    Vector(measured + result.ExtraAcceleration, planet.Gravity(circle.Position));
    Vector(gate.Evaluate(planet, circle, -100*x).ExtraAcceleration, default);
    Assert(default(FlightGate).Evaluate(planet, circle, measured).Status == FlightStatus.Disabled);
    Assert((gate with { VerifiedAuthoritativeStep = false }).Evaluate(planet, circle, measured).Status == FlightStatus.Unverified);
    Assert((gate with { SpeedLimit = 1100 }).Evaluate(planet, circle.AfterDeltaV(-100*y), measured).Status == FlightStatus.SpeedLimited);
    Assert((gate with { MaxCorrection = 1 }).Evaluate(planet, circle, measured).Status == FlightStatus.CorrectionLimited);
    Assert(gate.Evaluate(planet, circle, double.NaN*x).Status == FlightStatus.InvalidSample);
});
Check("two periods of independent velocity Verlet coast under the same gravity law", () =>
{
    foreach (var state in new[] { circle, ellipse })
    {
        var monitor = new CoastMonitor(planet, state);
        var p = state.Position;
        var v = state.Velocity;
        double dt = planet.Analyze(state).Period!.Value / 4096;
        for (int i = 1; i <= 8200; i++)
        {
            v += planet.Gravity(p) * (dt/2);
            p += v*dt;
            v += planet.Gravity(p) * (dt/2);
            monitor.Observe(i*dt, p);
        }
        var report = monitor.Report;
        Console.WriteLine($"  {report.Revolutions} periods, max relative errors radius {report.MaxRelativeRadialError:E3}, period {report.MaxRelativePeriodError:E3}");
        Assert(report.MeetsTarget && report.Revolutions == 2);
    }
});
Check("coast measurement detects drift and rejects interrupted samples", () =>
{
    var monitor = new CoastMonitor(planet, circle);
    for (int i = 1; i <= 201; i++)
        monitor.Observe(i*period/100, 1.02*planet.Propagate(circle, i*period/100).Position);
    Assert(!monitor.Report.MeetsTarget);
    Reject(() => monitor.Observe(period*5, circle.Position));
});
Check("invalid inputs fail closed", () =>
{
    Reject(() => planet.Analyze(default));
    Reject(() => planet.Analyze(circle.AfterDeltaV(x*double.NaN)));
    Reject(() => planet.Analyze(circle with { Velocity = new(double.PositiveInfinity, 0, 0) }));
    Reject(() => planet.Predict(circle, 100, -1));
    Reject(() => planet.Predict(circle, double.NaN));
    Reject(() => planet.Propagate(circle, -1));
    Reject(() => default(Planet).Analyze(circle));
    Reject(() => planet.Gravity(default));
    Reject(() => Sweep.Sphere(x, y, double.NaN));
});

Check("seeded conic conservation and reversibility", () =>
{
    var random = new Random(115);
    for (int i = 0; i < 2000; i++)
    {
        var initial = circle with { Velocity = new(4000*random.NextDouble() - 2000,
            2000*random.NextDouble(), 1200*random.NextDouble() - 600) };
        var initialOrbit = planet.Analyze(initial);
        var next = planet.Predict(initial, random.NextDouble()*400, 1)[^1];
        if (next.Impact)
        {
            Assert(initialOrbit.WillImpact);
            Near(next.State.Position.Length, planet.Radius, 1e-5);
        }
        else Assert(next.State.Position.Length >= planet.Radius);
        var final = planet.Analyze(next.State);
        Near(initialOrbit.SpecificEnergy, final.SpecificEnergy, 1e-4);
        Vector(Vector3d.Cross(initial.Position, initial.Velocity),
            Vector3d.Cross(next.State.Position, next.State.Velocity), 1e-3);
        var reversed = planet.Propagate(next.State with { Velocity = -next.State.Velocity }, next.Seconds);
        Vector(reversed.Position, initial.Position, 1e-4);
        Vector(reversed.Velocity, -initial.Velocity, 1e-5);
    }
});
Check("near-parabolic classification on both sides of escape speed", () =>
{
    foreach (double delta in new[] { -1e-8, -1e-12, 1e-12, 1e-8 })
    {
        var state = new OrbitState(circle.Position, (1+delta)*new Vector3d(-1000,1000,0));
        var orbit = planet.Analyze(state);
        Assert(orbit.IsBound == (delta < 0) && orbit.WillImpact);
        var hit = planet.Predict(state, 100, 1)[^1];
        Assert(hit.Impact);
        Near(hit.State.Position.Length, planet.Radius);
        Vector(planet.Propagate(state, hit.Seconds).Position, hit.State.Position);
    }
});
Check("near-radial outbound and inbound branch contact", () =>
{
    foreach (double v in new[] { -1e5, -1200, -10, 0, 10, 1200 })
    {
        var state = circle with { Velocity = x*v + 1e-8*y };
        var hit = planet.Predict(state, 200, 1)[^1];
        Assert(hit.Impact);
        Near(hit.State.Position.Length, planet.Radius, 1e-6);
        Vector(planet.Propagate(state, hit.Seconds).Position, hit.State.Position, 1e-5);
    }
});

var selected = new ShipSample(new(),1,circle,-80*x,true,true,true,new(true,true,true,true,2000,120));
Check("flight is opt-in and emits only one correction per new tick", () =>
{
    var ship = new ShipFlight(planet);
    Assert(ship.Take(selected).Status == FlightStatus.Disabled);
    Assert(ship.Arm(selected) == FlightStatus.Ready);
    Vector(ship.Take(selected).ExtraAcceleration,default);
    var tick = selected with { Tick=2 };
    Vector(ship.Take(tick).ExtraAcceleration,-20*x);
    Vector(ship.Take(tick).ExtraAcceleration,default);
    Assert(ship.Take(selected).Status==FlightStatus.Unverified && !ship.Armed);
});
Check("flight releases an anchored, docked, rebuilt or unverified ship", () =>
{
    foreach(var changed in new[] { selected with { Dynamic=false }, selected with { FreeOfConstraints=false },
        selected with { ControlVerified=false }, selected with { Ship=new() },
        selected with { Gate=selected.Gate with { DampenersOff=false } } })
    {
        var ship=new ShipFlight(planet);
        Assert(ship.Arm(selected)==FlightStatus.Ready);
        Assert(ship.Take(changed with { Tick=2 }).ExtraAcceleration==default);
        Assert(!ship.Armed && ship.Take(selected with { Tick=3 }).Status==FlightStatus.Disabled);
    }
});
Console.WriteLine($"{passed}/{total} orbit checks passed.");
return passed == total ? 0 : 1;
