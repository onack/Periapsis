# Plan 2232: the KIS container window does not open in `-mods-kis-gui`

**Status:** partly fixed. The drop runs again; the full sweep configuration still fails later at the backpack key (see Outcome and `known-bugs.md`). Branch `2232-kis-container-window` (from `origin/main` 867c0895).

## Problem

`-mods-kis-gui` (the head harness, `godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs`) fails at the drop step: the container's inventory window is not drawn ("container window: 0 slot candidates"), so the drag, the pick-back and the put-down do not run. Plan 2227 saw it on `dfebfc72` with and without its own change, and recorded it in `known-bugs.md`. Plan 2202's run 10 had passed on an earlier base.

## What was found

Runs were made on the worktree with the standard flags (`-mods-part-sweep 1 -mods KIS -mods-kis-gui -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench -sun-elevation 70`), the sweep's presses switched off where the run says so (`-mods-skip-presses`), and single presses added for the diagnosis (temporary harness flags, removed again before the commit):

| Run | Sweep | Presses before the GUI flow | Result |
|---|---|---|---|
| 2 | none | none | passed (container window: 41 slot candidates) |
| 4 | none | the container's `External:0:e:ToggleInventoryEvent` | passed |
| 5 | none | the pod's `GoEva:Tamon Glenton`, then the container's inventory press | **failed**: container window 0 slot candidates; `pre-EVA KIS windows:` empty although the container's `showGui` is True |
| 6 | none | the same as run 5, with plan 2201's assembly-list change reverted | **failed** the same way |

So the window fails to draw once the person is outside the pod before the container's inventory is opened. Run 4 (person inside, the window opened first, the flow's own Go EVA after the drag's setup) passes the whole flow. Plan 2227's failing report has the same lines (`pre-EVA ... showGui True; pre-EVA KIS windows: ;`, `container window: 0 slot candidates`).

The sweep presses Go EVA on the pod (`GoEva:Tamon Glenton`) before the GUI flow, so every `-mods-kis-gui` run that goes through the sweep reaches the container with the person outside.

Ruled out: plan 2201's assembly-list change in `NativeModListNames.cs` (`978f06c4`, reverted in the worktree for run 6: still fails). Plan 2227's person mass (its own control run, with the mass off, fails the same way, per `2227-kis-portrait.md`).

Not ruled out: the commits between `f8b8a02d` (plan 2202) and `dfebfc72` that touch the EVA kerbal or the flight: `5d8ffe2a` (plan 2207, EVA figure float; it changes only `EvaCheck.cs` and a doc), `2223` (save-resume bodies; resume only). Plan 2202 had the same sweep Go EVA, so the change that made an outside person's window undrawn is somewhere in that range, and was not bisected: a run takes 30 to 60 minutes on the shared machine, and each step of a bisect needs one.

## Cause (as far as measured)

The harness opens the container's inventory window with the person outside, because the sweep's Go EVA runs first. On this base KIS does not draw that window (its `showGui` is True, the mod's window list has no container). The mechanism inside KIS (reach, the active vessel, or the stand-in's draw pass) is not measured. Whether a player on EVA can open a container on the pad in the original game is an owner question (`owner-test-list.md`); until it is answered this is recorded as an open product question in `known-bugs.md`, not as a bug.

## Change

- `EditorCheck.ModParts.cs`, the part sweep's press list: with `-mods-kis-gui`, the pod's `GoEva` action is not queued. The GUI flow makes its own Go EVA (its EVA step, plan 1958) after the container's window is open, which is the order of run 4. The other pod presses (`ControlFromHere`, `TransferResources`, `ToggleLight`, `RenameVessel`, `ScienceRun`) and the container's presses are unchanged.
- No product code changed.
- `known-bugs.md`: the open harness entry is replaced by the open product question above.
- `owner-test-list.md`: one item (a kerbal outside, a container on the pad).

## Verification

- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors. `godot/Periapsis.Godot.csproj`: 0 warnings, 0 errors (the last edit after it was a comment).
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1405 passed, ModHost.Native 680 passed (8 skipped), Sim 6384 passed (1 skipped), 0 failed.
- `-mods-kis-gui` with `-mods-skip-presses` (run 8, the flow alone): `passed: true`, `container window: 41 slot candidates`.
- `-mods-kis-gui` with the full part sweep (run 7, the real configuration, GoEva guard in place): fails at the backpack step (see Outcome).

## Outcome

- The drop works again in the full configuration. Before the guard the flow stopped at the drop (`0 slot candidates`); with the guard the container's window opens, the drag, the release over the kerbal slot and the put-down pass (run 7's report).
- The full configuration still fails later: the backpack key (Tab) does not open the kerbal's window (`showGui False` before and after the press) and the pick-back has no dropped part to take. Run 8 (`-mods-skip-presses`) passes every step, so one of the sweep's other presses (the pod's Control from here, Transfer resources, Lights on, Vessel properties, Crew Report, or the container's Inventory) leaves the kerbal's inventory key dead. Not bisected: each run takes 30 to 60 minutes on this machine. This is recorded in `known-bugs.md` and is the open item of this plan.
- The product cause of the drop failure (KIS not drawing the container's window with the person outside) is not identified. The GoEva guard avoids the state; it does not explain it.
