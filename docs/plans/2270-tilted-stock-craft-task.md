# 2270 task: find the cause of the four tilted stock craft

Read `docs/plans/2266-pad-settle-sweep.md` first. Work in `tests/Periapsis.Sim.Tests/PadSettleSweepTests.cs` only; no product change unless a real defect is shown.

## Steps done

1. Traced the four craft (`PERIAPSIS_PAD_SWEEP_ONLY`, `PERIAPSIS_PAD_SWEEP_TRACE=1`): same final tilts as the sweep.
2. Added `DumpGeometry` to trace mode: body axes against up, each wheel anchor and its height, hull points (lowest and lowest aft of the centre of
   mass), centre of mass, resting surface radius.
3. AeroEquus: compared the plane through its three lowest hull points with the measured up vector (match to 0.001). Natural rest.
4. Runway craft: compared the centre of mass with the supports. Contradiction in all three; see the plan doc for the two open explanations.

## Checks

- Full sweep: 55 of 59 upright (unchanged).
- Quick tier, filtered install tests, godot build: see the commit message / report.

## Not done

- The runway fix (explanation 1 or 2 in the plan doc).
- Splitting plane pitch and roll in the sweep.
