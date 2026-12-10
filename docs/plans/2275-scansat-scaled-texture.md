# Plan 2275: does SCANsat's scaled-space texture path need layer 10? (not reached; no rule change)

**Status:** branch `2275-scansat-scaled-texture` (from `origin/main`), committed, not pushed. Measured negative result for the
open question in `known-bugs.md` (the P3 SCANsat entry, plans 2237 and 2241). No change to `CameraRaster`'s layer rule.

## Question

Plan 2237 made every world camera skip layer 10 (`CameraRaster.ScaledSpaceLayer`). Plan 2241 measured that no SCANsat picture
in `scansat-flight` is drawn by a camera, but `SCANsat.dll` references `set_targetTexture`, `Blit`, `ReadPixels`, `RenderTexture`
and `CacheScaledSpaceTexture` (with `x_ScaledSpaceOnDemand_LoadTextures` and `readableScaledSpaceMaps`), and no scenario reached
that path. If a render-texture camera draws the body there, the layer-10 skip would cut its picture. If the copy goes through
`Graphics.Blit`, the stub's no-op would leave the readable copy empty.

## Method

Harness `-harness scansat-flight` (`ScansatFlightCheck`, extended in its topic file). Mods `SCANsat,KerbalEngineer` from a private
copy of the modtest install, `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_CAMERA_DIAG=1`, `--max-fps 30 --audio-driver Dummy`, fresh
temp `-saves`, `-content-settings` and `-game-settings`.

Additions to the scenario (kept; read-only except the two steps named):

- **Projection toggle at 22 s:** the big map's "Projection" checkbox, clicked through the GUI input the toolbar toggles use
  (`ToggleBigMapProjection`). Its window is `Canvas:SCAN_BigMap`; the click was taken.
- **Big map pictures before and after the body change:** `scansat-flight-bigmap-before.png` at 26 s, `-after.png` at 36 s.
- **Body change at 30 s:** `SCANmap.setBody` with `FlightGlobals.fetch.bodies` (Kerbin to Mun), then the stub's camera list.
- **Stub copy diagnostic:** `CameraRaster.NoteCopy` counts `Graphics.Blit` and `Texture2D.ReadPixels` calls and logs the first 20
  as `[camera-diag]` lines under `PERIAPSIS_CAMERA_DIAG=1`. It performs no copy (the stub's behaviour is unchanged).

## Findings (measured)

Four runs, all `scansat-flight` with the same mod set. Logs under `C:/tmp/w2275-run1` to `C:/tmp/w2275-run4`.

| Run | What it did | `[camera-diag]` lines | Blit / ReadPixels calls | Result |
|---|---|---|---|---|
| 1 | Body change; a bug kept the target at `none` (name compare on a wrapped string); killed at 60 s | 0 | not measured (no copy diagnostic yet) | target not found, no change made |
| 2 | Body change fixed: Kerbin to Mun at 30 s | 0 | not measured | `setBody` returned; the big map's title still reads Kerbin in the 36 s picture |
| 3 | Copy diagnostic added; body change | 0 | 0 | SCANsat made no copy call in 70 s |
| 4 | Projection toggled (22 s), then body change (30 s) | 0 | 0 | projection checkbox ticked in the 26 s and 36 s pictures; a body-shaped overlay appears in the top left of the altimetry panel; no camera, no copy |

Stub cameras at 30 s (run 2 and 3, and the 10 s and 60 s probes): five cameras (`FlightCamera`, `Camera 00`, `Camera 01`,
`Camera ScaledSpace`, `Landscape Camera`). All have culling mask `0xFFFFFFFF` (layer 10 in), and none has a target texture.

Reading: in this scenario the path that calls `CacheScaledSpaceTexture` is not entered. Neither the projection toggle nor the
body change reaches a render-texture camera, nor a `Blit` or `ReadPixels`. The `Blit`/`ReadPixels` counts are zero, so there is
no evidence that a copy through the stub's no-op matters in this scenario.

Screenshots (the same scenario in runs 2 and 4; run 4 has the projection ticked):

- before (run 4, projection on, Kerbin): `C:/tmp/w2275-run4/out/scansat-flight-bigmap-before.png`
- after (run 4, body change to Mun, title still Kerbin): `C:/tmp/w2275-run4/out/scansat-flight-bigmap-after.png`
- run 2 (projection off, body change): `C:/tmp/w2275-run2/out/scansat-flight-bigmap-before.png`, `-after.png`

The before and after pictures differ only by the projection checkbox and the overlay; neither shows a scaled-space texture of the
body. The zoom, map and engineer pictures of the scenario are in the same folders.

## Decision

- **No layer rule change.** `CameraRaster` skips layer 10 for every world camera, as plan 2237 set. No render-texture camera
  drew a body in any run, so there is no per-camera exception to add.
- **No `Graphics.Blit` implementation.** No copy call reached the stub, so a pixel copy would be untested.
- The copy diagnostic (`NoteCopy`) stays: it names any `Blit` or `ReadPixels` a later scenario reaches.
- `known-bugs.md`: the entry stays open (the path is still not reached), with the measurement in place of the open question.

## Open

- Which SCANsat action calls `CacheScaledSpaceTexture`: not found by these four runs. Candidates not tried: the zoom map's own
  body (`zoomMapBodyScaledSpace`), the on-demand unload setting (`unloadOnDemandScaledSpace`), a body that has no scaled-space
  texture loaded yet (the first run of a body after a fresh start), or the map's projection with a body that is not Kerbin.
- The body change did not change the big map's title in run 2 or 4. The `setBody` call returns; whether the map then redraws is
  not checked.
- The stub's `Graphics.Blit` and `Texture2D.ReadPixels` are still no-ops. They matter only if a reached path copies through them.

## Verification

- Godot build (`dotnet build godot/Periapsis.Godot.csproj`): 0 warnings, 0 errors (the final build is in the hand-back).
- Quick tier: `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` (in the hand-back).
- No test covers the new harness steps; they are harness code, and the scenario is the check.
