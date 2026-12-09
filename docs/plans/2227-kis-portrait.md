# Plan 2227: KIS person window mass (portrait still open)

**Status:** branch `2227-kis-portrait` (from `origin/main`), committed, not pushed or merged. Half done: the window's mass is right; the portrait's pose is not fixed.

## Problem

The person's KIS inventory window reads `Mass: 0` where the original reads `94.0 kg` (owner's screenshot, 2026-12-09). The portrait is a grey helmet octagon where the original shows the head small and centred, seen from the front, with the face visible through the visor.

## Cause (mass)

The stand-in kerbal part (`kerbalEVA`) takes its mass from its config. The install's `Squad/Parts/Prebuilt/kerbalEVA.cfg` names no `mass`, so `PartDefinition.MassTonnes` is null and the part was built with mass 0. KIS's window shows the part's mass plus its contents (plan 1868 and its test `KisEditorContainerTests`: the container's 150 kg and the item's 300 kg read as 450 kg).

The install's `Physics.cfg` has `perCommandSeatReduction = 0.094` ("the kerbal, parachute and jetpack"). That matches the owner's 94.0 kg [P]. The constant `KerbalEvaMassTonnes = 0.094` is used only when the config names no mass.

## Change

- `modhost/Runtime/NativeModuleProvider.KisFlight.cs`: `KerbalEvaMassTonnes` and `PartMassTonnes(definition)` (config mass when it is positive, else 0.094 for `kerbalEVA`, else 0).
- `modhost/Runtime/NativeWorld.cs`: the two places that set a stand-in part's mass (the instance and the prefab) call `PartMassTonnes`.
- `modhost/Tests/KerbalStandInTests.cs`: `A_person_outside_weighs_the_originals_mass_when_its_config_names_none` (no corpus; a config mass is kept, another part with no mass weighs 0).

The sim's own person mass (its inventory's dry mass, about 115 kg in the plan 2202 runs) is not changed here. It is a separate number and not part of this window fix.

## Verified

- Picture after the fix: `C:/tmp/w2227-run3/out/kis-wrench-in-backpack.png` shows `Volume: 0 L / 110 L`, `Mass: 94.0 kg`, `Cost: √ 0.00`, window "Tamon Glenton | Pilot". The build is `2026.12.09.29 (dfebfc7-dirty)`. Before the fix (`C:/tmp/w2227-run2/out/kis-wrench-in-backpack.png`) the same window read `Mass: 0`.

## Not done: the portrait

The portrait is still the grey helmet octagon (`C:/tmp/w2227-run3/out/kis-wrench-in-backpack.png`). The camera's pose is KIS's own. The rasteriser (`modhost/Stubs/UnityEngine.CoreModule/CameraRaster.cs`) draws it from the camera's transform and projection. KIS's pose for the person's portrait camera was not read: the earlier IL scan (`docs/analysis-tools/modsigs`, plan 1914) covers the icon camera only, and no `Portrait` name is in `KIS.dll`. `PERIAPSIS_CAMERA_DIAG=1` (run `C:/tmp/w2227-run4`) wrote no camera line to the log, so the pose is still unknown. A fix needs that pose, or a reading of the figure's facing and scale, then a window picture.

## Open harness problem (not caused by this plan)

`-mods-kis-gui` fails at the drop: the container's inventory window does not open (`container window: 0 slot candidates`), so the drag, the pick-back and the put-down cannot run (reports `C:/tmp/w2227-run2`, `-run3`, `-run4`). The control run with the kerbal's mass set back to 0 fails the same way (`C:/tmp/w2227-run5`), so the mass change is not the cause. Plan 2202's run 10 passed on an earlier base. Recorded in `known-bugs.md`.

## Tests

Quick tier: see the hand-back report for the counts.
