# Hax orbital flight and asteroid requirements

**Target** — Retail Space Engineers 2 on Windows, initially in a disposable local single-player world. This document combines the transition guide with subsequent flight, asteroid, existing-world and discovery requirements. Live acceptance requires in-game evidence.

## Player experience

- Fly a real ship into a stable orbit around a fixed planet. Coast without continuous thrust, steer normally, and make burns that change the actual orbit.
- Toggle a flight instrument display and an interactive orbital map independently. Either display must remain usable on its own.
- Encounter asteroids that begin on stable, clear orbits. Attach propulsion to change an asteroid’s path, or alter it with a substantial collision. A ship or another asteroid can knock it onto a trajectory that intersects a planet.
- Observe the resulting surface impact in the simulated world. A predicted intersection or a visual effect alone does not satisfy this requirement.

## M4 — Flight instruments and orbital map

### Flight instruments

Display the selected body’s motion relative to the planet. Use synchronized world position and velocity, planet center, measured gravity and a terrain envelope. Perform planet-relative calculations in double precision.

Show altitude, speed, orbital classification, eccentricity, periapsis (PE), apoapsis (AP), bound period, time to each applicable apsis and directions for prograde, retrograde and radial maneuvers. Distinguish altitude above the reference surface from radius measured from the center. Show the prediction model, its limits and any expected impact.

Handle circular, nearly circular, radial, escaping, intersecting and invalid trajectories. Escape has no finite apoapsis. Do not display a fabricated period, direction or countdown when it is undefined. A bound trajectory can still intersect the terrain.

### Map

Provide a 3D orbital map with drag-to-rotate control, pan, zoom and object focus. Preserve the trajectory's inclination in a common planet-relative coordinate system. Keep the camera independent of the selected orbit. Moving the camera must not change velocity or simulation time.

- Place the planet, current body, other ships, asteroids, mobile bases, waypoints, PE, AP and the first predicted contact in three dimensions. Show time to reachable events and distinguish markers hidden by the planet. Inclined trajectories also show crossings of the reference plane.
- Recompute the coast and its markers continuously from synchronized position and velocity samples during thrust, braking and drag, including out-of-plane thrust. Refresh after asteroid propulsion or collisions. Retain camera orientation, zoom and focus through changes of orbital plane.
- Show what the prediction assumes about future forces. Stop the coast at first contact and omit unreachable events. A user-created marker remains at its recorded position while a body marker follows its source.

**3D acceptance.** Rotate a tilted orbit edge-on and back. Confirm that near and far markers exchange depth correctly and the mobile base stays on its rock. Hold forward thrust, reverse thrust, normal thrust and apply drag in separate trials. Verify that the live path, apsides and contact forecast change during each maneuver. Verify map-only operation with the flight HUD hidden.

### System hologram block

Place a dedicated projector on a ship or station. Render the current system in three dimensions above it, with the same observations, discovered targets, orbit predictions, markers and recommended interception path as the map. Preserve inclination and depth as the viewer walks around the display. The projection must remain aligned with a moving and rotating host. Never reveal undiscovered bodies. Hide invalid or missing predictions and expire stale links. Separate the block model from the dynamic projection.

**Acceptance** — Place the block from the build menu. Compare markers and event times against the map, walk around the projector and rotate the grid. Exercise loss of telemetry and loss of power. Verify save/load, streaming and removal with no duplicate or orphaned display. The current Table-hosted test adapter and standalone Blender model provide partial coverage only.

### Discovery, beacons and interception

- Keep unknown asteroids off the player map. Record discoveries using the rock's persistent identity, position, velocity and simulation time. Save discoveries with the checkpoint. A stationary coordinate pin cannot track an asteroid.
- Let the player attach a small transmitter to a rock or to its base. Prefer the stock antenna if it can be supported. Verify its physical attachment, power, broadcasting, permissions and receiver coverage. Update the track after burns and collisions. A detached beacon belongs to its new grid.
- Distinguish a live track from a predicted position. On signal loss, show the age of the last observation. Do not reveal unseen maneuvers. Reacquire the same identity after a new scan or signal. An unobserved impact must not leak through the map.
- Select a discovered asteroid as a target. Show its orbit and both predicted positions at the same closest-pass time. Report current range, time to pass, separation and relative velocity. Recalculate as the pilot maneuvers. A close pass at high relative speed is a collision risk. For rendezvous, guide the pilot to match velocity before final approach.
- Test discovery, off-axis and high-speed passes, loss of power, signal range, detachment, restored power, streaming, rollback and reacquisition. Verify that a lost signal never silently resumes after reload.

### Recommended intercept and automatic execution

1. Offer a recommended transfer on the 3D map. Show the proposed route alongside the current coast, time to arrival, clearance, peak acceleration needed and total Δv versus the ship's available capability. Allow inspection of an estimate. Require a fresh verified target track before execution.
2. Evaluate the **entire flight**, including out-of-plane corrections, gravity, acceleration, braking and final velocity matching. Account for actual loaded mass, thruster direction, power, fuel, atmosphere, speed governor and safety reserve. A strong forward engine alone cannot qualify a ship. Reject routes that violate the limits or rely on unverified capabilities. Explain the limiting factor.
3. Planning cannot command the ship. Provide a separate **Execute** action and an immediate **Abort**. Request physical thrust from the authoritative flight controller. Never teleport the ship or overwrite its velocity. Stop before contact and hand back control at low relative speed. The prototype targets 250 m between enclosing surfaces. Final docking is manual.
4. Monitor the ship, target and remaining route continuously. Cut automatic thrust on manual takeover, changed capability, missing telemetry, stale samples, a new obstruction, changed target motion, loss of control or insufficient remaining reserve. On reload, require a fresh plan and explicit execution. Show a warning if coasting after abort risks impact.
5. Test a nominal arrival and refusals for excess cargo, weak braking, exhausted propellant, insufficient lateral authority, an unsafe path, speed limits and a stale target. Interrupt an active transfer by cutting power, changing the asteroid orbit, taking manual control and saving then reloading. Verify acceleration and remaining fuel against measured values throughout.

| Flight HUD | Map | Required result |
|---|---|---|
| Off | Off | Normal unobstructed flight |
| On | Off | Flight instruments only |
| Off | On | Map only, with its own trajectory information |
| On | On | Both visible and independently controllable |

**Acceptance** — Exercise all four combinations. Check the displayed predictions against known trajectories, including circular and radial edge cases, escape and terrain intersection. M4 is read-only. Display controls must never change the physics.

## M5 — Real ship flight

1. Measure stock gravity falloff, other forces and the actual speed governor during a controlled coast. Check dampeners, sleeping, streaming, precision at distance, coordinate rebasing, collision stepping and persistence. For an inverse-square model compare available speed with circular speed given by `sqrt(μ / r)`, where μ is the gravitational parameter and r is distance from the center.
2. Use stock flight when feasible. If it cannot support bound orbits, test a verified, opt-in gravity replacement or compensation in an isolated range. Do not stack a second gravity model on top of stock gravity.
3. Keep one integration owner. When SE2 integrates a body, apply verified inputs once per authoritative simulation step. Never correct the ship’s position to keep it on a calculated path. Predict independently with the same force law and measure drift.
4. Keep planets fixed. Preserve player control and normal collision behavior. Use swept terrain and contact tests so a fast body cannot cross a surface undetected.
5. Raise the effective speed cap for orbital flight. Calculate the needed envelope from the planet and verify the effective governor on ships, EVA, attached grids and carried objects. Preserve inherited velocity when exiting a cockpit, separating or releasing cargo. Restore the previous cap when leaving orbital mode once remaining objects are slow enough. Never abruptly clamp a loaded ship's velocity.

**Acceptance**

- Coast a real ship for at least two complete periods without position corrections. Record predicted and observed PE, AP and period. The initial simple-case target is **less than 1% error in radius and period**.
- In known geometry, a prograde burn at PE raises AP and a retrograde burn at AP lowers PE. Confirm the expected changes in the actual flight and the prediction. Demonstrate escape with no finite AP and a separate intersecting flight with observable terrain contact.
- Retest pause and resume, save and reload, distant positions, cockpit changes and camera switching.
- Report blocked capabilities explicitly. An offline solver, a prediction-only HUD or a scaled arena does not establish stock-planet orbital flight.

## M6 — Orbiting asteroids, propulsion and impacts

### Stable starting population

Start with one stock voxel asteroid in a clear bound orbit. Verify that its transform, collision shape, resource deposits, mining edits, mass, inertia and identity move together. Check streaming and save/load before increasing the population.

After proving one asteroid, seed a small, deterministic population. Every supported asteroid must start on a stable orbit with adequate clearance from terrain and other bodies. Verify repeatability, uninterrupted coast, asteroid–asteroid interactions, streaming and performance before increasing the count.

- Match the surveyed stationary population by altitude band, including number per unit volume, size distribution, bulk density and remaining mineral quantities by type. Check rare ores individually. Preserve depleted sites in the baseline. Generate comparable mineable seams and verify actual recoverable yield in game.
- Use a common direction of travel and a narrow range of inclinations about the planet's reference plane. Start above significant atmospheric drag, on clear bound paths. Vary phase and node deterministically. Check the entire orbit, including intersections with protected structures. Keep the same population through streaming and repeated toggles.
- These are spawning conditions only. Preserve later changes caused by thrust, mining, impacts or capture. Never reseed a destroyed asteroid just to restore the initial density.

### Changing an orbit

- **Attached propulsion** — Mechanically attach a propulsion grid to a rock and apply thrust. The actual reaction force must change its measured motion and subsequent orbit. Compare trajectories before and after the burn.
- **Ship impact** — A substantial ship–asteroid collision must change the asteroid’s velocity and orbit. Record the bodies’ masses, relative velocity, contact and orbital elements before and after.
- **Asteroid impact** — In a separate test, collide two asteroids and measure both resulting trajectories. Check fast contacts for tunneling.
- **Planetary impact** — Deliberately deorbit an asteroid, observe the real surface contact and record its consequences. Keep the planet fixed. An animation or a moved render mesh cannot substitute for physical contact.

### Persistence and acceptance

| Case | Required evidence |
|---|---|
| Control orbits | Unperturbed rocks remain clear and bound for at least two periods without correction. |
| Tug | Attached thrust changes the orbit. The new trajectory persists after thrust ends. |
| Ship collision | A large ship impact measurably changes the rock’s orbit. |
| Rock collision | A separate asteroid–asteroid impact changes the trajectories of the affected bodies. |
| Deorbit | At least one controlled deorbit produces measured contact with a planet. |
| Mining | Voxel material, collider alignment and edits survive movement and reload. |
| Streaming and reload | No duplicate rocks, restored initial orbits, lost edits or repeated resolved impacts. |
| Population | The same seed reproduces the initial population. Record clearance, streaming and performance results. |

If the engine cannot safely move stock voxels, a **clearly labeled physical proxy or grid asteroid** may be tested separately. Keep the stock moving, mineable asteroid requirement marked blocked. Do not substitute a proxy population silently.

## Existing saves, mining and mobile bases

An existing world can already contain mines, excavated asteroids, outposts and ships attached to a moving rock. Preserve that work across saves, streaming and changes of control. The first activation policy below is a design decision for this prototype.

- Opening the HUD or map alone leaves the world unchanged. Enabling orbital simulation switches the entire stationary asteroid population and its attached stations into storage. Keep their identities, voxel edits, cargo, ownership, blocks and poses. Disable rendering, collisions, mining, scripts, resource transfers, power use, broadcasts and spawn points on dormant objects. Prevent newly streamed stationary asteroids from bypassing the switch.
- Only the moving population is active in orbital mode. On disable, park the moving population and its attached bases with their current orbits, edits and cargo. Restore the stationary originals. Re-enabling resumes the saved moving population. Independent ships and stations stay in the world.
- Stage the entire switch before committing. Check occupied seats and interiors, respawn dependencies, external connections, mission references, speed and overlap with new construction. If a switch would strand a player, bury a structure or affect an unresolved object, identify the conflict and leave the active world intact. Handle uninstall and loading without the plugin in disposable saves before supporting real saves.
- When loading a Hax checkpoint, restore that checkpoint's simulation time, current orbit, angular state and membership. Loading an older backup must restore its earlier state. Avoid wall-clock catch-up, duplicate bodies, fresh starting orbits and repeated impact events.
- A moving rock can carry a player-built base. Preserve the edited voxel storage, mineral distribution, rigid attachments, relative positions, orientations, blocks, ownership, cargo and component state. Account for their mass, center of mass, inertia and clearance. Never apply independent orbital acceleration to a grid that already moves with its rock.
- Mining or construction can shift the center of mass. Preserve the physical position and motion of the rock and base as the reference point changes. A detached grid should inherit the local point velocity, including rotation. Verify actual physical separation before treating it as independent.
- An incomplete stream, changed identity, missing attachment or unresolved storage revision must pause the affected simulation. Keep the original data recoverable. Never recreate a pristine rock over an excavated one or discard a missing base.
- Explicitly revalidate the controlled ship and attached propulsion after every load. Keep controls independent from observation, tether service and docking.

**Live acceptance case.** In a disposable world, excavate a recognizable tunnel, leave a resource seam, attach a powered grid with identifiable cargo and record its joint and relative pose. Coast and spin, mine more material and perform a tug burn. Save, travel far enough to unload the area, return, reload and compare the tunnel, deposits, grid, cargo, collider and motion. Repeat with an earlier backup and a separate Save As copy. Detach the grid on one branch and verify the other branch is unchanged. Confirm a single impact event after deorbit. Record each observation on the same build.

## Scope and verification

- Keep the HUD, flight dynamics and asteroids separately gated. Test the display first, then opt-in flight, then one asteroid, then the population. Use separate disposable worlds when isolating behavior.
- Defer gameplay time warp, multi-planet transitions, multiplayer and distribution. The guide does not prescribe a population count, impact damage formula, mandatory hotkeys or a specific gravitational parameter.
- Record the game branch and Steam Build ID, file version, plugin revision, feature settings, initial states, fixture masses, gravity, simulation timestep, elapsed periods, predictions and observed results. Record failure reasons and distinguish offline checks, loader evidence and in-game behavior.
- On unexpected drift or impulses, halt that run, preserve a short trace and reproduce in a fresh test world. Verify normal stock launch after disabling the plugin.
- Mark each case **PASS**, **FAIL**, **BLOCKED** or **NOT RUN**. Require observed in-game results on the same supported game build before claiming the orbital feature set complete.
