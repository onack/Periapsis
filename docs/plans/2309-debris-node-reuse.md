# Plan 2309: debris node reuse and the handover settle in a stage press

**Branch:** `2309-debris-node-reuse`. **Status:** diagnosis done; the premise of the plan is refuted for the debris build, and the two cheap cuts tried did not move the press frame, so no code change is shipped. **Follows:** plans 391, 401, 468, 618, 2306, 2307, 2308.

## Goal

Stop building the debris pieces' nodes in the stage-press frame (`others-update` up to 25 ms, `vessel-layout` 11 to 12 ms at that frame) by reusing the primary's stashed part nodes, and/or make `Settle` hide the holder in place instead of reparenting about 300 stashed subtrees (2.5 to 3.7 ms).

## Method

- Baseline `C:\tmp\w2309-base` (detached `origin/main`, `56142d5e`); branch `C:\tmp\w2309-perf`. Both built with `dotnet build godot/Periapsis.Godot.csproj`.
- Install: a robocopy of the shared read-only copy into `C:\tmp\w2309-install` (own copy, deleted before the report). Craft: `tools/gen-big-craft.py` (601 parts) into `C:\tmp\w2309-big601.craft`.
- Scenario: `-harness launch -site pad -craft <601> -out <run>`, `PERIAPSIS_LAUNCH_STAGE_EVERY=2`, `PERIAPSIS_FRAME_PROF=1`, `PERIAPSIS_HITCH_MS=20`, `PERIAPSIS_QUALITY=0`, `--audio-driver Dummy`, `--log-file` in the run folder, temporary `-saves`, `-content-settings` and `-game-settings` (`{"heads":{"godot":{"vsync":"false"}}}`), no `--max-fps`. One launch at a time.
- Presses: frames 152, 212, 272, 332, 392, 452 (every 60 frames, 30 Hz physics). The craft hits the ground at about frame 150 in every run, so the presses are debris presses. A flying variant was **not** run (see Not done).
- Instrumentation in the branch only for the diagnosis runs (`[vn-dbg]` log lines, sub-laps `vl.shrink.*`), removed again before the commit.

## 1. Where the press frame goes (before: `origin/main`, run base1; ms)

| Press frame | Wall | `pose-nodes` | `vessel-layout` (`vl.shrink` / `vl.rebuild`) | `vn.handovers` | `others-update` | `vessel-update` |
|---|---|---|---|---|---|---|
| 152 | 84.5 | 18.7 | 2.3 (0.8 / 1.4) | 2.9 | 5.9 | 10.4 |
| 212 | 50.7 | 10.8 | 2.0 (0.7 / 1.3) | 3.4 | 6.3 | 2.5 |
| 272 | 39.4 | 16.3 | 9.6 (7.7 / 1.9) | 2.0 | 5.4 | 2.2 |
| 332 | 37.6 | 2.8 | 0.3 | 0.2 | 0.5 | 1.1 |
| 392 | 41.7 | 19.5 | 8.3 (0.9 / 7.3) | 8.0 | 17.3 | 0.2 |
| 452 | 20.1 | 2.2 | - | 0.0 | 0.9 | 0.3 |

A second run of the same code with instrumentation (dbg1) gave the same shape: `pose-nodes` 13.2 / 9.2 / 23.9 / 2.8 / 13.3 / 1.8, `vessel-layout` 2.9 / 1.9 / 13.3 / 0.3 / 5.5, `vn.handovers` 3.4 / 2.4 / 3.8 / 0.5 / 5.8. The spread between identical runs is about 30 to 40 percent of the press-frame values, the same order as plan 2308 found.

## 2. The debris build is already a reuse (the premise does not hold)

Every debris piece is a new `VesselNodes` whose `Rebuild` takes its parts from the handover store (`TryTakePart`, plan 391). Logged in the branch for every rebuild of a debris piece across the run (dbg1, dbg3): `fresh=0`. Each takes 1 to 14 parts in 0.1 to 0.5 ms (taken parts only: no `InstancePart`, no model build). The 601-part build at start-up (`fresh=601`) is the only rebuild that builds nodes. So the press frame does not build new debris nodes. Open: the `vl.rebuild` lap is 4.8 to 7.3 ms at presses 272 and 392, and the logged debris rebuilds of those frames do not add up to it (the logged ones are 0.1 to 0.5 ms each); the cause was not resolved (a GC pause or the piece's first frame are the candidates, not measured).

What the press frame does pay, and where (from the sub-laps of `vl.shrink`, dbg6):

- **`vl.shrink` at press 272 (7 ms):** the time is in `PartVisibility.ApplyIfChanged` for the parts whose shroud or stack state changed when a decoupler let go (`vl.shrink.vis-apply` worst 4.3 ms; the rest of the shrink is under 0.2 ms). `ApplyObjects` looks up each shroud name, each variant object and each B9 and dynamic-node name below the model with `GodotClipTree.FindBelow`, a walk of the clone's tree per name.
- **`Settle` (`vn.handovers`, 2 to 8 ms a press):** the nodes of an unclaimed stash are moved into the stash's holder (`RemoveChild` and `AddChild`). Measured: 112 nodes 2.0 to 3.3 ms, 124 nodes 5.3 ms, 88 nodes 3.3 ms. The cost is the engine's subtree exit and enter, not the C# calls: `Node.Reparent(holder, false)` (one call instead of two) gave 5.32 ms against 5.42 ms for 124 nodes, no gain, reverted.
- **`others-update` (5 to 17 ms a press):** the per-frame posing of the debris pieces (`VesselNodes.Update` per piece, every part at its pose), which runs in every frame while debris exists, not only in the press frame. The press frame carries the first frames of new pieces.

## 3. What was tried

| Attempt | Result |
|---|---|
| `Settle` and `TryTakePart` with `Node.Reparent` instead of `RemoveChild` + `AddChild` | No gain (124 nodes 5.32 to 5.42 ms). Reverted. |
| Cache the shroud extent per definition, shroud, variant and holder matrix (`PartVisibility.EndShroudAtBottomNode`) | No gain: `vl.shrink.vis-apply` worst 4.3 to 4.8 ms. The vertex walk is not the cost (it is memoised per shroud node already). Reverted. |
| Debris nodes reused from the stash | Already the case (section 2). No change needed. |

## 4. Picture check

No change is shipped, so the branch draws what `origin/main` draws; no same-frame screenshot comparison was needed for a code change. The two experiments above were not compared on pixels because they were reverted for having no cost effect.

## 5. Checks

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors (branch = `origin/main` plus this plan doc).
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: Data 1067 of 1067 passed; ModHost.Native 751 passed, 8 skipped (of 759); Sim 5518 of 5518 passed. Three `Passed!` lines.
- Harness scenarios that exercise stage and decouple (`staging`, `vessels`, `launch`): not run, because no code changed.

## Not done

- A flying variant (clamp-held pad burn, a stock Kerbal X, a longer stage interval). Not run; the 601 craft falls back in every run, so every press here is a debris press.
- A design for hiding the holder in place: the stashed nodes are direct children of the old owner's root, and `ClearChildren`, `TryShrinkInPlace`, `StashOutgoing`, `TryTakePart` and `Boot`'s walks of the vessel root all assume that layout. Hiding them in place needs its own plan with a lifecycle audit; the saving is not known (the engine's tree work may move to the hide, not disappear).
- A per-part visibility lookup (a name map per clone, built once) to cut the 4 to 5 ms of `ApplyObjects` at a shroud-releasing press. Would need a check that names are unique per clone in the same order `FindBelow` finds them.

## Next (for a later plan)

1. `Settle`: a single parent node per vessel's part holders (one reparent of the group instead of one per part), or a hide-in-place with the ownership moved in the same step. Needs the lifecycle audit above and a same-frame picture check at press frames 152 to 452.
2. `ApplyObjects` for a changed part: a per-clone name index (built once, invalidated when a node is freed), so a press that changes the shroud of eight copies walks each clone's tree once.
3. Per-frame posing of debris (`others-update`): the audit of each applier's time dependence from plan 2308, step 3.

## Outcome

No code change shipped. The plan's premise (debris nodes built in the press frame) is refuted: every debris rebuild takes its parts from the stash. The two cheap cuts tried (reparent in one call, cached shroud extents) did not move the press frame, and were reverted. The measured press-frame costs are: `Settle` 2 to 8 ms a press (engine subtree moves), the visibility apply of a shroud-releasing part 4 to 5 ms at one press (`FindBelow` walks), and the per-frame posing of debris in `others-update`. The known-bugs entry is updated to these facts. The flying-scenario run and the hide-in-place design are open (see Not done and Next).
