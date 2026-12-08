# Plan 2184: a resized part in flight keeps its engine thrust, aft extent and drag cube at its size

Status: done on branch `2184-resized-part-flight`. Committed on the branch, not pushed, not merged. The flame's picture is not yet checked (see Outcome).

## Problem

Plan 2168 made a TweakScale-resized part draw and hull at its size in flight. Three things stayed at the stock part's size (`known-bugs.md`, the entry this plan narrows):

- A resumed flight builds `CraftAssemblyPart.EngineThrustFactor` as 1. A flight save is read without a catalogue, so `CraftModuleMass.EngineThrustFactor` (which reads the saved module nodes) never ran on resume. A resized engine lost its scaled thrust after a load.
- `AftExtentBelowOrigin` (the attach-node extent below the origin, read by the vessel's clearance, activation and collision code) was the stock part's.
- The drag cube a part is sampled with was the stock part's, so a resized part's drag and lift were those of the small part.
- The flame's length and fallback width came from the stock engine thrust (`ExhaustRules.MaxThrustKilonewtons`), not the rescaled one. Its anchor already follows the scaled model.

## Change

- **Thrust after a resume.** `CraftModuleMass.EngineThrustFactorOf(definition, nodes)` is the factor from saved module nodes alone (the launch path's `EngineThrustFactor(CraftPart, ...)` now calls it). `CraftModuleMass.WithModelScales`, which `FlightResume.Apply` runs over the loaded parts, sets `EngineThrustFactor` as well as `ModelScale` and the size key; a part with a stock size and a stock thrust is left as it was.
- **Aft extent.** `CraftAssembly.Build` multiplies the stock `AftExtentBelowOrigin` by the part's `ModelScale`. `WithModelScales` sets it from the catalogue definition (with the saved variant) at the ratio, so a resume does not depend on what the save wrote.
- **Drag cube.** `ScaledPartTable.ScalePartCubes` scales a part's drag cubes by the ratio (box and centre by the ratio, face area by its square, face length by the ratio, the coefficient kept). The session wraps the drag cube table in `ScaledPartTable<PartDragCubes>` (the same `sz=` key as the extent and hull tables), so a rescaled part's base cube is looked up under its size key and answers at its size. The stock table is untouched.
- **Flame.** `RenderFrameSnapshot.RenderPartSnapshot.EngineThrustFactor` (from `CraftAssemblyPart`) reaches the head. `VesselNodes` passes it to `PlumeNodes.Capture`, which sizes the nozzle's thrust (its length and the fallback width) by it. The layout key includes the factor, so a stock and a rescaled engine of one name do not share nodes.

## Outcome

Tests (Sim, new or changed):

- `RescaledEngineThrustTests.A_resumed_flight_burns_a_rescaled_engine_at_the_thrust_its_module_state_gives`: a vessel with a rescaled engine is saved to text, resumed into a fresh session, and the resumed part's `EngineThrustFactor` is 2 and its burn is twice the stock thrust.
- `ModelScaleTests.A_rescaled_part_has_its_aft_extent_at_its_size_from_the_build_and_from_a_resume`: the built part's aft extent is the stock extent at 2.5, and a resume with a stale saved value gives the stock extent at 2.0.
- `ModelScaleTests.A_rescaled_parts_drag_cube_is_the_stock_one_at_its_size`: `booster~sz=2` answers with the stock cube's box and centre times 2, face areas times 4, face lengths times 2, the coefficient unchanged; the stock entry is untouched.

Results: quick tier green (ModHost.Native 676 passed, 8 skipped; Data 1399; Sim 6375 passed, 1 skipped; 0 failed). Targeted tests green (48). `dotnet build Periapsis.sln --no-incremental` and `godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.

Harness: `editor-part-mods -mods-tweakscale` on the read-only `KSP-modtest` (mods `000_Harmony, 999_KSP-Recall, 999_Scale_Redist.dll, TweakScale, ModuleManager`, `PERIAPSIS_TWEAKSCALE_PART=solidBooster_sm_v2`, value 200, `-sun-elevation 80`, `--max-fps 30`). The first launch stalled in the native mod host's surface-map loading (Laythe took 1,118 s on a loaded machine) and was abandoned; the second run completed and launched the craft (`launchedLanded` true). Its thrust shot after the resume and stage press read 682,253,241.9 N. The stock-thrust value of the same craft was not measured in this run, so the number alone does not show the fix.

The flame is not checked in a picture: `C:/tmp/2184-run2/editor-tweakscale-thrust.png` is from inside the craft's body at 518 m with no flame in view, so the plume change is unverified visually. Known-bugs keeps the picture, the lights and the deflected drag cube open.

## Not done

- The flame's picture of a resized engine firing (needs a camera on the engine; the existing scenario's shot does not show it).
- The part lights of a resized part were not measured.
- A control surface's deflected drag cube (`DragCubeBlend.ForDeflection`, looked up by part name) and the static, shell and override cubes of `DragOcclusion` stay at stock size.

**Fixes:** the known-bugs entry "A resized part in flight: plume, drag and a resumed engine's thrust stay at stock size (plan 2168)" is narrowed: its resumed-thrust line, its aft-extent and base-drag-cube lines are deleted; the plume line is kept (the flame's size is changed, its picture is not checked), the lights and deflected cube lines are kept.
