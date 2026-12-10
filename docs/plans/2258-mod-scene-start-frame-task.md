# Plan 2258 task: the modded space-centre scene start

Companion to `2258-mod-scene-start-frame.md`. Done on branch `2258-mod-scene-start-frame` in worktree `C:/tmp/w2258-hub`; the baseline is a detached `origin/main` worktree `C:/tmp/w2258-base` with the same timing patch (deleted after the measurement).

## Steps taken

1. Read `StartScene` (`NativeModuleProvider.cs`) and `StartAddons` (`NativeModLoader.cs`). The hub calls `EnterScene` with `tick: true`, so the frame includes the addons' Awake and `world.Tick`'s Start and Update.
2. Temporary `[t2258]` laps per phase, per addon Awake over 5 ms, the mods' scopes from `PERIAPSIS_MOD_LAPS` around the tick, and process-wide JIT and GC counters per lap. Same laps in the baseline and the branch.
3. Added a temporary EventListener on `MethodJittingStarted` (main OS thread only) to count what the tick compiled, by namespace.
4. Found: the tick's cost is the mods' Start (FerramAerospaceResearch, KerbalEngineer), about 1,500 main-thread JIT compiles, and one gen2 GC pause of 0.5 to 0.9 s. No single heavy method.
5. Built `modhost/Runtime/ModMethodWarmUp.cs`: `PrepareMethod` over every method of the loaded mod assemblies on a background thread, started from `LoadedLoader` once the assemblies are loaded; stopped from `Boot.Hub.cs` beside `JitWarmup.Stop()`.
6. Removed all temporary code (the laps, the listener, the addon timing) before the commit: `git checkout origin/main -- modhost/Runtime/NativeModLoader.cs modhost/Runtime/NativeModuleProvider.cs`, then the one warm-up call added by hand.
7. `known-bugs.md`: the `EnterHub` clause now states the remaining scene start, its GC and its main-thread JIT, and drops the 2253 numbers.

## Runs (modded boot load, `C:/tmp/ksp-modtest-copy`, one launch at a time, temp saves seeded from the 2253 `hub-d` saves, game settings copied from it)

- Baseline: `base-1` 3,854 ms (no JIT counters), `base-2` 3,356, `base-3` 3,840 (unfiltered namespace listener: 1,809 methods process-wide in the tick), `base-4` 5,371 (1,521 main-thread methods), `base-5` 7,129 (1,511 main-thread methods).
- Branch: `hub-1` 3,248 ms (no main-thread counter yet), `hub-2` 2,869 (644 main-thread methods), `hub-3` 3,805 (727 main-thread methods).
- The warm-up's own time: 20.5, 23.3 and 25.7 s on its thread (73,307 methods in each branch run).
- Runs that were measured for the JIT split used the listener build (same code as the final except the removed laps); `hub-1` was the first warm-up build.

## Checks

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: see the hand-back.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): see the hand-back.
- No wall-clock assertions added to any test.
