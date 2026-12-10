# Plan 2243: the KIS container window with the kerbal outside (`-mods-kis-gui`)

**Status:** diagnosed; no native-host defect found. Branch `2243-kis-container-window-eva` (from `origin/main` 93cf0c6b). Not pushed.

## Problem

With KIS in the native mod host, a KIS container's inventory window is not drawn while the person is outside on EVA (the crew inventory works from inside). `-mods-kis-gui` fails at the drop with `container window: 0 slot candidates`, and `showGui` reads True (plans 2227, 2232).

## What was measured

Runs: `-harness editor-part-mods -install C:/tmp/ksp-modtest-copy -mods KIS -mods-part-sweep 1 -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench -mods-kis-gui -sun-elevation 70`, `PERIAPSIS_MODHOST_NATIVE=1 PERIAPSIS_QUALITY=0`, `--max-fps 30 --audio-driver Dummy`, temporary saves and settings. For the measurement the plan 2232 guard (the sweep's Go EVA skipped under `-mods-kis-gui`) was removed, so the sweep's Go EVA ran before the GUI flow opened the container; the guard is back in this branch.

1. The KIS IL (read from the mod's own DLL, `KisFlightIl` and the control-flow test) gives the gate. `ModuleKISInventory.OnGUI` draws only when `showGui` is true, the EVA construction controller is not open and `UIMasterController.IsUIShowing` is true (the stubs answer true and false respectively, so the gate passes). The window's `GUILayout.Window` runs inside that gate.
2. `CheckInventoryGUIVisibilityCoroutine` (started with `showGui`, 0.5 s wait) runs only while the container's vessel is not the active vessel. Then it calls `CheckActionMenuVisibility`, which is true only if some `ModuleKISPickup` of the active vessel satisfies `squaredDistance(pick-up position, container part) <= maxDistance²`, the distance from `KSPDev_Utils`' `Colliders.GetSqrDistanceToPartOrDefault` (the nearest point on the part's colliders; +Infinity when there is none). When it is false the coroutine logs "Out of distance to the nearest pickup. Closing GUI" and calls `ToggleInventoryEvent`, which closes the window.
3. The harness reach diagnostic (`NativeModuleProvider.KisFlightReachLines`, read only, added here) at the window open and after the 0.5 s wait, run r3 (`C:\tmp\w2243-run\r3\out\harness-editor-part-mods.json`):
   - the container is on the pod's vessel, not the person's (`container vessel is active False`);
   - the active vessel is the person alone (`kerbalEVA` at the origin, the floating origin is the active vessel's position);
   - the container's only collider (a `MeshCollider`) is measured at squared distance **57.168** from the person's pick-up (`maxDistance 3`, so the limit is 9), i.e. 7.56 m: out of reach;
   - the window was open and `showGui` True at the open, and the window list was empty at the check after 0.5 s (`container window: 0 slot candidates`).
4. The distance helper and the collider are fine: the helper returns a finite value for the container's collider (57.168), so the failure is the reach, not a missing collider. The stub `ClosestPointOnBounds` is not on this path.
5. The `kerbalEVA` transform sits at the origin because the active vessel is the floating origin (`NativeModuleProvider.Mirror` puts the active vessel's frame at the origin); the container's measured position is therefore relative to the person, and 7.56 m is the sim's own distance.

Why the person is 7.6 m out: the sweep's craft has the container 5 m from its vessel's origin (`container local (-5, 0, 0)` in the vessel, r3), and Go EVA puts a person at most 4 m out from the hatch (`AirlockExit`, `DemoFreePlaySession.Eva.cs`). Which of the two sets the 7.6 m was not separated; the sim's placement and the layout are both inputs, and neither is a native-host step.

## Cause

KIS closes a container's window when its person is outside and no pick-up of the person's vessel is within 3 m of the container. The native host runs that rule exactly as KIS wrote it (the coroutine, the reach test and the 0.5 s wait are all the mod's own code). In the `-mods-kis-gui` flow the person is 7.6 m from the container, so the window is closed. Inside the pod the container is on the active vessel, so the coroutine returns at once and the window stays; that is why the crew inventory works from inside.

This is therefore not a native-host fault. Whether the original game does the same at 3 m is an owner question (`owner-test-list.md`, the plan 2232 item, extended here).

## Change

- `modhost/Runtime/NativeModuleProvider.KisFlight.cs`: `KisFlightReachLines(containerId)`, a read-only diagnostic (the container's vessel and colliders, the active vessel's pick-ups with `maxDistance` and position, and KIS's own squared distance). Reflection on `KSPDev_Utils` is loaded through the KIS assembly's references, as `KisInventoryGuiIlTests` does.
- `godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs`: the GUI flow adds those lines to its report at the window open and after the wait.
- No product behaviour changed. The plan 2232 guard stays.
- `docs/plans/known-bugs.md`: the open mechanism is replaced by the finding (what KIS does, what remains open: the original's distance, and why plan 2202's run had the person in reach).
- `docs/plans/owner-test-list.md`: the plan 2232 item asks the owner to check the original's distance.

## Verification

- `dotnet build godot/Periapsis.Godot.csproj`: 0 warnings, 0 errors (the final build, with the guard restored).
- Quick tier: see the task doc's Check section.
- Screenshot: no run shows the window drawn with the person outside, because the person was out of reach in every run; the r3 run's pictures (`kis-wrench-in-backpack.png`, `p1937-drop.png`) are at `C:\tmp\w2243-run\r3\out\`. A window-drawn-outside proof needs the person within 3 m of the container, which this flow does not arrange.

## Outcome

The mechanism is found and measured; no defect in the native host. The window closes because the person is beyond KIS's 3 m reach, which is the mod's rule. Open items: the owner's check on the original (the owner-test-list item), and whether a stock craft puts a container within 3 m of its hatch (not measured; if it does not, a stock player outside would also lose the window, and the fix is in the craft or the EVA placement, not in the mod host).
