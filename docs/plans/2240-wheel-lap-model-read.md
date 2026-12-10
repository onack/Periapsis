# Plan 2240: the wheel-data lap reads the models ahead, in parallel

**Status:** branch `2240-wheel-lap-model-read` (from `origin/main` dc4c0e67), committed, not pushed.

## Problem

Plan 2238 measured a modded resume's wheel-data lap (`session create`, lap `wheel data`, `WheelPartData.BuildByPartName`) at 3.6 to 5.3 s. The lap calls
`NativeModuleProvider.ColliderWheelOf` for each of the 1,485 part definitions of the modded copy. For each part that is a candidate (no stock
`ModuleWheelBase`, and a module the DLLs supply) it asks the loader per module name (`SuppliesModule`) and reads the part's `.mu` models
(`ModelRoots`, then `WheelColliderSpec.TryFind`). Almost every definition is a candidate (1,466 of 1,485 on the `ksp-modtest-copy` set), so the lap
was one model read after another, plus a loader query per module name, per part, each opening the install folder scope.

## Measured (harness boot-load, same command as plan 2238)

Command: `-harness boot -boot-load editor-harness-game/persistent` with `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_FRAME_PROF=1`,
`PERIAPSIS_HITCH_MS=50`, `--audio-driver Dummy --max-fps 30`, temp `-saves` (a copy of the 2238 run's `saves`), temp `-game-settings`, `-content-settings`
a file that does not exist, `-pick-install C:/tmp/ksp-modtest-copy` (the shared read-only copy). Runs in `C:/tmp/w2240-runs/`. Times in ms, as logged.

| Run | State | wheel data | candidate test | models read | session task | EnterHub | install call |
|---|---|---|---|---|---|---|---|
| base-r1 | origin/main dc4c0e67 | 4,728 | | | 21,606 | 5,710 | 16,861 |
| base-r2 | origin/main | 4,990 | | | 19,248 | 9,121 | 25,212 |
| base-r3 | origin/main | 5,148 | | | 21,014 | 10,219 | 22,977 |
| mid-1 | parallel read only (no memo, no scope) | 1,839 | not logged | not logged | 16,302 | 8,636 | 25,223 |
| mid-2 | as mid-1, with the info line | 3,340 | 2,146 | 1,166 | 18,361 | 10,006 | 35,697 |
| new-r3 | final | 1,574 | 32 | 1,517 | 17,446 | 8,642 | 28,908 |
| new-r4 | final | 1,563 | 23 | 1,519 | 15,864 | 8,923 | 23,801 |
| new-r5 | final | 1,092 | 60 | 996 | 14,630 | 8,814 | 42,633 |

The info line (`[modhost-native] wheel models: ...`) needs `PERIAPSIS_MOD_LOG=info`, so the `new-*` runs were made with it; the baseline runs had no
such line (the timing is the same kind of log line, and the info line adds one log write).

Mid-2 showed the candidate test was the larger cost once the model reads were parallel (2.1 s, one loader query per module name per part). The final
version asks each module name once per pass, under one install folder scope, and takes 23 to 32 ms.

## Change

- `modhost/Runtime/NativeModuleProvider.cs`:
  - `ColliderWheelOf` is split: `IsColliderWheelCandidate` (the stock-wheel test and the loader query) and `ColliderWheelFromModel` (the model read,
    which touches no loader state). Its answers are unchanged.
  - `PrewarmColliderWheels(definitions)`: the candidate test runs in order, under one `InstallFolderScope`, with one loader query per distinct
    module name in the pass (`supplied` memo; the loader's answer does not change while it is loaded). The candidates' models are then read with
    `Parallel.For`, and each result is kept per definition in the same `ConditionalWeakTable` that `ColliderWheelOf` uses. A definition already answered
    is skipped. It logs one info line: definitions, candidates, candidate-test ms, model-read ms, parts with a collider.
  - The constructor sets `WheelPartData.ColliderWheelPrewarm = PrewarmColliderWheels`, next to `ColliderWheelSource`.
- `data/Parts/WheelPartData.cs`: `ColliderWheelPrewarm` hook (null by default), called by `BuildByPartName` before the parts are parsed. The sim does not
  know the mod layer; the hook is the same pattern as `ColliderWheelSource`.
- Thread safety of the parallel read: `ModelRoots` reads the part definition (not written), `ModelExtractCache.ExtractFile` is thread-safe (a
  `ConcurrentDictionary` of `Lazy`, or a direct read outside a session build), `NativePartHost.RootUrls`/`RootExtracts`/`MeshRoots` are
  `ConditionalWeakTable`s, `WheelColliderSpec.TryFind`/`Build` are pure. The only shared side effect is a `Log` line on a file that fails to read.

## Results are identical

Test `Prewarmed_wheel_specs_equal_the_sequential_ones` (`modhost/Tests/WheelColliderPrewarmTests.cs`, `[ModCorpusFact]`, Install tier): the wheel
data of the Firespitter set's parts, built once one part at a time (no prewarm hook) and once through `BuildByPartName` with the read-ahead. The keys
must be the same, and for each part the sim's fields (name, radius, travel, spring, damper, rated load, motor, brakes, kind, collider name, the
suspension axis, spin) must be equal exactly. The test also requires at least one wheel, so it does not pass on an empty result. The Firespitter
gear (`FSbiplaneGear`, plan 1799) is in that set.

## Verification

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- `dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj` filter `WheelColliderPrewarm|FirespitterWheelFromDll`: 2 passed (with
  `PERIAPSIS_MOD_CORPUS=C:/tmp/ksp-modtest-copy`).
- Quick tier and the warnings count of the test project: see the task doc.

## What is left

- The model read itself is about 1.5 s on this machine (1,466 `.mu` files, parsed in full to find 8 colliders). A cheaper test for "has a
  WheelCollider" would need the `.mu` tag table without the object tree; not done, and not needed for the lap now.
- `EnterHub` (8 to 10 s in these runs, one frame) and the install call (16 to 35 s, a harness overlay copy) are not changed here.
