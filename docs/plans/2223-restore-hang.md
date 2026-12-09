# Plan 2223: resuming a saved flight hangs at 41 % (the mod host's first world tick)

**Status:** fix on branch `2223-restore-hang`, not merged. Owner bug, 2026-12-09.

## Problem

With the native mod host on (`PERIAPSIS_MODHOST_NATIVE=1`), resuming the owner's modded save `modtest/persistent` hangs on the loading
screen at "Restoring the saved flight" (41 %). One core busy, working set growing to about 10 GB, never finishes. A new game on the
same build starts and works, and so does the hub; only resuming a save with mod parts hangs.

## Diagnosis

- A managed stack of the hung process (`dotnet-stack report`, both samples the same) runs:
  `FlightResume.Apply` → `CraftModuleMass.WithModelScales` → `ExternalModules.PartScale` → `NativeModuleProvider.DescribePart` →
  `EnsureWorld` → `EnsureWorldSteps` → `NativeWorld.Tick` → `EngineRuntime.RunTick` → Kopernicus `RuntimeUtility.Start` →
  `CalculateHomeBodySMA` → `CelestialBody.get_referenceBody` (the loop).
- The owner's log of the hung run shows the same order: after the Kopernicus and KSPTextureLoader start warnings, nothing more.
- `CelestialBody.referenceBody` in the stand-in answers `this` when `orbit.referenceBody` is null (`modhost/Stubs/Assembly-CSharp/World.cs`).
  Kopernicus walks from the home body up its reference chain until the star; a home body with no orbit parent answers itself forever.
- Instrumented run: the only body whose orbit parent was null at that moment was **Kerbin** (the home body). Each stock body was created once
  (`NativeWorld.Body`), so this is not duplicate creation. The orbit parents are set only by `NativeWorld.MirrorBodies`, which runs when the bodies
  are supplied.
- Why the bodies were not supplied: `DemoFreePlaySession` gives the mod host its bodies (`SupplySceneBodies`) when a craft file is launched
  (`externalCraftPath`) and in the hub and editor. A save resume gives no craft file. `FlightResume.Apply` then runs the part-scale probe
  (`WithModelScales`) on every saved part that keeps a module. That makes the mod host's world with no bodies, and its first tick runs the mods'
  start.
- The saves that hang carry such parts: `kis_concreteBase` (KIS) in every save and `TweakScale` in `persistent.sfs`. A new game has none of them
  at resume time, and its craft spawn through the editor path, which supplies the bodies first. That is why a new game works.
- Bisect of today's history is not conclusive: the hang reproduces on the oldest commit of the window tried (`dc36cecb`, Dec 7) and on
  `c37a2398` and `3d4029aa`. `4392683` (Dec 2) runs the resume without a hang, but that commit has no native host, so it does not run Kopernicus.
  The defect is in the resume path of the native-host era (plan 1648 introduced the body hand-over before the world; resume was never given one).

## Fix

- `DemoFreePlaySession.SupplyExternalBodiesBeforeResume()` (`sim/Presentation/DemoFreePlaySession.ExternalModules.cs`): gives the provider the
  home system (`SupplySceneBodies`) when a provider is set. `EnsureExternalHosts` gives them again once the flight runs, as the hub does.
- `FlightResume.Apply` (`sim/Presentation/FlightResume.cs`) calls it before the vessel loop, so the bodies precede the first part-scale probe.

## Test

- `tests/Periapsis.Sim.Tests/FlightResumeBodiesTests.cs`: a save with a part that keeps a module, a fake provider recording the order of
  `SupplySceneBodies` and `PartScale`. Asserts the bodies come first. **Fails without the fix** (verified by disabling the call:
  `Failed! 1`), passes with it.

## Results

- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors.
- Harness `-harness boot -boot-load modtest/persistent` on a copy of the owner's `modtest` save (read-only copy in `C:\tmp`) with the copied modded
  install and the save's mod list (`-mods`): before the fix the run hangs at the resume (one core, 5.8 GB, log stops at the Kopernicus warnings);
  after the fix `resume: 21 vessel(s) at UT 12316.9`, the hub is entered (`enteredHub: true`) and the run finishes. Session task 65 s (was
  unbounded).
- Quick tier: see the hand-back.

## Open

- The session task still takes about 65 s in the harness with the mod host on (the mod start itself, not the hang). Not in this plan.
- The fix relies on the stand-in's reference chain of a home body with no orbit parent; a defensive guard in the stand-in (a body with no orbit
  parent is not its own reference) is not added here, because the stock game answers the same way for the root only.
