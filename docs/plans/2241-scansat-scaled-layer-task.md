# Plan 2241 task: SCANsat and the scaled-space layer

Companion to `2241-scansat-scaled-layer.md`. Done on branch `2241-scansat-scaled-layer`.

1. Read plan 2237's rule (`CameraRaster.ScaledSpaceLayer`, skipped for every world camera) and plan 2239's risk note.
2. Ran the existing `-harness scansat-flight` (`ScansatFlightCheck`) with `PERIAPSIS_CAMERA_DIAG=1` and `SCANsat,KerbalEngineer` from the modtest copy, runs 1 and 3 (`C:/tmp/w2241-run1`, `C:/tmp/w2241-run3`).
3. Added `ScansatFlightCheck.LogCameras`: the stub's `Camera.allCameras` with masks, targets and enabled state, at 10 s and 60 s. Run 2 logged nothing (the stub is in another assembly; the lookup now scans the loaded assemblies).
4. Counted `[camera-diag]` lines in the SCANsat run (0) and in the KIS portrait run (8, the positive control; run 4).
5. Checked `SCANsat.dll` metadata strings for render-texture APIs (`Blit`, `set_targetTexture`, `ReadPixels`) and the scaled-space texture identifiers. Not exercised by the scenarios: recorded as open in the plan and in `known-bugs.md`.
6. No change to `CameraRaster`. The rule stays.
7. `known-bugs.md`: the open texture path entry added.
8. Quick tier and godot build: see the hand-back.
9. Not done: running the scaled-space texture path (big map projection or a body change) with the camera diagnostic; the stub's `Graphics.Blit` no-op as a stub gap.
