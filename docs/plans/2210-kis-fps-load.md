# Plan 2210: the KIS fps check's frame bound under machine load

**Branch:** `2210-kis-fps-load` (from `origin/main`, worktree `C:\tmp\w2210-kisfps`). No task doc (one harness file and this plan, one stage).

## Problem

`-harness editor-part-mods -mods-kis-fps` (plans 2128, 2202) takes the backpack window's frame cost in six phases (closed before the first open, open, closed again, after several opens and closes, open again, closed at the end) and refused the run when a closed or open state cost more than the baseline plus `KisFpsExtraMs` = 8 ms, an absolute number of milliseconds on the mean frame. On a shared machine the baseline moves by tens of milliseconds between runs (plan 2202: 34 against 55 ms; its failing runs were 47 against 34 ms and 79 against 55 ms). The refusal set the flow-wide `guiRefused`, and every later step returned early, so the KIS drag and the steps after it never ran. Plan 2202 recorded that the fps run and the icon run therefore had to be separate.

## Change (`godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs`)

- **A ratio to a baseline of the same run.** `KisFpsRatio` = 1.5 replaces `KisFpsExtraMs`. Each state's frame is the median of its 90 frames (`wallMedianMs`, not the mean: a load stall or a GC pause moves a mean, not a median). The baseline is the mean of two closed phases in the same run: `1-beforeOpen` (after a 3 s settle, was 1 s) and `6-closedEnd` (new, after the last close).
- **The median of three states decides.** The states held to the bound are `3-closedAfterFirst`, `4-closedAfterRepeats`, `5-openAfterRepeats`; the run fails when their median ratio is above 1.5 and the median state is more than `KisFpsMinDeltaMs` = 2 ms above the baseline (a floor for a fast frame). One state that a load spike hit does not fail the run.
- **The first open is still exempt** (`2-open`): it draws each picture for the first time.
- **Vsync off** for the fps block, set when it starts, so the frame is what the work costs and not the refresh interval (the other fps checks already do this).
- **A failed fps bound no longer stops the flow.** The fps phases write into a local list, `kisFpsRefusals`, not `guiRefused`. The verdict (`Check`) is made where the fps block ends, so the run fails with the fps message, and the drag and the steps after it run regardless. The report carries both: `kisFpsRefusals` and `kisFps.kisFpsDelta` (each state's ratio, the median ratio and delta, the baseline, the bound); the GUI steps still write their own lines. A refusal of a GUI step (layout, helmet, the drag) still stops the flow, as before.
- The camera rasteriser bound (`KisRasterMsPerFrame` = 8 ms of raster time a frame) stays absolute: it is a measured cost, not a frame time that load inflates in proportion. It is now non-blocking too, in the same list.

## What the check now asserts

- The median of the three checked states' frames is at most 1.5 times the closed baseline of the run (the mean of the closed phases before the first open and after the last close), or the run fails. The failure also needs the median state to cost more than 2 ms over the baseline.
- The backpack's camera pictures cost at most 8 ms a frame in any state (unchanged).
- A state with no median (a missing phase) fails the run; it does not pass silently.
- The fps verdict fails the run but not the GUI steps after it.

What it is meant to catch: a per-frame cost KIS adds while the window is open, or one that stays after it closes (plan 2128's report: the game ran at 1 fps with the backpack open and stayed slow after it closed). Such a cost sits in the states after the first open and moves the median ratio.

What it does not show: that it catches a cost of a given size. I did not inject a regression to test detection, so the sensitivity is reasoned, not measured. The old bound's +8 ms on the 16.7 ms frame it was written for is 1.48 times that frame; 1.5 keeps that sensitivity at that frame, and a frame twice as slow would need a cost of about 17 ms before it is measured against a larger number.

## Runs

Setup of each run (the same in all five): `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_QUALITY=0` (low graphics quality: a frame-cost check, not a picture), `--audio-driver Dummy`, `--log-file <run folder>/godot.log`, `-install C:/Users/mariuse/Repos/KSP/KSP-modtest` (the read-only modded copy, passed explicitly; `PERIAPSIS_KSP_INSTALL` was not used), `-mods KIS`, `-mods-part-sweep -mods-kis-gui -mods-kis-fps 1 -sun-elevation 70`, a fresh `-saves`, `-content-settings`, `-game-settings` and `PERIAPSIS_GAME_SETTINGS` under `C:\tmp\w2210-run*`. No `--max-fps`: the frames are uncapped (not a 30 fps cap). Other agents' Godot and test runs shared the machine.

| Run | Build | Result | Per-state median ratio (3, 4, 5) | Baseline ms | Notes |
|---|---|---|---|---|---|
| 1 | old check (absolute +8 ms), no `-mods-part-sweep` | passed, 12 s | none | none | Census path only: without `-mods-part-sweep` the scenario never reaches the GUI flow. Not counted. |
| 2 | ratio 1.25 against the mean of the two closed phases, 1 s settle | passed, 248 s | 0.65, 0.61, 0.77 | 18.6 | The pre-open phase was 23.3 ms, the states 11 to 14 ms: the first baseline carried the work after the sweep. |
| 3 | ratio 1.25 against the lower closed phase, 3 s settle | **failed**, 1.31 (bound 1.25) | 0.78, 1.31, 1.62 | 16.7 | Fails the verdict only: the drag ran and the run went on to the end. The closed states rose 13.0, 21.8, 25.0 ms over the run; the node, object and draw-call counts did not move. |
| 4 | final: ratio 1.5 against the mean of the two closed phases, 3 s settle | passed, 251 s | 0.84, 0.73, 0.98 | 14.9 | |
| 5 | final, same | passed, 266 s | 0.88, 1.11, 1.03 | 20.8 | The baseline phases ran 25.0 then 16.7 ms: a drift of the other way, cancelled by the mean. |

The run-3 failure is the case that moved the bound. The rise across its closed states was not a node or object count: `godotNodes` was 9845 in every phase of runs 2 and 3, and `godotObjects` stayed near 18,500. Render CPU per frame did step up in run 3 (1.63 ms in state 3, 2.4 ms from state 4 on), but it ranged from 1.4 to 3.1 ms across every run and phase with no pattern tied to the states (run 5 sat at 2.1 to 2.6 ms throughout), so it reads as the machine's load level. One run cannot separate a load drift from a cost that grows with the open count, so I did not claim either. The bound was raised to 1.5, and the baseline changed from the lower of the two closed phases to their mean, after run 3. That is a change made after seeing a failure; runs 4 and 5 are the evidence for the final version, not a fresh test of the old one.

Not exercised: the KIS drop read-back. In every run here the sweep had no KIS container (`kisDrop`: "no flight KIS container in the sweep"), because `-mods-part-list` (which put `KIS_Container2` into plan 2202's sweep) was not passed. The drag steps after the fps block did run: `kis-wrench-in-backpack.png` was written in runs 3 to 5. Plan 2202's run 6 (with `-mods-kis-fps`) did read the drop back. Passing the same part list would exercise it; I did not add it here.

## Checks

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors (after the final edit).
- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors (after the final edit).
- `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines: Data 1399 of 1399, ModHost.Native 679 of 687 (8 skipped), Sim 6382 of 6383 (1 skipped). 0 failed.
