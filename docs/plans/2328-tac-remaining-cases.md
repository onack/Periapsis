# Plan 2328: TAC Life Support, the remaining cases

**Status:** implemented on branch `2328-tac-remaining-cases`, not pushed. Test tiers: quick tier 3 Passed lines (Data 1067, Sim 5530, ModHost.Native 754), godot build 0 warnings, TAC unloaded and EVA classes 15/15.

## Problem

Plans 2321 to 2324 each left a "Not verified" list. Five of those cases were still open:

1. A crewed craft out of a supply with the mod's setting at "Hibernate".
2. Food and water deaths on an unloaded craft (only oxygen was tested).
3. A death in the space centre or tracking station reaching the sim at once, not at the next flight step.
4. A kerbal on EVA beyond 2.5 km during rails warp, and on EVA in the tracking station: the suit drains at the mod's rates.
5. The only person on an EVA vessel dying: the vessel is removed, as in the original.

## Changes

- `sim/Presentation/DemoFreePlaySession.ExternalModules.cs`
  - `LoadedExternalVessels`: an EVA stand-in stays loaded at any distance (it was dropped beyond 2.5 km, so the suit stopped draining). Case 4.
  - `TickClockOutsideFlight` now calls `ApplyExternalCrewLosses` after the forced mirror, so a death in the station reaches the sim in that step. Case 3.
  - `ApplyExternalCrewLosses` queues an EVA vessel that lost its last person into `_evaToRemove`; `RemovePendingEvaVessels()` removes it at the top of `TickExternalModules`. Case 5.
- `modhost/Tests/TacUnloadedCraftFlightTests.cs`: station death test (case 3), unloaded and loaded drain tests, processing-off test, a station drain test, and the oxygen death test.
- `modhost/Tests/TacEvaSuitFlightTests.cs`: EVA in the tracking station (case 4), EVA beyond the load range under rails warp (case 4), EVA vessel removed when its only person dies (case 5).

## Per-case results

| Case | Result |
|---|---|
| 3. Death in the tracking station | Passes: the death is in the sim in the station's clock step that kills (`A_death_in_the_tracking_station_reaches_the_sim_at_once`). Before the fix it reached the sim at the next flight step. |
| 4. EVA in the tracking station | Passes at the mod's rates within 10 %. Measured before the test was written: food 0.0101647 vs 0.0101562 expected, water 0.00671844 vs 0.00671285, oxygen 1.02898 vs 1.02812. Craft tank sums unchanged. |
| 4. EVA beyond 2.5 km under rails warp | Passes at the mod's rates within 10 %. Before the fix the stand-in was dropped at 2.5 km and the suit stopped draining. The stand-in now stays to about 100 km (see Not verified). |
| 5. Only person on an EVA vessel dies | Passes: the vessel is removed and the craft stays primary. |
| 1. Hibernate, unloaded and loaded | **Not verified.** Tests dropped (see below). |
| 2. Food and water deaths, unloaded | **Not verified.** Tests dropped (see below). |

## Not verified and why

- **Hibernate (case 1).** The mod's hibernate branch is taken only when the setting is "Hibernate" or "Die" (it is null by default), and the mod counts at most its `MaxDeltaTime` per call out of supply. A 30 s step test reached Tourist after about 1,200 calls on an unloaded craft, and the test passed alone. In the class run, earlier tests' mod records for the same roster names kept the count, and the loaded craft never reached Tourist within 2,000 steps of 30 s because emptying the sim tank does not reach the loaded stand-in part. Dropped; needs a fixture that empties the stand-in parts and clears the mod's records before the test.
- **Food and water deaths (case 2).** The unloaded craft dies of air toxicity (CO2) at 80,000 s with 20,000 s steps, long before the food limit (6,480,000 s) or the water limit (648,000 s). The mod's CO2 check ends the craft first, so the food and water limits cannot be reached without a CO2 control. Dropped; the mod's rate and limit values are in `LifeSupport.cfg`.
- **Far EVA beyond about 100 km under rails warp.** The EVA stand-in is dropped at about 100 km while the sim still lists the EVA vessel. No range check was found in the sim beyond `LoadRangeMetres`. Recorded in known-bugs.

## Owner test items

Added to `docs/plans/owner-test-list.md` for the original game only: hibernate on an unloaded craft (Tourist type, return), food and water death timing with CO2 controlled.
