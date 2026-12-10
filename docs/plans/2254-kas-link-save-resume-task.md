# 2254 task: a KAS link comes back when a save is resumed

Companion to `2254-kas-link-save-resume.md` (read it for the measurements and the open 2.0 m case).

## Steps (done)

1. Worktree `C:/tmp/w2254-kas` on branch `2254-kas-link-save-resume` from `origin/main`; `godot/.nuget-local` copied in.
2. Fix A: `sim/Presentation/DemoFreePlaySession.ExternalModules.cs`, the stand-ins of gone vessels are disposed before the creation loop (`DisposeGoneExternalHosts`).
3. Fix B: `modhost/Runtime/NativeModuleProvider.cs`, `NativePart.Dispose` removes its `_flightParts` entries.
4. Harness: `godot/Scripts/Harness/Flight/KasCableCheck.SaveResume.cs` (save and resume modes, `LogResumed`), hooks in `KasCableCheck.cs`, `SavesFolder` in `godot/Scripts/Boot.cs`.
5. Tests: `modhost/Tests/KasFromDllTests.Resume.cs`: `ResumeFlight` helper, six `Kas_tow_bar_is_restored_*` tests and the head-order test. Temporary diagnostics removed.
6. Measured the save and resume pairs for the tow bar at 1.2 and 2.0 m and the winch pair in orbit (table in the plan).
7. `docs/plans/known-bugs.md`: the KAS entry's solved sentence deleted; the open 2.0 m case written in its place.

## Checks

- Godot head: `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 errors, 0 warnings.
- Modhost test project builds: 0 errors.
- Quick tier: `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` (result in the report).

## Not in this task

- The `Cannot create joint` at the 2.0 m tow bar (open, plan 2254 "Open").
- Sim neighbour physics in orbit (plan 2245).
- Saves written before the flight id was kept: no such save in the workshop.
