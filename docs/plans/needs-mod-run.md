# Mod-test runs this machine owes

Open items only: a test class that skipped for a mod folder one machine lacks, and the machine that has that folder runs it on the current
`main`. On a pass, delete the line and name it in that machine's commit. On a failure, delete the line and open a plan or a `known-bugs.md`
entry with the failing names. Never mark a line done. The rules are `docs/43-mod-compatibility.md` section 6 (plan 2335).

Line format:

```
- [ ] <commit or plan NNN>: run <TestClass, ...> (Tier=Install) on a set with GameData/<Folder>, ... — from the <modtest|rss> machine, <date>
```

## Sets per machine

Names only (from `tools/ModCoverage` output, no paths). Update it when a machine's copies change.

- This machine (modtest and realism copies, odd plan numbers; recorded 2026-12-14 from `tools/ModCoverage`):
  - `modtest`: 000_ClickThroughBlocker, 000_Harmony, 000_KSPBurst, 000_SerializationFix, 001_ToolbarControl, 999_KSP-Recall, 999_Scale_Redist.dll, B9AnimationModules, B9PartSwitch, B9_Aerospace, B9_Aerospace_HX, BoulderCo, CTTP, CommunityCategoryKit, CommunityResourcePack, CommunityTechTree, ContractConfigurator, CustomBarnKit, Custom_FARAeroData.cfg, DMagicOrbitalScience, DeployableEngines, DynamicBatteryStorage, EnvironmentalVisualEnhancements, FerramAerospaceResearch, Firespitter, FuelTanksPlus, JSI, KAS, KIS, KSPCommunityFixes, KSPTextureLoader, KerbalChangelog, KerbalEngineer, Kopernicus, MechJeb2, MechJebForAll, Mk2Expansion, ModularFlightIntegrator, ModuleManager.4.2.3.dll, ModuleManager.ConfigCache, ModuleManager.ConfigSHA, ModuleManager.Physics, ModuleManager.TechTree, NearFutureAeronautics, NearFutureConstruction, NearFutureElectrical, NearFutureLaunchVehicles, NearFutureProps, NearFuturePropulsion, NearFutureSolar, NearFutureSpacecraft, OPM, ProceduralParts, REPOSoftTech, ROUtils, ReStock, ReStockPlus, SCANsat, SmokeScreen, Squad, SquadExpansion, StockAlarmClockDisabler, SystemHeat, ThunderAerospace, TriggerTech, TweakScale, TweakScaleCompanion, WildBlueIndustries, XenonHallThrusters
  - `rss`: 000_ClickThroughBlocker, 000_Harmony, 000_KSPBurst, 000_SerializationFix, 001_ToolbarControl, 999_Scale_Redist.dll, 999_Scale_Redist.version, AJE, CommunityResourcePack, EngineGroupController, FerramAerospaceResearch, KSPCommunityFixes, KSPTextureLoader, KerbalChangelog, KerbalJointReinforcement, Kopernicus, ModularFlightIntegrator, ModuleManager.4.3.0.dll, ModuleManager.ConfigCache, ModuleManager.ConfigSHA, ModuleManager.Physics, ModuleManager.TechTree, ROUtils, RSS-Textures, RealChute, RealFuels, RealHeat, RealPlume, RealSolarSystem, RealismOverhaul, SmokeScreen, SolverEngines, Squad, SquadExpansion
  - Not present here: KerbalAtomics, CryoTanks, PlanetaryBaseInc, FShangarExtender, ProceduralFairings, ProceduralFairings-ForEverything.
- The other machine (even plan numbers): not yet recorded here; it fills in its own sets on its next run.

## Open items

- [ ] plan 2335: run `HangarExtenderFromDllTests` (Tier=Install) on a set with GameData/FShangarExtender, GameData/000_Harmony, GameData/000_ClickThroughBlocker, GameData/001_ToolbarControl — from the modtest/rss machine, 2026-12-13
- [ ] plan 2335: run `ProceduralFairingsFromDllTests` (Tier=Install) on a set with GameData/ProceduralFairings, GameData/ProceduralFairings-ForEverything, GameData/ROUtils, GameData/KSPCommunityFixes, GameData/ModuleManager.4.2.3.dll — from the modtest/rss machine, 2026-12-13. ProceduralFairingsFromDllTests after plan 2337 (FindModelTransform checks the model root first again; the fairing mesh lookup is unchecked).
- [ ] plan 2335: run `NuclearThermalEngineFromDllTests` (Tier=Install) on a set with GameData/KerbalAtomics, GameData/CryoTanks, GameData/B9PartSwitch, GameData/DeployableEngines — from the modtest/rss machine, 2026-12-14. Before plan 2335 these five tests passed without running (silent early return); the modtest copy here lacks the two packs.
- [ ] plan 2335: run `KpbsConverterTests`, `KpbsFromDllTests`, `ModelObjectVisibilityTests` (Tier=Install) on a set with GameData/PlanetaryBaseInc — from the modtest/rss machine, 2026-12-13
