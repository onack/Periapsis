# Plan 2326: stage-press frames of a 600-part craft (allocation in the debris box search)

**Branch:** `2326-stage-press-frames`. **Status:** the largest press-frame scope (`pose-nodes`) is not cut here; a per-press allocation in the debris box search is removed, bit-identical, with no measurable change in press-frame time. **Follows:** plans 391, 401, 468, 618, 1487, 2306, 2307, 2308, 2309.

## Goal

Cut the stage-press frame of a 600-part craft further, with the picture and the sim bit-identical. Start from the numbers, take the largest remaining scope, fix it, and measure against an `origin/main` baseline run alternately.

## Method

- Baseline: detached worktree `C:\tmp\w2326b` at `origin/main` (`7febf3e0`, fetched for this plan; plan 2309's base was `56142d5e`). Branch: `C:\tmp\w2326` (`2326-stage-press-frames`). Both built with `dotnet build godot/Periapsis.Godot.csproj --no-incremental`.
- Craft: `tools/gen-big-craft.py <stock install> <out> 8` (601 parts), used from the stock install (read-only).
- Scenario: `-harness launch -site pad -craft <601> -out <run>` with `PERIAPSIS_LAUNCH_STAGE_EVERY=2`, `PERIAPSIS_HITCH_MS=20`, `PERIAPSIS_QUALITY=0`, `PERIAPSIS_KSP_INSTALL` at the stock install, `--audio-driver Dummy`, `--log-file` in the run folder, fresh `-saves`, `-content-settings` and `-game-settings` per run (`{"heads":{"godot":{"vsync":"false"}}}`).
- `PERIAPSIS_FRAME_PROF=1` for the timing runs, `=alloc` for the allocation runs. One launch at a time.
- **`--max-fps` was not used** (frame-time measurement, as AGENTS asks; vsync off through the game settings). Compare scope milliseconds, not fps.
- The craft hits the ground at about frame 150 in every run, so the six presses (frames 152, 212, 272, 332, 392, 452) are debris presses. As in plans 2308 and 2309, a flying variant was not run.
- Runs alternated: `base4, bf4, base5, bf5, base6, bf6`, after three earlier runs of each (`base1` to `base3`, and `bf1` to `bf3` of the first version of the change; see below). The machine was shared with other agents; the spread between identical runs is large (see the tables).

## 1. Where the press frame goes (baseline, `origin/main`, `PERIAPSIS_FRAME_PROF=1`)

Largest scopes in the press frames, run `base1` (milliseconds, `profilePresses`):

| Press frame | Wall | Largest scopes |
|---|---|---|
| 152 | 69.4 | session-step 31.7, pose-nodes 19.5 (vessel-update 11.2), pw.nearby 14.5, jit.compile 6.4 |
| 212 | 49.3 | session-step 22.8, pw.nearby 13.1, pose-nodes 12.0, others-update 6.4 |
| 272 | 56.5 | pose-nodes 22.6 (vessel-layout 13.3, vl.shrink 10.5), session-step 17.5, pw.nearby 10.8 |
| 332 | 33.0 | session-step 14.4, pw.nearby 4.8, pose-nodes 3.9 |
| 392 | 46.8 | pose-nodes 19.0 (others-update 17.2, vl.rebuild 7.0, rb.take 6.9), session-step 13.1, vn.handovers 8.3, gc 5.7 |
| 452 | 22.7 | session-step 5.9, pw.nearby 4.7, pose-nodes 2.4 |

`pose-nodes` is the largest scope of the press frames that are not the physics. It is the same cost the earlier plans measured (2308: the handover `Settle`, the visibility apply of a shroud-releasing part, the debris posing). Plan 2309 showed that the debris nodes are already taken from the handover stash, so those are not built in the press frame.

Allocation (`PERIAPSIS_FRAME_PROF=alloc`, `base-alloc`, KiB per frame, mean and worst frame):

| Scope | Mean KiB/frame | Calls/frame | Worst KiB |
|---|---|---|---|
| all frames | 524 | | 8,018 |
| session-step | 374 | 0.47 | 5,931 |
| pw.nearby | 306 | 0.47 | 2,477 |
| nb.collide-unpacked | 235 | 0.47 | 2,038 |
| **nbc.deepest** (`VesselPartCollision.DeepestContact`) | **211** | **5.6** | 1,849 |
| nbc.boxes-a | 10 | 5.6 | 67 |

The deepest-contact search allocates per call: `OrientedBoxCollision.TryIntersect` built three arrays and a closure for every box pair that passes the sphere test, and `DeepestContact`'s `foreach` over the `IReadOnlyList<PartBox>` boxed a new enumerator for every box of A (601 a call). The GC gen0 count is 535 in 900 frames.

## 2. The change (branch)

- `sim/Physics/OrientedBoxCollision.cs` `TryIntersect`: no arrays and no closure; the axes and half-extents are read by index (`AxisOf`, `HalfOf`) and the test is a method (`TestAxis`). The arithmetic and the order of the 3 + 3 + 9 tests are unchanged. `[MethodImpl(AggressiveOptimization)]` (a call for every pair from the first frame, not tier-0 code).
- `sim/Physics/VesselPartCollision.cs` `DeepestContact`: index loops in place of the two `foreach` loops (the same pair order, so the same deepest pair and the same ties: `depth > best.Depth` is strict), `[MethodImpl(AggressiveOptimization)]`.

Neither changes what is drawn or what the sim computes; the physics is the same arithmetic in the same order.

## 3. Allocation after the change (`PERIAPSIS_FRAME_PROF=alloc`, one run each)

| Build | KiB/frame, all | nbc.deepest | nb.collide-unpacked | pw.nearby | session-step | GC gen0 collections (900 frames) |
|---|---|---|---|---|---|---|
| `origin/main` | 524 | 211 | 235 | 306 | 374 | 535 |
| first version (closure and arrays removed) | 499 | 185 | 209 | 281 | 347 | |
| final (index loops too) | **314** | **~1** | 25 | 97 | 163 | 466 |

## 4. Timing (`PERIAPSIS_FRAME_PROF=1`, six runs each, alternated)

Press-frame wall is the mean of the six press frames of a run. `pose-nodes` and `pw.nearby` are the mean of the same six frames. Ms.

| Run | Build | Press wall mean | Press wall (152 / 212 / 272 / 332 / 392 / 452) | `pose-nodes` press mean | `pw.nearby` press mean | Mean frame after warm-up | Frames over 50 ms |
|---|---|---|---|---|---|---|---|
| base4 | origin/main | 87.7 | 108 / 73 / 128 / 75 / 105 / 38 | 24.5 | 16.1 | 15.0 | 9 |
| bf4 | branch | 50.6 | 53 / 54 / 55 / 43 / 67 / 32 | 15.0 | 8.4 | 9.7 | 1 |
| base5 | origin/main | 43.2 | 82 / 59 / 36 / 25 / 38 / 19 | 10.1 | 8.8 | 7.9 | 2 |
| bf5 | branch | 70.2 | 103 / 91 / 57 / 63 / 66 / 41 | 18.6 | 13.1 | 11.2 | 3 |
| base6 | origin/main | 75.2 | 90 / 66 / 109 / 42 / 94 / 50 | 22.3 | 15.5 | 13.1 | 7 |
| bf6 | branch | 75.8 | 109 / 99 / 80 / 56 / 66 / 47 | 20.4 | 11.4 | 12.6 | 4 |

Means of the matched triples: origin/main 68.7 ms press wall (base4 to base6), branch 65.5 ms (bf4 to bf6). Across all twelve runs (base1 to base6, and bf1 to bf6; bf1 to bf3 are the index-loop build without the `AggressiveOptimization` attributes, bf4 to bf6 the final build): origin/main press wall 63.9 ms mean (runs 43 to 88), branch 67.7 ms (runs 50 to 76).

**Result:** no measurable press-frame change. The spread of identical builds (43 to 88 ms press-frame mean) is far larger than any difference between the builds; the rule in AGENTS.md (under 15 % is noise) is not met by any pair.

## 5. Picture and sim

- **Sim (bit-identical in the run's end state):** all twelve runs end with the same primary altitude (10.1477 m), vertical speed (0), physics UT (11689.9401 s) and the same frame count (900). This is weak evidence: the craft is destroyed by the ground at frame 150, so the debris physics is not compared field by field.
- **Picture:** not compared (no same-frame screenshot diff). The change does not touch posing, visibility or what is drawn.
- Engine errors (`!is_inside_tree()` x6, image `create_from_image` x1) appear in every run, origin/main included: pre-existing, not from this change.

## 6. Checks

- Godot head: `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors (final code).
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1067 of 1067 passed; ModHost.Native 754 passed, 10 skipped (no install-tier result for the native host here); Sim 5530 of 5530 passed. Three `Passed!` lines.
- Targeted: `EvaVesselCollision323Tests`, `PartGeometryCollision114Tests`, `VesselPartContactSearchTests` (25 of 25 passed, run after each of the two edits).
- Install tier (`--filter "Tier=Install"`): not run here (orchestrator's check, AGENTS.md).

## Not done

- `pose-nodes`, the largest press-frame scope, is not changed. Its parts are the handover `Settle`, the shroud visibility apply (`PartVisibility.ApplyObjects`' name walks, plan 2309), the debris posing in `others-update`, and the per-part posing of the primary every frame (plan 2308). Each needs its own plan and a same-frame picture check.
- A flying variant (clamp-held pad burn, the stock Kerbal X, a longer stage interval) was not run.
- Picture check at the press frames: not done.
- The remaining allocation in `session-step` (163 KiB a frame, `pw.nearby` 97 KiB) is not chased.

## Next

1. The debris posing in `others-update` and the shroud visibility walks (`vl.shrink`) of a shroud-releasing press, each with a same-frame picture check.
2. A profile of a flying variant, so that the press frames of a real ascent are measured rather than the debris presses of a crash.
