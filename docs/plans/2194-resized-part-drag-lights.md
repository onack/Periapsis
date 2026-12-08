# Plan 2194: a resized part in flight flies its drag cubes at its size, and its lights reach as far as it does

Status: done on branch `2194-resized-part-drag-lights`. Committed on the branch, not pushed, not merged. The flame's picture is in Outcome.

## Problem

Plan 2184 made a TweakScale-resized part's base drag cube (the one a rescaled part is sampled with) answer at its size, through `ScaledPartTable<PartDragCubes>` and its `sz=` key. Three things still read the stock part's cubes (`known-bugs.md`, the entry this plan narrows):

- A control surface's deflected cube (`DragCubeBlend.ForDeflection`, called from `FlightSession` on the table entry looked up by part name) was the stock part's blend, so a deflected rescaled surface drew the small part's drag.
- `DragOcclusion` looked up every part's cube set by its plain part name. Its label choice, its static cubes (a servo at a position, a variant with a shroud), and so the shell cube of a fairing it chose, were the stock part's. The chute and deployable overrides (`DeployCubeOverrides`, the chute state of `StepParachutes`, the thermal exposure of a chute) looked up the plain name too. The cargo bay's closed cube did the same.
- `PartLightNodes`: a resized part's clone carries the scale, so each light's offset already follows the part (the light sits under the clone). A light's range is in metres and does not follow a node's scale, so a resized part's lamp reached as far as the stock one.

## Change

- **Size key lookup.** `PartExtentKey.TryGetDragCubes(table, partName, b9Key, out cubes)`: a part whose B9 key carries the size marker (`sz=`) takes the table entry under `partName~<b9Key>` (which `ScaledPartTable` answers scaled, from the base cube); every other part takes the plain entry, as before. It is used by `DragOcclusion.ChooseCube` (the label, static and shell cubes, so `FairingAero`'s shell follows), `CargoBayAero` (both the closed-cube checks), `DemoFreePlaySession` (`StepParachutes` and `DeployCubeOverrides`), `DemoFreePlaySession.Thermal` (a chute's exposure) and `FlightSession` (the deflection).
- **Control surfaces.** `ControlSurface` carries the part's B9 key (`B9Key`, optional, set by `ControlSurfaces.Find`); `FlightSession` blends the deflected cube of that key.
- **Lights.** `PartLightNodes.Capture(holder, clone, definition, model, modelScale)` multiplies each spot's and omni's range by the part's model scale once, when the part is built (`VesselNodes`, which passes `part.ModelScale`). A stock-size part is unchanged.

The stock table is not touched, and a part at stock size takes the same entry it took before.

## Outcome

Tests (Sim, new in `ModelScaleTests`):

- `A_rescaled_parts_drag_cubes_are_looked_up_by_its_size_key_and_a_stock_part_keeps_its_own`: `sz=2` gives the stock cubes' centres and extents at 2 (every label), a plain key or a B9 key without a size gives the stock entry, the stock cubes are untouched.
- `A_rescaled_control_surface_deflects_the_drag_cube_of_its_size`: `DragCubeBlend.ForDeflection` on the sized entry gives a cube with the extent at 2 and the face areas at 4.
- `A_rescaled_parts_occlusion_flies_its_label_cube_at_its_size_and_a_stock_part_its_stock_cube`: `DragOcclusion.ComputeState` over a rescaled and a stock booster: the rescaled part's chosen cube is at its size, the stock one's is stock.

Results: `dotnet build Periapsis.sln --no-incremental` and `godot/Periapsis.Godot.csproj --no-incremental` with 0 warnings and 0 errors. Quick tier: ModHost.Native 679 passed, 8 skipped; Data 1399 passed; Sim 6383 passed, 1 skipped; 0 failed. Targeted: `ModelScaleTests` and `RescaledEngineThrustTests` 16 passed; `DragOcclusion`, `CargoBay`, `ControlSurface` and `Deployed` 112 passed.

Light change: no harness reading of the range was taken in this plan (the lamp's range is read by the active-light selector and the lamp's own draw, not by a scenario). The position claim (the light follows the clone's scale) rests on the scene tree: the lights are collected under the holder, which holds the scaled clone.

Flame picture: one modded run (`editor-part-mods -mods-tweakscale`, `solidBooster_sm_v2` at 200 %, `PERIAPSIS_TWEAKSCALE_CAM_METRES=30`, `-sun-elevation 80`, `--max-fps 30`, `--audio-driver Dummy`, a temp `-saves`/`-content-settings`/`-game-settings`; run folder `C:/tmp/2194-run/out`). The scenario passed (`launchedLanded` true, thrust 682,063,278 N after the resume and the stage press, against 682,253,242 N in plan 2184's run: the thrust itself is unchanged by this plan). The picture `editor-tweakscale-thrust.png` shows the resized tank filling the frame at 507 m altitude, with no flame in it: the camera distance did not put the nozzle in view, and the flame's picture of a resized engine firing is not checked. Two mod-load notes from the same run's JSON (`999_Scale_Redist.dll` not loaded because the host's stand-in answers assembly `Scale_Redist`; `Scale_Sanitizer.dll` needs `KSPe.UI`) were there in plan 2184's run too.

## Not done

- The flame's picture is the open item of `known-bugs.md`'s entry (plan 2184's Not done).
- The static cubes of a servo or a variant are sized through the same key; no harness run of a resized servo was made.
- The thermal exposure of a rescaled part (`SampleExposure` of `DemoFreePlaySession.Thermal`) reads the sized table through the same helper, but no thermal test was run for it.

**Fixes:** the known-bugs entry "A resized part in flight: the flame's picture, the lights and the deflected drag cubes stay at stock size (plan 2168, narrowed by plan 2184)" is narrowed to the flame's picture: its deflected-cube line and its drag-cube line are deleted (fixed here), and its lights line is deleted (fixed here, the range).
