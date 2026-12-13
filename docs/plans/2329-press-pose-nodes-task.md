# Task 2329: stage press, pose-nodes (implementer brief)

Read `docs/plans/2329-press-pose-nodes.md` for the measurements and the reasoning. This brief says what to change, where, and how to prove it.

## Ground rules

- Work in your own worktree under `C:\tmp\<unique>` on branch `2329-press-pose-nodes` (or the branch the orchestrator names); copy `godot/.nuget-local` in, never commit it.
- Each slice is independent. One slice per agent is fine; land them as separate commits.
- **Bit-identical picture and sim.** Neither slice may change which node is drawn, where, or with what visibility at the end of any frame. Neither touches `sim/`.
- No new build warnings (`dotnet build godot/Periapsis.Godot.csproj --no-incremental`). Licence header on any new `.cs` file. Name files by topic, not plan number.
- Do not leave temporary laps or counters in the code. The plan's measurements used `tmp.*`/`n.*` laps that are not on `main`.

## Files to read first

- `godot/Scripts/VesselNodes.cs`: `Update` (the `ExpireHandovers`/`HideUnclaimedHandovers` lines), `HideUnclaimedHandovers`, `Settle`, `TryTakePart`, `TryShrinkInPlace`, `ClearChildren`, `FreeStash`.
- `godot/Scripts/OtherVesselNodes.cs`: `Update` (the per-piece loop).
- `godot/Scripts/Boot.cs`: the order `_vessel.Prepare` -> `others-update` -> `vessel-update` (around the `others-update` scope), and the map-open branch that skips `_vessel.Update`.
- `godot/Scripts/PartVisibility.cs`: `Apply`, `ApplyObjects`, `RestoreModuleHidden`, `ApplyModuleHidden`, `ApplyJettisoned`, `FindHiddenObject`.
- `godot/Scripts/GodotClipTree.cs`: `FindBelow`, `FindIn`, `NameOf`.

## Slice A: settle the handover stashes once, after every taker

**Problem.** `VesselNodes.Update` calls `HideUnclaimedHandovers` for every vessel. The debris pieces are updated in `OtherVesselNodes.Update`, one after another, so the first piece's update settles every stash of the press (moves all untaken part holders from the primary's root into the stash's `Holders` node), and every later piece then takes its parts back out of `Holders`. Each handed-over holder is moved twice. Measured: 112 / 112 / 88 / 124 holders settled at presses 152 / 212 / 272 / 392, of which 78 / 78 / 88 / 124 were taken again in the same frame.

**Change.**
1. `VesselNodes`: a settable property (for example `SettlesHandoversInUpdate`, default true) that gates the `HideUnclaimedHandovers()` call in `Update`; `ExpireHandovers()` stays as it is. Add a public method that runs `HideUnclaimedHandovers()` (for example `SettleHandovers()`).
2. `OtherVesselNodes`: set the property to false on every `VesselNodes` it creates, and after the per-piece loop in `Update` (all pieces have taken their parts) call `SettleHandovers()` once on any one entry's nodes (the handover store is shared through `_shared`; if there is no entry, nothing to do). The primary's own `Update` (later in the frame) keeps settling as before, which is a no-op for an already settled stash.
3. Nothing in `Boot.cs` needs to change: the primary's `Prepare` runs before the others (it creates the stash), the others take and then settle, the primary's `Update` settles again (idempotent). Confirm this order in `Boot.cs` and say so in the hand-back; if the map-open branch can skip both, the OtherVesselNodes call still covers it.

**Why the picture is the same.** At the end of the frame every holder has the same parent, in the same child order (takers add in the same order), the same visibility, and the stash holders are hidden in the same frame. Only the intermediate parent of the taken holders (the stash's `Holders`) is skipped. The `MoveTubesTo` condition in `TryTakePart` already handles both a settled and an unsettled stash.

**Test.** A unit test is not practical (Godot nodes). Checks:
- `-harness launch -site pad -craft <601-part craft>` with `PERIAPSIS_LAUNCH_STAGE_EVERY=2`: identical `altitudeEndMetres`, `utEndPhysics`, `partCount` and `frames` to the baseline; `harness-launch.png` byte-compare or visual compare with the baseline (same frame).
- `-harness staging` and `-harness vessels` pass as on `main`.
- Temporarily (not committed) count the settled holders: after the change the press frames settle only the holders nobody took (34 / 34 / 0 / 0 at presses 152 / 212 / 272 / 392 in the prototype).

**Expected saving.** `vn.handovers` in the press frames 2.3 to 9.4 ms -> 0 to 1.4 ms (prototype: 3.3 / 4.3 / 2.9 / 9.4 ms -> 1.4 / 1.0 / 0 / 0 ms).

## Slice B: one name index per part model for the visibility rules

**Problem.** `PartVisibility.ApplyObjects` (and `RestoreModuleHidden`, `ApplyModuleHidden`, `ApplyJettisoned`, the B9 and dynamic-node lookups) find each object with `GodotClipTree.FindBelow`, a walk of the clone's tree through `GetChildren()` and `HasMeta` (engine calls) per name. At the decoupler press (frame 272) 8 parts change shroud state and make 40 `FindBelow` calls that cost 6 to 15 ms (0.15 to 0.37 ms each).

**Change.**
1. `GodotClipTree`: a lookup that answers exactly what `FindBelow(root, name)` answers, from a per-root index built once. The index is built with the same walk `FindBelow`/`FindIn` does (children with the model-node meta only, pre-order, the root itself excluded), keeping the first node for each name (`TryAdd`), so the first pre-order match is the one returned. Keep it in a `ConditionalWeakTable<Node3D, ...>` keyed by the clone.
2. Staleness: on a hit, if `GodotObject.IsInstanceValid(node)` is false or the node is no longer below the root, rebuild the index once and answer from the rebuilt one. A name not in the index is a miss (as `FindBelow` returns null). Provide an explicit `Forget(root)` for code that adds or removes model objects under a clone after it was built; find such code (`grep` for `AddChild` under part clones: variant/B9 extra models, linked meshes, fairing shells) and either call `Forget` there or confirm in the hand-back that it adds nodes without the model-node meta (which `FindBelow` ignores anyway).
3. `PartVisibility`: use the indexed lookup in place of `FindBelow` in every call in the file (`FindHiddenObject` keeps its `FindMeshBelow` fallback unchanged).
4. A check mode: with `PERIAPSIS_VIS_INDEX_CHECK=1`, every indexed lookup also runs `FindBelow` and logs an error when the two differ. Run the `launch` and `staging` harness and the editor-fixes symmetry check with it on and report zero mismatches; the mode may stay in the code (it costs nothing when off).

**Test.** Install-backed test in the Godot-free layer is not possible; the check mode above is the test. Also run `-harness editor-fixes -sym638 vab` and `-harness staging` as on `main` (shroud and variant pictures).

**Expected saving.** At the shroud-releasing press: 40 walks -> 8 index builds (one per part) plus 40 dictionary lookups, so `vl.shrink` 7 to 15 ms -> about 1.5 to 3 ms. Later presses that touch the same clones pay only lookups.

## Acceptance (for each slice and for the two together)

- Build: 0 warnings, 0 errors. Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines.
- Timing per the plan's "How to measure": baseline worktree at the same `origin/main` commit, runs alternated base/branch, 3 each, `PERIAPSIS_FRAME_PROF=1`, vsync off through `-game-settings`, no `--max-fps`. Report `vn.handovers` (slice A) and `vl.shrink` (slice B) at each of the six press frames, and the press-frame `pose-nodes` mean. Under 15 % between the two builds is noise; the named scope must drop by more than that in all three pairs.
- Same end state as the baseline in every run (`altitudeEndMetres`, `utEndPhysics`, `partCount`, `frames`).
- Update `docs/plans/known-bugs.md` ("Stage press with a 600-part craft"): delete the text the slice fixed, name it on the plan's `**Fixes:**` line, and put the numbers in the plan's Outcome.
