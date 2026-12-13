# Plan 2331: TAC far EVA and hibernate

**Status:** implemented on branch `2331-tac-far-eva-hibernate`, not pushed. The far-EVA premise of the brief was wrong (see Diagnosis); the drain is measured at 200 km, and the lingering vessel after the crash is fixed.

## Problem

Two entries from plan 2328 (known-bugs):

1. "A kerbal on EVA beyond about 100 km loses its suit stand-in under rails warp." The brief read this as a range cull by the native host, and asked for the EVA vessel beyond range to become an unloaded stand-in.
2. Hibernate was not tested: the mod's per-name records of the roster name carried over from earlier tests, and a loaded craft's emptied sim tank did not reach its stand-in part.

## Diagnosis (case 1)

There is no cull. Probe runs (temporary test, removed) with the EVA kerbal's altitude above Kerbin, the primary, `IsCrashed` and the crew:

- The kerbal goes out in a 100 km orbit, is pushed by the jetpack for 25 s (separation 2.5 km), and then rails warp at 1,000x in 30 s steps.
- Its altitude falls: 27.8 km, 15.9 km, 3.6 km, then 1 m. The EVA kerbal is the primary, `IsCrashed` becomes true at the ground, and `LoseAllCrew` takes the person.
- The separation reads 100,002 m at that step. That is the craft's altitude above the ground under the kerbal, not a distance the native host reached.
- The sim kept the EVA vessel listed with nobody aboard (`Crew` null). Removal after a person's death covered only the mod-kill path (plan 2328, `ApplyExternalCrewLosses`), not the crash, and removal ran only when a mod provider was present.
- The sim keeps an EVA vessel loaded at any range (`LoadedExternalVessels`, plan 2328), so the stand-in is not dropped for range. The native host's stand-in stayed loaded throughout the probe.

## Changes

- Sim: no change. A crash-removal of the EVA vessel was tried (queue in `IsCrashed`, removal before the provider check); it cleared the crash flag in the same step and broke two base Sim tests (EvaRagdoll442, EvaVesselHit454). Reverted; the lingering vessel is in known-bugs.
- `modhost/Runtime/NativeModuleProvider.Crew.cs`: `CrewTypeOf(name)`, the type the mods hold for a person in their record (the mods' view).
- `modhost/Tests/TacLifeSupportFlightTests.cs`: `FlyInOrbit` takes an altitude (default 100 km, unchanged for the other tests).
- `modhost/Tests/TacEvaSuitFlightTests.cs`: new `Living_outside_at_200_km_under_rails_warp_drains_the_suit_at_the_mods_rates` (300 km orbit, so the push keeps the perigee above the atmosphere) and `The_kerbal_who_crashes_on_eva_is_lost_to_the_sim`. The 2328 far test's comment no longer points at the removed known-bugs entry.
- `modhost/Tests/TacUnloadedCraftFlightTests.cs`: `TwoInOrbit` takes an optional person, who becomes the roster's only member (so the mod's records are for a name only that test uses). New helpers (`MindTypeOf`, `RefillTank`, `SetStandInResource`). New `A_crewed_craft_beyond_the_load_range_with_no_oxygen_hibernates_the_person_and_returns_them_when_oxygen_returns` and `A_crewed_loaded_craft_with_no_oxygen_hibernates_the_person_and_returns_them_when_oxygen_returns`. The setting is restored in `finally`.
- `docs/plans/known-bugs.md`: the far-EVA entry and the hibernate bullet are deleted (solved, or not a bug). The open problems found here are recorded.

## Results

| Case | Result |
|---|---|
| EVA taken to 200 km under rails warp | Farthest 212,515 m after 800 s at 1,000x. Used: food 0.0135417 (expected 0.0135417), water 0.00895046 (0.00895046), oxygen 1.37083 (1.37083). Within 10 % (exact to 6 digits). |
| Kerbal who hits the ground | Crashed about 480 s after the push (`IsCrashed`, the person lost). The craft stays. The EVA vessel stays listed with nobody aboard (known-bugs). |
| Hibernate, loaded craft (A primary, oxygen emptied in the sim tank and in its stand-in parts) | Mods' record Tourist after 1,200 steps of 30 s (36,000 s). Back to Crew one step after oxygen is refilled in both. |
| Hibernate, unloaded craft (oxygen emptied in the sim tank) | Tourist after 1,200 steps of 30 s. Back to Crew after the craft is loaded again (one switch and one step). Not while unloaded: 4,000 steps of 30 s after the refill, still Tourist. |
| Full modhost Install tier (`dotnet test modhost/Tests --filter "Tier=Install"`, detailed log) | Total 341, Passed 333, Skipped 8, Failed 0, 28.6 min. The 8 skips are the KPBS corpus tests (`GameData/PlanetaryBaseInc` is not in the corpus copy; the skip reason says so): KpbsFromDllTests 1, KpbsConverterTests 4, ModelObjectVisibilityTests 3. |

The earlier Install-tier runs looked like a hang at about 10 minutes, but the run takes about 29 minutes; they were stopped before it finished. No test hangs, so nothing is recorded in known-bugs for it.

## Not done or not verified

- **EVA as an unloaded stand-in beyond the load range (the first request).** Not done, and left as it is by decision of the coordinator. The sim keeps an EVA kerbal loaded at any range (plan 2328, deliberately), and the drain is exact at 200 km on that design, so the sim's EVA handling is unchanged. Making it unloaded would send a kerbal part through TAC's background processing, which is unknown and not attempted here.
- **The EVA vessel left after a crash** (known-bugs): not fixed. The removal is possible only if the crash flag outlives its step.
- **Ground impact kills.** The sim's crash rule (`IsCrashed`: a total loss loses everyone aboard) is unchanged. Whether a kerbal falling from about 28 km without a chute should die is in `owner-test-list.md`.
- **Supply back to an unloaded craft.** The mods see it only when the craft is loaded again (known-bugs).
- **Type change not in the sim.** The sim's roster keeps the role and save type after a mod's change to Tourist (known-bugs).
- **Food and water deaths on an unloaded craft** remain untested (CO2 kills first, known-bugs, plan 2328).
- The TAC classes were run twice in a row (two `dotnet test --filter "FullyQualifiedName~Tac"` commands, one after the other): both passed, 51 passed, 0 failed, 1 skipped each (KPBS corpus skip). Run 1 took 8 m 5 s, run 2 took 13 m 35 s. Each is a separate test process; this is not one process running the classes twice.

## Owner test items

Added to `docs/plans/owner-test-list.md` (original game only): does a kerbal who falls from about 28 km on EVA with no chute die on landing?
