# Plan 2236 task: KIS person mass and portrait diagnostic

Plan: `docs/plans/2236-kis-portrait-mass.md`.

## Files

- `sim/Physics/EvaMotion.cs`: `DryMassKg` 90.0 to 94.0, with the install value named.
- `modhost/Runtime/NativeModuleProvider.KisFlight.cs`: `KerbalEvaMassTonnes` from `EvaMotion.DryMassKg`.
- `modhost/Stubs/UnityEngine.CoreModule/CameraRaster.cs`: `[camera-diag]` lines for `KASCam*` cameras and for each picture drawn (`DiagnosticLine`, the runtime's log sink). The lines do not yet reach the harness log (see the plan's "Still open").
- `godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs`: a Rename Vessel dialog left open is cancelled before the Tab (backpack key).
- `docs/analysis-tools/modil/Program.cs`: float and double operands printed.
- `docs/plans/known-bugs.md`: the backpack-key sentence is deleted; the portrait sentences are narrowed.
- `docs/plans/owner-test-list.md`: one item for the mass and the portrait.
- `docs/plans/2236-kis-portrait-mass.md`, this file.

## Steps done

1. Read the KIS portrait camera's constants from `KIS.dll`'s IL with the `modil` tool (no decompiled source).
2. Traced the mass: window reads `KerbalEvaMassTonnes` (0.094 t, plan 2227); sim `DryMassKg` 90 kg. Install `Physics.cfg` `perCommandSeatReduction` 0.094 matches the window, so the sim now uses 94 kg.
3. Tried a head-centring change to the stand-in figure; no visible change; reverted.
4. Added the camera diagnostic; it still writes nothing the harness log shows.
5. Fixed the harness's Tab step (cancel the Rename Vessel dialog); the person window opens.
6. Ran the KIS GUI harness six times (`-harness editor-part-mods -mods-part-sweep 1 -mods KIS -mods-kis-gui`, `PERIAPSIS_MODHOST_NATIVE=1`, `--max-fps 30`, `--audio-driver Dummy`, fresh folders). Pictures under `C:/tmp/w2236-run2/out`, `C:/tmp/w2236-run3/out`, `C:/tmp/w2236-run6/out`.

## Left for later

- Portrait pose: the camera's log line does not reach the harness log. Find why (LogSink path or the refresh path for this scenario), then pick the pose fix from the evidence.
- The part-sweep harness leaves the Vessel properties dialog open over the container window (run 6 picture).
