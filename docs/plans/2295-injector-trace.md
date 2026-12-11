# Plan 2295: where the planetary system's start goes (CPU trace; no product change)

**Status:** branch `2295-injector-trace` (from `origin/main` 5b1d0fb3). Measured and attributed; **no product change is shipped**. The
cause is in our `IJobParallelFor` stand-in, and the fix that would shorten the step (running the job's indices in parallel) changes the thread
every mod's job runs on. That is an owner decision, so it is written down here, not made. Not pushed.

**Fixes:** none. The known-bugs entry "A modded cold start" keeps the planetary-start bullet, now with its cause located.

## Question

Plan 2292 found the `Starting the planetary system` unit is `Kopernicus.Injector.Awake`, 26 to 33 s, and that 22 to 25 s of it was not inside
any stand-in it probed. Asked: where do those seconds go, measured with a CPU sampler; if one of our stand-ins is slow, fix it and measure; if
the time is in the mod's own logic, say so and stop.

## Answer: the seconds are the biome-map job, run serially on the main thread

Method: `dotnet-trace` 10.0.750501 (installed to `C:\tmp\2295-tools`), `--providers Microsoft-DotNETCore-SampleProfiler:0x0:5,Microsoft-Windows-DotNETRuntime:0x10:5`
(the `cpu-sampling` profile is not accepted by `collect` on this host), attached to the Godot engine process during a modded `-harness loading`.
Converted to speedscope (`dotnet-trace convert --format speedscope`; a "potentially broken trace" warning, but the main thread's events are
complete), then the main thread's `Kopernicus.Injector.Awake` window was split into exclusive and inclusive time per frame (two small PowerShell
scripts in the session scratchpad, not committed). The window is 29,052 ms on the traced run.

Inclusive time inside `Kopernicus.Injector.Awake` (ms, traced run):

| Frame | Inclusive |
|---|---|
| `Injector.Awake` | 29,052 |
| `PropertiesLoader.PostApply` (biome map set-up) | 25,710 |
| `PropertiesLoader.ParseBiomeMapAndBiomeDefinitions` | 25,700 |
| `KopernicusCBAttributeMapSO.CreateMap` | 25,679 |
| `KopernicusCBAttributeMapSO+ConvertFromTextureJob.Execute(int)` | 22,660 |
| `UnityEngine.Texture2D.GetPixels32` (our stub copy) | 3,008 |
| `UnityEngine.Texture2D.Materialise` (our stub, `UnityEngine.CoreModule/Rendering.cs:123`) | 2,901 |
| `ConfigParser.Parser.LoadCollectionMemberFromConfigurationNode` | 2,136 |
| `ConfigParser.Parser.ProcessValue` | 1,890 |
| `Periapsis.Data.Bundles.UnityFsContainer.Lz4` | 1,341 |

Inside `ConvertFromTextureJob.Execute` (22,660 ms):

| Callee | ms | Owner |
|---|---|---|
| CPU time with no managed callee (the loop body itself, incl. inlined code) | 12,250 | mod (Kopernicus) |
| `NativeArray<RGBA32>.get_Length` | 3,640 | our stand-in (`modhost/Stubs/UnityEngine.CoreModule/Jobs.cs`) |
| `NativeArray<RGBA32>.get_Item` | 2,237 | our stand-in |
| `NativeArray<byte>.set_Item` | 1,477 | our stand-in |
| `RGBA32.op_Inequality` | 1,360 | mod |
| `NativeArray<Color32>.get_Item` | 1,262 | our stand-in |
| `RGBA32.op_Implicit` | 434 | mod |

What this says. The job's `Execute(index)` runs once per index on the main thread because `IJobParallelForExtensions.Schedule`
(`modhost/Stubs/UnityEngine.CoreModule/AeroGeometry.cs`) is `for (i < arrayLength) jobData.Execute(i)`: "no job system here" (plan 1634). Unity
runs those indices on worker threads, and the job's contract is that they are independent, which Kopernicus's texel loop is (it writes distinct
output elements). So the serial loop is the stand-in's doing; the loop's own work is the mod's. The element accessors are ours but are a smaller
share (about 8.6 s of the 22.7 s, with the loop body 12.2 s).

This is what plan 2292 could not see: its probes covered `Texture2D` pixel calls, not the job's per-element loop.

## Stand-in experiments (one run each; the noise band is about 15 to 25 % on this machine, plan 2292)

Every run: `-harness loading -loading-menu-wait 10`, `--audio-driver Dummy`, `--log-file` in the run folder, fresh `-saves`,
`-content-settings`, `-game-settings`, `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_MENU_SCENE=on`, `PERIAPSIS_QUALITY=0`,
`PERIAPSIS_MOD_START_UNITS=1`, `-mods` = the 59-folder set of plan 2274 (`C:\tmp\2274-mods59.txt`), mods from the private copy
`C:\tmp\2295-modcopy`. No frame cap. One launch at a time.

| Run | Build | Planetary unit (ms) | Load total (s) | Log errors/warnings |
|---|---|---|---|---|
| t3 | `origin/main` + the CPU sampler attached (traced) | 30,841 | 257.6 | 26 warnings, 15 mod emits |
| B1 | `origin/main`, no env | 19,598 | 200.5 | 26 warnings, 16 mod emits |
| E1 | `origin/main` + `DOTNET_TC_CallCountingDelayMs=0` (tier-up delay off) | 21,787 | 202.0 | 26 warnings |
| T1 | branch: `NativeArray` accessors `[MethodImpl(AggressiveOptimization)]` | 20,904 | 193.5 | 26 warnings |
| X1 | branch experiment: `IJobParallelFor.Schedule` on `Parallel.For` (reverted) | **6,683** | 142.5 | 26 warnings, 16 mod emits (the same as B1) |

- The tier-up delay (E1) and the optimised accessors (T1) do not shorten the step beyond the noise: the accessor calls are not the cost.
- The parallel run (X1) is the only one outside the noise band: the step fell by 66 % against B1 (19.6 s) and the mod warnings and emits
  are the same as the baseline (16 emits, 26 warnings in both logs). One run each: this is evidence for the fix, not the three alternating
  runs a shipped fix needs.
- The brief named a 58-mod set from plan 2292's seed; that list is not in the repo any more, so the 59-folder set of plan 2274 was used
  (the known-bugs entry's "59-folder set").
- Two earlier launches are not timings. t1 attached the sampler to the wrong process at first (the owner's own Godot editor, pid 43428,
  matched by name): the sampler ran for a few seconds against that process and exited; the owner's process was not stopped or touched, but
  it was attached to. t1's own run was stopped. t2 had no mods (the set comes from the settings file unless `-mods` is given) and its
  scenario failed the bar check at 0.97; not used.

## Not done, and why

- **The parallel job run is not shipped.** It is the fix, and it is small (one `Parallel.For` in `AeroGeometry.cs`), but it changes what
  thread runs every `IJobParallelFor` in every mod (SystemHeat, Kopernicus, the 59-folder set's others). The results match in this run, but
  a mod whose `Execute` relied on running on the main thread would now race. Real Unity forbids engine calls in jobs, so most mods are
  safe; the owner should decide whether the stand-in keeps the main-thread rule for a list of known mods, or runs all of them in parallel.
  Needs its own plan with unit tests (indices run once each, exceptions propagate, the mod-set results unchanged) and three alternating runs.
- **Our per-pixel loops**: `Texture2D.Materialise` (2.9 s, `Rendering.cs:123`) and `Texture2D.GetPixels32` (3.0 s) are the same kind of
  serial loop; they are smaller, and the 3.0 s copy is the mod's own array read.
- **The loop body** (12.2 s with no managed callee) is Kopernicus's code; not ours to change.

## Verification

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental` on the branch: 0 warnings, 0 errors.
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines (ModHost.Native 709 passed, 9 skipped;
  Data 1,067; Sim 5,480; none failed).
- No product code changed on the branch, so no new unit test; the experiments were reverted before the commit.

## Open

- The owner decision on running `IJobParallelFor` indices in parallel (above). Expected effect: the planetary step from about 20 s to about
  7 s on this machine, one run.
- The two stub pixel loops (`Texture2D.Materialise`, `GetPixels32`), 6 s together.
- A cold start of the 59-folder set is still about 32 to 35 s, of which this step is the longest frame.
