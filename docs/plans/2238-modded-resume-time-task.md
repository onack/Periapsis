# Plan 2238 task: modded resume time

Companion to `2238-modded-resume-time.md`. Done in this branch; the measurements and the outcome are in the plan.

## Steps taken

1. Branch `2238-modded-resume-time` from `origin/main` in worktree `C:/tmp/w2238-resume` (copied `godot/.nuget-local`, `core.hooksPath` set).
2. Measured the harness boot-load of `editor-harness-game/persistent` with timing lines (`PERIAPSIS_FRAME_PROF=1`, `PERIAPSIS_HITCH_MS=50`, log file per run). Runs and their folders are under `C:/tmp/w2238-runs/` (not in the repo).
3. Found the largest laps: the planet-pack elevation read (about 10 s), the wheel-data lap (3.7 to 6.4 s, per-part model read), `EnterHub` (6.5 to 11 s, main thread), and the harness install overlay (21 to 50 s, harness only).
4. Changes kept:
   - `data/Scene/BlockDecoders.cs`: BC7 row-parallel decode (identical output, test `BC7_ParallelRows_MatchSequential`).
   - `modhost/Runtime/NativeModuleProvider.cs` and `godot/Scripts/Boot.cs`: loader warm-up started on a worker after the install call, overlapping the elevation wait.
5. Tried and reverted: a memo on `NativeModuleProvider.SuppliesModule` (no measured effect, wheel lap 5.3 s with it).
6. Removed all temporary `[t2238]` timing lines before the commit (`git diff origin/main` shows only the plan's files).

## Checks

- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- `dotnet test tests/Periapsis.Data.Tests --filter BC7`: 4 passed.
- Quick tier: Data 1,406 passed, ModHost.Native 682 passed (8 skipped), Sim as recorded in the plan's Verification section.

## Not done

See "What is left" in the plan.
