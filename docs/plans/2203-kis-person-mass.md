# Plan 2203: the KIS person's mass "117,000 kg" was a culture bug in the readout

**Status:** fixed on branch `2203-kis-person-mass` (from `origin/main`), uncommitted at hand-back. Not pushed.

## Problem

Plan 2202's modded KIS run (run 10) reported the person on EVA at "117,000 kg with the wrench in the backpack, 115,000 kg without", and "115,000 kg" again after the drop. A person should be about 100 kg, plus the 2 kg wrench.

## Cause

The sim is correct. The harness writes the number with the current culture. This machine runs Norwegian, whose decimal separator is a comma, so `{x:0.000}` printed 117.000 kg as `117,000` and 115.000 kg as `115,000`. Read as a thousands-grouped number, that is 117,000 kg and 115,000 kg. The `×1000` was never in the mass.

Evidence:

- Headless (the probe `Periapsis.ModHost.Native.Tests`, Install tier, since removed): the EVA inventory reports dry 90 and total 115 kg (`EvaMotion.DryMassKg = 90`, propellant 5 units at 5 kg), both before and after the wrench is given. The wrench, KIS `contentsMass` and `GetModuleMass` all stay at 0 headless, so the headless probe cannot exercise the 2 kg path; the modded GUI run is the only one that does.
- The wrench is 0.002 t in `KIS/Parts/wrench/part.cfg` (2 kg). The difference 117 − 115 = 2 kg matches it exactly, so the wrench is read at its true 2 kg. A double `TonnesToKg` would have made it 2,000 kg and the difference 2,000, not 2.
- Negative check: with the readout switched to the current culture, the new test fails with `Expected: "115.000 kg"`, `Actual: "115,000 kg"`, the same text as the 2202 report.

Not verified: that the sim's modded EVA total is 115 kg with KIS loaded. Run 6 (the mass-detail diagnostic: per-vessel dry, total and carried) timed out at step 1945 of 1949 in the part sweep before the report was written, so its vessel breakdown is not available. The headless probe is the only sim-side evidence.

## Change

- `sim/Units/MassUnits.cs`: `FormatKg(double kg)`, a culture-invariant `"{0:0.000} kg"`. Mass readouts go through it, not through the current culture.
- `godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs`: the five person-mass lines (with and without the wrench, the refusal texts, the drop check, and the "after the drop" line) use `MassUnits.FormatKg`. The using for `Periapsis.Sim.Units` is added.
- `tests/Periapsis.Sim.Tests/MassUnitsTests.cs`: `FormatKg_writes_a_point_decimal_under_a_comma_culture_and_restores_the_culture` sets the culture to `nb-NO`, checks 115, 117, 2 and 0 kg, and restores the culture in `finally`. It fails under the current culture (negative check above) and passes with the fix.
- No sim physics change. `MassUnits.TonnesToKg`, `NativeModuleProvider.CarriedMassKg` and `ApplyExternalCarriedMass` are unchanged.

## Outcome

- Targeted tests: `dotnet test tests/Periapsis.Sim.Tests --filter MassUnitsTests`: 8 passed, 0 failed (with the fix). With the current-culture negative check: 7 passed, 1 failed, the failure text above.
- Expected readout after the fix: "the person's mass with the wrench in the backpack 117.000 kg, without 115.000 kg". Not re-measured here: a modded harness run was not completed (run 6 timed out in the part sweep under load). The number is inferred from the unit test and the 2 kg difference, not seen in a run.
- Plan 2202's `docs/plans/2202-kis-eva-icon-shot.md` quotes run 10's numbers as "117,000 kg" and "115,000 kg". Read in its own culture, those are 117.000 kg and 115.000 kg. That plan is not edited here.
- Harness timeouts (not part of the fix): the FuelTanksPlus `-mods-stack` default check fails with index out of range at `stack[1]` (step 1949) on `origin/main` in this environment; `-mods-stack TPcone1m1` avoids it. `PartSweepTimeoutSeconds` (1500 s) is too short under load on this machine. Neither is changed here.

## Checks

- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: Data 1399 passed, 0 failed; ModHost.Native 679 passed, 0 failed, 8 skipped; Sim 6384 passed, 0 failed, 1 skipped.
