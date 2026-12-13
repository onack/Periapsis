# Plan 2345: the nuclear thermal engine pack and the cryogenic tank pack

**Status:** implemented on branch `kerbal-atomics`, not merged or pushed.

**Fixes:** nothing listed in known-bugs (the negative alternator rate was not recorded there).

## Problem

The owner's modded install holds the nuclear thermal engine pack (`GameData/KerbalAtomics`: configs, models and textures, no DLL), its hydrogen
patches for other packs (`GameData/KerbalAtomicsLH2NTRModSupport`, configs only) and the cryogenic tank pack it depends on (`GameData/CryoTanks`:
hydrogen tanks and `SimpleBoiloff.dll`). None of the three had a row in `ModCompatibilityNotes`, and nothing had been measured.

## What the packs use

- Engines (8 parts): stock modules (`ModuleEnginesFX`, `MultiModeEngine`, `ModuleGimbal`, `ModuleGenerator`, `ModuleAlternator`, `ModuleJettison`,
  `ModuleActiveRadiator`, `ModuleColorChanger`, `ModuleSurfaceFX`, `ModuleTestSubject`), `FXModuleThrottleEffects` (a stock class no stock part uses),
  `ModuleDeployableEngine` (the DeployableEngines DLL) on three engines and B9 Part Switch on two. The effects-mod plume files are gated on that mod
  (`NEEDS[Waterfall]`), which is not installed, so no part carries `ModuleWaterfallFX`. With the tank pack present the engines keep hydrogen (the
  pack's liquid-fuel fallback patch needs the tank pack absent).
- Tanks (15 parts): the tank pack's patch removes the hydrogen resource and adds a B9 fuel switch (hydrogen and oxidiser, hydrogen, methane, methalox,
  oxidiser) and `ModuleCryoTank` (boil-off 0.05 % an hour of hydrogen; cooling 0.05 charge/s per 1000 units for a hydrogen-only tank).
- The cryogenic module (`SimpleBoiloff.dll`, published source read, not copied; owner permission) runs in `FixedUpdate`: with cooling on it takes
  `cost x fixedDeltaTime` charge through `part.RequestResource`, and when it cannot (or cooling is off) it boils the fuel off through the same call.

## Changes

- `ModuleAlternator` with a negative rate is a draw while the engine burns (`data/Parts/AlternatorData.cs`, `sim/Resources/EcPoolSnapshot.cs`,
  `sim/Resources/ElectricalSystem.cs`, the part window's power line in `DemoFreePlaySession.PowerLines.cs`). The engines' reactor is a generator of
  2 charge/s that is always on and an alternator of -2: idle the engine charges the craft, at full thrust it takes the charge back. The reader dropped
  any rate at or below zero, so a burning engine still made 2 charge/s.
- Tests: `NuclearThermalEngineFromDllTests` (install tier, `PERIAPSIS_MOD_CORPUS`), a hydrogen tank case in `B9PartSwitchFromDllTests`, and
  `ElectricalSystem076Tests.Alternator_WithNegativeRate_DrawsInProportionToThrust` (quick tier, a positive rate as control).
- Docs: rows for `KerbalAtomics`, `KerbalAtomicsLH2NTRModSupport` and `CryoTanks`; docs/43 regenerated; known-bugs entries for what is left.

## Outcome

Measured with the owner's modded install as the corpus (pod, `hydrogen-125-1`, `ntr-sc-125-1` on the pad at 0.989 atm; the DLLs of B9 Part Switch,
the tank pack and DeployableEngines on the native host):

- Catalogue: all 8 engines and 15 tanks load; the only inert modules are those another DLL of the set runs (TweakScale, the aerodynamics mod's three,
  `ModuleCryoTank`, `ModuleDeployableEngine`) and `FXModuleThrottleEffects`. The editor's subtype chooser of the tank reaches the B9 DLL (index 2 held),
  and a craft saved with `currentSubtype = LH2` flies with 6000 units of hydrogen and no oxidiser.
- Engine, hydrogen mode, after the 10 s spool-up: flow 7.179 kg/s against 7.192 from the config (67 kN at Isp 950 s), Isp 198.4 s at 0.989 atm against
  198.3 s on a straight line between the config's 950 and 190 s; thrust 13,968 N.
- Oxidiser-augmented mode (the stock mode toggle): 160 kN vacuum figure, 44,991 N on the pad, hydrogen to oxidiser 15.00 against the config's 1.5 to 0.1.
- Charge: idle +1.521/s (generator 2, less 0.3 cooling and the pod's 0.18); burning -0.379/s, so the alternator takes 1.90 at 95 % of full thrust.
  Before the fix the burn read +1.917/s.
- Cryogenic tank: cooling costs 0.300 charge/s (config 6000/1000 x 0.05) and nothing boils off; with cooling off it loses 0.0500 units a minute
  (config 0.05 % an hour of 6000 = 0.05/min) and the mod's own status reads "Losing 0.05 u/min"; the charge the cooling took comes back. Without the
  tank pack's DLL nothing boils off (negative control).
- Look (`-harness launch`, sun at 85 degrees, `C:\tmp\watomics-run2\out\harness-launch.png`, not committed): the pod, the foil-finish tank and the
  engine are drawn, and a red-orange exhaust shows below the nozzle while it burns.

Not done or not measured: the heat glow (`FXModuleThrottleEffects` is inert, so the colour changers are not driven by throttle); whether the exhaust
drawn is the pack's own plume model; the deployable engines' shrouds and the jettisoned fairings of these parts; the active radiator's core cooling;
`KerbalAtomicsLH2NTRModSupport`'s patches (they target packs not in the set: Restock+ engines, Near Future Aeronautics, and others).
