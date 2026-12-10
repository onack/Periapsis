# Plan 2258: the modded space-centre scene start, its JIT on the main thread

**Status:** branch `2258-mod-scene-start-frame` (from `origin/main` 990a1f8e), not pushed. Measured in the harness with the mod copy `C:/tmp/ksp-modtest-copy`; baseline and branch built from the same timing patch.

## Problem

Plan 2253 left the modded hub entry (`EnterHub`, one frame) at 2.3 to 4.8 s in `NativeModuleProvider.StartScene` for the space centre. Its sample hinted the branch was higher than the baseline (3.9 against 2.7 s), unexplained.

## What the frame is made of (measured)

Boot harness `-harness boot -boot-load editor-harness-game/persistent` with the mod set of `C:/tmp/ksp-modtest-copy`, `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_FRAME_PROF=1`, `PERIAPSIS_MOD_LAPS=1`, `--max-fps 30`, temp saves seeded from the 2253 run. Temporary laps (`[t2258]` lines, `PERIAPSIS_T2258=1`) were in `NativeModuleProvider.StartScene`, `NativeModLoader.StartAddons` (per addon Awake over 5 ms) and around `world.Tick`. The JIT count is the EventListener on `MethodJittingStarted`, filtered to the main thread's OS id. None of these laps is in the commit.

`StartScene` for the space centre, baseline, one frame (ms):

| Phase | base-2 | base-3 | base-4 | base-5 |
|---|---|---|---|---|
| scenarios (ScenarioModule) | 99 | 93 | | |
| addons Awake (`StartAddons`) | 329 | 280 | | |
| `world.Tick` (the mods' Start, Update) | 2,527 | 2,591 | 4,015 | 5,130 |
| events and makeready | 42 | 545 | 553 | 590 |
| `EnterHub` total | 3,356 | 3,840 | 5,371 | 7,129 |

(`base-1` was 3,854 with the same laps but no JIT or GC counters.) Inside the tick, the largest mod scopes (PERIAPSIS_MOD_LAPS): FerramAerospaceResearch Start 847 to 1,044 ms, KerbalEngineer Start 567 to 769 ms, the coroutines phase 611 to 850 ms, KerbalAlarmClock Awake 236 to 265 ms; the rest is under 50 ms each.

The tick's cost is not the mods' own code alone. Process-wide counters (`JitInfo`, `GC.GetTotalPauseDuration`) inside the tick, baseline:

- JIT: 1,263 to 1,504 ms, 1,788 to 1,871 methods (process-wide, the background JIT warm-up is still running in some runs).
- GC: 603 to 929 ms of pause, with one gen2 collection in the frame (gen2 count 20 to 21, 24, 28, 34 in the runs).
- Main thread only (listener on the main OS thread): 1,511 and 1,521 methods compiled in the tick (base-4, base-5). They are spread over KerbalEngineer.Flight (471 methods), dynamic methods (167), Microsoft.Xml (123), System.Collections (94), System.Reflection (83), SCANsat (70 + 38 + 16 + 14), the stubs and the head's types. No single heavy method.

So the frame is a mix of the mods' Start, their first-call JIT on the main thread, and one gen2 GC.

The 2253 "branch higher" reading does not hold up: the baseline itself ranged 3.4 to 7.1 s across runs on this machine (other agents' runs and the shared machine were active).

## Change

`modhost/Runtime/ModMethodWarmUp.cs` (new): when the mod loader has loaded the mods' assemblies (`NativeModuleProvider.LoadedLoader`, once), a background thread (BelowNormal, `mod-jit-warmup`) calls `RuntimeHelpers.PrepareMethod` on every non-generic, non-abstract method and constructor declared in every type of those assemblies. Nothing is run; a `PrepareMethod` only compiles, so no mod sees a different state, and the order of the mods' starts is unchanged. `PERIAPSIS_MOD_JIT_WARMUP=0` turns it off. `ModMethodWarmUp.Stop()` (called in `godot/Scripts/Hub/Boot.Hub.cs` beside `JitWarmup.Stop()`) asks the thread to end and joins it for up to 5 s, because a compile running at exit crashes the runtime's teardown (the same reason `JitWarmup` has a stop).

Rejected in this plan: staging the mods' scene start over loading frames. It would split the frame but not reduce the JIT or the GC, and the mods' Start calls depend on each other within a frame (order would have to be kept by hand). Not done; the frame is still one frame.

## Measured effect

Alternating runs, same machine, same saves, `EnterHub` in ms (one frame):

| Build | runs | mean | range | main-thread JIT methods in the tick | tick total |
|---|---|---|---|---|---|
| `origin/main` + timing | base-1, 2, 3, 4, 5 | 4,710 | 3,356 to 7,129 | 1,511, 1,521 (base-4, base-5) | 2,527 to 5,130 |
| branch | hub-1, 2, 3 | 3,307 | 2,869 to 3,805 | 644, 727 (hub-2, hub-3) | 1,700 to 2,685 |

The main-thread JIT in the hub tick halves (1,511 to 1,521 against 644 to 727). The tick and `EnterHub` are lower in the three branch runs, but the baseline spread (3.4 to 7.1 s) is wider than the difference, so this is a reduction in work, not a measured wall-clock gain with confidence. The mod warm-up's own wall time was 20.5 to 25.7 s on its background thread (73,307 methods prepared in each run).

Not measured: the boot-load's total time with the warm-up (the thread competes with the loading frames on a small machine), and the GC pause, which the warm-up does not touch (0.5 to 0.9 s of gen2 in the frame).

## What is left

- **The gen2 GC in the hub frame (0.5 to 0.9 s).** Not addressed. Where it happens is the allocation of the boot load (the managed heap is large), so a fix belongs in the loading frames, not in the hub's frame.
- **The mods' own Start: FerramAerospaceResearch 0.8 to 1.0 s and KerbalEngineer 0.6 to 0.8 s,** with about 700 main-thread JIT methods still compiled in the frame. Their work is not split further.
- **The warm-up's cost:** 73,307 methods in 20 to 26 s of background CPU on each modded boot. A narrower set (MonoBehaviour types only) was not tried.
- The 2253 "branch higher" reading is not reproduced: the baseline varies more than the branch's gap.

## Verification

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: see the hand-back (0 warnings expected).
- Quick tier: see the hand-back.
- Harness: boot-load runs listed above, one launch at a time, logs in `C:/tmp/w2258-runs/<run>/` (not in the repo).
- Temporary timing lines and the JIT listener were removed before the commit; `git diff origin/main` lists `modhost/Runtime/ModMethodWarmUp.cs`, `modhost/Runtime/NativeModuleProvider.cs` (the warm-up call only), `godot/Scripts/Hub/Boot.Hub.cs` (the stop call), `docs/plans/2258-mod-scene-start-frame.md`, `docs/plans/2258-mod-scene-start-frame-task.md`, `docs/plans/known-bugs.md`.
