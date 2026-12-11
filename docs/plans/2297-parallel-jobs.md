# Plan 2297: an IJobParallelFor's indices run on worker threads

**Status:** branch `2297-parallel-jobs` (from `origin/main` 0cf5be56). Shipped as a product change. The owner's decision (orchestrator, 2026-12-11)
follows plan 2295: Unity runs an `IJobParallelFor`'s indices on worker threads, so the stand-in does too.

**Fixes:** the known-bugs cold-start entry's planetary-start bullet (the serial job run and its owner decision). Open there: the two stub
pixel loops (`Texture2D.GetPixels32`, `Texture2D.Materialise`).

## Question

Plan 2295 found that the planetary system's start (`Kopernicus.Injector.Awake`, about 20 s) is the biome-map job's `Execute(index)` run once per
index on the main thread, because `IJobParallelForExtensions.Schedule` in `modhost/Stubs/UnityEngine.CoreModule/AeroGeometry.cs` called every
index in turn. Its one experiment (not shipped then) ran the indices on `Parallel.For` and cut the step from 19.6 s to 6.7 s with the same warning
and mod-emit counts. This plan ships that, with tests, a serial fallback, and three alternating runs against a baseline.

## Change

- `modhost/Stubs/UnityEngine.CoreModule/Jobs.cs`: `Unity.Jobs.JobParallelRun.Run<T>(jobData, arrayLength, innerloopBatchCount)`.
  - The job struct is one copy, made when it is scheduled (the parameter); every worker calls `Execute` on that one copy, so a field the job writes
    is shared, as in the engine.
  - `innerloopBatchCount > 1`: a worker takes that many consecutive indices at a time (`Parallel.For` over the batches); otherwise one index per
    iteration of `Parallel.For`.
  - The call returns when every index has run, so the `JobHandle` returned is still complete and `Complete()` still returns at once. This is the
    same blocking behaviour as before, but the wall clock of the block is the parallel one.
  - A job exception is rethrown as the job threw it (`ExceptionDispatchInfo` on the first inner exception of the `AggregateException`), because mods
    catch by type.
  - `PERIAPSIS_JOBS_SERIAL=1` runs the indices in turn on the calling thread (diagnosis; the behaviour before this plan). Read at each schedule.
- `modhost/Stubs/UnityEngine.CoreModule/AeroGeometry.cs`: `IJobParallelForExtensions.Schedule` calls `JobParallelRun.Run`.
- Thread safety of the `NativeArray` stand-in (`Jobs.cs`): reads and writes of a managed-backed array go to the shared `T[]` (distinct indices are
  distinct elements, and a byte or int write does not tear a neighbour); a pointer-backed array writes the caller's memory the same way. No lazy
  state is shared on those paths. The one shared lazy state found is `PinnedArrays.Address` (a `ConditionalWeakTable` filled on first use, called
  for the buffer pointer from any worker): it now runs under a lock, so one array is pinned once.

## Not changed, and why

- `IJobParallelForExtensions.Run` (`KopernicusGenericEngineMembers.cs`) is an empty stub with a different shape (one argument, no batch count), not
  the `Schedule` loop; it does nothing today and is left as it was. Real Unity runs `Run` on the calling thread, so if a mod needs it, it is a
  serial loop of its own, not this change.
- `IJobExtensions.Schedule` (one `IJob`) and `IJobParallelForTransformExtensions.Schedule` (transform jobs) still run on the calling thread. Transform
  access touches the scene's transforms, which the stand-in does not make thread-safe; the owner's question was the indexed job.
- The two stub pixel loops (`Texture2D.GetPixels32`, `Materialise`, about 6 s of the step together) are still serial.

## Tests

`modhost/Tests/JobParallelForTests.cs` (collection `NativeWorld`; each test that sets `PERIAPSIS_JOBS_SERIAL` restores it in `finally`):

- the parallel result equals the serial one on a job that writes index-derived values (lengths 1, 7, 10000; batch 0, 1, 64, 4096);
- every index runs exactly once, parallel and serial, with and without a batch;
- the serial fallback runs every index on the calling thread;
- only `"1"` selects the serial run;
- a job exception reaches the caller with its own type, parallel and serial;
- an empty job runs nothing and its handle is complete.

`dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj --filter "JobParallelForTests|UnityCollectionsStandInTests"`: 24 passed.

## Checks

- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines. Data 1,067; ModHost.Native 723 passed, 9 skipped
  (709 before this plan plus the 14 new cases); Sim 5,484. None failed.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors (branch and baseline).

## Measurements

`-harness loading -loading-menu-wait 10`, `--audio-driver Dummy`, no frame cap, `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_MENU_SCENE=on`,
`PERIAPSIS_QUALITY=0`, `PERIAPSIS_MOD_START_UNITS=1`, the 59-folder set of plan 2274 (`C:\tmp\2274-mods59.txt`), mods from the private copy
`C:\tmp\2297-modcopy` (byte-identical to `C:\tmp\ksp-modtest-copy`, 9,960,381,339 bytes). Fresh `-saves` and settings per run. Runs alternated,
baseline (`origin/main`, worktree `C:\tmp\w2297-base`) first.

| Run | Build | Planetary unit (ms) | Load ready (ms) | Warnings | Mod-emit events | Harness |
|---|---|---|---|---|---|---|
| B1 | baseline | 13,729 | 63,301 | 26 | 15 | passed |
| X1 | branch | 6,310 | 55,429 | 26 | 15 | passed |
| B2 | baseline | 14,439 | 66,786 | 26 | 15 | passed |
| X2 | branch | 6,634 | 53,103 | 26 | 15 | passed |
| B3 | baseline | 13,866 | 61,454 | 26 | 15 | passed |
| X3 | branch | 7,051 | 55,085 | 26 | 15 | passed |

Means: planetary unit 14,011 ms baseline, 6,665 ms branch (about 52 % less); load ready 63,847 ms baseline, 54,539 ms branch (about 15 % less,
the rest of the load is not the job). Warnings match in every run (26). Mod-emit events match (15 per run: the emit lines counted by the
`NativeModuleProvider.Emit` event line; in B2 the stack's `at:` trace line is missing, the event count is the same). The baseline's step is
13.7 to 14.4 s here against 19.6 s in plan 2295's run: the machine's load differs between sessions, so the comparison is within this table only.

`-harness scansat-flight` on the branch (the SCANsat check, which reads the biome maps): exit 0, 100 km orbit, the scan started through SCANsat's
`startScan`, the altimetry map built (`SCANdata` built, altimetry coverage non-zero along the equator), the pictures
`scansat-flight-map.png` and `scansat-flight-engineer.png` written. Run folder `C:\tmp\2297-runs\SS`. No `kopernicus` scenario exists; SCANsat is the
biome-map reader that was checked.

## Open

- The two stub pixel loops (above).
- A cold start is still about 53 to 67 s in these runs, most of it outside this step.
