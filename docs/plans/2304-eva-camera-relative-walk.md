# Plan 2304: camera-relative walk for a person outside

**Branch:** `2304-eva-camera-walk`. **Owner report (2026-12-11):** on the ground a crew member outside uses tank controls (A/D turn the person, W/S walk
forward and back). The original walks them relative to the camera: W away from the camera, S toward it, A and D left and right on the screen, and the
person turns to face the direction they walk (diagonals combine).

## Problem

`CrewInputRules.EvaInputFor` mapped the ground keys to the person's own axes: W/S forward and back, A/D `Turn` (`EvaMotion.StepGround` turns about the
ground normal), Q/E strafe. The camera heading already reached the session (`EvaCameraForward`, set by the Godot head in `FlightInput` each frame, used by
plan 741's alignment on a control switch), but a walk key never read it.

## Change

- **`sim/Physics/EvaMotion.cs`:** `EvaInput` gains `AlongCamera` (default false) and `Across`. New `EvaMotion.WalkAlongCamera(input, attitude, groundNormal,
  cameraForward)` (pure): the walk direction is the camera's forward and right on the ground (right = forward x up, the person's own right), combined by
  `Forward` (away from the camera) and `Across` (right on screen), diagonals normalised. The person turns about the normal toward it at a rate proportional
  to the error (`Turn = -error / CameraWalkFullTurnRadians`, full at 0.5 rad) and walks at the cosine of the error, so they turn in place before a walk
  back toward the camera. No camera direction means the facing stands in for it. `Right` (Q/E strafe), `Run` and `Jump` are kept. Inputs without the flag
  come back unchanged.
- **`sim/Presentation/CrewInputRules.cs`:** on the ground, `EvaInputFor` returns `AlongCamera: true` with `Forward` (W/S) and `Across` (A/D, the yaw keys);
  Q/E stay the person's strafe. Free flight and the ladder are unchanged, so the jetpack controls keep A/D as turn.
- **`sim/Presentation/DemoFreePlaySession.Eva.cs`:** in the ground branch of `StepEva` the input is converted with the camera's inertial forward taken to
  body-fixed (`BodyFixedFrame.FromInertial(EvaCameraForward, theta0)`) before `StepGround`; `CrewMotion.TurnInput` reads the converted turn, so the turn
  clip plays while turning in place. The head is unchanged: it already sets the camera heading through the session before `CrewInputRules.Apply`.
- **`data/Settings/InputActionCatalog.cs`:** the A/D labels read "Walk left on screen / turn left in flight" and the right-hand counterpart.
- **Harness (`godot/Scripts/Harness/Eva/`):** new script `-eva-script camwalk` (`EvaCheck.CameraWalk.cs`): W then D after going outside, each measured
  against the camera's own forward and right on the ground, with pictures. The legacy `ground`, `controls` and `roof` scripts walked backward or turned
  with A/D; they now place the camera behind the person first (`PlaceCameraBehindPerson`, along the sim's facing) and use S or W as the new semantics
  need. `controls` also checks that D walks right on screen (`CameraRightResult`). The walk-back and roof-turn stages wait until the facing is within about
  5 degrees before walking.
- **Tests:** `tests/Periapsis.Sim.Tests/EvaCameraWalkTests.cs` (new, 6 tests): W with the camera facing north walks north and faces it; D walks east;
  S walks south and turns round; W+A walks north-west at the walk speed and faces it; a turn in place reads as a turn (`TurnInput` above 0.3, no forward
  speed); the pure rule (turn direction and sign, no walk while a quarter turn off, full speed when aligned, strafe/run/jump kept, non-camera input
  unchanged). `CrewInputRulesTests.Ground_keys_walk_relative_to_the_camera...` replaces the old ground-key test.

## Verification

- Sim tests: `EvaCameraWalkTests` and `CrewInputRulesTests` 13 of 13 pass. EVA/crew/ladder filter (`Tier!=Install&Tier!=Slow`): 453 of 453 pass.
- Quick tier, `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: `Periapsis.ModHost.Native.Tests` 750 passed, 9 skipped, 0 failed;
  `Periapsis.Data.Tests` 1067 passed, 0 failed; `Periapsis.Sim.Tests` 5501 passed, 0 failed. Three `Passed!` lines.
- `dotnet build godot/Periapsis.Godot.csproj`: 0 warnings, 0 errors.
- Godot harness (`-harness eva -site pad -eva-script camwalk -craft "Ships/SPH/Crater Crawler.craft" -sun-elevation 70`, `PERIAPSIS_EVA_CAM_YAW=180`, the
  shared read-only install copy): W: 8.40 m, all of it along the camera's forward, the facing 0.9999 along it (`eva-cam-walk-w.png`). D: 9.43 m,
  9.01 m of it along the camera's right, the facing 1.0 along it (`eva-cam-walk-d.png`). Run folder `C:\tmp\w2304-out\cw2\`.
- `-eva-script controls`: exit 0; jump 1.186 m (expected 1.226), strafe E/Q pass, D walks 5.2 m along the camera's right on screen, jetpack and
  menu steps pass.
- `-eva-script ground`: turn 175 degrees, walk 5.01 m at 5 degrees off the facing, board passes. The `packFlagTexture` step fails, and fails the same way
  on `origin/main` (`patchFound=False`), so it is not this change.

## Outcome

Done in the sim and the head path; the walk keys are camera-relative on the ground, and W and D verify in the harness. Two things remain open:

1. **Roof harness (`-eva-script roof`) fails `roofWalk`.** The person walks 1.6 m along the narrow truss and steps off (`framesOffGround` 14 to 16),
   where `origin/main` walks it clean. The cause is the residual turn error (a few degrees) carried over 1.6 m. Logged in `docs/plans/known-bugs.md`
   (P2, [verified]). Not fixed here; the next step is to settle the facing before the walk moves.
2. **Camera-relative turn-around is a behaviour change for any caller that walks backward.** The ground and controls scripts now place the camera
   behind the person first; any other scripted flow that presses S or W on the ground needs the same placement.

Pictures for the owner: `C:\tmp\w2304-out\cw2\eva-cam-walk-w.png` and `eva-cam-walk-d.png` (sun at 70 degrees). These were taken before the last
harness edits; the camwalk script did not change after them.
