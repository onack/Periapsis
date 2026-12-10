# Plan 2236: KIS person mass and portrait camera

**Status:** branch `2236-kis-portrait-mass` (from `origin/main`), committed, not pushed or merged. Mass: fixed and consistent with the install. Portrait: still open (pose read, not yet the cause).

## Problem

Two numbers and one picture of the person in Kerbal Inventory System (KIS), after plan 2227:

1. **Mass.** The sim's person was 90 kg dry (`EvaMotion.DryMassKg`) plus 25 kg of jetpack propellant, about 115 kg, while KIS's inventory window reads 94.0 kg for the same person (the originals' value, plan 2227).
2. **Portrait.** The window's portrait is a grey helmet octagon, close up and side-on. The original shows the head small and centred, seen from the front, with the face visible through the visor (owner's screenshot, 2026-12-09).
3. **Diagnostic.** `PERIAPSIS_CAMERA_DIAG=1` was meant to log the portrait camera's pose and target. In plan 2227's runs it logged nothing.

## Cause (mass)

The install's `Physics.cfg` has `perCommandSeatReduction = 0.094` (the comment reads "the kerbal, parachute and jetpack"). KIS's window reads the same 94.0 kg (`KerbalEvaMassTonnes`, plan 2227). The sim's own 90 kg was a guess [H]: no install value was behind it.

## Change (mass)

- `sim/Physics/EvaMotion.cs`: `DryMassKg` 90.0 becomes 94.0, with a comment naming the install value. The propellant is on top of it. `JetpackThrustNewtons` and `JumpImpulseNewtonSeconds` derive from this number and move with it.
- `modhost/Runtime/NativeModuleProvider.KisFlight.cs`: `KerbalEvaMassTonnes` is `EvaMotion.DryMassKg / 1000.0` (was the literal 0.094), so the window and the sim read one constant.

Judgement, to check: the window's 94 kg is treated as the person's dry mass with propellant on top. A full 5-unit jetpack (25 kg) gives an EVA total of 119 kg.

## Verified (mass)

- `C:/tmp/w2236-run6/out/kis-wrench-in-backpack.png`: `Tamon Glenton | Pilot`, `Mass: 96.0 kg` with a wrench in the backpack (94.0 + 2.0). Before the wrench the window reads 94.0 kg (plan 2227's picture, `C:/tmp/w2227-run3/out/kis-wrench-in-backpack.png`).

## Change (portrait diagnostic and harness)

- `modhost/Stubs/UnityEngine.CoreModule/CameraRaster.cs`:
  - `RenderCore` writes a `[camera-diag]` line for each `KASCam*` camera it draws (name, parent, local position and Euler, target and size, the notes of the render).
  - `Refresh` writes a `[camera-diag] draw of target` line for each picture drawn, with the cameras aimed at it (by name), so a portrait that is never drawn shows as "0 camera(s) aimed at it".
  - The lines go through `DiagnosticLine`, the engine runtime's `LogSink`, with stderr as the fallback. The change is that the lines are no longer lost in the harness log. In run 6 they still did not appear (see below).
- `godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs`: before the Tab (backpack key) step, a Rename Vessel dialog left open by the part sweep is cancelled. Without this the Tab was swallowed and the person's window did not open (`showGui False`). Run 2 and run 6 open the window: `C:/tmp/w2236-run6/out/kis-wrench-in-backpack.png`.
- `docs/analysis-tools/modil/Program.cs`: the IL dump prints float and double operands (`ldc.r4`/`ldc.r8`), which read the portrait camera's constants from KIS's `MakeKerbalAvatar`.

## Portrait: what is known and what is not

- Pose, from KIS's IL (`MakeKerbalAvatar`): the camera sits at the part's local (0, 0.35, 0.7), Euler (0, 180, 0), orthographic with a half height of 0.35, far 1, near 0.3 (the default), clear to a solid colour. The render texture is the size KIS asks for.
- Not solved: the portrait still shows the grey helmet octagon. Six pictures of the window show the same octagon (2227 run 3, 2236 runs 2 to 6).
- Tried and reverted: `CentreHeadOnPortrait` moved the stand-in's figure so its helmet centre sat on the camera's centre (0, 0.35, 0). It made no visible difference in the picture and was taken out.
- Still open: the camera diagnostic does not reach the harness log. Run 6 had `PERIAPSIS_CAMERA_DIAG=1` and `LogSink` routing, yet `godot.log` has no `[camera-diag]` line, not even the per-draw one, so either the lines are dropped before the log or the refresh path is not taken in this scenario. Until a line appears, which camera draws the portrait and from where is unknown, and the pose fix cannot be chosen.
- A harness leftover, not a KIS defect: in run 6 the picture of the container's window (`kis-backpack-open.png`) shows the Vessel properties dialog open over it. The new cancel step only closes the Rename Vessel dialog.

## Fixes

**Fixes:** the sim's person dry mass (90 kg, a guess) is now the install's 94 kg, the same number KIS's window reads; `known-bugs.md`'s "Still open, found by plan 2232" backpack-key sentence (the Tab opens the person's window once the rename dialog is cancelled; run 6 picture above).

## Tests

- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`, on the final tree): Data 1405 passed, 0 failed; Sim 6384 passed, 1 skipped; ModHost.Native 682 passed, 8 skipped.
- Build: `dotnet build Periapsis.sln --no-incremental` reports 0 warnings, 0 errors. The Godot head is built separately (see the report).

## Owner checks

See `docs/plans/owner-test-list.md`, item "Person's mass and portrait (plan 2236)".
