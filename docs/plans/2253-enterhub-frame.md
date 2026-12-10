# Plan 2253: the modded hub entry (EnterHub's one frame) starts without measuring the terrain again

**Status:** branch `2253-enterhub-frame` (from `origin/main` ecca9f08), not pushed. Measured in the harness with the mod copy `C:/tmp/ksp-modtest-copy`; the stock boot was measured too.

## Problem

Plan 2238 measured a modded resume's `EnterHub` at 6.5 to 11 s on the main thread, in one frame, and left it open. This plan measured what the frame is made of and cut the part that repeats work.

## What the frame is made of (measured)

Harness `boot -boot-load editor-harness-game/persistent` with the mod set of `C:/tmp/ksp-modtest-copy` (`PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_FRAME_PROF=1`, `PERIAPSIS_HITCH_MS=50`, `--max-fps 30`, temp saves, `--audio-driver Dummy`). Timing laps were temporary (`[t2253]` lines: `Boot.Hub.cs` `EnterHub`, `Boot.ModScenes.cs` `EnterModScene` and `SupplyModSceneBodies`, `NativeModuleProvider.EnterScene`, `DemoFreePlaySession.SupplyExternalTerrain`, `NativeWorld.EnsureTerrain`); they are not in the commit.

Baseline (`origin/main`, timing laps only), `EnterHub` total and its parts, ms:

| Run | EnterHub | `SupplyModSceneBodies` | of which `SupplyTerrain` | biome lists and set | provider `StartScene` (space centre) |
|---|---|---|---|---|---|
| base-a | 6,190 | 3,725 | (not split) | | 2,332 |
| base-b | 6,672 | 4,355 | 4,338 | 1 + 1 | 2,174 |
| base-c | 7,763 | (not split) | 5,131 | | |
| base-d | 9,970 | | 5,886 | | 3,901 |
| base-g | 7,003 | | | | 2,330 |

Mean of five: 7,520 ms (6.2 to 10.0 s). The rest of `EnterHub` (flags, release, hub enter, music, `EnterModScene`'s layers, prices, saving the scenarios) is under 0.1 s in every run.

What `SupplyTerrain` costs: each body's terrain is `EnsureTerrainCore` (`modhost/Runtime/NativeWorld.cs`), which measures the body's range on a 360 by 180 grid through the terrain hook (`PeriapsisMeasureRange`, `modhost/Stubs/Assembly-CSharp/World.cs`): about 65,000 calls a body, 20 to 680 ms each (Kerbin 400 to 530 ms, Ike and Bop about 650 ms). It is the first real terrain measure of the session in this path: the boot load's supply runs with no hook yet (the flat stand-ins), and the hub's supply is the first with the sampler. Biome maps cost 1 ms.

The provider's `StartScene` for the space centre is 2.2 to 4.8 s in one frame (`NativeModuleProvider.EnterScene`: `LoadedLoader` and `EnsureWorld` are under 10 ms, `EndScene` 3 ms, `EndLoadMenuAddons` 4 ms; the rest is `StartScene`, not split further here).

A stock boot (`-install` the reference install, which has only `Squad` and `SquadExpansion`, New Game ends in the hub): `EnterHub` 123 ms.

## Changes

1. **The terrain is measured in the loading frames, not in the hub's frame** (`godot/Scripts/Hub/Boot.ModScenes.cs`, `ModStartSteps`). When the provider's world has already started (the boot load's install call starts it, so the staged start that mirrors the bodies and makes the terrain is never run in this path), the load gives the session's terrain and biome maps through the provider's existing staged steps (`IExternalStagedStart.SupplyTerrainSteps`, the same units the staged start uses: one body a frame, then the biome maps), one loading-screen frame each, named by the same texts. Nothing is measured on the main thread of the hub's frame.
2. **The hub's repeat is skipped** (`SupplyModSceneBodies`). `_stagedTerrainSession` records the session whose terrain the start gave; `EnterModScene` gives terrain again only for another session. The provider's body and atmosphere supply still runs in the hub frame (8 ms).

The staged start (`WorldStarted: false`) also records its session, so the same skip applies there. No harness path reaches that branch (the world has started before the start in every harness run, with or without `PERIAPSIS_LOADING=1`), so it is not measured here.

## Measured effect

Modded boot load, `EnterHub` in ms (one frame, main thread):

| Build | runs | mean | range | provider `StartScene` (ms) |
|---|---|---|---|---|
| `origin/main` (timing only) | 5 (a, b, c, d, g) | 7,520 | 6,190 to 9,970 | 2,330 to 3,901 (mean 2,691 over four) |
| branch | 3 (d, e, g) | 4,118 | 2,852 to 5,071 | 2,704 to 4,844 (mean 3,939) |

The terrain part is gone from the hub's frame in every branch run (`set-terrain` 0 to 1 ms; the same measure runs in the load frames). The provider's scene start is now the main cost of the hub's frame, 2.2 to 4.8 s in both builds. Its mean in the branch's three runs is higher than the baseline's four (3.9 against 2.7 s); with three runs and a shared machine this is not separated from noise, and it is not explained. It is the next thing to look at.

Correctness: the terrain state of every body is the same after the entry, to the last digit. The state dump (`radiusMin`, `radiusMax`, `radius`, the body radius, `R` format) for the 32 bodies, last state per body, is `cmp`-identical between `origin/main` (run `base-c`) and the branch (run `hub-d`, the same logic as the final code): 31 bodies carry a measured range, the Sun carries none.

Rejected: a parallel measure of each body's grid (`Parallel.For` over the 180 rows, min and max joined in row order). Its state was identical, but `set-terrain` took 92.9 s against 3.5 s serial: the mod hook's calls on the pool threads are very slow (not investigated further; the install-folder context is one suspect). Reverted.

## What is left

- **`StartScene` for the space centre, 2 to 5 s in one frame.** The largest cost in the modded hub frame after this change. Not split further; it is the provider's own scene start (addons and objects), a larger change.
- **The staged start's skip (`WorldStarted: false`) is not measured here** (see above).
- The biome maps in the terrain steps and the terrain steps themselves now run as one loading frame each; the load's total time is not measured separately (the harness's load includes its own waits).

## Verification

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors (branch).
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1,064 passed; ModHost.Native 690 passed (8 skipped); Sim 5,471 passed (the Sim result line is printed twice in the output).
- Stock boot on the branch: `EnterHub` under the 100 ms print threshold (the baseline printed 123 ms).
- Harness runs: boot-load runs listed above, one launch at a time, logs in `C:/tmp/w2253-runs/<run>/` (not in the repo).
