# Plan 2240 task: the wheel-data lap reads the models ahead

Companion to `2240-wheel-lap-model-read.md`. Done in branch `2240-wheel-lap-model-read` (worktree `C:/tmp/w2240-wheel`, from `origin/main`).

## Steps taken

1. Worktree from `origin/main` (dc4c0e67), `godot/.nuget-local` copied in.
2. Baseline: three harness boot-load runs of origin/main (wheel data 4,728, 4,990, 5,148 ms). Runs in `C:/tmp/w2240-runs/base-r*`, not in the repo.
3. Found that `ColliderWheelOf` is a candidate test (one loader query per module name, per part) and then a model read; 1,466 of 1,485 definitions are candidates on the modded copy.
4. Changes:
   - `modhost/Runtime/NativeModuleProvider.cs`: `IsColliderWheelCandidate` and `ColliderWheelFromModel` split out of `ColliderWheelOf`; `PrewarmColliderWheels` (candidate test in order with one folder scope and a per-pass memo per module name, the model reads in `Parallel.For`, results in the same `ConditionalWeakTable`), info log line; constructor sets the hook.
   - `data/Parts/WheelPartData.cs`: `ColliderWheelPrewarm` hook, called by `BuildByPartName`.
   - `modhost/Tests/WheelColliderPrewarmTests.cs`: new, Install tier; prewarmed specs equal the one-part-at-a-time specs field for field.
   - `docs/plans/2240-wheel-lap-model-read.md` (plan with numbers), `docs/plans/known-bugs.md` (the 2238 sentence that said the lap was an open per-part model read is deleted).
5. Not kept: a first version that read the candidates in parallel but ran the candidate test per part (`mid-2`: the candidate test was 2.1 s), replaced by the per-pass memo (candidate test 23 to 60 ms).
6. Logs of the final runs were made with `PERIAPSIS_MOD_LOG=info` (the info line of the prewarm); the baseline runs had no such line.

## Checks

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- `dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj` with `PERIAPSIS_MOD_CORPUS=C:/tmp/ksp-modtest-copy`, filter `WheelColliderPrewarm|FirespitterWheelFromDll`: 2 passed.
- Quick tier and the solution build: see the report.
- Not run: the full install tier (it reads the whole mod set and is the orchestrator's); `FirespitterFromDll`/`TweakScaleFromDll` were started with the same filter and not finished within the run (the run was stopped; the two wheel tests were re-run on their own).
