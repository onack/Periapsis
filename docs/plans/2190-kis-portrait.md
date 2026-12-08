# Plan 2190: KIS portrait shows the kerbal

**Status:** implemented on branch `2190-kis-portrait` (from `origin/main`), committed, not pushed. The person's inventory window was not photographed (see Outcome).

## Problem

KIS takes the portrait of a person (and a container's picture) from a camera that renders the part's model into a texture (`CameraRaster` draws the mesh renderers on the camera's layers). The stand-in kerbal part had bones (`EnsureKerbalRig`) and an empty helmet object but no mesh and no texture; the figure the player sees is drawn by the head from `CrewFigureReader`'s prefab, not from the part. So the portrait was empty or showed whatever else the camera saw (plan 2128, `known-bugs.md`).

## Change

- **The stand-in part carries the figure.** `modhost/Runtime/NativeModuleProvider.KerbalFigure.cs`: `EnsureKerbalFigure(part, female)` adds a `figure` object under the part's transform, built from the walking prefab of the install's player file (`CrewFigureReader.Read`, the one the head draws). Each drawn node (the head's rule, `CrewFigureVisibility.IsHidden` and the active flags above it) gets a `MeshFilter` and `MeshRenderer` with its vertices as a static mesh (`NativePartHost.MeshOf`), and its `_MainTex` skin texture decoded to RGBA (`FacilityTextureDecoder`, `BundleTextures.Pixels`, rows flipped as `DdsTextureFile` does).
- **Skinned meshes are drawn at rest.** The rasteriser draws mesh renderers only, so a skinned mesh is a static mesh of its bind-pose vertices. The bones the head sends still go to the stand-in's own bones; the portrait is the rest figure.
- **Off the main thread.** The read and the texture decode run on a worker (`Task.Run`, one per data folder and sex). The part gets its objects on a later step, once the worker has finished; the main thread builds GameObjects and Unity textures only.
- **Sex in the sim record.** `ExternalEvaState` gains `Female` (default false), set in `DemoFreePlaySession.ExternalEvaOf` from the roster, so the portrait is the person's own figure.
- **Install folder.** `NativeModuleProvider` sets `KerbalFigureDataDirectory` (`<install>/KSP_x64_Data`) in its constructor; the figure is read from there.
- **Shared rule.** `CrewFigureVisibility` moved from `godot/Scripts/CrewFigureActor.cs` to `data/Scene/CrewFigureVisibility.cs` (same logic, namespace `Periapsis.Data.Scene`) so the mod host can use it. The head's two callers are unchanged in behaviour.
- `NativeWorld.MeshOf` is `internal` (was `private`) for the figure builder.

No hand-port of KIS (plan 1728): the figure is the install's own prefab, drawn by the existing stand-in machinery.

## Tests

- `modhost/Tests/KerbalFigureStandInTests.cs` (`KisCorpusFact`, needs `PERIAPSIS_MOD_CORPUS`): after a bounded wait the stand-in kerbal has more than 20 drawn `MeshRenderer`s with a mesh, one has a main texture with pixels, the bones are still there, and a second step adds no second figure. Passes against `KSP-modtest` (12 of 12 in the filter run, 0 skipped for this class).
- Quick tier, whole solution: `Periapsis.ModHost.Native.Tests` 679 passed (8 skipped, install-backed), `Periapsis.Data.Tests` 1399 passed, `Periapsis.Sim.Tests` 6375 passed (1 skipped). Three `Passed!` lines.
- `--no-incremental` builds of the modhost test project and `godot/Periapsis.Godot.csproj`: 0 warnings.

## Picture check

A throwaway test (deleted, not committed) rendered the stand-in part with a camera at 2.2 m, 30 degrees field of view, through `CameraRaster`, the same path KIS's portrait camera uses. The picture (`C:/tmp/w2190-run/figure-portrait.png`) shows the kerbal: the white and red suit with its skin texture, arms, legs and backpack, the helmet cut off at the top of the frame. The feet are at the part's origin, the same place the head puts the feet of the drawn figure. KIS frames its own camera, so the framing in the window may differ.

## Outcome

- Done: the stand-in kerbal part has the figure's meshes and skin texture; a camera render of it shows the kerbal (picture above).
- **Not done: the person's KIS inventory window has not been photographed.** Two `-harness editor-part-mods -mods-kis-gui -mods-kis-fps 1` runs against `KSP-modtest` (`-mods KIS`, the mod set was empty without it) reached the launch and the container's window (`partsweep-KIS_Container2-...png`), but neither reached the person's window (`kis-backpack-open.png` never written; the `kisFps` block did not run). The run that skipped the presses (`-mods-skip-presses`) ended earlier still without it. The window picture is the remaining check.
- **Not done: the helmet.** The figure's own helmet pieces are drawn whatever the helmet state; Remove Helmet hides only the stand-in's helmet object. A later step can set the figure's `helmet01/helmet` and `helmet01/visor` nodes from `ExternalEvaState.Helmet`.
- Cost: the figure read and the skin decode (a 2048 x 2048 texture) run on a worker; the first step after a person goes outside builds the objects (a few ms; 100 nodes). The worker's time is not measured here.

## Fixes

`known-bugs.md`: the entry "the person's portrait in the inventory window is not the kerbal (plan 2128)" is narrowed to the remaining items (the window's picture, the helmet, the rest pose); its solved part is deleted.
