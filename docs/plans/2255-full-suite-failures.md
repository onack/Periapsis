# 2255: five tests failing in the full suite on main

**Status:** diagnosed and fixed in code on branch `2255-full-suite-failures`, committed on the branch, not pushed. Verification is in the Outcome section.
**Fixes:** the five failures the full run on `origin/main` (11bf2274, with `PERIAPSIS_MOD_CORPUS=C:/tmp/ksp-modtest-copy`) reported.

## Goal

The full suite is green on the merged result again, and each of the five tests asserts what it was written to assert.

## Problem

| Test | Project | Failure in the full run |
|------|---------|-------------------------|
| `LandedHold096Tests.Corpus_rocket_warped_on_the_pad_with_assist_lifts_off_vertical("Kerbal 1")` | Sim | deterministic, also alone |
| `LargeCraft391Tests.FrameProfiler_records_scopes_and_laps_on_the_thread_that_enabled_it_and_nothing_when_off` | Sim | only in the full project |
| `StandInGetTypesTests.Every_loaded_mod_assembly_lists_its_types_without_a_type_load_exception` | ModHost | only in the full project (also in the pre-2218 baseline) |
| `PlanetPackTests.The_outer_planets_pack_asteroid_groups_spawn_around_their_bodies` | ModHost | only in the full project |
| `PlanetPackTests.A_craft_dropped_on_an_outer_moon_lands_on_its_terrain` | ModHost | only in the full project |

## Diagnosis

**`Kerbal 1` case (the fixture now passes the install root; the tip-over that remains is open, plan 2266, known-bugs P2).** The craft is the stock `Kerbal 1` (`Ships/VAB/Kerbal 1.craft`, identical in the reference install and the mod copy): a pod (`mk1pod_v2`), a parachute, a tank, a decoupler and an engine, 33 parts, no landing legs and no launch clamp. It has a command part and a crew, so plan 727 does not apply; an earlier reading that it lacked a command module was wrong. The case was added by plan 1489 (commit 7feecbdb, 2026-11-05). Findings:
- The session reads its part meshes, deployed hulls and panels from the install root it is given. `DemoFreePlaySession.Create` takes that root from the `PERIAPSIS_KSP_INSTALL` fallback (`InstallRootSetting`), and the test did not set it. With no root the pad seat was 0.24 m lower (craft at 8.72 m, the `Kerbal 1` alt in the trace), the craft was not supported on its footprint, and it toppled over during the first seconds (30 degrees by the first sample after two seconds of settling, 88 degrees later). With the root passed (`FlightSessionBootstrap` does the same for the game) the craft stands at 0.00 degrees (alt 8.96 m) for the whole trace. Run it with `PERIAPSIS_KSP_INSTALL` set to either reference install and it stands.
- No regression. The same trace with the reference install stands upright at 7feecbdb (plan 1489), at c33aa801 (plan 1618, the commit before plan 1672) and on current main. The earlier "pod loss" (5 vessels, 6 parts left) came from the default install lookup, which walked the workshop folder and found a modded sibling install before the reference one. `KspCorpus` now tries the reference `Kerbal Space Program` folder first, so no test reads the modded install by default.
- The warp gate that refused the craft earlier came from the same tip-over, not from the test's own bounce. With the craft at rest, pad warp is granted.

**`LargeCraft391` profiler test (the test's thread assumption).** The second half of the test checks that another thread's work is not recorded, using `Task.Run`. `Task.Run` queues the work to the thread pool, and the test thread (which called `FrameProfiler.Enable`) is itself a pool thread. When the pool is busy, the queued item runs on that same thread after the test yields, so `Mark()` on the "other" thread returns a timestamp: the full Sim run showed `Expected 0, Actual 363571025506`. Plan 2255 changes the worker to a dedicated `Thread`, joined. `FrameProfiler.Add` is also gated on the recording thread now: `LapSet.Flush` calls it from whichever session runs the frame (the static `DemoFreePlaySession.DebrisLaps`), so a session on a parallel test thread could write the profiler's shared dictionaries. That gate is hardening; it was not the failure seen.

**`StandInGetTypesTests` (process-wide scope).** The test scanned `AppDomain.CurrentDomain.GetAssemblies()` as well as its own loader's assemblies. The process holds assemblies other tests loaded (their own mod copies and stand-ins), and a type-load error in one of those (`Scale_Sanitizer: Access is denied: 'TweakScale.GUI...'`, `KSPSteamCtrlr: Could not load type 'Steamworks...'`) failed this test, which passes alone. The test now checks only its loader's assemblies, which is what its doc comment describes.

**`PlanetPackTests` (a stale process-wide static).** `NativeModuleProvider`'s constructor set `WheelPartData.ColliderWheelSource` and `WheelPartData.ColliderWheelPrewarm` to its own instance methods, and nothing restored them. Dozens of ModHost tests construct providers, so the static pointed at the last one constructed, and its `Log` callback was a finished test's `ITestOutputHelper`. The PlanetPack tests call `DemoFreePlaySession.Create`, which runs the prewarm, and it threw `There is no currently active test`. The head sets `ExternalModules.Provider` straight after it builds the provider (`NativeModuleProvider.cs`, the install path), so the product sees the same provider either way. The hooks now read the active provider (`ExternalModules.Provider`), and a test that clears the provider clears them too.

## Solution

- `tests/Periapsis.Sim.Tests/LandedHold096Tests.cs`: the warp test passes the install root to the session it builds (`DemoFreePlaySession.InstallRootForCreate`, set for the one `Create` call and restored after), so both the `"Kerbal X"` and `"Kerbal 1"` cases run on the real craft. The `"Kerbal 1"` case is kept.
- `tests/Periapsis.Data.Tests/KspCorpus.cs`: the install walk tries the reference `Kerbal Space Program` folder before its siblings.
- `tests/Periapsis.Sim.Tests/LargeCraft391Tests.cs`: the "other thread" check runs on a dedicated, joined `Thread` (not `Task.Run`); the test is no longer `async`.
- `sim/Diagnostics/FrameProfiler.cs`: `Add` returns unless profiling is on and the call is on the thread that enabled it, the same rule as `Begin`, `Mark` and `Lap`.
- `modhost/Runtime/NativeModuleProvider.cs`: the two wheel hooks dispatch to `ExternalModules.Provider` at call time instead of to the constructed instance.
- `modhost/Tests/StandInGetTypesTests.cs`: the check covers `loader.Assemblies` only.

Rejected: removing the `Kerbal 1` case (it is a real stock craft that must stand on the pad; the owner's report says so); a settle wait before the warp (the craft never bounced once the install root was given, so a wait would hide the fixture problem); adding `Serial` to every class that runs debris (fixes only the symptom and leaves the unsynchronised writer); adding a reset of the wheel hooks inside each PlanetPack test (the hooks would still leak from every other provider-building test).

## File Changes Summary

| File | Change |
|------|--------|
| `tests/Periapsis.Sim.Tests/LandedHold096Tests.cs` | warp test passes the install root to its session; `Kerbal 1` case kept |
| `tests/Periapsis.Data.Tests/KspCorpus.cs` | install walk tries the reference folder first |
| `tests/Periapsis.Sim.Tests/LargeCraft391Tests.cs` | other-thread check on a joined `Thread` |
| `sim/Diagnostics/FrameProfiler.cs` | `Add` gated on the recording thread |
| `modhost/Runtime/NativeModuleProvider.cs` | wheel hooks follow `ExternalModules.Provider` |
| `modhost/Tests/StandInGetTypesTests.cs` | checks the loader's own assemblies only |
| `docs/plans/2255-full-suite-failures.md` | this plan |
| `docs/plans/2255-full-suite-failures-task.md` | task brief and checks |

## Outcome

Verification (numbers in the task doc): the full Sim project passes (6282 passed, 6 skipped, 0 failed); the quick tier prints three `Passed!` lines (Data 1064, Sim 5471, ModHost 698, 0 failed); a no-incremental build has 0 warnings. The full ModHost run on the shared mod copy failed 312 tests, all with the corpus-changed guard (plan 1659), because the mods wrote logs into the copy during the run; it was not re-run (owner's instruction: CI and the 06:00 run cover it). The Kerbal 1 tip-over with no install root is open: known-bugs P2, plan 2266.
