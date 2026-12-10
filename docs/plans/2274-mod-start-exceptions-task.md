# Plan 2274 task: the mod start's exceptions

Companion to `2274-mod-start-exceptions.md`. Measurements and the decisions are in the plan.

## Steps taken

1. Worktree `C:/tmp/w2274-exc` (branch `2274-mod-start-exceptions` from `origin/main` bf11ed47), `godot/.nuget-local` copied in, `core.hooksPath` set.
2. Read plan 2261 (its exception list and the `ExternalGui` note), the modhost README (the native host's start-up, the stand-ins) and the install and
   load path (`NativeModuleProvider.InstallIfEnabled`, `Boot.cs` load steps, `Hud._Ready`).
3. Baseline build (origin/main code): godot head, 0 warnings.
4. Private install copy `C:/tmp/2274-modcopy` (robocopy of the shared read-only copy, 9.4 GB). Mod list: `C:/tmp/2274-mods59.txt`.
5. Run r0 (58 folders plus `ModuleManager.4.2.3.dll`): the loader refused the resume with a mod-set dialog (exit 1). Not used for counts.
6. Run r1 (59 folders, baseline binary): ZipStorer TypeInitializationException (3), FAR save NRE, and the load failure: `ObjectDisposedException` in
   `Hud._Ready` at the mod-panel `AddChild`, then the `Boot.cs:1091` NRE.
7. Traced the failure to `ModFlightPanels.All` (a `Lazy` list of the Readouts head's boxes, children of the first flight's HUD).
8. Added `modhost/Runtime/NativeHostStartup.cs` (code-pages provider, once) and its calls in `InstallIfEnabled` and the provider constructor; test
   `modhost/Tests/NativeHostStartupTests.cs`.
9. Fixed the stale panel path: `godot-modapi/Mods/ModFlightPanels.cs` (rebuild when a control is freed), `mods/Readouts/Head/ReadoutsHead.cs` (new
   boxes for freed ones), `godot/Scripts/Hud.cs` (a try per mod panel, logged), `godot/Scripts/Boot.cs` (the layer's null guard, logged).
10. Godot build after the fixes (`--no-incremental`): 0 warnings, 0 errors (one build error fixed on the way: the box is not a `GodotObject`, its `Control` is).
11. Run r2 (after): exit 0, the resumed flight built, no ZipStorer, no load failure. Counts in the plan.
12. Known-bugs: the ZipStorer clause removed from the P2 cold-start entry; a P2 entry for FAR's save and destroy NREs (open); a P3 entry for Kopernicus's
    `No main menu object!` (open).

## Checks

- Godot build: `dotnet build godot/Periapsis.Godot.csproj --no-incremental`, 0 warnings, 0 errors.
- Targeted: `dotnet test modhost/Tests --filter NativeHostStartupTests`, 2 passed.
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines, 0 failed: Data 1,064 passed, ModHost.Native 692 passed
  (9 skipped; plan 2261 had 690, the two new tests), Sim 5,471 passed.
- Harness: r1 (before) and r2 (after) with the 59-folder set.

## Not done

- FAR's `MainThread` instance: which addon makes it, and whether it starts in the save's flow.
- The exposure renderer's NRE at a craft's destroy.
- Kopernicus's `No main menu object!`: a stand-in gap, not checked for effect.
- The `-mods` `.dll` entry (r0).
- The `readouts` harness scenario was not run.
