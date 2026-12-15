# Plan 2369 task: Two-Stage Lander on the pad

Single slice, done in the diagnosis branch (no Haiku delegation needed).

## Slice A — applied thrust in the launch trace (done)

- File: `godot/Scripts/Harness/Harness.cs`, the launch-scenario line (`thrustN`).
- Add `appliedThrustN` = `_session.AppliedThrustNewtons`; say in the comment that `thrustN` is the vacuum rating.
- Acceptance: stock Two-Stage Lander run shows `appliedThrustN` 59.1 kN +/- 10 % after the press
  (measured 61,051 N, `C:\tmp\2369d-out-1`); Godot build 0 warnings; quick tier three `Passed!` lines.
- Delete the known-bugs entry (the craft has T/W 0.55 at sea level; staying on the pad is correct).
