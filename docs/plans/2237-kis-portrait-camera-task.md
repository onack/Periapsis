# Plan 2237 task: KIS portrait camera

Companion to `2237-kis-portrait-camera.md`. Done on branch `2237-kis-portrait-camera`.

1. Diagnostic reaches the log: `godot/Scripts/Boot.cs` prints `[camera-diag]` Info lines on their own (the native sink drops Info lines unless `PERIAPSIS_MOD_LOG=info`).
2. Per-camera diagnostic logs the first draw of each camera name (not only `KASCam*`), `modhost/Stubs/UnityEngine.CoreModule/CameraRaster.cs`.
3. Bodies' scaled-space objects go on layer `CameraRaster.ScaledSpaceLayer` (10) in `modhost/Runtime/StockSystemPrefab.cs`, and the rasteriser skips that layer for world cameras.
4. Known-bugs entry for the KIS portrait updated: the camera is `KASCamItem6`/`8`, the open question is the helmet's placement about 1 m from the camera.
5. Harness runs 1 to 3 (see the plan's table). Picture checked by eye: the portrait is the helmet, not the body spheres.
6. Quick tier and related ModHost tests run; one unrelated file-lock flake in `ModDependenciesCacheTests`.

Not done: the portrait's framing (helmet about 1 m out, not centred); owner-test-list item.
