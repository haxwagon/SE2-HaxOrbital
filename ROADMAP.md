# HaxOrbital roadmap

The [flight lab](orbital.html) and native solvers demonstrate planning offline. The [plugin](README.md#try-a-real-coast) automatically applies planetary and lunar gravity for every free dynamic ship in a local world. The [orbital requirements](Orbital-Requirements.md) contain the full acceptance cases.

Start with the [live flight integration plan](docs/live-orbits.md). The first milestone is a measured two-orbit coast in a real ship.

## Work to verify on the prototype

- [ ] Place and reload the system projector. Match its 3D markers and paths to the independently toggled map and HUD. Check line thickness, depth, occlusion, moving hosts, camera drag and live updates during thrust, braking and drag.
- [ ] Measure actual gravity, drag, governor limits, thruster response and fuel use. Compare predicted and observed burns with loaded ships. Preserve read-only operation when flight control is disabled.

## Flight trial and high-speed physics

- [ ] Verify a Steam-relaunched plugin session requests the new limits on both sides. Confirm an actual speed over 300 m/s in clear space. Compare peak speed with circular speed for the selected planet.
- [ ] Test entry and exit from the trial, including pilot change, subgrid attachment, dampeners, frame gaps, pause and reload. Measure drift for two uninterrupted orbits above the stock gravity cutoff. Test a burn with the map closed.
- [ ] Measure net acceleration across the stock cutoff, the near-surface blend and a planet–moon transfer. Check unpiloted ships before and after undocking. Preserve unrelated gravity and drag. Check collision tunneling and inherited speed before testing a populated world.

- [ ] Enable an opt-in orbital speed envelope without double gravity or artificial position corrections. Test two complete coasts, aiming for under 1% error in radius and period. Verify fast impacts, cockpit exits, EVA, cargo release and safe restoration of the stock cap.
- [ ] Offer an intercept preview with total Δv, time, closest approach and fuel reserve. Check **the entire maneuver** against loaded mass, axis-specific thrust, power, drag, gravity, braking and velocity matching. Reject a ship that accelerates well but cannot stop.
- [ ] Keep Execute and Abort separate. Use physical thrust and hand back control before contact. Abort on pilot input, target maneuver, blocked path, power loss or stale tracking. Reload must never restart a burn.

## When mineable voxels, streaming and saves support moving bodies

- [ ] On first enable, stage a reversible switch. Hide and deactivate **all** stationary rocks and their attached stations. Preserve mining edits, attachments, ownership and cargo. If occupied interiors, missions, respawns or overlaps make restoration unsafe, leave the world unchanged.
- [ ] Prove one moving rock before populating stable, mostly co-directional orbits with small plane inclinations. Match regional number density, sizes, remaining minerals and rare ore yield. Test tug burns and physical ship, asteroid and planetary impacts.
- [ ] Mine a tunnel, build a powered mobile base and move the rock. Verify edits, collision, inertia and passengers after streaming, save, rollback, Save As and detachment. Disabling parks the moving population and restores originals. Re-enabling resumes the edited population.
- [ ] Attach a powered beacon to a discovered body. Share only authorized observations with the map and hologram. Show track age on signal loss. Test detachment and reacquisition without revealing unknown rocks.

## When multiplayer and supported mod interfaces are ready

- [ ] Let the server advance each body once and own population changes, mining, thrust and impacts. Replicate simulation time, motion, attachments and permitted tracks to late joiners.
- [ ] Test two miners on one moving base, pilot disconnect during Execute, simultaneous impacts, server restart and a client without beacon access. Check no duplicated ore, stale autopilot, leaked targets or replayed damage.
- [ ] Move simulation, persistence and display code to supported interfaces independently. Preserve project IDs and checkpoint identity. Test removing the plugin on a copy of a migrated world.

## Recording a pass

Keep each box open until the behavior works in game. Record the SE2 build, mod revision, test world, steps and observed result here or in a linked test log. For multiplayer, include host and client observations. Test a dedicated server separately before claiming support.
