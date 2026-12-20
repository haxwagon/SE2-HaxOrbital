# Hax orbital dynamics

`native/Hax.Orbits` is a game-independent .NET 9 library. It computes orbits in double precision for one stationary spherical planet with inverse-square gravity. It has no SE2 hooks, game writes, multiplayer state, or save data. All distances here are in metres, velocities in m/s, accelerations in m/s², times in seconds and μ in m³/s².

Run the checks from the repository root with PowerShell.

```powershell
dotnet run --project .\native\Hax.Orbits.Checks -c Release
```

## Predict a coast

These numbers are deliberately simple fixtures. No game constants are assumed.

```csharp
using Hax.Orbits;

var planet = new Planet(Mu: 1e10, Radius: 6000);
var state = new OrbitState(new(10000, 0, 0), new(0, 1000, 0));
var initial = planet.Analyze(state);
var burned = state.AfterDeltaV(initial.Retrograde * 200);
var path = planet.Predict(burned, initial.Period!.Value, segments: 180, bodyRadius: 5);
var firstContact = path[^1].Impact ? path[^1].Seconds : (double?)null;
```

- Convert world data with `OrbitState.FromWorld(position, velocity, planetCenter)`. Use the same inertial axes and synchronized origin for every argument. Each sample subtracts the fixed center before analysis. A velocity relative to a rotating frame needs conversion by the caller.
- `Analyze` reports specific energy, eccentricity, classification, periapsis and apoapsis **radii from the center**. Subtract `Radius` to display clearance above the reference envelope. `Radial` points outward. Prograde and retrograde follow velocity and its negative. Both are zero when stationary.
- A negative energy conic can still intersect the planet. Check `WillImpact` alongside `IsBound`. An outbound escape can have a mathematical periapsis below the surface in its past without any future contact. Escape has no finite apoapsis or period. The energy threshold treats |2 − v² r / μ| below 1e-14 as parabolic. Nearly radial states are classified separately when transverse speed is below 1e-12 times circular speed.
- Time-to-apsis is the forward time along the unimpeded mathematical conic. Apsides within a circular orbit (eccentricity below 1e-10) have no unique times. Past escape periapsis and missing apoapsis times are null. Hide markers beyond the first contact. The formal period of a radial bound conic does not imply safe passage through the center.
- `Propagate` solves Kepler's equation in universal variables with a bracketed Newton iteration. It returns a coast prediction, independent of any game integration. It ignores the terrain envelope and rejects radial propagation through the singularity. For map paths use `Predict`, which finds the first contact in anomaly space even when it lies between samples. It clips the path at the envelope plus the supplied body radius and marks the endpoint. The path is evenly sampled in time across the clipped interval. Choose enough segments near fast periapsis passes. Invalid samples, intervals or unsupported numerical ranges raise `ArgumentException`. Discard an invalid prediction and show the reason.
- `Sweep.Sphere` computes the first contact fraction of a straight segment against a sphere. For two moving spheres use relative start and end positions and the sum of radii. Curved tracks need subdivision. Neither a chord test nor the spherical envelope detects exact voxel or terrain geometry.

## Flight validation

1. Sample stock gravity during a controlled coast at several radii. `GravitySample.Measure` separates inward acceleration from residual acceleration. Compare inferred μ across radii, and compare speed governor measurements against circular and peak speeds. Characterize natural gravity, other forces, damping, sleeping, unloading and collision stepping before enabling any correction.
2. `FlightGate` defaults to disabled. The caller supplies verified single-player authority and timing, range membership, dampener status, opt-in, speed and acceleration limits. A ready command is only the **extra** acceleration needed to reconcile the measured stock gravity with the model. Do not include engine thrust or user input in measured gravity. Refusals return zero acceleration. The adapter must independently verify identity, liveness, frame, authority, phase, contact and one application per step. SE2 remains the only body integrator. No adapter is enabled here.
3. Create one `CoastMonitor` per uninterrupted bound coast clear of the surface. Observe planet-relative positions at strictly increasing elapsed simulation times with a gap at most one eighth of the predicted period and less than a quarter revolution per sample. Use much finer sampling for high eccentricity. Discard interrupted runs. The monitor measures successive full turns about the initial orbit normal, interpolates crossing times, tracks sampled apsides, and compares radius against analytic predictions. `MeetsTarget` requires at least two turns and less than 1% error for period, radius and both apsides. The monitor cannot detect a hidden position correction or verify the engine's integration method.
4. The console checks independently integrate two coasts with velocity Verlet at 4096 steps per period. They also exercise burns, a large world origin, angular momentum and energy conservation across 2000 seeded trajectories, escape, radial fall, high-speed crossings, invalid inputs and correction gates. These fixtures give numerical evidence only. Live SE2 flight, stock gravity behavior, collision consequences, controls, persistence and voxel mobility still require the disposable-world validation in the transition guide.

## M6 asteroid fixture

`native/Hax.Asteroids` runs a deterministic offline experiment. It has no model of stock voxel geometry, mineral edits, streaming or game serialization. The spherical bodies and a simulated tug are useful for validating momentum, timing and state handling before a game probe.

```powershell
dotnet run --project .\native\Hax.Asteroids.Checks -c Release
```

```csharp
using Hax.Asteroids;
using Hax.Orbits;

var planet = new Planet(1e10, 6000);
var field = AsteroidField.Seed(planet, seed: 7, count: 4, innerRadius: 10000,
    spacing: 500, rockRadius: 10, density: 2500);
var first = field.Bodies[0];
var retrograde = planet.Analyze(first.State).Retrograde;
if (field.AttachTug(first.Id, maxForce: 3e9))
    field.Step(1, retrograde * 2.1e9);
field.DetachTug();
var saved = field.Capture();
var restored = AsteroidField.Restore(planet, saved);
var contacts = restored.Step(1d / 60);
```

- Seeding uses a fixed phase generator, varied inclinations and concentric circular orbits. Spacing must exceed a diameter. Density in kg/m³ gives spherical mass. Constructors accept up to 16 bodies with unique positive IDs, radii 0.1–10,000 m, and masses 1–10¹² kg. The bounds are fixture limits.
- The tug applies a bounded external force to its attached asteroid through the center of mass. It adds no separate inertia or joint dynamics. A force stays fixed in inertial axes for one call only. Detach, impact or restore clears the attachment.
- Steps of up to 10 seconds use half velocity kicks around linear drifts. Subdivision depends on surface gravity, requested acceleration and the smallest body. Each drift checks moving spheres for first contact, resolves a frictionless normal impulse with restitution 0.25, and rechecks remaining crossings in time order. Planetary contact absorbs the body and leaves a stationary impact record. Body contacts report the impulse on the first ID. Unresolved chains or excessive subdivision reject the staged step.
- A versioned snapshot contains the planet, simulated time and a detached copy of the full body set. Restoring replaces the set and validates identities, overlaps and impact records. The checks use a JSON round trip with `IgnoreReadOnlyProperties = true`. An impacted body stays inactive after reload. Only the caller holds past contact events.
- The checks run four uncorrected circular orbits over at least two periods at 60 Hz, apply a prograde tug burn, produce a retrograde planetary impact, and separately strike a rock with a ship and a second asteroid. Live testing still needs to establish actual support for movable voxel bodies, attached propulsion, physical impact effects and persistence.

## Tracking a ship or rock

The Orbital group contains the orbit solver, map and asteroid model. OrbitDisplay.Sample accepts a field and a body ID. It reads the current state and collision radius on demand. A tug or collision changes the next prediction. A missing or impacted body clears the path. The test field uses physical spheres in a local calculation. A moving mineable voxel and the actual HUD still need independent SE2 validation.

## Loading an existing world

See [the orbital review](../orbital.html) and [the load and mobile-base acceptance case](../Orbital-Requirements.md). This implementation runs offline. The game adapter and snapshot stream registration still require the disposable-world loader and game checks.

| Condition | Offline behavior |
|---|---|
| First activation, no prior population confirmed | Observe the existing ship. Create no population, apply no gravity correction and emit no orbital record. |
| Unknown history, expected record missing, invalid format or wrong primary | Block simulation and preserve original data for recovery. The read-only display can still analyze separately measured states. |
| Explicit installation | Require a complete survey and no existing managed identities. Reject the whole candidate set on a conflict. |
| Snapshot restored | Hold motion until all live identities and modified assemblies match. Restore exact simulated seconds, positions, velocities and resolved impacts. |
| Missing grid, stale edit, duplicate identity or obstruction | Keep the saved field paused. Recheck a fresh survey after streaming completes. |
| Feature paused | Clear flight and tug commands. Keep orbital data for autosave and require fresh verification to resume. |
| World disposed | Release the transient simulation and controls. A second load requires its own world instance. |

### Reversible asteroid belt

The legacy single-rock and collision fixtures use `Install`. A replacement population uses `InstallBelt`. Supply a complete `BeltSurvey` of stationary asteroids and attached stations. For each source, include a persistent ID, revision, whole-assembly exclusion sphere, station IDs, remaining voxel mass, rock radius and mineral masses. `Source(id)` reports the initial allocation for a moving body. It is never a source of fresh ore on reload. Physical ore placement, mining and attachment contents remain external to this model.

The planner preserves the number of rocks, size, mass and mineral budget in each spherical altitude band. It uses the original distance where possible and searches the same band for clearance otherwise. The default inclination is 0–3° about the XY plane. Random phases and ascending nodes use the world seed. Radial separation protects the whole unperturbed orbit. The entire survey must fit the 16-body fixture. A crowded or unknown survey fails together. Production needs streamed sectors, local density and ore-yield measurements.

`DormantStock` lists identities the adapter must suspend as one operation, including stations. The adapter owns the actual visibility, collision and simulation switch. Its occupancy and dependency survey supplies `CanSuspend`. A simulation pause keeps the current selection. Disabling an active belt requires a fresh shutdown survey in `PrototypeWorld.Configure`. `RestoreStock` checks the returning volumes and speed of remaining objects before parking the belt. A changed stock revision while disabled blocks reactivation pending reconciliation. The prototype preserves the initial stock and replacement records separately. It has no shared cross-mode depletion ledger.

`OrbitalSpeed.For` requests the higher of the old cap and 110% of the inverse-square surface escape speed, rounded up. This gives 2,009 m/s for the 6 km test planet with a 150 m/s starting cap. The adapter must verify the effective cap before activation. The library never edits the installed game or clamps a vehicle to force a switch.

### Snapshot boundary

The retail 4.1.1.97 managed API exposes named streams through the save listener's container. The intended file is `Hax.Orbital.json` within the exact snapshot being loaded or saved. The stream implementation is exercised with in-memory snapshots. Version 2 handles the original fixtures. Version 3 includes the replacement belt, original cap, activation choice and last observations. Signal evidence and automatic commands expire on load. No plugin listener has been installed. The game save component exposes a persistent ID, but the first Save As copy can still carry the previous ID. A display name, most recent backup, current folder and session handle are unreliable lookup keys. Read the selected snapshot directly and validate the available world, checkpoint and primary identities before resuming.

`OrbitalArchive.Load` accepts a missing stream as a first activation only with positive confirmation of no previous population. A known checkpoint with a missing stream stays blocked. A complete survey must account for streamed-out managed objects and historical records, including previously resolved impacts. A real adapter must establish this coverage. Never infer it from the objects visible on screen. Save to a fresh stream in the pending transaction. Do not replace recoverable data after a read or validation error.

For each protected volume, supply its planet-relative center and a radius covering geometry and relevant movement. The installer checks the shortest distance to the entire inclined circular path and includes the candidate radius plus margin. These initial clearances do not guarantee clearance after a burn or a collision.

### Mined asteroids and mobile bases

`RockAssembly` binds a managed rock to its persistent voxel store and revision. Each rigid grid member carries its grid ID, joint ID, topology revision, mass, bounding radius, local center and orientation. The stock world owns actual voxel bytes, deposits, inventory, blocks and access permissions. An adapter must verify those native objects independently. The offline record stores references and geometry, and cannot reconstruct a missing mine or base.

The fixture computes a shared center of mass and a sphere large enough to contain the rock and attached grids through a full rotation. An edit shifts the reference point while preserving the voxel origin's position and velocity. The position of a base follows the orientation of the rock. Its velocity includes angular velocity crossed with the offset from the combined center of mass. `Locate` exposes this pose for a prospective separation. After a verified detachment the revised membership excludes the detached grid. Its independent flight and inventory remain the engine's responsibility.

Call `UpdateAssembly` with a verified replacement after mining or construction. Any incomplete or invalid update pauses the population. For a load, `Survey.Live` must contain the exact live population IDs and `Survey.Assemblies` the measured modified or occupied rocks. `Survey.Protected` excludes these same bound members to avoid double counting. Missing, duplicate, mismatched or stale records prevent resumption. All modified records must be rechecked against their native storage and joints. A rock with no remaining attached grid can still have a mining history.

The rigid fixture assumes constant spin between changes, center-applied forces and spherical contact. It does not simulate off-center torque, fracture, moving subgrids, material removal, stock voxel collisions or a live inventory. Verify the physical inertia tensor, joint strength, contact response and edit persistence in game before enabling those features. Never write proxy positions into a live world.

### Ship flight and display

`ShipFlight` requires a fresh per-body opt-in. The arming tick applies no correction. A later tick can supply one extra acceleration after authority, dynamic state, dampeners, speed, controller, test range and constraints are verified. An attached base is ineligible. Changing body lifetime, losing control or docking disarms the correction. The display accounts for the body's radius even when only the HUD is enabled and hides apsis countdowns after contact.

### 3D map and live preview

The [offline map](../orbital.html) starts with the .NET solver's planet-relative positions, velocities and body radii. The native display stores an unprojected 3D coast and inertial markers in `Track.Projection.Space`. `OrbitDisplay.Project` reuses that sample when the camera moves. `OrbitDisplay.Sample` rebuilds the prediction from each fresh measurement. In game, thrust and drag must come from the body's measured state. The map itself never applies forces.

| Control | Effect |
|---|---|
| Drag or arrow keys | Rotate about the selected focus in 3D. |
| Shift-drag, right-drag or two-finger drag | Pan the camera. |
| Scroll, pinch or +/− | Change the orthographic zoom. |
| Planet, Follow body, Fit | Change the focus or restore a view of the current coast. |
| Select a marker | Locate its position and read XYZ in km. FAR labels denote markers behind the globe. |
| Pin position | Leave a temporary inertial waypoint at the selected body's current position. Reset or switching cases clears the pins. |
| Prograde / retrograde | Hold to accelerate along or against velocity. |
| Normal + / − | Hold to thrust perpendicular to the orbital plane. |
| Drag | Set quadratic deceleration, in m/s² at 1 km/s. Zero turns it off. |
| Pause / Reset flight | Freeze the simulation or reload its starting state paused. A burn or a positive drag setting resumes playback. |

### Discovery and automatic approach

**Existing save** starts paused with both survey targets within 6 km. Scan, select **Rock 01**, simulate a beacon, then plan and execute an intercept. The blue curve is the ship's coast, the dashed amber curve is the target orbit and the green curve is the recommendation. Clear the plan to compare the ship and rock markers at the closest predicted pass. Reduce thrust per unit mass or Δv and replan to try a refusal.

- Scans require range and a clear line past the planet. Estimates coast independently of unobserved changes. For a lost-signal experiment, cut the simulated beacon, apply a test tug burn and restore the beacon. The preview button simulates receipt of valid telemetry. It does not place an SE2 block.
- Native discovery requires a verified detection or an authorized, powered, broadcasting antenna on a grid attached to the correct rock. Signal evidence expires each step and when the assembly changes. The native map reads these observations. The stand-alone test field still exposes its bodies for diagnostics.
- The planner blends two gravitational coasts. The blend starts at the ship with its current velocity and ends outside the target with the target's velocity. Its second derivative minus gravity gives required thrust per unit mass. The integral of acceleration magnitude gives Δv. The preview compares 16–90 second windows in two-second increments, then simulates the selected route at 120 Hz. These short windows suit the miniature test planet. A refusal applies to the sampled routes.
- The preview assumes the same acceleration capability in every direction and a user-supplied Δv budget. The default is 35 m/s² and 800 m/s. It reserves 10% of each. Set drag to zero before planning. Execution requires the beacon, debits the budget, checks the live states against the plan and pauses on arrival. Manual thrust, a changed limit, drag, lost signal, a test tug burn or **Abort** ends automatic control. Coasting after an abort can still be hazardous.
- The independent native fixture accepts loaded mass, separate positive and negative force limits in three fixed inertial axes, a speed limit and usable Δv. It assumes those force limits are simultaneously available throughout the maneuver. It checks the entire route at 60 Hz, including final velocity matching. The controller requires a verified body, clear corridor, current signal and sufficient remaining budget each tick. Its output is a thrust acceleration request. Real thruster orientation, spooling, damage, electrical loads, fuel flow, drag and traffic clearance require SE2 measurements. The preview uses a spherical planet and checks known test rocks. Neither implementation guarantees a collision-free approach in a live world.

PE and AP indicate the nearest and farthest points of the coast. AN and DN mark ascending and descending crossings of the inertial XY plane. Base markers use the actual grid offset from the assembly's center of mass. Their projected separation may be less than a pixel at planetary scale. Select the base marker in the HUD to inspect it. The preview suppresses unstable apsis labels below eccentricity 0.00001.

The browser advances a disposable copy at 120 fixed steps per simulated second with a fourth-order Runge–Kutta integrator. Burn acceleration is 35 m/s². Drag opposes velocity with a magnitude proportional to speed squared. Both settings are illustrative. This experiment has no atmospheric altitude profile or measured SE2 drag law. The displayed conic assumes the non-gravitational forces stop now. It updates during every active frame and clips to the surface plus the body's radius. Escape shows a 45-second forecast. The page never touches a game world. The Node checks compare the initial marker locations and times with native calculations and exercise camera motion, coasting, burns, resistance and contact.

Rebuild the sample file from the repository root after changing the numerical code.

```powershell
dotnet run --project native/Hax.Map.Checks -c Release --no-build -- --preview models/orbit-samples.js
node tests/orbital.test.cjs
```
