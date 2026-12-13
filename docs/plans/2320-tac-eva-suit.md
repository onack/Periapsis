# Plan 2320: TAC Life Support EVA suit supplies in the native mod host

## Goal

With TAC Life Support running in the native host (`PERIAPSIS_MODHOST_NATIVE=1`), a kerbal going on EVA takes the EVA default amounts of
Food, Water, Oxygen and ElectricCharge from the craft into the suit (TAC's `FillEvaSuit`, on `GameEvents.onCrewOnEva`): the craft loses exactly
what the suit gains. The suit's supplies drain while the kerbal is out; on boarding the remainder goes back to the craft; a kerbal whose suit runs
out dies by the mod's rule, and the death reaches the sim World (including for EVA vessels).

## Problem (as found)

Plan 2317 left the suit's amounts at zero. The causes, each verified in the native host:

1. **The per-step mirror zeroed the suit.** The step's resource mirror reset every part's resources of a vessel, including the kerbal part. The sim's
   EVA vessel has no tank for TAC's resources (only `EVA Propellant`), so the suit's amounts and maxima were zeroed each step.
2. **The suit had no resources when it was announced.** The going-out event copied the prefab's supplies onto the suit once, at the announcement. In
   a flight started with no scene (the test path, and any flight whose first step enters the flight scene), the space centre's tick (where TAC fills
   the prefab) runs in that same step, after the event. The copy then found nothing, and the suit was empty when TAC read it.
3. **TAC's FillEvaSuit threw.** It calls `RSTUtils.Utilities.requireResourceID` on the suit's vessel, whose `resourcePartSet` was not yet set (the
   set is kept for flight vessels only after the flight announces them, and the suit's vessel is made in the same step). `NullReferenceException`
   inside TAC's handler, after the craft had already lost the pulled amounts.
4. **The kerbal stand-in had no TAC LifeSupportModule.** TAC's `AddLifeSupport.run` adds the module to the kerbal prefab; the stand-in is made from the
   config, which names none (the `MM_AddLifeSupportModule.cfg` patch needs `CrewCapacity > 0` at patch time).

## Outcome

### Done (branch 2320-tac-eva-suit)

- `modhost/Runtime/NativeModuleProvider.cs`: the mirror resets only the resources the sim names on a person's kerbal part (`onEva`), so a mod's
  supplies on the suit are kept; every other part is reset as before. `CopyEvaSupplyResources` runs for the suit every step (adds only what the suit
  lacks). `RefreshCrewedParts` now calls `RefreshResourcePartSet(v)`, a static helper that makes the connected-resource set for one vessel.
- `modhost/Runtime/NativeModuleProvider.CrewEva.cs`: the going-out and boarding events wait for the flight scene (`_scene != Flight` returns).
  Before each event the vessel(s) involved get their resource set (`RefreshResourcePartSet`).
- `modhost/Runtime/NativeModuleProvider.KisFlight.cs`: `KerbalExtraModules` adds TAC's `LifeSupportModule` to the kerbal stand-in when the module
  resolves (the module TAC's `AddLifeSupport` adds to the prefab). KIS's nodes are unchanged.
- `modhost/Tests/TacEvaSuitFlightTests.cs` (new): `Going_out_moves_the_eva_default_amounts_from_the_craft_into_the_suit`.
- `modhost/Tests/TacLifeSupportFlightTests.cs`, `modhost/Tests/TacRecyclersFlightTests.cs`: the two CS8604 warnings fixed (`Parts.OrThrow().Value!`);
  `FlyInOrbit` is `internal` for the new test.
- `docs/plans/known-bugs.md`: the entry is reduced to what is still open (drain, boarding, death). The going-out part is solved and is not listed.

### Measured (going out, one craft in a 100 km orbit, one crew, 1x)

- Suit after going out: ElectricCharge 91.8/91.8, Food 0.36562/0.36562, Water 0.24166/0.24166, Oxygen 37.012/37.012 (the prefab's maxima).
- Craft lost exactly those amounts: Food 1.09700 to 0.73138 (0.36562), Oxygen 111.038 to 74.026 (37.012), ElectricCharge 300 to 208.2 (91.8).
  The new test asserts equality to 1e-9 for the four resources (1 test, passed).

### Not done (open, see known-bugs)

- **Drain while out.** The suit's supplies do not change over 600 s at 1x. TAC's `OnCrewOnEva` removes the craft's `knownVessels` record and the
  person's `knownCrew` record (`RemoveVesselTracking`), and TAC's `ValidVslType` accepts vessel types 3 to 10 only (its IL; EVA is 11 in the game's enum [H]), so no
  record is made for the EVA vessel. `FillEvaSuit` builds a `VesselInfo` for the EVA vessel without storing it. Not found: where TAC registers the EVA vessel.
- **Boarding return.** Not reached: TAC's `EmptyEvaSuit` logs "Cannot find Vessel Info" for the EVA vessel (the record above).
- **Death when the suit runs out.** Not run. TAC's `KillCrewMember` (IL seen) calls `ProtoCrewMember.Die` and removes the person from the part; the
  host's crew mirror does not report a loss for an EVA vessel (`MirrorLoadedCrew` returns early for `Eva`), so the death would not reach the sim.

## Not verified

- The 600 s drain, boarding, and death tests were not written: they would fail on the open causes above, and a test that passes because
  nothing drains would be wrong.
- Whether the going-out event also fires in the main-menu path (space centre, then flight) with the same result: only the test path (flight
  started with no scene) was run. The gate waits one step in that path and none in the main-menu path (the scene is already the flight).
- The full install-backed tier and the godot build: see the hand-back report for the results and counts.
