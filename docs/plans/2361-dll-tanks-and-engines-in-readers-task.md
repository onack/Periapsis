# Plan 2361 task: DLL tanks and engines in every reader

Companion to `2361-dll-tanks-and-engines-in-readers.md`. Read its Causes and Design first. Slice A lands first. After it, slices B, C, D and E
touch separate files and can run in parallel. F is last.

## Rules for every slice

- Read `AGENTS.md`, `modhost/README.md` and `docs/plans/how-to-implement-a-plan.md` Stage 3.
- Own worktree: `git -C <repo> worktree add -b 2361<x>-<slug> C:\tmp\w2361<x> origin/main`. Never edit or build the main checkout.
- Own corpus copy: `robocopy C:\tmp\ksp-rss-copy C:\tmp\2361<x>-rss /E` (PowerShell). Never write to the shared copy, and never use `KSP-modtest*`.
  Set `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_RSS_CORPUS=C:\tmp\2361<x>-rss`. Delete the copy before you report, with its own command
  (`Remove-Item C:\tmp\2361<x>-rss -Recurse -Force`).
- Provider fixture: copy `ExternalEngineStateTests.WithBoosterOnPad` (`modhost/Tests/ExternalEngineStateTests.cs:32-58`). It sets the mod set and
  the provider, runs a pad session of `solidBooster_v2` for 5 steps so the provider has its parts, and restores the provider in `finally`.
- Crafts: `<corpus>/Ships/VAB/Jumping Flea.craft` (8 parts, all installed; the booster `solidBooster.sm.v2` holds 1,701 HTPB units = 2,011 kg
  from its RF tank) and `Space Station Core.craft`. Load them with `EditorAssemblyDraftCraftLoader.Load(CraftDocument.Parse(text), catalogue)`.
- With no provider, every changed reader must give exactly what it gave before (`EditorPartResources.Of` returns the config list then).
- Licence header on new `.cs` files; no `==` on floats; no new warnings; quick tier (`dotnet test Periapsis.sln --filter
  "Tier!=Install&Tier!=Slow"`, three `Passed!` lines) plus your targeted classes. Stop before committing. Report the files, the result lines,
  the warning count and the numbers.

## Slice A: cost reads the DLL tanks

**Files:** `sim/Career/CraftCostRules.cs`.
**First:** measure for `solidBooster.sm.v2` with the provider: `def.Cost` and `FullResourceValue` with the real unit costs
(`ResourceDefinitionConfig.UnitCosts`), the config list and `EditorPartResources.Of`. If config cost minus the full RF tank value goes below 0,
RealFuels' tank cost is not in the config cost. Then `Dry` subtracts only the config-listed resources, and the module's tank contents are added as
`Resources`. Write down which case holds in the plan's Outcome.
**Change:** `CostedPart` gets `IReadOnlyList<ConfigNode>? Kept = null`. `CostedPartOf` passes `entry.KeptModules`, and `OfCraftText` passes
`CraftModuleMass.NodesOf(p, ModuleSupport.For(...))` (the catalogue is not at hand there: take the kept nodes as `ResourcesForCraftPart` does, or
leave `OfCraftText` on its instance `RESOURCE` nodes, which the craft carries). `FullResourceValue(part, unitCosts, kept)` and the fills map at
`:128` read `EditorPartResources.Of(definition, kept)`, using `spec.Amount` as the default, not `MaxAmount`, where the module's amount is below max.
**Test:** `DllTanksAndEnginesTests.Cost_counts_the_rf_tank`: `Jumping Flea` draft, unit cost 1, `CraftCostRules.OfDraft(...).Resources`. It was 0 and
should now be 1,701 +/- 1 %. `Space Station Core`: 1,600 -> 126,807 +/- 1 %. The existing cost tests stay green.

## Slice B: facility limits and the contract observation read the DLL tanks

**Files:** `sim/Career/FacilityLimitRules.cs`, `sim/Presentation/DemoFreePlaySession.Contracts.cs` (only `:254`).
**Change:** at `FacilityLimitRules.cs:136` and `:186`, read `EditorPartResources.Of(def, e.KeptModules)` (pass `kept` into `ResourceTonnes`). In the
contract editor observation, read `EditorPartResources.Of(definition, e.KeptModules)`.
**Test:** `Facility_mass_counts_the_rf_tank`: `Jumping Flea`, `OfDraft(...).MassTonnes - dry` goes from 0 to 2,011 kg +/- 1 %.
`Editor_observation_holds_the_rf_tank`: drive it through a session with contracts on if one is cheap to set up. Otherwise extract the
resource sum into an internal static helper and test that, with HTPB = 1,701 +/- 1 %.

## Slice C: one engine reader for a definition; flight and part-window readers use it

**Files:** `sim/Craft/DemoEngineModule.cs`, `sim/Presentation/DemoFreePlaySession.cs` (only `EngineReadouts`, `:10279-10330`),
`sim/Presentation/DemoFreePlaySession.PartInfo.cs`, `sim/Presentation/PartActions.cs` (only `:1707-1719`),
`sim/Presentation/DemoFreePlaySession.PlaneType.cs`, `sim/Presentation/DemoFreePlaySession.Contracts.cs` (only `ContractPartCanWork`, `:676-690`;
coordinate with slice B on the file and merge B first).
**Change:** add `TryParseDefinitionEngine(def, secondary, out spec)` = `EngineModes.TryPickFor(def, EditorPartId, secondary, out spec)`, with
`public const string EditorPartId = "\u0001editor"`. `ElectricChargeRateAtFullThrust` uses it. `EngineReadouts` uses `TryParseEngine(def,
part.PartInstanceId, secondary, ...)`. `IsEnginePartByName(string)`, `PrimaryHasJetEngine` and `ContractPartCanWork` use the definition reader. Leave
`BuildJetAir` (`:2346`) and `StepJetFlameout` (`:10351`) on the stock reader, with a comment saying why: a DLL jet runs its own flameout.
**Test:** `Definition_engine_reader_finds_every_engine_the_stager_finds`: over the copy's 24 non-RO VAB crafts, for each entry,
`TryParseDefinitionEngine(...) && VacuumIspSeconds > 0` equals `PartStagingEligibility.IsEngine(def)`. Report the counts: `Jumping Flea` 1, `Ariane 5`
10, `FAR Shuttle 'Montauk'` 23 (before: 0 everywhere with `TryParseStockEngine`). `Engine_readout_lists_the_rf_booster`: in `WithBoosterOnPad`
with `BurnCraft`, stage once and step 10. Measure the row count before the change and put the number in the report. After: 1 row, max thrust
533.3 kN +/- 0.1 %.

## Slice D: the catalogue card and sort see DLL engines and tanks

**Files:** `data/Parts/PartInfoLines.cs`, `sim/World/ExternalModules.cs` (only the `Provider` setter).
**Change:** add `public static Func<PartDefinition, (double MaxThrustKn, double VacuumIsp, double SeaLevelIsp)?>? ExternalEngine` and
`public static Func<PartDefinition, IReadOnlyList<(string Name, double Max)>>? ExternalResources` to `PartInfoLines`. They are used only when the
config has no stock engine module or no `RESOURCE` node. The `Provider` setter sets them from `EditorEngineStateOf` (via
`DemoEngineModule.TryParseDefinitionEngine`, so it needs slice C merged) and `EditorPartResources.Of(def, null)`, and sets them to null when the
provider is null.
**Test:** `Catalogue_card_shows_the_rf_booster`: `PartInfoLines.EngineMaxThrustKn(solidBooster.sm.v2)` was null and should now be the editor engine
state's thrust +/- 0.1 %. The card text has an HTPB line. A stock install-free test: with the hooks null, the card of a stock fixture part is
unchanged.

## Slice E: contract module type, craft writer stage flag, thrust limiter

**Files:** `sim/Contracts/Config/Runtime/ConfigRequirements.cs`, `sim/Contracts/Config/Expressions/ConfigWorld.cs`, `sim/Contracts/ContractWorld.cs`,
`sim/Presentation/DemoFreePlaySession.Contracts.cs` (wire the callback only, after B and C), `sim/Craft/EditorAssemblyDraftCraftWriter.cs`,
`sim/Craft/EditorAssemblyDraftCraftLoader.cs` (only `:1020`).
**Change:** `PartModuleTypeUnlocked` with `type == "Engine"` calls a new `ModuleTypeUnlocked("Engine")`. The session answers it with an unlocked
part that has a module name for which `EngineModuleNames.IsEngine(name)` is true. Other types keep today's path. In the writer, `IsStageAction`
and `GetEngineModuleName` accept `EngineModuleNames.IsEngine(name)`. **First** check whether a DLL engine's kept module already round-trips
`thrustPercentage`: set a thrust limit on the booster in a draft, write, load, compare. Change the loader at `:1020` only if it does not.
**Test:** install-free `PartModuleTypeEngineTests`: a `ConfigWorld` whose unlocked part has `ModuleEngines`. `PartModuleTypeUnlocked type=Engine`
was false and should now be true. Realism: `Writer_stages_the_rf_engine`: write the `Jumping Flea` draft; the booster's `sqor` was -1 (measure it
first) and should now be its stage.

## Slice F: regression and leftovers

**Files:** tests only, plus `sim/Presentation/PartCatalogue/PartStagingEligibility.cs` if the test fails.
**Change:** a test that classifies `solidBooster.sm.v2` with `PartStagingEligibility.IsEngine` **before** the provider is set, then sets it and asks
again. If the first answer sticks (the per-definition cache), clear `FlagsByDefinition` from the `ExternalModules.Provider` setter in the same way as
`EditorEngineCache`. Check `sim/Vessel/CraftSpawn.cs:113,231` (`EstimateDryMass` without `CraftModuleMass.Bind`). If a head's spawn reaches it,
pass the binder and test a Procedural Parts tank's spawn dry mass. Otherwise add it to `docs/plans/known-bugs.md` with the evidence.
**Test:** the stock regression run of the plan's last table row, and the full set of `DllTanksAndEnginesTests`.
