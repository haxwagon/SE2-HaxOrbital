# Contributing to HaxOrbital

Start with the [player guide](Workshop/PlayerGuide.md) and [roadmap](ROADMAP.md). Use [Issues](https://github.com/haxwagon/SE2-HaxOrbital/issues) for bugs and proposals. For gameplay bugs, include the SE2 build, commit, how you launched the game, enabled plugins and the shortest reproduction you can find. Remove player names, local paths and server details from logs.

## Make a change

1. Fork the project, clone your fork and branch from `main`.
2. Install PowerShell 7, Node.js 20 or newer and the .NET 9 SDK. Run `./Test.ps1` from the repository root. These checks work without game binaries.
3. Edit the source in `native/`, `Plugin/` or `Mod/`. Add a test for behavior changes. Run `node tools/pulsar.cjs` to refresh the generated C# in `Pulsar/`. Include those changes in the same commit. Run `node tools/pulsar.cjs --check` to catch stale files.
4. For integration changes use `./Test.ps1 -Plugin` with SE2 installed. Build block changes with the SE2 Mod SDK using `./Build-Mod.ps1`. Test in a copy of a single-player world. Follow the relevant [checklist](Workshop/Checklist.md).
5. Open a pull request describing what changed and which checks you ran. Flag save compatibility concerns. Keep game files, build outputs, credentials and machine-specific settings out of the repository.

## Test a Pulsar source build

From a clean standalone clone run `node tools/pulsar.cjs --descriptor`. It writes `HaxOrbital.xml` at the root with the current commit and plugin ID. In Pulsar Modern add this folder and XML as a local source, choose Release and enable only HaxOrbital. Launch with source loading enabled. Disable any standalone copy of the same plugin.

Use the HaxOrbital content for the projector block. Use the block project and game arguments described in the README. Check the plugin log in `%APPDATA%\SpaceEngineers2\HaxOrbital`. The XML is a local test descriptor. A public PluginHub entry requires a separate submission.

## Rights

Submit only work you can share under the [MIT license](LICENSE). Preserve third-party notices. The [Keen prototype helpers](licenses/Keen-prototype.txt) carry their own MIT notice. The game, SDK, game assets referenced by ID and external dependencies retain their respective terms.
