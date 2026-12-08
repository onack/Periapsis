# Plan 2177: EVA Science row hidden without a kit

Owner decision, 2026-12-08 (item 9 of `docs/plans/2167-eva-context-menu.md`). Follows plan 2167's audit.

## Problem

A person outside on EVA showed a greyed "Perform EVA Science" row with "needs an EVA science kit" as its reason while the
person carried no kit. The original hides the row entirely without a kit; a greyed row that can never work is clutter.

## Change

- `sim/Presentation/DemoFreePlaySession.EvaCrewActions.cs`: `EvaExperimentAvailable(evaScience)` is false while
  `EvaScienceKitRefusal()` is non-null. The row builder (`godot/Scripts/Ui/CrewPanel.cs`, the outside section of the crew
  window) asks that predicate, so the row is not listed at all. `EvaExperimentRefusal` and `ExperimentRunRefusal` are unchanged
  (other callers, and the run itself, still refuse without a kit).
- The crew window's row for the other EVA experiments (EVA Report, Surface Sample) is unchanged.
- Tests: `InventoryKits451Tests.Install_the_eva_science_button_needs_a_kit_...` now asserts no row without a kit, the row
  listed and enabled with one, and no row again once the kit is taken in flight. A synthetic (no-install) test was tried and
  removed: the test fixture's person has no `evaScience` module, so the "with a kit" half needs the install.
- Harness `godot/Scripts/Harness/Science/ScienceCheck.Kits.cs`: after the kit is placed on the ground the check expects no
  EVA Science button (was: a disabled one with the tooltip).

## Outcome

- Builds: `Periapsis.sln --no-incremental` 0 warnings, 0 errors; `godot/Periapsis.Godot.csproj --no-incremental` 0 warnings, 0 errors.
- Quick tier (`--filter "Tier!=Install&Tier!=Slow"`): Data 1399 passed, 0 failed; ModHost.Native 676 passed, 8 skipped, 0 failed;
  Sim 6370 passed, 1 skipped, 0 failed.
- `InventoryKits451Tests` with the install found: 14 of 14 passed, 0 skipped.
- A timing-threshold test (`SolarPanelShadeTests`, 600-part craft, budget under 1 ms per cast set) failed once at 2.16 ms
  under load from other agents and passes alone (22 of 22).
- Not run: the Godot harness scenario (`-harness science -science-script kits`); the check changed but was not launched in this run.
