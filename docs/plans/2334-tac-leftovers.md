# Plan 2334: TAC leftovers

**Status:** implemented on branch `2333-tac-leftovers` (renumbered 2334 at the merge: 2333 was taken by Procedural Fairings). Two of the three known-bugs entries are narrowed, not closed; one is solved.

## Problem

Three open entries from plan 2331 (`docs/plans/known-bugs.md`, the TAC section and the EVA crash entry):

1. A supply returned to an unloaded craft is seen by the mods only once the craft is loaded.
2. A mod's change of a person's type (TAC hibernate, Tourist and back) does not reach the sim's roster.
3. An EVA vessel stays listed after its only kerbal dies in a ground crash.

## Diagnosis

**1.** The brief said the unloaded mirror does not write the sim's tank changes into the proto snapshot each step. It does. `MirrorUnloadedExternal` runs on every step (its period is 1 s, a step is 30 s in the test), and `MirrorUnloaded` writes each part's resource amount into the snapshot (`s.amount = r.Amount`, and the baseline for the mods' change). A probe test with a refilled tank (`A_refilled_unloaded_craft_has_the_refill_in_its_proto_snapshot_after_one_step`) shows the refill in the snapshot after one step. What is missing is the mod's return of the person: TAC still holds the person as a Tourist for 4,000 steps of 30 s while the craft is unloaded, and returns them only once the craft is loaded. So the gap is in the mod's own path, not the mirror. Not identified which mod call does the return.

**2.** The sim's roster (`CrewMember.SaveType`) was never updated from the provider's record. The provider's record (`ProtoCrewMember.type`) is what changes to Tourist.

**3.** The crashed EVA's vessel keeps `Crew` null. The crash flag (`_isCrashed`) is read by the step that declares it and by the tests after it (EvaRagdoll442, EvaVesselHit454 assert `IsCrashed` after 150 steps). `ResetPrimaryCaches` clears the flag, so removing the vessel in the crash path (the plan 2331 attempt) clears it: the tests fail.

## Changes

- `sim/World/ExternalModules.cs`: the interface member `TakeCrewTypeChanges()` (default none) and the record `ExternalCrewTypeChange(Name, Type)`.
- `modhost/Runtime/NativeModuleProvider.Crew.cs`: `TakeCrewTypeChanges()` reports each record whose type differs from the type last reported (a record starts as Crew).
- `sim/Presentation/DemoFreePlaySession.ExternalModules.cs`: `ApplyExternalCrewLosses` (run after each provider step and each clock step) sets the roster's `SaveType` to the reported type.
- `sim/Presentation/DemoFreePlaySession.Eva.cs`: `SwitchControlTo` removes a crashed EVA vessel with no person aboard when control moves on from it (it is at the next index after the switch, `RemoveVessel`'s rule). The crash is cleared by the switch, as before.
- `sim/Presentation/DemoFreePlaySession.Remove.cs`: nothing new (the attempt to remove in the crash step is reverted; the crash flag stays with the crashed vessel).
- Tests:
  - `tests/Periapsis.Sim.Tests/EvaRagdoll442Tests.cs`: `Leaving_the_kerbal_who_died_on_eva_removes_their_vessel_and_the_crash_goes_with_it`.
  - `modhost/Tests/TacEvaSuitFlightTests.cs`: `The_kerbal_who_crashes_on_eva_is_lost_to_the_sim` now switches to the craft after the crash and checks the EVA vessel is gone and the crash cleared.
  - `modhost/Tests/TacUnloadedCraftFlightTests.cs`: `A_refilled_unloaded_craft_has_the_refill_in_its_proto_snapshot_after_one_step` (new); the roster `SaveType` asserted Tourist and back to Crew in the two hibernate tests. The existing unloaded hibernate test refilled index 0, which is B (the controlled craft) once B is flown; it now refills A.
- `docs/plans/known-bugs.md`: the type-change entry is deleted (solved). The supply and EVA-crash entries are rewritten to what is still open.

## Results

See the hand-back for the numbers (quick tier, Sim targeted tests, the TAC classes, the full modhost Install tier, the godot build).

## Not done or not verified

- **Item 1, the return of the person while the craft is unloaded.** Not fixed. The mirror already writes the refill each step (verified); the mod's return needs the craft loaded. Open in known-bugs.
- **Item 3, the crashed EVA stays listed while crashed.** Partly fixed: it goes when control moves on from it. The removal in the crash step is not done, because the crash flag must outlive the step for the tests and the head.
- Not run in the head (`godot/`): a removed crashed EVA leaves the session with the switched-to vessel, which the head has not been seen with.
