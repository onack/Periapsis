# Plan 2275 task: reach SCANsat's scaled-space texture path

Companion to `2275-scansat-scaled-texture.md`. Done on branch `2275-scansat-scaled-texture`.

1. Read `known-bugs.md`'s P3 entry, plans 2237 and 2241.
2. Extended `ScansatFlightCheck` (`godot/Scripts/Harness/Flight/ScansatFlightCheck.cs`): a projection toggle at 22 s
   (`ToggleBigMapProjection`), a big map picture before (26 s) and after (36 s) the body change, the body change to Mun at 30 s
   (`ChangeBigMapBody`, `SCANmap.setBody`, the stock `FlightGlobals.fetch.bodies`), and the camera list after it.
3. Added the copy diagnostic to the stub (`modhost/Stubs/UnityEngine.CoreModule/CameraRaster.cs` `NoteCopy`, called from
   `Graphics.Blit` in `Camera.cs` and `Texture2D.ReadPixels` in `Rendering.cs`). It counts and logs the first 20 calls under
   `PERIAPSIS_CAMERA_DIAG=1`; the copy itself is not performed, as before.
4. Four `scansat-flight` runs (`C:/tmp/w2275-run1` to `run4`), each with `PERIAPSIS_CAMERA_DIAG=1`, `PERIAPSIS_MODHOST_NATIVE=1`,
   `--max-fps 30 --audio-driver Dummy`, fresh temp saves, mods from a private copy. Run 1 had a bug (the body name was compared
   as a wrapped string, so no target was found); it was killed. Runs 2 to 4 found Mun.
5. Counted `[camera-diag]` lines (zero in every run), `Blit`/`ReadPixels` calls (zero in runs 3 and 4), and the stub's five cameras
   (no render-texture target).
6. Looked at the before and after pictures (run 4): the projection checkbox is ticked and a body-shaped overlay appears; neither
   shows a scaled-space texture, and the title stays Kerbin after the change.
7. No change to `CameraRaster`'s layer rule; no `Graphics.Blit` implementation (no copy call was reached).
8. `known-bugs.md`: the P3 entry stays open, with the measurement in place of the question.
9. Not done: a scenario that reaches `CacheScaledSpaceTexture` (see the plan's Open section); the body-change title not redrawing.
