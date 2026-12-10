# Plan 2248: the KIS checks after plan 2246's layout change (backpack key, portrait, container window)

**Status:** done on branch `2248-kis-backpack-recheck` (from `origin/main` c7eb00bb). Not pushed. One harness change: the EVA pod is back in the sweep's press list.

## Problem

Plan 2246 moved the crewed pod to 225 degrees on the sweep's ring and left the ring's copy of the pod unplaced. The sweep presses the buttons of the parts in its list, and the EVA pod was not in that list (it was kept out of `present` on purpose), so under `-mods-kis-gui` no pod press ran at all. Plan 2232 and 2235 had recorded that pod's presses as part of the full configuration: Control from here, Transfer resources, Lights, Vessel properties (whose rename dialog 2235 found holding KIS's keys, and the sweep closes it with Cancel), and the Crew report. Their coverage was lost without a failure, which is why the check needed a run.

## Measured

All runs: `-harness editor-part-mods -harness-wallclock 3600 -install C:/tmp/ksp-modtest-copy -mods KIS -mods-part-sweep 1 -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench -mods-kis-gui -sun-elevation 70`, `PERIAPSIS_MODHOST_NATIVE=1 PERIAPSIS_QUALITY=0`, `--max-fps 30 --audio-driver Dummy --log-file <out>/godot.log`, temporary `-saves`, `-content-settings`, `-game-settings`, the mod set `C:/tmp/ksp-modtest-copy`.

| Check | Run A (main, plan 2246) | Run B (this branch) | Recorded before |
|---|---|---|---|
| `passed` | true | true | 2235 full sweep true; 2246 r6 true |
| Sweep presses on the pod (`part sweep press mk1pod_v2 ...`) | **none** | ControlFromHere, TransferResources, ToggleLight, RenameVessel, ScienceRun:0, all accepted, 0 threw | 2232/2235 pressed the same five |
| Rename dialog closed by Cancel | not run | yes (`part sweep closed the rename dialog`) | 2235's fix |
| Backpack key (Tab) | `showGui False` -> `True`; the window with `ILC-18k Container` and `Tamon Glenton \| Pilot` | the same | 2235 passed |
| Container window | 41 slot candidates | 41 slot candidates | 2232 run 8, 2246 r6: 41 |
| Drop, pick-back, put-down | put down 2,37 m; `pick back: [0=KIS_wrench]` | the same | 2235 |
| Person to hatch / to container centre (Go EVA) | 0.13 m / 3.20 m | 0.13 m / 3.20 m | 2246 r6: 0.13 / 3.20 |
| Portrait (plan 2239) | helmet centred, seen from the front (`kis-wrench-in-backpack.png`) | the same picture | 2239 run 7 |

Pictures:
- Run A: `C:/tmp/w2248-run/A/out/kis-wrench-in-backpack.png` (portrait and backpack), `C:/tmp/w2248-run/A/out/kis-container-window-eva.png`.
- Run B: `C:/tmp/w2248-run/B/out/kis-wrench-in-backpack.png`, `C:/tmp/w2248-run/B/out/kis-container-window-eva.png`, `C:/tmp/w2248-run/B/out/kis-backpack-open.png`, `C:/tmp/w2248-run/B/out/partsweep-editor.png`.
- Reports: `C:/tmp/w2248-run/A/out/harness-editor-part-mods.json`, `C:/tmp/w2248-run/B/out/harness-editor-part-mods.json`; logs `godot.log` in each folder.

## Change

- `godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs`: the EVA pod is added to `present` (as `("stock", mk1pod_v2)`) when it is placed under `-mods-kis-gui`, so the sweep presses its buttons. Go EVA stays excluded by the existing GUI guard, so the person stays in the seat and the placement from plan 2246 is unchanged. The ring slot stays empty.
- No product code changed. No `sim/`, `modhost/` or head code outside the harness.

## Known-bugs

No KIS entry in `known-bugs.md` is proven fixed by these runs. The portrait entry (head size against the original; the scaled-space risk) and the reach question (whether the original closes a container's window out of reach) are owner questions and stay open. Nothing deleted.

## Not covered

- The portrait is checked by picture only (the harness has no numeric check of the portrait). Its framing is the same as in plan 2239's run 7.
- The reach close rule after Go EVA is still not exercised (the container's window is open before the kerbal leaves); plan 2246's open item, unchanged.
