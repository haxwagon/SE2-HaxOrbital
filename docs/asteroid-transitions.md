# Existing asteroid worlds

This is a tested offline model. The live trial leaves stock voxel terrain, ownership and world saves under game control. No conversion runs when the plugin starts.

## What a transition must preserve

- Use the same voxel store and its current revision in both modes. Remember its original position and orientation. Never restore an old ore snapshot on disable or duplicate the rock with an invisible second resource deposit.
- [InstallExisting](../native/Hax.Asteroids/ExistingRocks.cs) validates the census and stages safe prograde rings for whole assemblies. Bounds include the mass, radius and position of attached structures. A failed survey leaves the prior state intact.
- [PlanTransition](../native/Hax.Asteroids/WorldTransition.cs) uses a single frozen snapshot. Keep the rock, anchored structures, docked grids, passengers and supported people together. Transform velocities in the moving frame, including rotation. An independent mobile group can follow the closest eligible part within 100 m of its bounding surface and 5 m/s relative speed. These are configurable first-pass values. Fast flybys stay independent.
- Reserve mandatory destinations first. Relocate a movable obstruction as one group to verified free space, allowing a 2 m margin. Hold the transition if it conflicts with terrain, a protected site, an immovable obstacle or a speed limit. Never delete an obstruction.
- [OrbitalArchive](../native/Hax.Asteroids/OrbitalArchive.cs) prepares a home-frame layout and orbital state for one checkpoint. Native checkpoint serialization would need to write edited stores at home alongside their passengers without teleporting the running scene. Resume only after matching the world, checkpoint, stores, revisions and assemblies. Mismatched saves must remain playable at home pending a fresh survey.
- A verified empty voxel revision can retire a rock. Release verified surviving structures with their individual poses and velocities. Retire its tracking signals and cancel guidance. An impact or an unloaded sector is insufficient proof of destruction.

## What still needs a live prototype

Stock voxel collider chunks are static. Prove that rendering, broad phase, collision, ore queries, drilling and save serialization can all describe the same moving body before enabling a conversion. The offline spheres are only conservative planning bounds. A live adapter needs precise occupancy queries for tunnels and pads, plus ownership, passengers, physical groups and attachment information from the game.

Use a disposable copy. Mine a marked tunnel, attach a powered station and dock a loaded tug. Capture the store revision, mineral inventory, cargo, transforms and passenger identities before changing frames. Exercise an obstructed return, save, reload with the plugin absent and verify the edited tunnel at home. Reload the paired save with the plugin active and verify the moving frame. Repeat after a stock-mode edit, Save As, interruption between writes, undocking and complete destruction. Never enable world conversion on a partial census.

The executable scenarios are in [ExistingRockChecks](../native/Hax.Asteroids.Checks/ExistingRockChecks.cs). Run `./Test.ps1` from HaxOrbital for the offline suite.
