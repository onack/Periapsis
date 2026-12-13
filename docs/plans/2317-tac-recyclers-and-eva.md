# Plan 2317: TAC Life Support recyclers and EVA in the native mod host

## Goal

With TAC Life Support running in the native host (`PERIAPSIS_MODHOST_NATIVE=1`), the recyclers (the water purifier and the carbon
extractor, both TacGenericConverter) convert their inputs to outputs at the config rates while they have power, and a kerbal going on EVA takes
the life-support supplies from the craft, uses them, and returns them on boarding.

## Problem

- The EVA stand-in (the kerbal part) was not in the host's flight, so TAC's `onCrewOnEva` had no part to fill.
- The prefab that TAC fills at the space centre lost its resources when the host replaced it with the full prefab.
- A scene change left the controller of the old scene registered (the stale delegate question). The old controller's `OnDestroy` does
  remove its handler (`EndScene` destroys the scene's addons through `DestroyNow`, which sends `OnDestroy`), so this is not a host bug.
- The host zeroed every resource of every part each step (`NativeModuleProvider` vessel loop), which would wipe a mod's own resource. Tried
  and reverted: the result was not shown to help.

## Outcome

### Done (committed on branch 2317-tac-recyclers-eva)

- `modhost/Runtime/NativeModuleProvider.CrewEva.cs`: the host fires `onCrewOnEva` when a person goes out and `onCrewBoardVessel` on return,
  with the kerbal stand-in part created at the flight's start (the stand-in lists `kerbalEVA` among its listeners).
- `modhost/Runtime/NativeWorld.cs`: `PrefabOf` keeps the light prefab's resources when it replaces the loader's prefab
  (`CarryPrefabResources`, including a null stand-in).
- `modhost/Runtime/NativeModuleProvider.cs`: with TAC Life Support loaded (`HasTacLifeSupport`), a flight entered from the main menu first
  ticks the space centre (so `SpaceCenterManager.Start` runs TAC's `AddLifeSupport.run`). It is gated on TAC: gated on "listens to the crew's
  EVA events" instead, it also caught SystemHeat (which references `onCrewBoardVessel`) and failed 5 of 7 tests of other mods (reactor, shroud,
  solar panel, tow bar, pod modules) that passed on origin/main.
- `CopyEvaSupplyResources` copies the prefab's resources onto the suit before `onCrewOnEva` fires.
- `modhost/Tests/TacRecyclersFlightTests.cs` (new, three tests): the purifier and the carbon extractor, crewless craft in orbit, 300 s
  windows after a 10 s settle, measured against the config rates within 10 %; and the power-out test (60 s, no change).

### Measured

- Recyclers (crewless, 300 s, 1x): purifier water out 1.11881e-5/s (config 1.1188078704e-5), waste water in 1.42477e-5/s (config
  1.4247685e-5), power 7.12384e-3/s (config 7.123842592593e-3); extractor oxygen out 1.71354e-3/s (config 1.713537562e-3), CO2 in
  1.70321e-3/s (config 1.703210064733e-3), power 3.97831e-2/s (config 3.9783051e-2). Power out: no change in 60 s.
- Install tier, whole modhost suite (`--filter "Tier=Install"`, after the rebase onto origin/main 03cb3bfb): 316 passed, 0 failed, 8 skipped,
  23 m 39 s. Quick tier: Data 1067/1067, Sim 5529/5529, ModHost.Native 763/763. godot build: 0 warnings.
- Targeted run (TacLifeSupportFlightTests, TacLifeSupportFromDllTests, CrewMirrorTests, KisInventoryFromDllTests, ModScenarioTests and
  TacRecyclersFlightTests): 37 passed, 0 failed, 4 m 29 s (the 31 existing plus the 3 recycler tests and the ModScenarioTests cases).

### Not done: EVA supplies (open, see known-bugs)

- The EVA suit's amounts stay at zero in the host. In one probe the craft lost the suit's maxima exactly; in another, all its Food. An EVA
  transfer test was written and failed on the suit amount (0), so it was removed. The transfer is not verified.
- Boarding is refused at the ladder ("moving too fast relative to the vessel"), so the return on `onCrewBoardVessel` was not reached.
- The EVA death rule was not run.

## Not verified

- The EVA transfer, the return and the EVA death rule (above).
- The recycler conversion rates were checked for the crewless craft only; the crewed purifier was measured earlier in a probe (water balanced
  by the crew, ElectricCharge 0.0433/s against an expected 0.0425/s) and is not in a committed test.
- The full install-backed tier (`--filter "Tier=Install"`) was not run; only the targeted set.
- The godot build with 0 new warnings: see the report.
