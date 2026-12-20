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

**Before you run it** — A plugin runs code with access to your computer. Only use a build you trust. The Workshop download contains no plugin DLL. These controls apply to the separate local test build.

If you have the source checkout, follow the build steps in the mod README. Close SE2 and launch with `./Start-Mod.ps1 -WithPlugin` from the mod folder in PowerShell 7. Use the local project in a separate test world with the equivalent Workshop copy disabled.

1. Open **Map → Orbital → Nearby**. Drag to rotate, right-drag to pan and scroll to zoom. The standalone view opens with **Left Alt+M** and captures flight controls. Exit with **Esc**.
2. Select a marker to focus on a ship, base or asteroid. Toggle **Solo**, **Drops** and **Vectors**. Choose relative velocity to subtract your own motion.
3. Aim at a projector or table within 12 m and press **Left Alt+T**. Hold Left Alt and use **N** for labels, **V** for scope, **Q** for line weight or **Z** for width.

## Limits and troubleshooting

Nearby shows loaded objects within 5 km. The coast prediction excludes future thrust and drag. The plugin leaves gravity, speed limits and asteroid movement unchanged. Automatic interception remains an offline experiment.

- **Missing block** — Check the world’s active mods, restart SE2 after the download, then search for **Hax System Projector**.
- **Block visible, extra controls missing** — Check how you launched SE2 and whether the plugin was built for your game version. A normal Workshop launch supplies the content alone.
- **Reporting an issue** — Include the game build, mod version or update date, whether you used the plugin, the steps you took and what happened. Remove identifying details from screenshots and logs.

## Update or remove

Keep a separate backup before changing mods. Turn off the projection. Remove the custom blocks on a copy of your save while the content is still enabled. Save, exit and reopen that copy with the mod disabled. Check the grid before unsubscribing. To disable the local plugin, quit the game and start normally through Steam without the plugin launch option.
