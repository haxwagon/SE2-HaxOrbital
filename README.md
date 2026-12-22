# HaxOrbital

**Space Engineers 2 · Single-player preview** · [Contribute](CONTRIBUTING.md) · [Report a problem](https://github.com/haxwagon/SE2-HaxOrbital/issues) · [MIT license](LICENSE)

[Player guide](Workshop/PlayerGuide.md) · [Steam Workshop draft](Workshop/content-only.bbcode) · [Release checklist](Workshop/Checklist.md)

[Feature roadmap and in-game acceptance checks](ROADMAP.md)

The system projector uses a custom housing on a stock Table block. The optional plugin recognizes the projector and a standard table. Open [the 3D flight lab](orbital.html) locally to try the offline map, burns, tracking and interception.

[SDK project](Mod/HaxOrbital/HaxOrbital.vrgproj) · [Local design gallery](preview.html)

![System projector](models/Hax-Projector.png)

## What works

The HaxOrbital plugin provides flight instruments and automatically applies gravity from planets and moons for independent dynamic bodies in single-player. The SDK block alone is static. The [orbital solver](docs/orbits.md), asteroid simulation and intercept planning have offline tests. Moving mineable rocks, existing-world conversion, beacon tracking and automatic intercepts remain outside the live trial. See the [requirements](Orbital-Requirements.md) for the full target.

## Try a real coast

Use Steam SE2 **4.1.1.97** and a disposable single-player Creative world. The plugin requests **2,500 m/s for non-character physics bodies and 2,510 m/s for characters** in local worlds during this launch. This affects other ships and cargo from world load. High-speed impacts, splitting, saving and EVA have not been validated. Keep clear of terrain, traffic and structures. Slow below the original speed limit before saving, leaving the cockpit or removing the plugin.

From this folder in PowerShell, build and start the plugin. The **-FlightTest** shortcut skips the optional projector content. The regular **-WithPlugin** launch uses the same physics.

```powershell
./Test.ps1 -Plugin
./Start-Mod.ps1 -FlightTest
```

1. **Loading the plugin starts gravity automatically.** Free ships, cargo, unsupported engineers and traveling projectiles can fall, even far from planets. Anchored grids, scripted motion and mineable voxel terrain stay under SE2 control. Motion can persist in your save.
2. Open **Map → Orbital → Flight data**. Compare **Stock gravity** with **Net gravity** and check the ship count. Gravity from tracked planets and moons adds together and weakens with the square of distance from each center. Near the surface it blends back to stock. The **Gravity scale** row shows SE2’s rigid-body multiplier. Other gravity fields can suspend the correction.
3. Pilot a free ship. For a clean coast, leave the atmosphere, switch off dampeners and keep **Above forecast limit** positive. Fly parallel to the horizon. Match **Tangential** to **Circular target** and bring **Radial** near zero. The map, HUD and LCD forecast a coast around the strongest primary. Drag, thrust and other bodies can change the actual trajectory.
4. Release thrust. **Left Alt+H** toggles the HUD. For the acceptance test, wait for **Full orbits** to reach two and check radius and period errors. A burn resets the measurement. Leaving the cockpit stops the report while your ship continues to move.
5. Closing **Flight data** hides the panel. Gravity keeps running when you close the map or leave the ship. To return to stock physics, exit the game and relaunch without the plugin.

Logs are in the active SE2 profile's `HaxOrbital` folder, normally `%APPDATA%/SpaceEngineers2/HaxOrbital`. Check for the two flight hooks, both speed requests, the server job order and the coast reports. See [live test notes](docs/live-orbits.md) for verification limits.

## Build and test

Use Windows, PowerShell 7, the .NET 9 SDK, Node.js 20 or newer, Steam Space Engineers 2 and its Mod SDK. This project targets game and SDK **4.1.1.97**. No sibling repository is required.

```powershell
./Build-Mod.ps1
./Test.ps1 -Plugin
./Start-Mod.ps1 -WithPlugin -CheckOnly
```

The SDK build stages a copy in `bin/build-<timestamp>/HaxOrbital` and prints its project path. It checks the compiled meshes, nine definitions per block and both caches. The local builder loads Keen's pipeline from the installed Editor. It stages the SDK templates listed in `tools/sdk-inputs.txt` outside the package. Use `-FullSdk` for a complete SDK scan or `-SdkRoot 'D:\SteamLibrary\steamapps\common\Space Engineers 2 - Mod SDK'` for a separate installation. Review `build.log` for material, mesh, triangle and level-of-detail warnings.

Run `./Test.ps1` for the offline checks. The optional `-Plugin` switch builds the local instrument plugin, tests its embedded models and checks references against the game. Supply `-Game2Dir` to select an installed Game2 directory. Add `-Blender` for the rig tests with Blender 5 on PATH.

## Local gameplay test

Close the game first. Run `./Start-Mod.ps1` for the latest local content build, or `./Start-Mod.ps1 -WithPlugin` to include the prototype. The check-only command above checks local files without launching. Use a disposable creative world. Search the build menu for **Hax** and verify placement, collision, rotation and reload before relying on a block. In-game loading of this separate package is unverified.

### Full-screen orbital map

Open **Map → Orbital**. Drag to rotate, right-drag to pan and scroll to zoom from **Nearby** through **Orbit** to **System**. **5 km** frames local traffic. **System** fits tracked planets and visible saved locations. Planets outside the current view have edge markers.

**Nearby** fits the nearest contacts. Click a count bubble or scroll up over it to frame its members. Each gets a separate marker. A fine line connects an offset marker to its actual position when several objects overlap. Click a marker or its list row to select it. Zoom back out to group contacts again. **Solo** hides other nearby traffic during close inspection. **Track ship** returns to your position. Toggle **References**, **Drops** and **Labels** to adjust guides, lines to the plane and marker names.

| Layer | Visibility |
| --- | --- |
| Ships, bases and asteroids | Loaded objects within 5 km, plus those estimated to span at least one pixel beyond that. Planet spheres block the sight line. |
| Suits & cargo | Loaded, unseated characters and floating objects meeting the same apparent size test. The estimate uses the game camera and bounding boxes. It does not test local terrain or walls. |
| Signals | Working antenna markers within the game's broadcast range. Live tracking ends when reception stops. |
| GPS | Saved locations, including nested groups, plus game markers flagged for the map. |

**Vectors** shows your world velocity in amber. Arrow length is bounded for readability. A dot means motion toward the camera and a cross means motion away. Other arrows show displacement over the selected 1, 5, 10 or 30 seconds. **Relative velocity** subtracts your motion from those arrows.

Choose **Orbit** to fit the primary and keep your target. **My orbit** toggles the green prediction and its events. **Target orbit** toggles the violet prediction for a selected moving contact. Target predictions assume an inverse-square coast even when the target has no orbital gravity. A dashed line to the reference plane is a height guide. Hide it with **Drops**.

**My arrow** cycles through 0.5×, 1×, 1.5× and 2×. The arrow shortens as it points toward or away from you. A dot means toward you and a cross means away.
Click **Focus me** or your amber marker to center on yourself at the current zoom. Drag to rotate around that point. **Velocity lock** looks along your velocity with cockpit or suit up projected to the top. A selected target supplies the travel direction while you keep your own up reference. At rest the view uses the subject's forward axis when available. Drag to unlock.

**Left Alt+M** opens standalone navigation. The screen captures flight controls. **Reset** restores the initial view. Press **Esc**, **Enter**, **Left Alt+M** or select **Exit** to return to flight.

The map samples the piloted grid up to five times per second. When the game supplies usable gravity and velocity, it predicts a coast around the dominant body, with markers for periapsis, apoapsis, plane crossings and surface contact when applicable. Changes to measured velocity update the prediction. The forecast assumes inverse-square gravity and a spherical terrain envelope. It does not simulate future thrust or drag. With no tracked planet, the Nearby view continues to show loaded contacts.

### Flight director and cockpit screens

Enable **Map → Orbital → Flight director** or press **Left Alt+H** in flight. Close the map and pilot the ship. The flight director follows your camera and leaves flight controls active. **BACK** means a direction lies behind the camera. Center your cockpit view before aligning the ship.

| Cue | Direction |
| --- | --- |
| PRO / RET | Along your velocity / against it |
| N+ / N- | Orbit normal / antinormal |
| R+ / R- | Away from the planet / toward it |

At rest only the radial pair is defined. A purely radial flight has no orbital plane. Pe and Ap give periapsis and apoapsis heights above the planet's maximum hill radius. Times count down to the next event. To raise Ap, burn prograde near Pe and watch Ap increase. Use a retrograde burn there to lower it. Forecasts update during the burn assuming you release thrust at the current instant.

On a standalone LCD or a cockpit custom display on the piloted grid, select **Text and image**, remove any images, and enter one tag as the entire text. Set the font size and colors to suit the screen. Each surface has its own selection.

| Text | Live page |
| --- | --- |
| `[HaxOrbit]` | Altitude, speed, Pe and Ap with times, radial speed and circular speed |
| `[HaxOrbit:Nav]` | Cockpit-relative yaw and pitch in degrees for each defined direction. Positive yaw is right and positive pitch is up. |
| `[HaxOrbit:Path]` | Orbital plane with the planet in blue, current position in amber and predicted coast in green |

LCDs update locally while you pilot the grid near a tracked planet. The stored tag stays intact. Replace it to stop the display. The HUD can stay off. Use a test save until the screen layouts and performance have been verified in game.

Aim at a table or projector within 12 m and press **Left Alt+T** for the independent hologram. Hold **Left Alt** and press **N** for projector labels, **V** for scope, **Q** for line weight, or **Z** to cycle projection width.

**Left Alt+F** cycles the inspection models. Keep Left Alt held and press **Ctrl+P** to pin a preview, **Ctrl+O** to toggle playback or **Ctrl+X** to clear it. The preview has no collision. Game shortcuts can also respond to these keys.

## Editing

Edit the Blender sources under `models/blocks`. Run the following commands from the repository root to regenerate the SDK geometry and the inspection models.

```powershell
blender -b --factory-startup --python-exit-code 1 --python ./models/export.py
blender -b --factory-startup --python-exit-code 1 --python ./models/inspection.py
```

Keep project and asset IDs stable. Commit the source assets and their metadata together. Generated SDK references, packages and plugin binaries are ignored. The bundled prototype helper code is covered by [Keen's license](licenses/Keen-prototype.txt).

## Source distribution

This is a development build for Windows. Use a copy of your world. The SDK project supplies the block content. The companion plugin supplies the live behavior. The [contributor guide](CONTRIBUTING.md) explains how to build and test with a local Pulsar source folder. PluginHub and Workshop publication are separate steps.

Original Hax work is available under the [MIT license](LICENSE). Retain the [Keen prototype notice](licenses/Keen-prototype.txt) for the bundled helpers. External dependencies, the game, the SDK and assets referenced from the game keep their own terms.
