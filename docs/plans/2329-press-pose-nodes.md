# Plan 2329: stage press, what in pose-nodes scales with the press

**Branch:** `2329-press-pose-nodes`. **Status:** slice A implemented and measured on branch `2329a-settle-once` (Outcome below); slice B not started. **Fixes:** known-bugs "Stage press with a 600-part craft": the handover `Settle` text (slice A). **Follows:** plans 391, 401, 468, 474, 476, 618, 1487, 1538, 2306, 2307, 2308, 2309, 2326. Task doc: `docs/plans/2329-press-pose-nodes-task.md`.

**Fixes (slice B):** known-bugs "Stage press with a 600-part craft" - the visibility apply of a part whose shroud changes at a decoupler press (`PartVisibility.ApplyObjects`' name walks of the model).

## Goal

On the 601-part launch, `pose-nodes` is the largest scope of the stage-press frames after the physics. Plans 2308 and 2309 named its parts (handover `Settle`, the shroud visibility apply, the debris posing) but cut nothing. This plan measures what in it grows with the press, finds a cause the earlier plans missed, and designs two changes that make a press pay only for the parts that left or changed, with the picture and the sim bit-identical.

## Method

- Baseline: detached worktree `C:\tmp\w2329b` at `origin/main` (`a636f3f0`). Branch worktree `C:\tmp\w2329`, with temporary laps and counters (`tmp.*` timings, `n.*` counts written into the profiler as values; the press line printed every scope of the press frame and the two frames after it). None of that is committed.
- Craft: `tools/gen-big-craft.py <stock install> <out> 8` (601 parts). Stock install read-only, used in place.
- Scenario: `-harness launch -site pad -craft <601>`, `PERIAPSIS_LAUNCH_STAGE_EVERY=2`, `PERIAPSIS_FRAME_PROF=1` (one run with `PERIAPSIS_PART_LAPS=1`), `PERIAPSIS_HITCH_MS=20`, `PERIAPSIS_QUALITY=0`, `--audio-driver Dummy`, `--log-file` in the run folder, fresh `-saves`, `-content-settings` and `-game-settings` (`{"heads":{"godot":{"vsync":"false"}}}`) per run, no `--max-fps`, one launch at a time.
- Presses at frames 152, 212, 272, 332, 392, 452. As in plans 2308 to 2326 the craft is on the ground by frame 150, so these are debris presses; a flying variant was not run.
- A prototype of slice A behind a temporary environment switch (`PERIAPSIS_TMP_PROTO=1`) in the instrumented build, run alternately with the baseline build.
- Every run (base-laps, dbg1, dbg2, base2, base3, proto1 to proto3) ended in the same state: altitude 7.6698 m, physics UT 11703.3068 s, 25 parts, 900 frames.
- **Reproduction (plan 2330, 2026-12-13): the state above did not come back.** Every later run of this craft ended in the crash below: more than ten runs of plan 2329's (the `a7d8e52`-dirty builds in `C:\tmp\w2329a-runs` and `C:\tmp\w2329b-runs`) and plan 2330's runs on `origin/main`. The craft files in the two plan 2329 run folders are byte-identical (`md5` equal); the generator was not rerun in plan 2330 (the shell guard refused the `python` call), so the composition was checked by counting parts (8 x 73 + 17 = 601). The command lines that reproduce each end state (replace `<install>` with the stock install, `<godot>` with the editor binary, `<out>` with a fresh run folder, `<craft>` with the generated file):

  - `python tools/gen-big-craft.py "<install>" <craft> 8` (run alone in its command): the 601-part craft, 8 copies of the stock `Kerbal X` (73 parts each) and `Kerbal 2` (17 parts).
  - **Crash end state (the 601-part craft, 900 frames):** `PERIAPSIS_KSP_INSTALL="<install>" PERIAPSIS_LAUNCH_STAGE_EVERY=2 PERIAPSIS_FRAME_PROF=1 PERIAPSIS_HITCH_MS=20 PERIAPSIS_QUALITY=0 "<godot>" --path godot --audio-driver Dummy --max-fps 30 --log-file <out>/godot.log -- -harness launch -site pad -install "<install>" -craft <craft> -out <out> -saves <out>/saves -content-settings <out>/content.json -game-settings <out>/game-settings.json`. Result: "Craft destroyed: Impact at 27.1 m/s", altitude 10.1477 m, UT 11689.9401 s, 0 parts, 499 physics ticks (the flight ends at 16.6 s). `ASYNC` (`PERIAPSIS_ASYNC_ANALYSIS=1`) gives the same result; `--max-fps` was only passed in plan 2330's runs (physics is the fixed tick, so it does not move the end state, but plan 2329's runs did not pass it).
  - **Stock baseline (the same scenario, `-craft "<install>/Ships/VAB/Kerbal X.craft"`):** flies: altitude 490.6 m, vertical -5.7 m/s at 30 s, no destruction.
  - Staging timeline of the crash run (`PERIAPSIS_LAUNCH_STAGE_EVERY=2`: the first press at 1 s, `Harness.LaunchStageAtSeconds`, then every 2 s; `profilePresses` lists only the frames from 150 on, which is why its first line is frame 152): at 1 s the 24 launch clamps split off (vessels 1 to 25); at 9 s the copies split from each other (81 vessels, the primary 153 parts, 137 t, thrust 1.9 MN at TWR 1.44); at 13 s the primary loses 124 parts and all its thrust (33.5 t, 26 parts, falling from 39 m at 28 m/s). With heating switched off (a temporary switch, not committed) the timeline is identical.
  - The 4-second cadence (`PERIAPSIS_LAUNCH_STAGE_EVERY=4`, `PERIAPSIS_LAUNCH_SECONDS=40`) also ends in a crash (impact 32.2 m/s, 62 m apex).
  - Verdict (plan 2330): the crash is what this craft and cadence produce, not a thrust, mass or ground-contact fault. Thrust (19.1 MN at 1043.7 t, TWR 1.87 at full stack) and mass (the craft's own dry and total mass, 8 stock copies plus one `Kerbal 2`) agree with the stock data; the first press releases the clamps; the press at 9 s separates the copies, and the press at 13 s removes the primary's engines. Not traced: the code path that separates the surface-attached copies at 9 s (the craft's own decoupler data applied to glued copies). A flying variant of this press needs a craft whose copies are one stack.
  - The 25-part, 7.6698 m end state above is not reproduced by any run on this code. Checked in plan 2330: the scenario flags above and `PERIAPSIS_ASYNC_ANALYSIS=1`. Not checked: the craft generated again by the planner's own run (its file is not in any kept folder), and the planner's install and build state. Its cause is open.

## 1. Where `pose-nodes` goes in a press frame

Instrumented run `dbg2` (ms; counts are holders or calls):

| Press | `pose-nodes` | `vn.handovers` (= `Settle`) | holders settled / of them taken again this frame | `rb.take.holder` | `vl.shrink` (of it: visibility apply, parts, `FindBelow` calls) | `others-update` |
|---|---|---|---|---|---|---|
| 152 | 15.1 | 3.3 | 112 / 78 | 1.5 | 1.1 | 7.9 |
| 212 | 14.9 | 4.3 | 112 / 78 | 1.4 | 0.8 | 8.4 |
| 272 | 28.8 | 2.9 | 88 / 100 * | 2.8 | 15.2 (14.7, 8 parts, 40 calls: 14.4 ms in the calls) | 9.2 |
| 332 | 3.9 | 0.3 | 3 / 0 | - | 0.4 | 0.8 |
| 392 | 22.2 | 9.4 | 124 / 124 | 7.5 | 1.0 (0.5, 9 parts, 8 calls) | 19.4 |
| 452 | 2.1 | 0.0 | 0 / 0 | - | - | 1.0 |

\* at 272 some takers also take from an older stash (still within its 300-frame expiry).

What the counts say:

- **Every handed-over holder is moved twice.** `VesselNodes.Update` calls `HideUnclaimedHandovers` for every vessel, not only the primary (its comment says the primary's update, last in the frame, calls it). The debris pieces are updated one after another in `OtherVesselNodes.Update`, so the first piece's update settles the primary's whole stash (moves every untaken holder from the primary's root into the stash's `Holders` node), and every later piece takes its parts back out of `Holders` (`n.take-from-holder` = 78 / 78 / 100 / 124). The engine's subtree exit and enter is paid twice per holder. Plan 2309 measured `Settle` and `Reparent` but not who settles when.
- **The decoupler press's shroud apply is `FindBelow`.** At press 272, 8 kept parts change shroud state; `PartVisibility.ApplyObjects` makes 40 `GodotClipTree.FindBelow` calls (shroud names, variant objects), 0.15 to 0.37 ms each, 6 to 15 ms in all (`tmp.vis.find` 14.4 of `tmp.vis.objects` 14.6 ms). The rest of the apply (visibility writes, `EndShroudAtBottomNode`) is under 0.3 ms. Each call walks the clone through `GetChildren()` and `HasMeta` (engine calls per node).
- **`rb.take.holder`** (1.4 to 7.5 ms) is the one move each handed-over holder must make (owner root to taker root, about 0.06 ms a holder). It stays.
- **Per-part posing is not the press cost.** With part laps, the whole per-part loop of all vessels is 1.6 to 4.1 ms in press frames and 1 to 4 ms in the frames after (`pp.clamp` 1.4 to 2.1, `vn.plumes` 0.3 to 0.9, the rest under 0.4 each). In a press frame almost every primary holder is rewritten (431 of 441, the centre of mass moved), at 0.3 ms for the writes. That is the picture changing, not waste.
- GC pauses of 2 to 8 ms land in some press frames (`gc.pause-ms-of-last-collection`); not chased here.

## 2. Prototype of slice A (stashes settled once, after the debris)

The debris pieces' `VesselNodes` skip `HideUnclaimedHandovers` in their `Update`; the primary's `Update` (after `others-update`) settles. Runs alternated with the baseline build (ms):

| Run | Build | `vn.handovers` per press (152 / 212 / 272 / 332 / 392 / 452) | Sum | `pose-nodes` press mean |
|---|---|---|---|---|
| base2 | origin/main | 2.2 / 2.3 / 2.8 / 0.4 / 5.6 / 0.0 | 13.3 | 10.1 |
| proto1 | prototype | 1.4 / 1.0 / 0 / 0.5 / 0 / 0 | 2.8 | 9.8 |
| base3 | origin/main | 5.8 / 3.6 / 5.3 / 0.9 / 9.2 / 0.0 | 24.8 | 18.6 |
| proto2 | prototype | 1.2 / 1.5 / 0 / 0.4 / 0 / 0 | 3.1 | 11.3 |
| proto3 | prototype | 1.9 / 3.4 / 0 / 0.8 / 0 / 0 | 6.1 | 14.5 |
| dbg2 | instrumented, prototype off | 3.3 / 4.3 / 2.9 / 0.3 / 9.4 / 0 | 20.2 | 14.5 |

Holders settled per press: 112 / 112 / 88 / 3 / 124 / 0 before, 34 / 34 / 0 / 3 / 0 / 0 after (only the ones nobody takes). The handover scope drops by 75 to 90 % in every pair, far outside the spread. The press-frame `pose-nodes` mean is dominated by the spread of identical builds (10.1 to 18.6 ms in the baseline), as plans 2308 and 2326 found; judge the slices by their own scopes. End state identical in all runs. The prototype is not the final design (see slice A: the settle call moves to the end of `OtherVesselNodes.Update`, so it does not depend on the primary being posed this frame).

## 3. Design

**Slice A: settle once, after every taker.** The handover store is shared by the primary and every debris `VesselNodes`. A stash must be settled (untaken holders moved into its hidden `Holders`) in the frame it is made, after every taker of that frame. The takers are the primary's `Prepare` (first) and the debris pieces in `OtherVesselNodes.Update`; the primary's `Update` takes nothing new (its layout was settled in `Prepare`). So the debris `VesselNodes` do not settle in their own `Update`, `OtherVesselNodes.Update` settles once after its loop, and the primary keeps its call (idempotent: `Stash.Settled`). At the end of the frame every holder has the same parent, child order and visibility as now; only the intermediate stop in `Holders` is gone. `TryTakePart` already handles an unsettled stash of another owner (`stillHere` false: one `RemoveChild`/`AddChild` from the owner's root). Expected: `vn.handovers` 2 to 9 ms -> 0 to 1.5 ms a press (sum over six presses 13 to 25 ms -> 3 to 6 ms).

**Slice B: one name index per part model.** A `ConditionalWeakTable` from a part clone to a name -> node map, built by the same pre-order walk `FindBelow` makes (model-node meta only, root excluded, first node per name kept), answers what `FindBelow` answers. Stale entries (freed node, node no longer below the clone) rebuild the index once; code that adds model objects to a built clone calls `Forget`. `PartVisibility` uses it for every lookup. A check mode (`PERIAPSIS_VIS_INDEX_CHECK=1`) runs both and logs any difference. Expected at the shroud-releasing press: 40 walks -> 8 walks (one build per clone) plus lookups, `vl.shrink` 7 to 15 ms -> about 1.5 to 3 ms; later applies to the same clones cost only lookups.

**Considered and not taken:**

| Idea | Why not |
|---|---|
| Hide untaken holders in place instead of `Settle` moving them | 34 holders a press (about 1 ms) after slice A; plan 2309's lifecycle audit (`ClearChildren`, `TryShrinkInPlace`, `StashOutgoing`, `Boot` walks) would be needed for little gain. |
| All part holders under one shared container, posed in world terms, so a handover moves no node | Removes `rb.take.holder` (1.4 to 7.5 ms a press) but writes every holder's transform every frame the root moves (600 writes a frame against one root write today). A per-frame cost for a per-press saving. |
| Skip `PosePart` for parts that did not change | Not a press cost (section 1); plan 2308's applier audit is still the precondition. |
| Godot's native `FindChild` for the visibility names | Different matching: engine node names are renamed on sibling clashes and it does not follow the model-node meta. The index keeps `FindBelow`'s exact answer. |

## File Changes Summary

| File | Change | Slice |
|---|---|---|
| `godot/Scripts/VesselNodes.cs` | A switch that keeps `Update` from settling; a public settle call | A |
| `godot/Scripts/OtherVesselNodes.cs` | Turn the switch off for its pieces; settle once after the loop | A |
| `godot/Scripts/GodotClipTree.cs` | Indexed `FindBelow` equivalent, `Forget`, check mode | B |
| `godot/Scripts/PartVisibility.cs` | Use the indexed lookup | B |
| Code that adds model objects to a built clone (found by the slice) | Call `Forget` if it adds model-meta nodes | B |
| `docs/plans/known-bugs.md` | Delete the fixed text, per slice | A, B |

## Implementation Order

1. Slice A (smallest, largest certain saving). 2. Slice B. They touch different files and can run in parallel.

## Verification

- **Same picture and sim:** `-harness launch` with the 601-part craft and `PERIAPSIS_LAUNCH_STAGE_EVERY=2`: end state (`altitudeEndMetres`, `utEndPhysics`, `partCount`, `frames`) equal to the baseline; `harness-launch.png` compared with the baseline's. `-harness staging`, `-harness vessels` pass; slice B also `-harness editor-fixes -sym638 vab` and its check mode with zero mismatches.
- **Tests:** quick tier, three `Passed!` lines. No test change is expected (Godot-side code).
- **How to measure acceptance:** a baseline worktree detached at the branch's merge base, built the same way. Runs alternated base, branch, base, branch, base, branch (3 each), one launch at a time, the scenario and environment above (`PERIAPSIS_FRAME_PROF=1`, vsync off through `-game-settings`, no `--max-fps`). Read `profilePresses` for the six press frames; report the slice's own scope per press (`vn.handovers` for A, `vl.shrink` for B), and the `pose-nodes` press mean. Compare scope ms, not fps or wall. A difference under 15 % between builds is noise; a slice is accepted when its scope drops by more than that in all three pairs and the end state matches.

| Scope | Before (base2, base3, dbg2) | Expected after |
|---|---|---|
| `vn.handovers`, sum of six presses | 13 to 25 ms | 3 to 6 ms (A) |
| `vl.shrink` at the decoupler press (272) | 7 to 15 ms | 1.5 to 3 ms (B) |

## Risk / Trade-offs

| Concern | Impact | Mitigation |
|---|---|---|
| A frame where no `OtherVesselNodes.Update` and no primary `Update` run leaves a stash unsettled and visible | Medium | The primary keeps its own settle; `OtherVesselNodes` settles after its loop; check `Boot` for a frame that runs neither while a stash exists (map open skips only the primary). |
| The name index answers differently from `FindBelow` after a model changes under a clone | Medium | Rebuild on a stale hit, `Forget` at the places that add objects, and the check mode run over launch, staging and the editor. |
| The improvement disappears in the noise of the press frame | Low | Accept on the slice's own scope, as above. |

## Future Enhancements

1. A flying variant of the press measurement (clamp-held pad burn or a longer stage interval), so a real ascent's presses are measured.
2. The GC pauses in press frames (an `=alloc` run of the press frames).
3. `rb.take.holder`: the one necessary move per handed-over holder; only a different node layout removes it (see the table above).

## Outcome

### Slice A (settle the handover stashes once, after every taker)

Branch `2329a-settle-once` (worktree `C:\tmp\w2329a`), baseline detached at `a7d8e523` (`C:\tmp\w2329ab`, the same code as `origin/main` `a636f3f0`). Both built with `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.

Change: `VesselNodes.SettlesHandoversInUpdate` (default true) gates the `HideUnclaimedHandovers` call in `Update`; `VesselNodes.SettleHandovers()` runs it. `OtherVesselNodes` sets the flag false on each piece it creates and, after its per-piece loop, calls `SettleHandovers()` once on the first drawn piece (the handover store is shared). The primary's `Update` still settles (no-op for a settled stash).

Quick tier: three `Passed!` lines (ModHost.Native 754 passed, Data 1067, Sim 5530).

Timing: `-harness launch -site pad -craft <601 parts>`, `PERIAPSIS_LAUNCH_STAGE_EVERY=2 PERIAPSIS_FRAME_PROF=1 PERIAPSIS_HITCH_MS=20 PERIAPSIS_QUALITY=0`, `--audio-driver Dummy`, vsync off through `-game-settings`, no `--max-fps`, one launch at a time, runs alternated base, branch, three pairs. `vn.handovers` (ms) per press frame, from `profilePresses`:

| Pair | Build | 152 | 212 | 272 | 332 | 392 | 452 | Sum |
|---|---|---|---|---|---|---|---|---|
| 1 | base | 3.03 | 3.98 | 3.47 | 0.50 | 7.07 | 0.01 | 18.06 |
| 1 | branch | 0.01 | 0.00 | 0.02 | 0.03 | 0.01 | 0.02 | 0.07 |
| 2 | base | 5.11 | 2.34 | 2.96 | 0.67 | 14.35 | 0.02 | 25.45 |
| 2 | branch | 0.03 | 0.04 | 0.03 | 0.02 | 0.06 | 0.03 | 0.21 |
| 3 | base | 2.08 | 3.88 | 4.25 | 0.60 | 6.90 | 0.02 | 17.73 |
| 3 | branch | 0.02 | 0.01 | 0.02 | 0.01 | 0.02 | 0.01 | 0.09 |

The sum falls by 99 % or more in all three pairs, and every press falls. The press-frame `pose-nodes` did not separate the two builds: per press it ranged 2.9 to 39.2 ms in the baseline and 3.4 to 30.4 ms on the branch, with the spread between identical builds as large as any difference. As in the plan, judge the slice by its own scope. `vl.shrink` is not touched by slice A.

End state: all six runs identical: `altitudeEndMetres` 10.1477, `utEndPhysics` 11689.9401, `partCount` 0, `frames` 900. The picture is the "Craft destroyed" report (0 of 601 parts, impact at 27.1 m/s) in every run, base and branch alike; `harness-launch.png` is not byte-identical even between two baseline runs (SHA-256 differs in all six), so the comparison was visual (base1 and br1 read side by side: the same). Note: this end state is not the one the plan recorded (7.67 m, 25 parts, UT 11703.3068 s); the baseline here already gives the crash, so this is an environment or build difference that slice A does not cause and this run did not investigate.

Not verified: `-harness staging` and `-harness vessels` were not run; the temporary settled-holder count (34 / 34 / 0 / 0 expected) was not taken. Not run: the flying variant of the press.

### Slice B: one name index per part model (branch `2329b-part-name-index`, from a7d8e523)

**Change.** `GodotClipTree.FindBelowIndexed` answers `FindBelow` from a per-model name index (the same pre-order walk, the first node of a name kept), built once per model in a `ConditionalWeakTable`. A hit that was freed or is no longer below the model rebuilds the index once. `GodotClipTree.Forget` drops it. `PartVisibility` uses the indexed lookup in every call. `ModelBuilder.AddExtraBlocks` calls `Forget` after it adds an extra `MODEL` block, the one place found that adds model objects under a built clone (`PartLookNodes` and `PartSpinNodes` add nodes without the model-object meta, which `FindBelow` ignores too). `PERIAPSIS_VIS_INDEX_CHECK=1` also runs `FindBelow` on every lookup and logs `visibility index differs from FindBelow`.

**Runs.** `-harness launch -site pad` with the 601-part craft (`tools/gen-big-craft.py`, 8 copies), `PERIAPSIS_LAUNCH_STAGE_EVERY=2`, `PERIAPSIS_FRAME_PROF=1`, `PERIAPSIS_HITCH_MS=20`, `PERIAPSIS_QUALITY=0`, vsync off through `-game-settings`, no `--max-fps`. Baseline worktree detached at a7d8e523, branch worktree; alternated base, branch, three times. Scope: `vl.shrink` (`profilePresses`) at the decoupler press, frame 272.

| Pair | base (ms) | branch (ms) | change |
|---|---|---|---|
| 1 | 7.65 | 1.13 | -85 % |
| 2 | 14.21 | 1.03 | -93 % |
| 3 | 19.81 | 0.80 | -96 % |

At the other presses (152, 212, 332, 392) there is no consistent change. At the first press (152) the branch was 0.3 to 1.3 ms higher in each pair (the index builds, one walk per model), within the noise of values under 3 ms. `pose-nodes` at frame 272 was base 29.8 / 46.0 / 54.8 ms and branch 33.1 / 26.1 / 19.0 ms: the spread of identical builds (plans 2308, 2326) is larger than any difference here, so the press mean is not used as the acceptance number.

**Same end state** in all six runs and in the check run: `altitudeEndMetres` 10.1477, `utEndPhysics` 11689.9401, `partCount` 0, `frames` 900. The craft is destroyed in every run (impact 27.1 m/s after 17 s of flight, "0 of 601" parts). That does not match the end state recorded in Method above (7.6698 m, 11703.3068 s, 25 parts). The baseline at a7d8e523 does not reproduce it either, so it is an environment difference that was not investigated here. The baseline and the branch agree with each other.

**Screenshot.** `harness-launch.png` is not byte-identical even between two base runs, so the comparison was visual: base and branch show the same "Craft destroyed" frame with the same layout.

**Check mode.** Launch with `PERIAPSIS_VIS_INDEX_CHECK=1` (at frame 272: `vl.shrink` 7.36 ms, as expected with the second walk), `-harness staging` and `-harness editor-fixes -sym638 vab` with the check on: exit 0 and zero "differs from FindBelow" lines. The check prints a count only at the first lookup and every 1000th, and only the first appeared, so each run made fewer than 1000 compared lookups (the exact number was not logged).

**Tests.** Quick tier: three `Passed!` lines (Data 1067, ModHost.Native 754 with 10 skipped, Sim 5530). `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.

**Not verified.** Slice A (not in this branch). A flying variant of the press. `-harness vessels`. The baseline's recorded end state (see above). The `editor-fixes` check was run only with the check on (exit 0), not compared with a base run.