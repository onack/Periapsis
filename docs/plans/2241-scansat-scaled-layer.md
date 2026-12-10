# Plan 2241: does SCANsat draw the scaled-space layer? (measured: no picture of its own does)

**Status:** branch `2241-scansat-scaled-layer` (from `origin/main`, which has plan 2239), not committed or pushed when this was written. Measured negative result; no rule change.

## Question

Plan 2237 made `CameraRaster` skip renderers on layer 10 (`ScaledSpaceLayer`, the bodies' scaled-space objects) for every world camera, so the KIS portrait stopped drawing six body spheres. Plan 2239 flagged the risk: `SCANsat.dll` references `ScaledSpace`, and a mod camera that draws a planet on purpose would lose its picture. Does any SCANsat camera or picture (its map, its big map, any render-to-texture) rely on drawing layer-10 objects?

## Method

Harness `-harness scansat-flight` (the existing scenario, `ScansatFlightCheck`): 100 km orbit, a one-part scanner craft (`scansat-radar-seasat-1`), `startScan` through the module, the rail button, the small map, the zoom map, the big map and Kerbal Engineer's readouts. Mod set `SCANsat,KerbalEngineer` from `C:/tmp/ksp-modtest-copy`, `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_CAMERA_DIAG=1`, `--max-fps 30 --audio-driver Dummy`, fresh temp saves.

Two additions to the scenario (`ScansatFlightCheck.LogCameras`, a read-only probe, kept):

- At the first probe (10 s) and at 60 s, every camera in the stub's list (`UnityEngine.Camera.allCameras`) is logged with its culling mask, whether layer 10 is in it, its target and whether it is enabled.

The existing `[camera-diag]` line is printed by `CameraRaster` for every world camera that renders into a render texture (the stub rasteriser).

## Findings (measured)

Runs in `C:/tmp/w2241-run1` (before the listing), `C:/tmp/w2241-run2` (listing failed: the stub is in another assembly), `C:/tmp/w2241-run3` (listing works), `C:/tmp/w2241-run4` (KIS positive control).

| Measurement | Result |
|---|---|
| `[camera-diag]` lines in the SCANsat run (run 1, 3) | 0. No world camera rendered into a render texture in any SCANsat map, big map, zoom map or engineer picture |
| Cameras in the stub's list (run 3, at 10 s and 60 s) | 5: `FlightCamera`, `Camera 00`, `Camera 01`, `Camera ScaledSpace`, `Landscape Camera` |
| Culling mask of each | `0xFFFFFFFF` (the stub default), so layer 10 is in every one. Not a mask a mod chose |
| Target of each | none (no render texture). The mask says nothing about use here |
| SCANsat pictures | the small map, the big map (altimetry, with coverage) and the zoom map drew; they are CPU textures, not camera renders |
| `SCANsat.dll` metadata strings | contain `Blit` (1), `set_targetTexture` (1), `RenderTexture` (3), `ReadPixels` (1), and the identifiers `CacheScaledSpaceTexture`, `x_ScaledSpaceOnDemand_LoadTextures`, `unloadOnDemandScaledSpace`, `readableScaledSpaceMaps` |
| KIS portrait positive control (run 4, `editor-part-mods` with KIS, plan 2239's command) | 8 `[camera-diag]` lines including `KASCamItem6` and `KASCamItem8` (the portrait pair); portrait picture is the helmet and visor, no octagon, no body spheres (`kis-wrench-in-backpack.png`) |

So: for every picture SCANsat draws in this scenario, no camera is involved and layer 10 is not drawn by anything. The diagnostic path reaches the log (the KIS positive control), so the zero in the SCANsat run is a real zero and not a dropped line.

## Decision

No rule change. `CameraRaster` keeps skipping layer 10 for every world camera. No mod camera in a harness run wants scaled space, and the camera named `Camera ScaledSpace` in the list has no render-texture target, so the rasteriser never draws it.

## Open (not measured here)

`SCANsat.dll` has a render-texture path that these scenarios do not reach: `set_targetTexture`, `Blit` and `ReadPixels` next to `CacheScaledSpaceTexture` and the on-demand scaled-space textures. It looks like a copy of a body's scaled-space texture into a readable render texture. Two consequences, neither checked:

- If that path calls `Camera.Render` on a render-texture camera, the layer-10 skip would matter for it (the picture would lose the body). The rule would then need a per-camera exception.
- The stub's `Graphics.Blit` is a no-op (`modhost/Stubs/UnityEngine.CoreModule/Camera.cs`), so if that path copies through `Blit`, the readable copy is empty in the harness whatever the layer rule says. That is a separate stub gap.

Which path runs, and when, is not known. A run that exercises the scaled-space texture cache (the big map's projection or a body change) with `PERIAPSIS_CAMERA_DIAG=1` would show whether a render-texture camera draws there.

## Verification

- Scenario pictures (run 3, the final listing run): `C:/tmp/w2241-run3/out/scansat-flight-map.png`, `scansat-flight-zoom.png`, `scansat-flight-engineer.png`, `harness-scansat-flight.png` (run 1's copies are the same scenario and match).
- KIS portrait (run 4): `C:/tmp/w2241-run4/out/kis-wrench-in-backpack.png`, log `C:/tmp/w2241-run4/godot.log`.
- Logs: `C:/tmp/w2241-run3/godot.log` (camera list), `C:/tmp/w2241-run4/godot.log` (camera-diag lines).
- Godot build: `dotnet build godot/Periapsis.Godot.csproj` 0 warnings (after the change).
- Tests: see the hand-back.

## Owner checks

Added to `docs/plans/owner-test-list.md`: none needed for the layer rule (the measurement is complete for the exercised paths). The open texture path is in `known-bugs.md`.
