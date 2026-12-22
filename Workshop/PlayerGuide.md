# HaxOrbital · System Projector

Build a chart table into the heart of your bridge.

**This item adds a static System Projector with a custom housing. Live contacts, the interactive map and hologram require the separate HaxOrbital plugin.**

## Install the block content

1. Subscribe to the Workshop item when available. Allow Steam to finish downloading it.
2. Enable HaxOrbital for a new single-player Creative world or a copy of an existing save. This preview targets Space Engineers 2 **4.1.1.97** on Windows. The other Hax mods are optional.
3. Open **G** and search for **Hax System Projector**. Place the table in a clear area of the bridge. Leave headroom above it if you plan to use the hologram.

- Set a recessed circular plotting surface into a navigation room or command deck.
- Use the stock table as the base for a dedicated briefing station.

## Use the companion plugin

Which ship is closing on you, and how far above the base is it? The companion map lets you isolate a nearby contact, rotate the scene and compare its motion with your own.

**Before you run it** — A plugin runs code with access to your computer. Only use a build you trust. The Workshop download contains no plugin DLL. Loading the companion plugin starts orbital gravity on free dynamic bodies, including unattended ships and engineers in free fall, and raises the speed limits. Parked ships can fall. Use a disposable single-player world.

If you have the source checkout, follow the build steps in the mod README. Close SE2 and launch with `./Start-Mod.ps1 -WithPlugin` from the mod folder in PowerShell 7. Use the local project in a separate test world with the equivalent Workshop copy disabled.

1. Open **Map → Orbital → Nearby**. Drag to rotate, right-drag to pan and scroll to zoom. The standalone view opens with **Left Alt+M** and captures flight controls. Exit with **Esc**.
2. Select a marker to focus on a ship, base or asteroid. Toggle **Solo**, **Drops** and **Vectors**. The amber arrow shows your world velocity. Rotate the map to see its projected length change. **My arrow** adjusts the scale. **Focus me** or your amber marker recenters the view. **Velocity lock** looks along your motion or the selected target’s motion. Your cockpit or suit provides the up axis. Drag to unlock. Relative velocity subtracts your motion from other contact arrows.
3. Choose **Orbit**. Toggle **My orbit** for your green prediction and **Target orbit** for the selected contact's violet prediction. Look at Pe and Ap to compare the low and high points before and after a burn.
4. Scroll out or choose **System** to fit the tracked planets. At closer scales, off-screen planets have edge indicators. Use **GPS** for saved locations and **Signals** for working transmitters in range.
5. Aim at a projector or table within 12 m and press **Left Alt+T**. Hold Left Alt and use **N** for labels, **V** for scope, **Q** for line weight or **Z** for width.

### Flying with instruments

Select **Flight director** in the orbital map and close the map. PRO and RET follow and oppose your velocity. N+ and N- point along the two normals to the orbital plane. R+ points away from the planet and R- toward it. Watch Pe and Ap while thrusting. **Flight data** shows the number of affected ships and compares stock and net gravity. Closing the panel leaves gravity active.

Choose a standalone LCD or an individual cockpit custom screen. In **Text and image**, clear images and enter just `[HaxOrbit]` for flight data, `[HaxOrbit:Nav]` for direction bearings or `[HaxOrbit:Path]` for a projected orbit. The display follows the grid you pilot. Replace the tag to stop it.

## Limits and troubleshooting

Nearby includes loaded ships, bases and asteroids within 5 km, plus visually detectable contacts. Visual detection estimates apparent size and checks planetary obstruction. It can miss local obstructions. Coast predictions exclude future thrust and drag. The standard plugin leaves gravity, speed limits and asteroid movement unchanged. Automatic interception remains an offline experiment.

- **Missing block** — Check the world’s active mods, restart SE2 after the download, then search for **Hax System Projector**.
- **Block visible, extra controls missing** — Check how you launched SE2 and whether the plugin was built for your game version. A normal Workshop launch supplies the content alone.
- **Reporting an issue** — Include the game build, mod version or update date, whether you used the plugin, the steps you took and what happened. Remove identifying details from screenshots and logs.

## Update or remove

Keep a separate backup before changing mods. Turn off the projection. Remove the custom blocks on a copy of your save while the content is still enabled. Save, exit and reopen that copy with the mod disabled. Check the grid before unsubscribing. To disable the local plugin, quit the game and start normally through Steam without the plugin launch option.
