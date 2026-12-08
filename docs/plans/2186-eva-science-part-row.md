# Plan 2186: EVA Science and stored-data rows hidden on the person's own part window

Owner request, 2026-12-08. Follows plan 2177 (the crew window's "EVA Science" button, hidden without a kit) and plan 2167's audit (rows 9 and 13).

## Problem

Plan 2177 hid "EVA Science" in the Crew window without an EVA science kit. The person's own part window (right-click on the person,
ACTIONS section, `PartActions.GetAvailableActions` → `AddScienceActions` for the person's own science modules) still listed a greyed
"Perform EVA Science" row ("needs an EVA science kit"). The original does not list it. The same window also listed a greyed
"Review stored data (0)" row while the person held nothing (plan 2167 row 13, "hidden while empty" recommended, owner's call).

## Change

- `sim/Presentation/DemoFreePlaySession.ScienceRun.cs`, `AddScienceActions`:
  - the experiment run row of the person's own part (`ScienceActor.Self`) is not listed while the module needs a kit
    (`m.RequiresInventoryPart` and `EvaScienceKitRefusal()` is not null). The run itself is unchanged (`ExperimentRunRefusal`).
  - the stored-data review row of the person's own part is not listed while `state.Stored` is empty. Containers of other parts
    (a pod, the cockpit) are unchanged; the cockpit's row 19 is still the owner's call.
- Rows with a kit, and the Review row with stored data, are listed as before.
- Tests: `tests/Periapsis.Sim.Tests/InventoryKits451Tests.cs`, `Install_the_persons_own_menu_hides_the_eva_science_run_and_the_empty_review_without_a_kit`:
  no kit, no "EVA Science" run row and no Review row for the person; with a kit, one enabled "EVA Science" run row; still no Review row
  while nothing is stored.

## Outcome

- Builds: `Periapsis.sln --no-incremental` and `godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Targeted tests (install found): `InventoryKits451Tests`, `EvaPartWindow581Tests`, `Science405Tests` and the `Eva` filter, 42 of 42 passed, including the new `Install_the_persons_own_menu_hides_the_eva_science_run_and_the_empty_review_without_a_kit`. Quick tier (`--filter "Tier!=Install&Tier!=Slow"`): three `Passed!` lines, Data 1399, ModHost.Native 676 (8 skipped), Sim 6375 (1 skipped), 0 failed.
- Harness: `-harness eva -site pad -eva-script controls` (install, temp saves, `--max-fps 30`): 19 of 19 steps pass. `eva-menu.png` shows the person's ACTIONS list as Plant flag, Helmet off, Open parachute, Take Surface Sample, EVA Report, with neither "Perform EVA Science" nor "Review stored data (0)". The window reaches the bottom edge of the 1152x648 picture, so the absence below EVA Report rests on the unit test.
