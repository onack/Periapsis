# Plan 2319: the space centre before every flight in the native mod host

## Goal

In the original a game always enters the space centre before a flight, so the space centre's addons and scenario modules have run by the time
the flight starts. Plan 2317 made the native host tick the space centre first, but only for a mod set with TacLifeSupport (`HasTacLifeSupport`).
This plan removes that gate: the space centre is ticked for every mod set, and the state that the tick leaves behind is fixed so that the
seven mod tests that the ungated tick broke pass again.

## Problem

With the gate removed, seven Install-tier tests failed (they pass on `origin/main`, where the flight does not tick the space centre):

- `SystemHeatFromDllTests.Reactor_modules_run_from_the_dll`
- `ScansatFlightTests.Coverage_saved_and_loaded_through_the_restricted_formatter_is_equal`
- `NearFutureSolarFromDllTests.The_curved_solar_panel_runs_from_its_dll_and_makes_charge_in_sunlight`
- `ModSetRoundTripTests.A_career_with_all_sixteen_mods_survives_save_and_resume`
- `KasFromDllTests.Kas_tow_bar_is_restored_when_a_head_resumes_before_its_first_step`
- `FlightComputerModsTests.The_pod_modules_run_in_flight_and_their_toolbar_buttons_open_windows`
- `DeployableEnginesFromDllTests.Lift_fan_shroud_opens_when_the_engine_ignites_from_the_dll`

Each one fails alone too, so none of them is cross-test interference. The causes were found by tracing the scene starts and ends (a temporary
log, removed before the commit) and by one-variable changes between runs:

1. **The craft's parts ticked in the space centre.** The craft is spawned before the first step, so `Tick` ran its parts' `Update`/`FixedUpdate`
   under the space centre's scene flags (`HighLogic.LoadedSceneIsFlight` false). With the tick skipped entirely, NearFuture's curved panel,
   DeployableEngines' lift fan and SystemHeat all passed. Fix: the craft's vessel and part objects are inactive for the space centre's tick and
   active again after it (`TickSpaceCentreWithoutCraft`).
2. **The craft's vessels were announced as loaded in the space centre.** `RefreshVesselModuleActivation` only reacts to a change of `loaded`, so
   the vessel modules heard `OnLoadVessel` in the space centre, and the flight-scene-only modules (SystemHeat's heat vessel module, flagged
   FlightScene | UnloadedVessels) were never enabled in the flight: the radiator loop stayed at 0 K, and the career's heat loop was empty after a
   resume. Fix: the craft is unloaded (`loaded = false`) for the tick and loaded again after it, so the flight's first tick announces the load.
3. **The space centre's end destroyed the craft's own mod objects.** `DestroySceneObjects` destroys every root a mod made that holds a mod
   component. A KAS tow bar's connector object (a root with a `Rigidbody`, `ConfigurableJoint` and `KASInternalBrokenJointListener`) was made
   before the first step, so the space centre's end destroyed it and the resumed link was lost (`VesselLinks` 0, the joint itself still there).
   The MechJeb test changes from failing to passing with this keep and no other change; which MechJeb root it was was not traced. The original's space centre has no craft, so nothing of the craft is destroyed
   there. Fix: the roots that exist when the space centre's tick starts are kept through that scene's end (`_spaceCentreKeptRoots`, cleared at
   the end of the space centre).
4. **ScanSat's test, not the host.** `Coverage_saved_and_loaded...` waits for the first formatter read (`RestrictedBinaryFormat.ReadCount`), a
   process-wide counter. The first flight's own scenario load already read a `System.Byte[]` (`SCANcontroller.OnLoad` reads the blob the space
   centre saved), so the second session's wait loop ended at 0 steps, before that session had entered its flight, and its coverage read found no
   data. Fix in the test: the counter is cleared after the second session's load, so the wait is for that session's own read. The host's
   behaviour is unchanged: the read is the first flight's load of the saved blob, as in the original.

## Outcome

### Done (branch 2319-space-centre-before-flight)

- `modhost/Runtime/NativeModuleProvider.cs`: the gate on `HasTacLifeSupport` in `EnterScene` is removed; `TickSpaceCentreWithoutCraft` (items
  1 and 2) is the space centre's tick; `_spaceCentreKeptRoots` (item 3) is set by it and cleared at the space centre's end in `EndScene`, and
  `DestroySceneObjects` skips those roots.
- `modhost/Tests/ScansatFlightTests.cs`: the formatter read counter is cleared before the second session's wait loop (item 4), with a comment.
- `docs/plans/known-bugs.md`: the entry "A flight from the main menu passes the space centre only when TAC is loaded (plan 2317)" is deleted.

### Measured

- The seven tests, run together with the final code: 7 passed, 0 failed (`dotnet test modhost/Tests --filter ...`).
- Ablation runs (same seven tests, one change at a time): items 1 only: NearFuture, DeployableEngines and ScanSat pass; SystemHeat, the career,
  KAS and MechJeb fail. Items 1 and 2: SystemHeat and the career pass; KAS and MechJeb fail. Items 1, 2 and 3: all 7 pass. Items 2 and 3 without
  item 1: NearFuture, DeployableEngines and SystemHeat fail, the career, KAS and MechJeb pass.
- The full acceptance is in the report below.

## Not verified

- The EVA and TAC behaviour of plan 2317 (`TacRecyclersFlightTests`, `TacLifeSupportFlightTests`) is covered by the Install-tier run only.
- The space centre's tick now runs for every mod set, so a flight that is entered from the main menu of a mod set with no space-centre addons
  takes the same path. Its effect on the harness's `pad-idle`/`launch` scenarios was not measured.
- Two warnings in `modhost/Tests/TacRecyclersFlightTests.cs` and `TacLifeSupportFlightTests.cs` (CS8604, `TrySpawnSingleCraftOrbital`
  catalogue argument) come from plan 2317 and were left as they are.
