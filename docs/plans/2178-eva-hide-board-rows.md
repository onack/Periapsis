# Plan 2178: EVA part window hides the control rows

Owner decision, 2026-12-08 (rows 21 to 25 of `docs/plans/2167-eva-context-menu.md`; the last open call of `docs/plans/owner-test-list.md`'s "Person's EVA menu" item).

## Problem

A person outside on EVA, opening a part's window on a craft, saw every row that needs someone at the controls greyed with the reason "board the craft to use this" (plan 581 rewrote "not controlled" to that text): staging, engines, lights, converters, Control from here, and the crew's Go EVA and Transfer crew rows (greyed "not available" and "not controlled") and Transfer resources. None of them can work for that person, so they are clutter. The owner's decision: hide them, do not grey them.

## Change

- `sim/Presentation/PartActions.cs` (`GetAvailableActions`):
  - `evaOutside` (a person outside another craft's part) is computed once near the top, next to `isControlled`, instead of mid-method.
  - The Go EVA and Transfer crew rows and the Transfer resources row are not built while `evaOutside`.
  - The plan 581 rewrite of the reason (`NotControlled` to `BoardToUse`) is replaced by dropping every row whose reason is `NotControlled`. Rows the person can use (science, repair, reachable deployables, the greyed "too far away" rows with their own reason) are untouched.
- `sim/Presentation/ActionText.cs`: `BoardToUse` removed (no callers left); the class summary updated.
- `data/Strings/*.cfg` (en-us, de-de, es-es, fr-fr, pt-br, ru, zh-cn): `#PERI_act_board_to_use` removed (dead key).
- Tests:
  - `tests/Periapsis.Sim.Tests/ActionTextTests.cs`: the `BoardToUse` assertion removed.
  - `tests/Periapsis.Sim.Tests/EvaPartWindow581Tests.cs`: new `Install_PersonOutsideBesideCrewedPod_HasNoControlRowsAndNoGoEvaOrTransfer` (install-backed). On a crewed pod with the person outside it asserts no `NotControlled` reason, no `TransferCrew:`, `TransferResources`, `GoEva:` or `ControlFromHere` row, and that the thermometer still offers its reach-gated science run with no `NotControlled` reason.
- Harness: no harness code expected the Board-to-use rows (`godot/Scripts/Harness`, grep `board the craft`: none). `ScienceCheck.Kits` checks that no window says "not controlled" and that science buttons work, which still holds; not re-run (see Outcome).
- Docs: `docs/plans/owner-test-list.md` (the "Person's EVA menu" item and its empty "Your design calls" heading removed); `docs/plans/2167-eva-context-menu.md` rows 21 to 25 marked decided: hidden (owner 2026-12-08, plan 2178), and the summary line updated.

Unchanged on purpose: the controlled person's own menu; `Go EVA` on a part of the controlled craft; `TransferWindowRefusal` and the Transfer window itself; the reach-gated rows of plan 581.

## Outcome

- Builds: `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors. `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Quick tier (`--filter "Tier!=Install&Tier!=Slow"`, install variable unset): Data 1399 passed, 0 failed; ModHost.Native 676 passed, 8 skipped, 0 failed; Sim 6371 passed, 1 skipped, 0 failed.
- Targeted, install-backed (`PERIAPSIS_KSP_INSTALL` set to the reference install): `EvaPartWindow581Tests`, `ActionTextTests`, `PartActionSessionTests`, `ControlFromHereTests`, `ResourceTransfer758Tests`, `Facilities417Tests`, `EvaFloatingPlaneTests`, the `OwnText` tests: 116 passed, 0 failed, 0 skipped. The new test on its own: 1 passed.
- Harness scenarios not run in this change: the reasoning is that `ScienceCheck.Kits` reads only the science rows and the "not controlled" text, both unchanged for a person outside.
