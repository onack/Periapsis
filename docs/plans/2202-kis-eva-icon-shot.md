# Plan 2202: KIS item icons in the person's backpack, photographed

**Status:** harness fixed and run to the end; picture taken. Branch `2202-kis-eva-icon-shot` (from `origin/main`), uncommitted at hand-back.

## Problem

Plan 2198 changed the KIS item icons to the part's editor picture, and its follow-up gave the flight head the same pictures. It was never seen working in the person's backpack: plans 2190, 2195 and 2198 each record that `-mods-kis-gui` never reached the backpack (`kis-backpack-open.png` never written).

Stall found: the whole GUI flow in `godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs` (the drop, the drag into the kerbal's inventory, the Tab backpack, the fps phases, the helmet, the grab and equip steps) sat inside `if (FlowCheckInput.Arg(..., "-mods-kis-drop") is not null)`. A run with `-mods-kis-gui` and no `-mods-kis-drop` skipped all of it, the report had no `kisDrop` and no `kisFps`, and the run still ended `passed: true`.

## Change

- `EditorCheck.ModParts.cs`: the block's gate also accepts `-mods-kis-gui`, `-mods-kis-attach` and `-mods-kis-stock-pack` (the `-mods-kis-drop` slot value still defaults to 0 without a number).
- The plain `-mods-kis-gui` run takes `kis-backpack-open.png` too: a Tab, the shot and a Tab to close, before the fps block (which keeps its own backpack shot).
- The EVA step: the part sweep presses the pod's Go EVA before the GUI flow, so the person is already outside. `GoEva` was refused ("only from a crewed craft") and the flow went on without the person outside. The step now takes "outside already" (a KIS kerbal inventory exists) as done and says so in the report.
- After the release over the kerbal's slot, the container's window is closed with its own Close button (its items stay in it) and the person's window is photographed: `kis-wrench-in-backpack.png`.
- No change to the icon code (`ExternalGuiLayer.cs`, `Boot.cs`); the icon path was not the stall.

## Runs (`-mods-kis-gui`, `KSP-modtest`, `-mods KIS` list from `C:\tmp\w2202-modlist.txt`, `-sun-elevation 70`)

- Runs 1 and 2: the boot did not start (a C# class missing while the harness DLL was being written, then a settings path that must be a file). Not counted.
- Run 3: the stall guard fired at 104 s (default 90 s) while the main thread was inside a mod's synchronous `Start` ("Starting the planetary system", 52 s in). A long finite step, not a deadlock: run 4 with `-harness-stall 1200` got past it.
- Run 4: passed, but the GUI flow was skipped (the gate above).
- Runs 5 and 6: run 5 used a stale `Periapsis.Godot.dll` (the editor does not recompile on launch; a `dotnet build godot/Periapsis.Godot.csproj` does). Run 6 reached the backpack and the drop, and failed at `-mods-kis-fps`'s frame bound (47.3 ms against 33.9 ms + 8 ms, measured under load from other agents), which refused the drag.
- Run 7: the EVA fix worked ("outside already"); the fps bound failed again (79.4 ms against 55.1 ms + 8 ms, the baseline itself rose under load).
- Run 8 (plain `-mods-kis-gui`, no `-mods-kis-fps`): passed. Drag from the container into the kerbal's inventory, the release over the kerbal's slot 0 (`kerbal items [0=KIS_wrench]`), the grab and the put-down (the wrench lay 2.12 m from where it was dropped), the equip (`equipped True`, the head draws one equipped `KIS_wrench` 0.030 m from `bn_r_mid_a01`), the person's mass 117.000 kg with the wrench, 115.000 kg without (written here as "117,000 kg" and "115,000 kg": the culture comma, not a 1000x error; see plan 2203). Its `kis-backpack-open.png` was taken before the drag (empty slots).
- Run 9: passed, but the shot showed the container's window over the person's.
- Run 10 (final, `-mods-kis-gui -sun-elevation 70`, no `-mods-kis-fps`): passed. Picture: `C:/tmp/w2202-run10/kis-wrench-in-backpack.png`.

## Picture

`C:/tmp/w2202-run10/kis-wrench-in-backpack.png` (sun 70 degrees): the window "Tamon Glenton | Pilot" (KIS's person window) with the wrench in its first slot, a grey wrench drawn at the top right of the slot, and `Volume: 0.115 L / 110 L`, `Mass: 2.00 kg`. The container's window is closed in this shot. The kerbal's portrait, Remove Helmet and Close are the same window.

What I can and cannot say: the wrench is drawn in the slot, and the item is the one KIS holds (the report's kerbal items read `[0=KIS_wrench]`). I did not confirm from a log line that the slot's picture came from the editor's part picture (plan 2198's follow-up path, `ExternalGuiLayer.PartPictureMaker`) rather than KIS's own icon: the godot log has no trace of that renderer. Judged by eye at this size (about 40 px), the picture is a clean render of the wrench, as the container's icon was in run 6 (`C:/tmp/w2202-run6/kis-backpack-open.png`).

## Limits

- `-mods-kis-fps` still refuses under load: the frame-time bound (+8 ms) on the open/closed phases failed in runs 6 and 7 (47 to 79 ms against 34 to 55 ms before the first open). The baseline itself moved from 34 to 55 ms between runs, so this is noise from shared load, not an icon cost. The bound was left as it is; the fps check is not measured here. Its refusal stops the drag, so the fps run and the icon run must be separate.
- The Go EVA is pressed by the part sweep first, so the flow's own EVA step is a no-op in this scenario.

## Checks

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors (`C:/tmp/w2202-godotbuild4.log`).
- Quick tier and the solution build: see the hand-back report.
