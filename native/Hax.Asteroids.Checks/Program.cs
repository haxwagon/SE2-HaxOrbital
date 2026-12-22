using System.Text.Json;
using Hax.Asteroids;
using Hax.Orbits;

var x = new Vector3d(1,0,0);
var y = new Vector3d(0,1,0);
var planet = new Planet(1e10,6000);
var rock = new Body(1, BodyKind.Asteroid, 1e6, 10, new(10000*x,1000*y));
AsteroidField Seed(uint seed = 7) => AsteroidField.Seed(planet, seed, 4, 10000, 500, 10, 2500);
AsteroidField Reload(AsteroidField field)
{
    var options = new JsonSerializerOptions { IgnoreReadOnlyProperties = true };
    string json = JsonSerializer.Serialize(field.Capture(), options);
    return AsteroidField.Restore(planet, JsonSerializer.Deserialize<FieldSnapshot>(json, options)!);
}
int total = 0, passed = 0;
void Check(string name, Action test)
{
    total++;
    try { test(); passed++; Console.WriteLine($"PASS {name}"); }
    catch (Exception e) { Console.Error.WriteLine($"FAIL {name} {e}"); }
}
static void Require(bool ok)
{
    if (!ok) throw new Exception("Assertion failed.");
}
static void Near(double actual, double expected, double tolerance)
{
    if (!(Math.Abs(actual - expected) <= tolerance))
        throw new Exception($"Expected {expected:R} ± {tolerance:R}, got {actual:R}");
}
static void Reject(Action action)
{
    try { action(); }
    catch (ArgumentException) { return; }
    throw new Exception("Expected rejection.");
}

Check("reproducible circular shells with terrain and mutual clearance", () =>
{
    var field = Seed();
    Require(field.Bodies.SequenceEqual(Seed().Bodies));
    Require(!field.Bodies.SequenceEqual(Seed(8).Bodies));
    double previous = planet.Radius;
    foreach (var b in field.Bodies)
    {
        var e = planet.Analyze(b.State);
        Require(e.Kind == OrbitKind.Circular && !e.WillImpact);
        Require(e.Periapsis - b.Radius > previous);
        previous = e.Apoapsis!.Value + b.Radius;
    }
});
Check("four control rocks coast for two full periods without corrections", () =>
{
    var field = Seed();
    var monitors = field.Bodies.Select(b => new CoastMonitor(planet,b.State)).ToArray();
    double longest = field.Bodies.Max(b => planet.Analyze(b.State).Period!.Value);
    const double dt = 1d/60;
    while (field.Time <= 2*longest + dt*2)
    {
        Require(field.Step(dt).Count == 0);
        for (int i = 0; i < field.Bodies.Count; i++)
            monitors[i].Observe(field.Time, field.Bodies[i].State.Position);
    }
    Require(monitors.All(m => m.Report.MeetsTarget));
    Console.WriteLine($"  max fractional errors radius {monitors.Max(m => m.Report.MaxRelativeRadialError):E3}, period {monitors.Max(m => m.Report.MaxRelativePeriodError):E3}");
});
Check("bounded propulsion requires an attached tug and changes AP", () =>
{
    var field = new AsteroidField(planet,[rock]);
    Reject(() => field.Step(1, y));
    Require(!field.AttachTug(5,1e8) && field.AttachTug(1,1e8));
    Require(!field.AttachTug(1,1e8));
    Reject(() => field.Step(1, y*2e8));
    Require(field.Time == 0 && field.Bodies[0] == rock);
    field.Step(1, y*1e8);
    Require(planet.Analyze(field.Bodies[0].State).Apoapsis > 14000);
    var reloaded = Reload(field);
    Require(reloaded.TugTarget == null && reloaded.Bodies.SequenceEqual(field.Bodies));
    field.DetachTug();
    Reject(() => field.Step(1, y));
    reloaded.Step(1);
    field.Step(1);
    Require(field.Bodies.SequenceEqual(reloaded.Bodies));
});
Check("controlled deorbit contacts the surface once, even after reload", () =>
{
    var field = new AsteroidField(planet,[rock]);
    Require(field.AttachTug(rock.Id, 2e8));
    field.Step(1, -y*2e8);
    var state = field.Bodies[0].State;
    Require(planet.Analyze(state).WillImpact);
    var predicted = planet.Predict(state, 60, 1, rock.Radius)[^1];
    Require(predicted.Impact);
    var events = new List<Contact>();
    for (int i = 0; i < 60; i++) events.AddRange(field.Step(1));
    var hit = events.Single();
    Require(hit.OtherId == null && field.Bodies[0].Impacted && field.TugTarget == null);
    Near(hit.Time, predicted.Seconds + 1, 0.01);
    Near(hit.Position.Length, planet.Radius, 1e-8);
    Near(field.Bodies[0].State.Position.Length, planet.Radius + rock.Radius, 1e-8);
    var restored = Reload(field);
    Require(restored.Step(1).Count == 0 && restored.Bodies.SequenceEqual(field.Bodies));
    Require(!restored.AttachTug(1,1e7));
});
foreach (var kind in new[] { BodyKind.Ship, BodyKind.Asteroid })
{
    Check($"{kind} collision transfers momentum and lowers PE", () =>
    {
        // Without CCD the projectile crosses the entire target before the end of the drift.
        var striker = new Body(2, kind, 10_000, 2, new(10000*x + 40*y, -19000*y));
        var field = new AsteroidField(planet, [striker,rock]);
        var contact = field.Step(0.004).Single();
        Require(contact.Id == 1 && contact.OtherId == 2);
        Near(contact.Time, 28d / 20000, 1e-7);
        double expected = (1+AsteroidField.Restitution)*20000/(1/rock.Mass + 1/striker.Mass);
        Near(contact.Impulse.Length, expected, 10);
        Require(planet.Analyze(field.Bodies[0].State).WillImpact);
        double deltaA = field.Bodies[0].State.Velocity.Y - rock.State.Velocity.Y;
        double deltaB = field.Bodies[1].State.Velocity.Y - striker.State.Velocity.Y;
        Near(rock.Mass*deltaA + striker.Mass*deltaB, 0, 500);
        var again = Reload(field);
        Require(again.Step(0.004).Count == 0);
    });
}
Check("planet crossing at high speed cannot tunnel out the far side", () =>
{
    var field = new AsteroidField(planet,[rock with { State = new(10000*x, -1e7*x) }]);
    var hit = field.Step(0.003).Single();
    Near(hit.Time, (10000 - 6010)/1e7, 1e-9);
    Near(hit.Position.X, planet.Radius, 1e-8);
    Require(field.Bodies[0].Impacted);
});
Check("restore rejects duplicate IDs, bad version, wrong planet and inconsistent impact", () =>
{
    var saved = Seed().Capture();
    Reject(() => AsteroidField.Restore(planet,saved with { Bodies = [rock,rock] }));
    Reject(() => AsteroidField.Restore(planet,saved with { Version = 0 }));
    Reject(() => AsteroidField.Restore(planet with { Radius = 6001 },saved));
    Reject(() => AsteroidField.Restore(planet,saved with { Bodies = [rock with { Impacted = true }] }));
    var restored = AsteroidField.Restore(planet,saved);
    saved.Bodies[0] = default;
    Require(restored.Bodies.Count == 4 && restored.Bodies[0].Id == 1);
});
Check("invalid seeds, body data, overlaps and step sizes are rejected", () =>
{
    Reject(() => AsteroidField.Seed(planet,1,AsteroidField.MaxBodies+1,10000,100,10,2500));
    Reject(() => AsteroidField.Seed(planet,1,4,10000,19,10,2500));
    Reject(() => new AsteroidField(planet,[rock with { Mass = 1e15 }]));
    Reject(() => new AsteroidField(planet,[rock with { Mass = double.NaN }]));
    Reject(() => new AsteroidField(planet,[rock, rock with { Id = 2 }]));
    Reject(() => Seed().Step(double.NaN));
    Reject(() => Seed().Step(-1));
});
Check("a grazing tangent transfers no impulse", () =>
{
    var still = rock with { State = new(10000*x, default) };
    var grazer = rock with { Id = 2, State = new(9950*x + 20*y, 100*x) };
    var fixture = new AsteroidField(new(1e-50,6000), [still,grazer]);
    Require(fixture.Step(1).Count == 0);
    Near(fixture.Bodies[1].State.Position.X, 10050, 1e-8);
});
WorldChecks.Run(Check);
BeltChecks.Run(Check);
ExistingRockChecks.Run(Check);
Console.WriteLine($"{passed}/{total} asteroid checks passed.");
return passed == total ? 0 : 1;

