# Plan 2238: modded resume time (BC7 decode in parallel, loader warm-up overlapped with the elevation wait)

**Status:** branch `2238-modded-resume-time` (from `origin/main` d5950f18), committed, not pushed. Measured on the dev machine with the harness; the gain is small and within the run-to-run noise, see Outcome.

## Problem

Plan 2223 measured a modded save's resume at about 65 s; plan 2230 found the ocean-moon colour map decoded on the main thread (about 1.6 s). This plan asks for both to be cut without changing results.

## What the resume is made of (measured)

Harness runs of `-harness boot -boot-load editor-harness-game/persistent` with the mod set of `C:/tmp/ksp-modtest-copy` (native host, `PERIAPSIS_MODHOST_NATIVE=1`, frame profiler on, `--max-fps 30`). The log lines are `[Periapsis] load step 'Loading the game's data'`, `session create`, `EnterHub took`.

| Lap | What it is | Measured (ms) |
|---|---|---|
| native mod host install call | the provider's constructor and, in a harness run, the copy of the mod folders into the run's protected overlay (`ModWriteOverlay.Seed`, harness only: a player's start does not make it) | 21,553 to 50,006 |
| elevation read (`BodySurfaces`, `KopernicusSurfaces.Read`) | planet pack surfaces: bundle open 2,641 to 2,705, decode 1,337 to 1,800, resample 53 to 64; 43 loads, all 43 distinct paths | 10,010 to 10,091 (body surfaces 10,645 to 10,796) |
| session bootstrap, `height and biome maps` | waits for the elevation read | 12,200 to 13,897 |
| session create, `wheel data` (`WheelPartData.BuildByPartName`) | per part definition `ColliderWheelOf` (1,466 definitions) | 3,747 to 6,356 |
| session task (waiting frames included) | whole session | 18,524 to 25,639 |
| `EnterHub` (one frame, main thread) | provider's space-centre scene start 2.6 to 4 s, space centre nodes, biome images wait | 6,543 to 11,185 |

Runs: `base1` (origin/main, no instrumentation), `base2` (origin/main with timing lines only), `a2`, `b1`, `b2`, `b3` (branch states below), `f1` (the final code plus the memo that was later reverted). Machine load varied between runs (other agents' Godot and test runs were active); the session task spread is 18.5 to 25.6 s on origin/main alone.

## Findings

1. **The loader is not the wheel-data lap.** In the baseline the wheel lap was thought to be the mods' DLL load (5.9 s inside one `LoadedLoader()` call). Start it early (below) and the lap stays at 4.2 s: the DLL load was 3.9 s and was not what the lap waited on.
2. **The wheel-data lap is the per-part model read.** Run `b3` timed each `ColliderWheelOf` call: 1,466 definitions, 3,602 ms in total, 22 of them 10 ms or more (slowest 40 ms, `nflv-engine-rd701-1`), every one with no wheel spec. The call reads the part's `.mu` model (`ModelRoots`, `ModelExtractCache.ExtractFile`) and then `WheelColliderSpec.TryFind` for any part with a DLL module.
3. **A memo on `SuppliesModule` did not help.** The first guess was `ResolveModule` per module name. A memo was built and run (`f1`): wheel lap 5,272 ms, no reduction, so the memo was reverted and is not in the commit.
4. **Elevation read and planet pack.** The bundle open (2.6 to 2.7 s) and decode (1.3 to 1.8 s) are the largest parts of the 10 s. All 43 loads are distinct paths, so a per-path cache gives nothing.
5. **The menu read-ahead does not run in a scripted harness run.** `LoadingScreen.EnabledFor` is false when the run is scripted (`PERIAPSIS_LOADING` unset), so the menu's preloads are skipped and `a2`/`b2` show the elevation read beginning about 28 ms after the load step. A player's menu time may hide part of it; not measured here.

## Changes

- `data/Scene/BlockDecoders.cs`: `DecodeBC7(src, w, h)` decodes block rows in parallel (`Parallel.For`) when the image has at least 1,024 blocks. Each block decodes from read-only tables, so the rows are independent; the output is byte-identical to the sequential path (test `BC7_ParallelRows_MatchSequential` in `tests/Periapsis.Data.Tests/SceneTextureTests.cs`, 256 by 192 random input).
- `modhost/Runtime/NativeModuleProvider.cs`: `StartLoaderWarmUp()` starts `NativeModLoader.Load` on a worker. `LoadedLoader()` takes the warm-up's result, or loads on the spot, under `_loaderGate`, so the field is still set in one place. Behaviour is unchanged for a caller that asks first.
- `godot/Scripts/Boot.cs`: the load step calls `StartLoaderWarmUp()` after the install call, before the session's bootstrap waits on the elevation read.

## Measured effect

Timings in ms, as logged by each run.

| Run | State | install call | wheel data | session task | EnterHub |
|---|---|---|---|---|---|
| base1 | origin/main | 29,517 | 6,356 | 25,639 | 7,528 |
| base2 | origin/main, timing only | 50,006 | 4,497 | 18,524 | 10,553 |
| a2 | BC7 parallel only | 28,372 | 4,473 | 19,332 | 8,714 |
| b1 | BC7 + warm-up (no ticks) | 21,553 | 5,078 | 21,940 | 7,749 |
| b2 | BC7 + warm-up, ticks | 28,243 | 4,225 | 18,731 | 6,900 |
| b3 | as b2, per-part timing | 26,570 | 3,747 | 18,996 | 6,543 |
| f1 | BC7 + warm-up + memo (reverted) | 27,641 | 5,272 | 20,928 | 11,185 |
| f2 | committed build (e22f948c), one run | 33,263 | 4,803 | 18,730 | 9,406 |

In `b2` the loader was ready at 11,891,871 ticks, 9 s before the bootstrap's wheel lap began (11,900,847 ticks was the elevation wait's return), so the warm-up does take the 3.9 s DLL load off the critical path. The wheel lap did not shrink by that amount, because its cost is the per-part model read (finding 2).

**Net:** no measurable change to the session task or to `EnterHub` beyond the noise (18.5 to 25.6 s on origin/main). The planet-pack decode is a few hundred ms faster (1,337 in `b2` against 1,538 in `a2`, and 1,800 in some runs), not separated from noise. I did not reproduce the 65 s of plan 2223 in the harness: the harness's install call (21 to 50 s, the overlay copy) is the largest single lap there, and a player does not pay it.

## What is left

- **The per-part model read in the wheel lap (3.6 s over 1,466 definitions).** The fix is to read the models of the part definitions on the warm-up thread (or to make `ModelRoots` keyed by definition and warm before the session), not to memo the module lookup. Not done.
- **`EnterHub` (6.5 to 11 s, one frame, main thread).** Mostly the provider's space-centre scene start and the biome images wait. Not done.
- **The planet-pack bundle open (2.6 to 2.7 s) and the 1.3 to 1.8 s decode.** The bundle is opened per process and read whole into the catalogue; a lazy open is a larger change. Not done.
- **The harness install call (21 to 50 s).** A harness-only overlay copy (`ModWriteOverlay.Seed`); not on a player's path, but it makes harness timings slow. Not changed.
- **The menu read-ahead in scripted runs.** A player's menu time would hide part of the elevation read; measure it through the owner's path, not the scripted harness.

## Verification

- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- `dotnet test tests/Periapsis.Data.Tests` filter `BC7`: 4 passed (including the new parallel-equality test).
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1,406 passed; ModHost.Native 682 passed (8 skipped); Sim 6,384 passed (1 skipped).
