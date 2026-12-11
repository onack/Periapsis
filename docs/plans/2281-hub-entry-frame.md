# Plan 2281: the modded space-centre entry frame (what it does, and what did not shorten it)

**Status:** investigation and measurement; branch `2281-hub-entry-frame` (from `origin/main` fa482e41). No product change is kept: every candidate cut below was measured and either made the frame longer or did not move it beyond noise. Not pushed.

**Fixes:** none. The known-bugs entry "Entering the space centre with mods" keeps its open lines and gains the split below.

## Problem

The known-bugs entry (plans 2098 to 2260) records one modded frame of about 3 to 6 s when the game enters the space centre, with a
budget gen2 pause of 0.5 to 0.8 s inside it. The goal was to shorten that frame: find what it does, then cut it while keeping the picture and the
simulation the same.

## Method

- Baseline: a detached worktree of `origin/main` at fa482e41 (`C:\tmp\w2281-base`). Branch: `2281-hub-entry-frame` at the same commit.
  During the session `origin/main` moved to 00353aa3 (plan 2279, which touches the quit messages in `EngineRuntime.cs` and `NativeModuleProvider.cs`).
  The measurements are on fa482e41; the branch was not rebased.
- Run: `-harness boot -boot-load editor-harness-game/persistent` with a fresh copy of a seeded `-saves` and `-game-settings` per run (the seed and
  its mod list come from the 2269 run folder), `-content-settings` and `-pick-install` of the private copy `C:/tmp/2281-modcopy` (robocopy of
  `C:/tmp/ksp-modtest-copy`, 13,195 files, 0 failed), `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_FRAME_PROF=1` (or `alloc`),
  `PERIAPSIS_HITCH_MS=50`, `--audio-driver Dummy`, `--log-file` in the run folder. **No `--max-fps` cap: these are frame-time runs.** One launch at a time.
  The machine was shared with other agents, so the runs alternate and the spread is reported.
- The hub frame is `Boot.cs`'s `EnterHub()` (the one frame the boot runs at the hub). It is timed in a probe that also reads
  `GC.GetTotalPauseDuration()`, `GC.CollectionCount(2)` and the main thread's allocation, and it diffs the cumulative frame profile before
  and after (the scopes the frame added). Temporary laps in `NativeModuleProvider.StartScene` and in the routine stepping of `EngineRuntime`
  give the phases. None of the probes is committed; the patch is `C:/tmp/w2281-probes-and-fix.patch`, outside the repo.
- The boot report has no profile (the boot scenario does not write `profileHitches`, and the hub frame is not a frame the profiler ends, so
  `profileHitches` is empty for it). The probe's per-scope diff is what names the frame.

## What the frame does (measured)

Attribution run (`PERIAPSIS_MOD_LAPS=1`, probe on the baseline; frame 1,791 ms):

| Part of the frame | ms | Source |
|---|---|---|
| Scene teardown and start (`EnterScene`, `StartScene` before the addons) | about 12 | ours |
| The addons' Awake (`loader.StartAddons`) | about 150 | mods (SCANsat, Kerbal Alarm Clock, Contract Configurator, ...) |
| `mod.phase.start-check`: the mods' `Start` in the tick | 935 | mods: FerramAerospaceResearch 446, KerbalEngineer 360, Kopernicus 60, SCANsat 13, the rest under 25 each |
| `mod.phase.frame-coroutines` | 353 | SCANsat `SCAN_Unity.SCAN_UI_Loader` (508 to 585 ms in the coroutine probe runs) |
| The rest of the frame: the named phases above add to about 1.45 s, and about 0.3 s is not named (the scopes too small to list, plus the stepping outside the named phases) | about 340 | mixed |
| GC pause inside the frame (budget gen2, reason AllocSmall) | 370 to 570 | the allocation of the frame |

The GC pause is not separate from the phases above: it happens inside them, in the allocation that crosses the budget.

Allocation run (`PERIAPSIS_FRAME_PROF=alloc`, baseline): main-thread allocation of the frame is 294 MB, of which FerramAerospaceResearch's
`Start` is 169 MB (173,014 KiB), KerbalEngineer's `Start` 10 MB, KerbalAlarmClock's `Awake` 13 MB, SCANsat's `Awake` 2.6 MB. FAR's `Start`
is the allocation that triggers the gen2. Its input (the part geometry our stand-ins hand it) was not measured.

The SCAN coroutine's main-thread time is pixel conversion: 15 bundle textures of 4096 x 2048 RGB24 (texture format 3) decoded on the main
thread in the frame, at 9 to 29 ms each (the stream bytes are in memory: `io` 0 ms). 27 more decodes of other textures ran on worker threads
at boot (822 ms, off the frame).

## Measured frame (hub-enter ms, GC pause ms in the frame)

| Run | Build | Hub frame ms | GC pause ms |
|---|---|---|---|
| base-p1 | baseline, probe | 1,391 | 371 |
| base-p2 | baseline, probe | 1,774 | 446 |
| base-p3 | baseline, probe, laps | 1,818 | 439 |
| base-attr1 | baseline, MOD_LAPS | 1,768 | 408 |
| base-attr2 | baseline, coroutine probe | 2,190 | 571 |
| base-attr3 | baseline, under load | 3,416 | 790 |
| base-attr4 | baseline, decode probe | 1,543 | 377 |
| alloc-base-1 | baseline, FRAME_PROF=alloc | 1,494 | 382 |
| hub-p1 | branch before the candidate (probe) | 2,153 | 470 |
| low-p1 | candidate: `LowLatency` around the frame | 2,773 | 1,208 (1,709 gen0) |
| region-p1 | candidate: `TryStartNoGCRegion(320 MB)` | 1,327 | 435 (gen2 = 2) |

The three alternating runs the plan asks for (baseline and candidate, same probe):

| Pair | Baseline (ms, GC) | Candidate (ms, GC) | Ratio (candidate / baseline) |
|---|---|---|---|
| 1 | 2,276 (547) | 2,318 (653) | 1.02 |
| 2 | 1,535 (421) | 1,596 (427) | 1.04 |
| 3 | 1,605 (386) | 1,747 (396) | 1.09 |
| Mean | 1,805 | 1,887 | 1.05 |

Frame minus its GC pause: baseline 1,729, 1,114, 1,219 (mean 1,354); candidate 1,665, 1,169, 1,351 (mean 1,395); ratio 1.03. Every ratio is
inside the 15 % noise band, and the spread of identical builds (1.4 to 2.3 s, see the table) is wider than any difference between them.

Main-thread bundle-texture decode in the frame (the decode probe, summed per run): baseline 472, 407, 247 ms; candidate 91, 7, 6 ms.

## Candidates tried

1. **`GCLatencyMode.LowLatency` around the frame.** No gen2 in the frame, but the gen0 collections go to 1,709 (pause 1,208 ms), the heap ends at
   5.4 GB and the frame is 2,773 ms. Rejected.
2. **`GC.TryStartNoGCRegion(320 MB)` around the frame.** `TryStartNoGCRegion` runs a blocking collection to reserve the memory, so the frame
   still has two gen2 collections and 435 ms of pause. No gain. Rejected.
3. **A full collection as the last loading step, then the frame** (plan 2260, not repeated here). It moves the pause into the loading screen;
   the total stall the player sees is the same. Not kept.
4. **Row-parallel RGB24 to RGBA conversion** for textures of 262,144 pixels or more (`BundleTextures.Pixels`, format 3; 64K-pixel blocks on the
   thread pool; each pixel written by one block, so the bytes are the serial loop's; a test compares a 512 x 512 texture with the per-pixel
   rule). The main-thread decode falls by 80 to 98 %, and the SCAN coroutine's own time moves from 240 to 355 ms (baseline) to 208 to 413 ms
   (candidate): no consistent change. The frame does not move. The freed main-thread time is not on the frame's critical path as measured,
   or the thread pool is busy with the mods' Starts; that was not measured. **Not kept**: a change that does not move the frame is not shipped.
   The patch is `C:/tmp/w2281-rgb24-fix.patch` (outside the repo).

## What is left

- FAR's `Start` allocates 169 MB in the frame, and that allocation sets the gen2 (about 0.4 s). Its input is the per-part geometry our stand-ins
  give it (vertex and triangle counts, the bounds). Measuring that input is the next step (plan 2260's open item 3). Whatever changes the input
  must not change what FAR computes.
- The mods' `Start` work (0.9 s) runs in the scene's first tick, after the addons' Awake, with the level event after it. Spreading it over the
  loading frames changes the Start order (the level event must follow the Start), so it is an ordering change, not a cut. Not attempted.
- The SCAN coroutine has about 0.2 s of time besides the decode that is not attributed.
- The 3 to 6 s figure is not reproduced on this machine (1.4 to 2.3 s, one outlier at 3.4 s under load). The owner's machine and set are
  larger (the known-bugs entry); this plan's runs cannot say whether their frame is the same frame.
- The harness gap: a boot run writes no frame profile, and the hub frame is not a frame the profiler ends, so `profileHitches` is empty for it.
  Naming a frame's scopes needed a diff of the cumulative report (a probe, not committed).

## Verification

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental` on the branch: 0 warnings, 0 errors.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`) on the branch: three `Passed!` lines (ModHost.Native 692 passed, 9 skipped; Data 1,067; Sim 5,475).
- The branch's diff is the docs only: this plan, its task doc and `docs/plans/known-bugs.md`.
- Logs and run folders: `C:/tmp/w2281-runs/` (not in the repo). Laps files: `C:/tmp/w2281-laps-*.txt`.
