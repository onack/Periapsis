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
  to the error (`Turn = -error / CameraWalkFullTurnRadians`, full at 0.5 rad) and walks only once within `CameraWalkAlignRadians` (0.1 rad, about 6 degrees) of
  the walk line, so a turn-around is a turn in place. No camera direction means the facing stands in for it. `Right` (Q/E strafe), `Run` and `Jump` are kept. Inputs without the flag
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
  unchanged; a 45-degree-off case walks zero, a 0.02-rad-off case walks at full speed). `CrewInputRulesTests.Ground_keys_walk_relative_to_the_camera...`
  replaces the old ground-key test.

## Verification

- Sim tests: `EvaCameraWalkTests` and `CrewInputRulesTests` 13 of 13 pass (after the alignment change).
- Quick tier, `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: `Periapsis.ModHost.Native.Tests` 750 passed, 9 skipped, 0 failed;
  `Periapsis.Data.Tests` 1067 passed, 0 failed; `Periapsis.Sim.Tests` 5501 passed, 0 failed. Three `Passed!` lines.
- `dotnet build godot/Periapsis.Godot.csproj`: 0 warnings, 0 errors.
- Godot harness, all on the final code (`-harness eva -site pad`, the shared read-only install copy, sun 70):
  - `-eva-script camwalk` (`PERIAPSIS_EVA_CAM_YAW=180`): exit 0. W 8.40 m, all along the camera's forward, facing 0.9999 along it. D 7.74 m, 7.54 m
    of it along the camera's right (97 %), facing 1.0 along it. Pictures `eva-cam-walk-w.png` and `eva-cam-walk-d.png` in `C:\tmp\w2304-out\f-camwalk\`.
  - `-eva-script roof`: `roofWalk` ok: 1.48 m along the truss, lateral 0.02 m, 0 frames off the ground, the turn-around 0.002 m from where it stood.
    `roofBoard` and `roofStepOff` ok. The run exits 1 on `eva packFlagFollows` (worst flag spread 10.06 mm against a 2 mm limit), which the baseline
    `origin/main` roof run shows too (flag check, not this change).
  - `-eva-script ground`: turn 175 degrees, walk 5.02 m at 4.5 degrees off the facing, board ok. Exit 1 on `packFlagTexture`, which fails the same way on
    `origin/main` (`patchFound=False`).
  - `-eva-script controls`: exit 0; every step ok (jetpack start, jump 1.186 m of 1.226, strafe E/Q, D walks 3.9 m along the camera's right, the rest).

## Outcome

The walk keys are camera-relative on the ground; the person turns in place to face the walk and then walks along the camera's line. W and D pass in
the camera-walk harness, and the controls, ground and roof scripts pass on the final code (the two exit-1 flag checks above fail on `origin/main` too).

The roof walk fall was a real sim behaviour, not the camera. The cause was `WalkAlongCamera`'s cosine ramp, which walked the person about 1.1 m along
their new heading while they were still 60 to 90 degrees off it during a turn-around, so the walk ran out of the narrow truss. The fix: the person walks
only within `CameraWalkAlignRadians` (0.1 rad) of the walk line, so a turn is in place (the roof turn-around moves them 2 mm). The camera was on the
right line (0.02 degrees off the sim's facing) throughout, so the harness camera placement was correct.

Two harness changes follow from the turn now being in place, and are not sim changes: the controls back-walk stops at 7 m from the craft (not after a
fixed time, which put the pad's edge under the person), and the ground script waits to settle after letting go of the ladder before it presses board
(as the ladder script already did, plan 2183).

Known-bugs: nothing added or left open by this plan.
