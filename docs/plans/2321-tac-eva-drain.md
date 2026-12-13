# Plan 2321: TAC Life Support EVA suit drain, boarding return and EVA death

## Goal

Continues plan 2320 (going out already moves the EVA default amounts from the craft into the suit). With TAC Life Support in the native
host (`PERIAPSIS_MODHOST_NATIVE=1`): the suit's supplies drain while the kerbal is out; boarding returns what is left to the craft; a kerbal
whose suit runs out of oxygen dies by the mod's rule, and the death reaches the sim World, for EVA vessels too.

## Problem (as found)

Plan 2320 left three open problems. Each cause was found by decoding TAC's IL (a reflection dump of `Tac.LifeSupportController`, the same
method as 2320's probe) and by reading the host's state at each step.

1. **The EVA vessel was never registered with TAC.** `onVesselCreate` gates on `Utilities.ValidVslType`, which excludes vessel type EVA (11).
   TAC's registration path for a vessel is `CreateVesselEntry`, reached from `onVesselSwitching` (no type gate) and from `onVesselWasModified`
   through `onVesselCreate` (gated). The host fired `onVesselSwitching(craft, eva)` in `SwitchControlTo` before the person's stand-in existed,
   so the handler found no `to` vessel and skipped it. Without a `knownVessels` record, `FixedUpdate` never visits the EVA vessel: no drain,
   no `ConsumeResources`, no death.
2. **TAC read the suit as empty.** `CreateVesselEntry` / `UpdateVesselInfo` take the vessel's totals from `Vessel.GetConnectedResourceTotals`,
   which the host answers from `_totals`, built from the sim's `ResourceTotals`. The sim keeps no tank for the suit's Food, Water, Oxygen and
   ElectricCharge (its only tank is `EVA Propellant`), so every total was 0: `remainingFood` and the rest were 0, and every consumption branch
   took its "not enough" path.
3. **A death was not reported for a person outside.** `MirrorLoadedCrew` returned early for an EVA vessel, so a loss TAC made (the kill in
   `KillCrewMember`) never reached the sim. Also, the kerbal part's `ProtoCrewMember` is the one `ApplyEvaState` makes, not the roster record
   that `_crewRecords` keeps, so checking the record could never see the kill; and the EVA vessel's `GetVesselCrew` (the instance TAC reads) is
   not the same stand-in object as the one the host keeps in `_parts`.

## Fix

- `NativeModuleProvider.CrewEva.cs` (`FireCrewEvaEvents`, going-out branch): after `onCrewOnEva`, fire
  `GameEvents.onVesselSwitching(origin.vessel, kerbal.vessel)` once the EVA stand-in exists (the original hands control over once the vessel
  is made, and TAC registers the vessel on that switch). Skipped when the origin is unknown (the first step of a flight).
- `NativeModuleProvider.cs` (the per-vessel resources block): for an EVA vessel, `_totals` are the amounts of its kerbal part after the mirror's
  writes (the sim has no tank for the suit's supplies; the part is the truth for them, and a pool request then reduces the part's own amounts).
- `NativeModuleProvider.Crew.cs` (`MirrorLoadedCrew(v, vessel)`, now given the stand-in vessel): an EVA vessel whose announced person is no
  longer seated (or is Dead or Missing, read from the vessel the mod sees) is a loss, reported as a craft's is; the sim then takes the person
  off the vessel (`ApplyExternalCrewLosses`, `World.LoseCrewAboard`). Only persons already announced outside are checked, so the step that seats
  them is not misread as a loss.
- `NativeModuleProvider.cs`: the call site passes the stand-in vessel.

## Tests (modhost/Tests, Install tier)

- `TacEvaSuitFlightTests.Going_out_moves_the_eva_default_amounts_from_the_craft_into_the_suit`: unchanged in intent; the suit is full and the
  craft's loss equals the suit's gain to within 0.1 % of the suit's maximum (the suit drains over the first two seconds).
- `Living_outside_drains_the_suit_and_leaves_the_craft_alone`: ten game minutes in orbit; each of the four supplies on the suit falls, and the
  craft's sums do not change.
- `Boarding_returns_what_is_left_in_the_suit_to_the_craft`: on the pad (a person beside a craft on the ground); the craft gains back what the
  suit held, to within 0.1 % of that amount.
- `A_person_who_runs_out_of_oxygen_outside_dies_and_the_sim_loses_them`: in orbit (on the pad the person breathes the air); the suit's oxygen
  is emptied on the kerbal part and the mod's setting for running out is "Die" for the test (restored in `finally`); the person dies after the
  mod's 7200 s oxygen limit, and the sim no longer lists them aboard.
- `TacLifeSupportFlightTests.Fly` is now `internal` (the pad fixture, used by the boarding test).

## Outcome

- The four EVA suit tests pass (`dotnet test modhost/Tests --filter "FullyQualifiedName~TacEvaSuitFlightTests"`: 4 of 4).
- The existing `TacLifeSupportFlightTests` are unchanged in behaviour (`Fly` made internal only).
- Known-bugs entry "TAC Life Support: a kerbal's EVA suit does not drain, return or kill (plans 2317, 2320)" deleted (solved).

## Not done / not verified

- Death of the kerbal on a pad (no oxygen need in air) and the water and food limits (36 h and 15 days in the mod's config) are not tested;
  the oxygen test covers the path the three share.
- The death test sets the mod's "running out" setting to "Die" (the default is not that value); the hibernate choice is not tested.
- The sim does not remove the EVA vessel when its only person dies; the vessel is left with no crew. What the player then sees is not checked.
- Not checked in the native host with the drain at 600 s under the real craft's time warp above 1x.
