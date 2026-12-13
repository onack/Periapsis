# Plan 2318: TAC Life Support on a craft out of the load range

Branch `2318-tac-unloaded`, from `origin/main` (4044a829). Follows plan 2311 (slice B: unloaded resources read back as deltas) and plan 2314 (in-flight
consumption). Not pushed.

## Goal

A crewed craft beyond the 2.5 km load range (or while time passes in a scene without a flight) keeps using food, water, oxygen and charge at the mod's
rates through TAC and BackgroundResources, and the sim gets the reduced amounts back when the player switches to it.

## What was found and fixed

1. **One stand-in per craft.** A loaded stand-in that left the load range kept its loaded object (`KeepAsUnloaded` refused a stand-in that still held a
   DLL-module part, and it refused the primary stand-in), and `UnloadedVessel` made a second object for the same key. TAC then saw two vessels with the
   craft's id, and its record was dropped at the switch ("Deleting vessel ... does not exist anymore"). Fixed in `NativeModuleProvider.MirrorUnloaded`
   (`EmptyStandIn` takes every part off the stand-in that becomes unloaded) and `NativeWorld.KeepAsUnloaded` (no guard on the primary stand-in). The
   same object is now the unloaded one, with the same id.
2. **Stand-in identity.** A stand-in takes its sim key as its `Vessel.id` (`NativeWorld.GiveSimIdentity`), so a mod that keys its records by id finds the
   craft again. `VesselFor` keeps an unloaded stand-in on a lookup; `VesselForLoaded` is the drop for the loaded path.
3. **Crew of an unloaded craft.** `GetCrewCount` and `GetVesselCrew` (stubs) count the crew of the saved proto parts of an unloaded craft; `crewedParts` is set
   from the mirrored parts (`CrewedPartCount`).
4. **The switch is announced.** `IExternalModuleProvider.VesselSwitching` (default: nothing), implemented by `NativeModuleProvider.VesselSwitch.cs`, fires
   `GameEvents.onVesselSwitching` before the session moves the craft. The session calls it from `NotifyExternalVesselSwitch` through a one-line hook in
   `DemoFreePlaySession.Eva.cs` (`SwitchControlTo`). That file is the EVA agent's area: expect a merge conflict on that line.
5. **Crew losses of unloaded craft reach the sim.** `ApplyExternalCrewLosses` visits every craft with the loss's key, not only the loaded ones (the host
   still reports losses only from loaded parts: see known-bugs).

## Tests

`modhost/Tests/TacUnloadedCraftFlightTests.cs` (corpus, Install tier). Two craft in one 100 km orbit: A crewed, B uncrewed 90 degrees round. The player
flies B, time passes at 1,000x, the player switches back to A and reads A's tanks.

- `Crew_supplies_drop_at_the_mods_rates_while_the_craft_is_unloaded_and_the_sim_gets_the_reduced_amounts_back`: 600 s unloaded. Food 0.0101562, water
  0.00671285, oxygen 1.02812, each the mod's rate times 600 s, within 10 %. PASS.
- `With_the_unloaded_processing_setting_off_an_unloaded_craft_keeps_its_supplies`: the same flow with TAC's and BackgroundResources' "Unloaded Vessel
  Processing" (field `backgroundresources`) off: no drop. PASS.

Not written: a crew-loss test. With 70,000 s unloaded at 1,000x the supplies reached about zero and the crew stayed aboard (known-bugs, this plan).

Settings note: the helper matches the switch by its label or by its field id. On the first attempt it matched the label only and set nothing on TAC's page, so
TAC kept the processing on; the field id is now matched too.

## Verification (this branch)

- Targeted run: `TacUnloadedCraftFlightTests`, `TacLifeSupportFlightTests`, `CrewMirrorTests`, `ModScenarioTests`, `NativeFlightWorldTests`: 21 of 21 passed.
- Quick tier, whole solution: three `Passed!` lines (ModHost.Native 753 passed, 10 skipped; Data 1067; Sim 5529).
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 errors, 0 warnings.
- A warning CS8604 in `modhost/Tests/TacLifeSupportFlightTests.cs` line 97 predates this plan (plan 2314's file); not touched.

## Not done

- Space-centre and tracking-station stepping for an unloaded craft (`ClockStepOutsideFlight`): gap in known-bugs.
- Crew death of an unloaded craft: gap in known-bugs; owner item in `owner-test-list.md` (Mods).
