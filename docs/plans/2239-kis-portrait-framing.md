# Plan 2239: KIS portrait framing (the octagon was an icon prefab; the head is centred)

**Status:** branch `2239-kis-portrait-framing` (from `origin/main`), committed, not pushed or merged. The octagon is gone and the helmet is centred from the front. The head is still larger than the original's (see Open).

## Problem

Plan 2237 left the KIS person's portrait (`KASCamItem6`/`8`, parent `kerbalEVA`, part-local (0, 0.35, 0.7), Euler (0, 180, 0), orthographic 0.35, near 0.3, far 1) as a grey octagon. Its helmet was logged at 0.98 to 1.71 m view depth, past the far plane, and the camera's forward was turned away from the figure's front. The owner's original shows the head small, centred and seen from the front.

## Cause

Two separate things, found in order with `PERIAPSIS_CAMERA_DIAG=1` (the figure and the drawn list now reach the log, see below):

1. **The octagon is not the person.** The portrait camera has every layer in its mask (KIS does not set one), so it draws every mesh renderer in the world. The drawn list (`CameraRaster` diagnostic, now with each renderer's path) named the octagon's meshes `icon/model/probeCoreOcto_v2/model/octo/octoBody`: the part's editor icon prefab (`NativeWorld.IconPrefabOf`, `AvailablePart.iconPrefab`, a copy of the pod's model). It was an active object at the world origin on layer 0, about 1 m from the portrait camera. The stock icon is an asset, not a scene object, so nothing in the scene draws it. Run 1's and run 2's earlier reading of the helmet as the figure's `octoBody` was wrong: the figure's own nodes (`helmet`, `visor`, `headMesh02`, `body01`) were never in the octagon's list.
2. **The figure's head was above the frame's centre.** The walking figure's origin is at its hips (the head's build log: "feet 0,262 m below the origin"). Its head pieces span y 0.34 to 0.91 m in the part frame (centre about 0.62), while the camera's picture spans y 0 to 0.7 m. Its helmet was in the top of the frame and the face was cut. The figure faces +Z in the model's numbers, which is the camera's side (the camera at +0.7 m looks back along -Z), so the figure's facing was right; it is an offset, not a turn. Its helmet and visor are centred on x and z (x ±0.3, z about 0), so no rotation or handedness change was needed.

Plan 2236's `CentreHeadOnPortrait` attempt "made no difference" because the icon prefab covered the picture; with the icon out of the scene the offset shows.

## Changes

- `modhost/Runtime/NativeWorld.cs` (`IconPrefabOf`): the icon prefab is inactive (`SetActive(false)`), as the original's icon asset is. A copy made from it is active when its maker activates it. Part-list pictures in the editor (`partsweep-editor.png`) still show every icon.
- `modhost/Runtime/NativeModuleProvider.KerbalFigure.cs`:
  - `CentreHeadOnPortrait` (called once when the figure is built): the centre of the helmet and visor pieces' vertices, in the figure's own frame, is moved onto (0, `PortraitCentreHeight` = 0.35, 0), the KIS portrait camera's centre line. The figure is a child of the part, so only its own offset changes; bones and the part's other models are not moved.
  - `FigureFrameDiagnostic` (only with `PERIAPSIS_CAMERA_DIAG=1`): one `[camera-diag] figure of part` line per built figure: the part's euler and scale, the bones, the drawn nodes' origins and the head pieces' vertex bounds in the part's frame, and the part's own children. It walks each point up its local transforms, not through the world transform.
- `modhost/Stubs/UnityEngine.CoreModule/CameraRaster.cs`: the per-camera diagnostic's drawn list names each renderer's path (`PathOf`), so a picture's objects can be traced to the object that made them.
- `godot/Scripts/Boot.cs` is not changed. The figure line starts with `[camera-diag]`, the prefix the head's log sink keeps (plan 2237). The first attempt with `[figure-diag]` was dropped by that sink.

Plan 2237's scaled-space change (`StockSystemPrefab`, `CameraRaster.ScaledSpaceLayer`) is unchanged. See the risk below.

## Verification

Runs, all `-harness editor-part-mods -mods-part-sweep 1 -mods KIS -mods-kis-gui -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench`, install and corpus `C:/tmp/ksp-modtest-copy`, `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_CAMERA_DIAG=1`, `--max-fps 30 --audio-driver Dummy`, fresh temp saves, background, `--log-file` in each run folder:

| Run | Change | Portrait picture | Note |
|---|---|---|---|
| 1 (`C:/tmp/w2239-run1`) | baseline (2237 head) | octagon | the portrait's drawn list in the log |
| 2 to 4 | diagnostic only | octagon | figure line dropped by the head's sink (run 2), then printed (run 3), part's children (run 4) |
| 5 (`C:/tmp/w2239-run5`) | path in the drawn list | octagon | `icon/model/probeCoreOcto_v2/...` named |
| 6 (`C:/tmp/w2239-run6`) | icon inactive | the figure: suit and helmet, face cut at the top | `vertex bounds`: helmet y 0.34 to 0.91 |
| 7 (`C:/tmp/w2239-run7`) | + head centred | helmet and visor centred, seen from the front | `vertex bounds`: helmet y 0.07 to 0.63 (centre 0.35) |

Pictures: `C:/tmp/w2239-run7/out/kis-wrench-in-backpack.png` (the portrait, the window reads `Mass: 96.0 kg`), `C:/tmp/w2239-run7/out/partsweep-editor.png` (part-list icons still drawn), `C:/tmp/w2239-run1/out/kis-wrench-in-backpack.png` (the octagon, for comparison).

Tests and build: see the hand-back.

## Risk: plan 2237's scaled-space skip

`CameraRaster` draws no renderer on `ScaledSpaceLayer` (10) for any camera, and the bodies' scaled-space objects are on it. That is right for the stock main camera, and it kept the six body spheres out of the portrait (run 2 of plan 2237: 61.9 % coverage by spheres). But a mod camera that draws a planet from a mask that includes layer 10 would now lose its picture. `SCANsat.dll` references `ScaledSpace` (`SCANsat/Plugins/SCANsat.dll` in the modtest copy). Not checked by picture: the harness has no SCANsat map scenario, and this branch did not run one. Open: a picture of SCANsat's map view (or a check of which cameras draw a body) before the layer rule is kept.

## Open

- **Head size.** The helmet is about 0.6 m across in a 0.7 m picture (KIS's orthographic size 0.35 is fixed by KIS). The original's head is small, so either the original's figure is smaller or its camera is wider; the install's data does not settle which. An owner check is in `owner-test-list.md` (the portrait framing item).
- **The walking figure is not the stock part model's figure.** The stand-in's stock model is not drawn in the portrait (only the icon was, and it is out now), so the portrait is the walking figure from `CrewFigureReader`. Whether the original's portrait is the same figure is not known (`[H]`).
- **Scaled-space layer rule** (see Risk).
- The figure moves down by 0.27 m in the part's frame; its feet are now about 0.54 m below the part origin. Nothing in the harness reads the figure's feet, but a mod that reads a part's model extent (a bounds check) would see it.
