# Plan 2237: KIS portrait camera (diagnostic reaches the log; the picture is partly fixed)

**Status:** branch `2237-kis-portrait-camera` (from `origin/main`), committed, not pushed or merged. Step 1 (the diagnostic) is done. Step 2 found the camera and removed the bodies from its picture; the helmet still fills the frame, so the portrait is not fixed. Step 3 (the Vessel properties dialog) holds in the run.

## Problem

Plan 2236 left the KIS person's portrait as a grey helmet octagon and the camera diagnostic (`PERIAPSIS_CAMERA_DIAG=1`) silent in the harness log. The owner's original shows the head small and centred, seen from the front.

## Step 1: why the diagnostic lines were lost

Three causes, found in order:

1. **Info lines are dropped by the head's sink.** The camera lines are kind `Info` (`CameraRaster.DiagnosticLine` calls the engine runtime's `LogSink`). `godot/Scripts/Boot.cs`, where the native provider's `Log` is set, prints an `Info` line only when `PERIAPSIS_MOD_LOG=info` (`ModInfoLines`). Plan 2236's run had only `PERIAPSIS_CAMERA_DIAG=1`, so every line was dropped. Confirmed: run 1 has zero `[modhost-native]` lines. The sink is the same instance as the world's runtime (`EngineRuntime.Reset()` in `NativeWorld`).
2. **The portrait camera's name never matched.** The per-camera line tested `cam.gameObject.name.StartsWith("KASCam")`, and it was capped at 40 lines. Run 1 logged no `KASCam` camera at all, because the names are `KASCamItem<n>` and the icon cameras (`KASCamItem2`, `4`, …) filled the cap first. Run 1's camera lines were all icon cameras (target `''`), not the portrait.
3. **The portrait camera is then named.** With the sink and the name test fixed, run 2 logs `KASCamItem6` and `KASCamItem8` (parent `kerbalEVA`, the portrait pair).

## Step 2: which camera draws the portrait, and what it draws

From run 2's diagnostic (`godot.log`, the `KASCamItem6` line):

- Camera `KASCamItem6` (and its twin `KASCamItem8`), parent `kerbalEVA`, local (0, 0.35, 0.7), local Euler (0, 180, 0), orthographic size 0.35, near 0.3, far 1, culling `0xFFFFFFFF` (every layer; KIS does not set the mask, the stub's default is -1).
- It drew six body spheres (`Sun`, `Eeloo`, `Jool`, `Dres`, `Duna`, `Kerbin`, 117 vertices each, all on layer 0) covering 61.9% of the picture. The bodies' scaled-space objects (`StockSystemPrefab.ScaledVersionOf`) sit within about 1.7 m of the stand-in, because the stub has no orbital placement for them. The grey was these spheres.
- Run 3, with the bodies excluded, draws the stand-in's own meshes (`collider`, `octoBody` 530 vertices, `tapas`). `octoBody` is the helmet, at view depth 0.98 to 1.71 m: past the far plane (1 m) for part of it, and the helmet fills the frame. The picture still shows the grey helmet octagon.

So the octagon is the helmet itself, at about 1 m from the camera, not a body. The camera's world pose is turned away from the figure's front (forward (-0.65, 0.10, 0.75)), and the helmet is not at the camera's centre. Why the helmet sits 1 m out is not known: it is the figure's placement or facing on the stand-in (a part-frame question, not a camera-setting one), and that is what is left.

## Changes

- `godot/Scripts/Boot.cs`: the native provider's log sink prints a `[camera-diag]` `Info` line on its own (`[modhost-native]`), without `PERIAPSIS_MOD_LOG=info`.
- `modhost/Stubs/UnityEngine.CoreModule/CameraRaster.cs`:
  - the per-camera diagnostic logs the first draw of each camera name, whatever the name (`LoggedCameraNames`), and only with `PERIAPSIS_CAMERA_DIAG=1` (cap unchanged, 40);
  - `ScaledSpaceLayer` (10): a renderer on that layer is not drawn by a world camera, as the stock main camera culls that layer. The stub's body objects are on it.
- `modhost/Runtime/StockSystemPrefab.cs`: `ScaledVersionOf` puts a body's scaled-space object on `CameraRaster.ScaledSpaceLayer`.

Risk: any mod camera that drew a body's scaled-space sphere from the world now does not. Only the portrait's picture is checked; a mod that draws a planet from its own camera should be looked at.

## Step 3: Vessel properties dialog over the container window

The part sweep closes the Vessel properties dialog (`RenameDialog`, plan 2235) by its Cancel, when the dialog holds focus. Run 2's log: `part sweep closed the rename dialog the press opened (Cancel)`, and `kis-backpack-open.png` shows the container window with no dialog over it. No change was made. Plan 2236's run 6 picture had the dialog; the focus-based close is the current evidence it is handled. If it reappears, the next step is to cancel every open `RenameDialog` in the scene tree rather than only the focused one.

## Verification

Runs (all `-harness editor-part-mods -mods-part-sweep 1 -mods KIS -mods-kis-gui -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench`, `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_CAMERA_DIAG=1`, `--max-fps 30 --audio-driver Dummy`, fresh temp `-saves`):

| Run | Head | Camera lines in `godot.log` | Portrait picture |
|---|---|---|---|
| 1 (`C:/tmp/w2237-run1`) | before the sink fix | 0 | octagon |
| 2 (`C:/tmp/w2237-run2`) | sink fix, name widened | 9 (`KASCamItem6`, `8` are the portrait) | octagon, bodies drawn |
| 3 (`C:/tmp/w2237-run3`) | + scaled-space layer | 9 (the portrait draws `octoBody`, `collider`, `tapas`) | octagon (the helmet) |

Pictures: `C:/tmp/w2237-run3/out/kis-wrench-in-backpack.png` (the portrait is the helmet, the window reads `Mass: 96.0 kg`), `C:/tmp/w2237-run1/out/kis-backpack-open.png` (no dialog over the container).

Tests: quick tier on the branch: Data 1405 passed; Sim 6384 passed, 1 skipped; ModHost.Native 681 passed, 1 failed, 8 skipped. The failure is `ModDependenciesCacheTests.A_second_read_opens_no_header_and_a_changed_dll_is_read_again`, a file lock on `deps.txt.tmp` by another process; the class passes when rerun alone (targeted filter: ModHost 36 passed, 43 skipped (install-backed), 0 failed).

Godot build: `dotnet build godot/Periapsis.Godot.csproj` 0 warnings at the baseline (2237's worktree, before changes); the build after the changes is rerun in the hand-back.

## Owner checks

Add to `docs/plans/owner-test-list.md`: whether a planet is ever drawn from a camera of a mod (the scaled-space change) and what the original's portrait framing is (the head small, from the front).
