# Plan 2307: stage press, `pw.nearby` (debris and neighbour physics)

**Branch:** `2307-stage-press-nearby`. **Status:** partly done. The vessel-pair test in `MaintainNearbyPhysics` is cheaper (about a quarter of `pw.nearby` in the stage-press frames); the debris integration and the per-pair box search remain. **Follows:** plans 391, 401, 468, 476, 618, 1487, 1538, 2306.

## Goal

Plan 2306 measured each stage press during a 601-part launch as about eight frames of 25 to 38 ms, with `pw.nearby` at 18 to 32 ms. Find what inside `MaintainNearbyPhysics` costs, and make it cheaper without changing its results: the same physics, bit-identical where a test can check it.

## Method

- Baseline: `C:\tmp\w2307-base` (detached `origin/main`, `6e3e10e9`). Branch: `C:\tmp\w2307-perf`.
- Craft: 601 parts from `tools/gen-big-craft.py` (stock install, 8 copies of the Kerbal X), and the stock Kerbal X on the pad.
- Scenario: `-harness launch -site pad`, `PERIAPSIS_LAUNCH_STAGE_EVERY=2`, `PERIAPSIS_FRAME_PROF=1`, `PERIAPSIS_HITCH_MS=20`, `PERIAPSIS_QUALITY=0`, `--audio-driver Dummy`, temporary `-saves`, `-content-settings` and `-game-settings` per run, no `--max-fps`.
- Vsync off: the run's `-game-settings` file holds `{"heads":{"godot":{"vsync":"false"}}}`; the game rewrote the file with `"vsync": "false"` under `godot`, which confirms it was read.
- Runs alternated (base, branch, base, branch), one agent running. Identical builds in plan 2306 varied by 1 to 2.5 ms in the warm mean; the same spread is here (base `pw.nearby` mean 6.02 and 4.53 ms).
- The craft is destroyed by an impact at about frame 150 in both builds (`partCount` 0 at the end; `stageStart` 7). The debris physics is therefore busy for the whole press sequence in every run, so the scenario is the same for both builds, but it is not a clean ascent.
- The stage-press frames are the six frames after each press (frames 152, 212, 272, 332, 392, 452; `profilePresses`).

## 1. Where `pw.nearby` goes (diagnosis, branch with laps)

Laps added: `nb.prune-separating`, `nb.collide-unpacked` in `MaintainNearbyPhysics`, and `nbc.*` (`LapSet`, flushed once a frame) inside `TryComputeVesselCollision`: `broad`, `boxes-a`, `boxes-b`, `ports`, `deepest`, `push`. Run 1 of the branch with laps (before the fix), 900 frames, mean ms per frame and total over the run:

| Scope | Mean per frame (ms) | Total (ms), calls |
|---|---|---|
| `pw.nearby` | 5.62 | 5,390, 499 ticks |
| `nb.collide-unpacked` | 3.32 | 3,524, 468 |
| `nbc.deepest` (box-pair search, first call) | 1.31 | 1,344, 5,169 pair tests |
| `nbc.push` (`TryCompute`, which searched the box pairs again) | 1.31 | 1,364 |
| `nbc.boxes-a` (the primary's boxes) | 0.31 | 375 (about 72 us a call) |
| `nbc.ports` (`DockingMagnet.PortsOn` for both sides) | 0.25 | 306 |
| `nbc.boxes-b` | 0.08 | 75 |
| `nb.step-debris` | 2.23 | 1,785, 468 (its `db.integrate` 1,447 ms, mostly aero sampling; `db.clearance` 0.15 mean, `db.occlusion` and `db.inertia` under 0.1) |

Three findings, all in the vessel-vessel test that runs once per debris piece per tick:

1. **The box pairs were searched twice.** `TryComputeVesselCollision` called `DeepestContact` for the contact it records, then `VesselPartCollision.TryCompute` searched the same pairs again for the push.
2. **The primary's boxes were rebuilt.** `CollisionBoxesOf` kept four entries and replaced them first-in, first-out. Each piece adds two entries (its own boxes, and the primary's are asked for again only after four insertions), so the primary's 600 boxes were rebuilt again and again (inferred from the replacement order; `boxes-a` averaged 72 us a call).
3. **The docking ports of the 600-part primary were re-read for every piece.** `PortsOn` walks the whole part list and sums the centre of mass on each call.

## 2. Changes on the branch

- `sim/Physics/VesselPartCollision.cs`: `ComputeFromContact(a, b, contact, ...)` is the push that `TryCompute` made from its own `DeepestContact`. `TryCompute` now calls it, so its results are unchanged.
- `sim/Presentation/DemoFreePlaySession.cs` `TryComputeVesselCollision`: searches the pairs once and passes that contact to `ComputeFromContact`; the ports come from `PortsOfParts`, a `ConditionalWeakTable` keyed by the part list (and checked against `World.DockNodeOf`), so a list is read once. The laps are `CollideLaps` (behind the profiler, a no-op when it is off).
- `sim/Presentation/DemoFreePlaySession.Eva.cs` `CollisionBoxesOf`: the four-entry memo replaces the least recently used entry (a stamp per entry) instead of the next one in a ring. The boxes returned are the same objects a rebuild would make, so nothing else changes.
- `tests/Periapsis.Sim.Tests/VesselPartContactSearchTests.cs`: 400 seeded random pairs of box sets on a half-metre grid (so depths tie), with and without docking skips. The push from one search (`DeepestContact` then `ComputeFromContact`) is compared with the original two-search path (`TryCompute`) to the bit, for position and velocity, on both vessels. At least 50 of the 400 must push, so the equality is not vacuous.

Not changed: the box search itself (`DeepestContact` is still the brute pair loop, about 0.2 ms a call), the debris integration (the aero sampling per part per tick is the sim's physics; a cache would change its results), and `PieceClearance`.

## 3. Numbers

### 601-part launch (900 frames, six stage presses)

Mean per frame after warm-up, and the six stage-press frames of each run (`pw.nearby` in ms, `session-step` in ms, `wall` in ms):

| Build | Run | Frame mean after warm-up (ms) | Frames over 50 ms after warm-up | `pw.nearby` mean (ms) | Press frames `pw.nearby` | Press frames `session-step` | Press frames wall |
|---|---|---|---|---|---|---|---|
| baseline | 1 | 12.35 | 5 | 6.02 | 29.2, 27.5, 14.6, 10.5, 6.1, 10.1 | 55.3, 43.3, 18.5, 27.2, 9.2, 12.1 | 116.9, 82.6, 46.0, 60.2, 68.8, 40.3 |
| baseline | 2 | 9.23 | 3 | 4.53 | 24.0, 19.5, 16.2, 6.2, 19.8, 10.6 | 38.1, 27.2, 23.6, 17.1, 25.5, 11.8 | 70.6, 46.2, 48.5, 38.0, 78.2, 27.2 |
| branch, before the fix (laps) | 1 | 11.36 | 9 | 5.62 | 44.2, 31.2, 30.8, 6.8, 10.0, 6.9 | 66.7, 48.9, 39.9, 19.0, 19.2, 8.3 | 106.0, 86.4, 79.9, 31.7, 69.7, 30.6 |
| branch | 2 | 9.61 | 4 | 3.88 | 15.3, 13.6, 16.5, 6.0, 11.2, 10.7 | 30.5, 28.4, 24.6, 16.5, 15.9, 12.8 | 65.4, 61.5, 69.1, 38.1, 56.6, 44.9 |

- Press-frame `pw.nearby`, average of six presses: baseline 16.2 ms (two runs), branch 12.2 ms (one run after the fix), a fall of about a quarter. The per-run mean of `pw.nearby`: 5.3 ms baseline (two runs), 3.9 ms branch.
- The branch before the fix (run 1 with laps) was no better than the baseline in the press frames, so the change is the fix, not the laps.
- The press frames are still 38 to 69 ms of wall time and 12 to 31 ms of `session-step` in the branch. What is left of `session-step` is outside `pw.nearby` (`pose-nodes` 15 to 30 ms in press frames, vessel layout), and that is not this plan's change.
- Frames over 20 ms: the hitch list (`profileHitches`) is capped at 40 entries and was full in all four runs, so it does not count them. All six press frames were over 20 ms in every run.
- Remaining per-tick costs of `pw.nearby` (branch): `nb.step-debris` 2.4 ms mean (its `db.integrate` 2.0, mostly the aero sampling of each piece's parts); `nbc.deepest` 1.2 ms mean (about 0.2 ms a pair, one search per pair now).

### Stock Kerbal X launch (one run each; the craft is spent by the end, 73 parts to 3)

| Build | Frame mean after warm-up (ms) | Frames over 50 ms after warm-up | `pw.nearby` mean (ms) | `nb.step-debris` mean (ms) |
|---|---|---|---|---|
| baseline | 7.36 | 1 | 1.41 | 1.14 |
| branch | 8.98 | 2 | 1.87 | 1.62 |

Not a like-for-like win on this craft: the stage debris is a few parts and each run is a single sample (the branch build's extra laps sit in the same frames). The two numbers differ by about the spread seen between identical builds. The Kerbal X's `pw.nearby` is 1 to 2 ms a frame in both builds, so the 601-part case is the one this plan needed.

## Checks

- Targeted: `dotnet test tests/Periapsis.Sim.Tests --filter "FullyQualifiedName~VesselPartContactSearchTests|FullyQualifiedName~PartGeometryCollision114|FullyQualifiedName~EvaVesselCollision323"`: 25 of 25 passed (the new test among them).
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`), three `Passed!` lines: Data 1067 of 1067; ModHost.Native 750 passed and 9 skipped (759); Sim 5518 of 5518.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.

## Outcome

`pw.nearby` in the 601-part stage press is cut by about a quarter (press frames, 16.2 to 12.2 ms on average; the warm mean 5.3 to 3.9 ms), with the same results: the push is the same to the bit (`VesselPartContactSearchTests`), and the other two changes only remove repeated work (a box set and a port list that are the same each time they are asked for). Two costs are left for a later plan: the box-pair search of each piece (about 0.2 ms a pair; a spatial index that keeps the same tie-break order would cut it) and the per-part aero sampling of the debris pieces (`db.integrate`, about 2 ms a frame, the sim's own physics). The press frames still take 38 to 69 ms of wall time, of which `pw.nearby` is now a fraction; the rest is `pose-nodes` and vessel layout, not this plan.
