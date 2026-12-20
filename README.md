# HaxOrbital

**Space Engineers 2 · Single-player preview** · [Contribute](CONTRIBUTING.md) · [Report a problem](https://github.com/haxwagon/SE2-HaxOrbital/issues) · [MIT license](LICENSE)

[Player guide](Workshop/PlayerGuide.md) · [Steam Workshop draft](Workshop/content-only.bbcode) · [Release checklist](Workshop/Checklist.md)

[Feature roadmap and in-game acceptance checks](ROADMAP.md)

The system projector uses a custom housing on a stock Table block. The optional plugin recognizes the projector and a standard table. Open [the 3D flight lab](orbital.html) locally to try the offline map, burns, tracking and interception.

[SDK project](Mod/HaxOrbital/HaxOrbital.vrgproj) · [Local design gallery](preview.html)

![System projector](models/Hax-Projector.png)

## What works

The [orbital solver](docs/orbits.md), asteroid simulation and intercept planning have offline tests. The [requirements](Orbital-Requirements.md) describe the target. The SDK block alone is static. The plugin visualizes flight data. It does not change gravity, speed limits, asteroids, saves or ship controls.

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

Open **Map → Orbital**. **Nearby** centers on you and fits the nearest ship, base and asteroid. The numbered list shows center distances for up to 12 loaded objects of each kind within 5 km. Rings mark ships, squares mark static grids and orange dots mark asteroids. Your piloted grid is the gold observer. On foot the camera is the observer. A beacon is optional for these local contacts. Objects outside the loaded scene disappear from this list.

Use **5 km** to frame the full search radius. Pan or zoom to keep the current scale as contacts move. Select **Nearby** to restore automatic framing.

Select a ship, base or asteroid by clicking its marker or list row. The view follows that object. Read its range, height relative to your XY plane, speed, closing or opening rate and relative XYZ velocity in the sidebar. **Track ship** returns to your position. A selected contact keeps a slot even when the list fills. Unloaded or out-of-range targets lose live tracking.

**Drops** connects each contact to the reference plane. **Vectors** shows motion arrows. Switch between **World velocity** and **Relative velocity** to subtract your own motion. The interval button cycles through 1, 5, 10 and 30 seconds. Arrow length shows displacement at constant velocity over that interval, projected onto the view. Rotate the map to see motion along your line of sight. Stationary objects and objects with unknown velocity have no arrow. The map samples successive positions for contacts without live velocity data.

**Solo** starts enabled. Selecting a target hides the other markers, labels and arrows on the plot. The contact list remains available for switching targets. Turn Solo off to see surrounding traffic without leaving your target. Toggle **Ships**, **Bases**, **Asteroids**, **GPS**, **Labels**, **References** and **Coast** independently. A check mark means the layer is on.

**References** toggles the projected XY plane, distance rings, scale, axes and drop line. The gold marker follows your position. **GPS** toggles up to 32 nearby markers with Show on Map enabled. Distant markers affect the System fit only. Green shows the predicted path when gravity and velocity data are available. Press **Left Alt+M** during play for standalone navigation. The screen takes mouse input and blocks flight controls while open. Drag to rotate, right-drag to pan, and scroll to zoom around the pointer. **Orbit** fits the nearby orbit. **System** includes other tracked planets. **Track ship** follows the current observer. **Labels** toggles marker names and predicted event times. **Reset** restores the initial view. Press **Esc**, **Enter**, **Left Alt+M** or select **Exit** to return to flight.

The map samples the piloted grid up to five times per second. When the game supplies usable gravity and velocity, it predicts a coast around the nearest planet, with markers for periapsis, apoapsis, plane crossings and surface contact when applicable. Changes to measured velocity update the prediction. The forecast assumes inverse-square gravity and a spherical terrain envelope. It does not simulate future thrust or drag. With no tracked planet, the Nearby view continues to show loaded contacts.

**Left Alt+H** toggles flight instruments. Aim at a table or projector within 12 m and press **Left Alt+T** for the independent hologram. Hold **Left Alt** and press **N** for projector labels, **V** for scope, **Q** for line weight, or **Z** to cycle projection width.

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
