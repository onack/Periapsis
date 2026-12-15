# Plan 2361: readers that see only config tanks and stock engines miss the mod DLLs' tanks and engines

**Status:** diagnosed, plan written, not implemented. **Branch:** `2361-mod-dll-tanks-engines`.
**Set measured:** the realism set (RSS/RO, `PERIAPSIS_RSS_CORPUS`, every `GameData` folder but `Squad`/`SquadExpansion`), native host
(`NativeModuleProvider`, the mods' own DLLs). Base: `origin/main` 22fc4370.

## Problem

With a mod that makes tanks or engines at run time (RealFuels `ModuleFuelTanks` and `ModuleEnginesRF`, SolverEngines/AJE engines, B9PartSwitch,
Procedural Parts), the part's config has no `RESOURCE` node for its tanks and no `ModuleEngines`/`ModuleEnginesFX` node for its engine. Plans
1761/1776/1868 (tanks: `ExternalModules.PartScale` -> `EditorPartResources.Of`) and 2332 F2/K (engines: `EngineModes.TryPickFor` ->
`ExternalModules.EngineStateOf`/`EditorEngineStateOf`) taught the editor stage readout and the flight thrusters to read the provider. Many other
readers still read the config only. The player sees a craft cost without fuel, a facility mass limit that passes a craft too heavy for it, empty
engine readouts, missing catalogue engine stats, and contract checks that do not see the engines.

## Measurements (before)

Temporary install-tier probe (`modhost/Tests`, `NativeWorld` collection, not committed). It used a pad session of `solidBooster_v2` to bring the
provider up, the same way `ExternalEngineStateTests.WithBoosterOnPad` does. Then it went over every non-RO craft in the copy's `Ships/VAB` and
`Ships/SPH`. The RO/RN/FASA crafts were left out because their parts are not installed: `RO RN Sputnik 1` misses 29 of 33 parts and `RO RN Vanguard-1`
misses 10 of 12. In this set only stock parts with RO patches can be built.

**Engines.** Over the 24 VAB crafts and their part entries, `DemoEngineModule.TryParseStockEngine(def)` found **0** engines in every craft. The
provider-aware `DemoEngineModule.TryParseEngine(def, <id>, false)` found 1 in `Jumping Flea`, 1 in `Kerbal X` (`liquidEngine1-2`), 10 in `Ariane 5`,
23 in `FAR Shuttle 'Montauk'`, and 1 per `turboFanEngine` entry in `Aeris 3A`. `PartStagingEligibility.IsEngine` and `StageIconClassifier` already
agree with the provider-aware reader on those parts.

**Tanks.** `Jumping Flea`, loaded as a draft (`EditorAssemblyDraftCraftLoader.Load`, kept modules from the craft), 8 entries:

| Reader | Resources it counts |
|---|---|
| `EditorPartResources.Of(def, kept)` with the entries' fills: what the editor stage readout uses | **2,011 kg, 1,701 units** (the booster's HTPB) |
| `FacilityLimitRules.OfDraft(...).MassTonnes` less the dry 1.305 t | **0 kg** |
| `CraftCostRules.OfDraft(...)` with unit cost 1 for every resource (`Resources` = units counted) | **0 units** |

`Space Station Core` shows the same thing in units: 126,807 live against 1,600 for the cost reader. `Bug-E Buggy` (530 against 530) and
`Prospector Rover` (200 against 200) agree, because their tanks are config tanks. Totals over the config only versus `EditorPartResources.Of(def,
null)`: `Jumping Flea` 0 against 2,011 kg, `Ariane 5` 31,600 against 1,295,509 kg, `Learstar A1` 3,006 against 2,593,648 kg, `Science Jr` 210 against 98,020
kg. Some RO-patched stock tanks hold nothing by default (`fuelTank`, `Rockomax32_BW`: 0 resources from both). A stock craft's `LiquidFuel`/`Oxidizer`
`RESOURCE` nodes are names an RF tank does not take. Both of those are outside this plan.

`CraftMassEstimate.EstimateWetMass` (data layer) reads the craft file's `RESOURCE` nodes, and the realism crafts carry them (`Kerbal X`: 18,824 kg in
the file). It has no caller in `sim/` or `godot/` outside tests. The dry-mass half (`EstimateDryMass`) is used without the module-mass binder at
`sim/Vessel/CraftSpawn.cs:113,231` (see "Other readers").

## Causes (file:line, at 22fc4370)

### A. Tank contents read from the config's `RESOURCE` nodes only

| # | Where | Reader | Player sees |
|---|---|---|---|
| A1 | `sim/Career/CraftCostRules.cs:22` `PartCostRules.FullResourceValue` | `ParseResourceNodes(part.SourceNode)` | The full-tank value is 0 for an RF tank. `Dry` = cost less contents, so the dry cost is too high and the content cost is 0 (editor cost, launch charge) |
| A2 | `sim/Career/CraftCostRules.cs:128` `CraftCostRules.CostedPartOf` (draft fills -> amounts) | config specs only | A fill the player set on a DLL tank is dropped: amounts are built over config names only |
| A3 | `sim/Career/CraftCostRules.cs:94-96` `Compute`, `Amounts is null` -> `FullResourceValue` | via A1 | A draft entry without fills costs no fuel |
| A4 | `sim/Career/FacilityLimitRules.cs:136` `OfDraft` (fills map) and `:186` `ResourceTonnes(def, null)` | config specs only | The facility mass limit leaves out DLL tank contents: `Jumping Flea` 1.305 t instead of 3.316 t. A craft over the pad's limit launches |
| A5 | `sim/Presentation/DemoFreePlaySession.Contracts.cs:254` editor `VesselObservation` resources | config specs only | Contract "has resource X" checks in the editor (pre-launch) see no RF tank contents |
| A6 | `sim/Presentation/DemoFreePlaySession.EvaConstruction.cs:56` | config specs only | A part built on EVA in flight gets no DLL tanks (`[P]`, by reading) |
| A7 | `sim/Presentation/DemoFreePlaySession.PartSwitch.cs:133` | config specs of the new bound definition | A part switch in flight drops DLL tanks (`[P]`, by reading) |
| A8 | `data/Parts/PartInfoLines.cs:62` catalogue card resource lines | config `RESOURCE` nodes (data layer, no provider) | The catalogue card lists no tanks for an RF tank |
| A9 | `data/Craft/CraftMassEstimate.cs:98` `EstimateWetMass` | the craft file's `RESOURCE` nodes | Correct for saved crafts; no product caller. Left as it is. It is noted because the brief named it |

`CraftResourceBuilder.ResourcesForInstance`/`ResourcesForCraftPart` (`sim/Craft/CraftResourceBuilder.cs:80-110`), `EditorStageAnalysis`
(`:288`, `:365`) and `PartWindowModel.Editor` (`:275`, `:422`) already go through `EditorPartResources.Of`. They are the pattern to copy.

### B. Engines read from the stock module names only

`EngineModuleNames.IsEngine(name)` (`sim/Craft/EngineModuleNames.cs:24`) and `DemoEngineModule.TryParseEngine` (`sim/Craft/DemoEngineModule.cs:216`)
are provider-aware. Callers of `TryParseStockEngine`, and the hard-coded `"ModuleEngines" or "ModuleEnginesFX"` lists, are not:

| # | Where | Player sees |
|---|---|---|
| B1 | `sim/Presentation/DemoFreePlaySession.cs:10294` `EngineReadouts()` | The flight engine readout (thrust, Isp per engine) is empty for RF/AJE engines |
| B2 | `sim/Presentation/DemoFreePlaySession.PartInfo.cs:242` -> `DemoEngineModule.ElectricChargeRateAtFullThrust` (`sim/Craft/DemoEngineModule.cs:512`) | The part window's EC rate of a DLL electric engine reads 0 |
| B3 | `sim/Presentation/PartActions.cs:1707-1719` `IsEnginePartByName(string)` (the overload without an instance id) | Part actions that ask "is this an engine" by name skip DLL engines |
| B4 | `sim/Presentation/DemoFreePlaySession.Contracts.cs:678` `ContractPartCanWork` | A part-test offer for a DLL jet is not checked for an intake (an offer that cannot be flown) |
| B5 | `sim/Contracts/Config/Runtime/ConfigRequirements.cs:116-118` `PartModuleTypeUnlocked` | `partModuleType = Engine` asks `ModuleUnlocked("ModuleEngine")`, an exact name no part has, so the requirement is false **even on stock**. In the original, the type means the module class and its subclasses (stock engines and `ModuleEnginesRF` alike) |
| B6 | `sim/Presentation/DemoFreePlaySession.PlaneType.cs:45` `PrimaryHasJetEngine` | No player effect today. `PrimaryIsPlane` reads the vessel type only since plan 708, and nothing outside the file reads `PrimaryHasJetEngine`/`PrimaryHasPoweredWheels` (checked by grep over `sim/` and `godot/`). The fix makes it provider-aware so it is right if it is used again |
| B7 | `data/Parts/PartInfoLines.cs:102-103,204` card engine lines, `EngineMaxThrustKn`/`EngineVacuumIsp` (catalogue sort by thrust/Isp, `godot/Scripts/Ui/CataloguePanel.cs:867`) | No thrust or Isp on the card. RF engines sort as having none |
| B8 | `sim/Craft/EditorAssemblyDraftCraftWriter.cs:817-821` `IsStageAction` -> `sqor` (`:899-901`) | A saved craft writes `sqor = -1` for a DLL engine (the original's loader then treats it as unstaged; Periapsis restages it) `[P]` |
| B9 | `sim/Craft/EditorAssemblyDraftCraftWriter.cs:682-694` `GetEngineModuleName` and loader `sim/Craft/EditorAssemblyDraftCraftLoader.cs:1020` (thrust limiter) | The thrust limiter of a DLL engine is not read from a craft, or written to one, as a launch setting. The kept module may still carry `thrustPercentage` through the provider's kept nodes: `[H]`, a slice checks it first |

These stay stock-only, and that is correct:
- `DemoFreePlaySession.cs:2346` `BuildJetAir` and `:10351` `StepJetFlameout`: the stock jet curves (`velCurve`/`atmCurve`). A DLL jet runs its own
  flameout (`ExternalEngineState.FlameOut`), so the stock rule must not apply to it.
- `CraftModuleMass.cs:40`: TweakScale's rescale of a stock engine's thrust.
- `EngineEffects.cs:204`, `ExhaustRules.cs:511`, `PartThermal.cs:179`: stock effects and heat. RealPlume/RealHeat run from their own DLLs.

### C. Other readers of the same kind

- `ContractModules.Has` (`sim/Contracts/ContractModules.cs:23`) and `UnlockedPartHasModule` (`DemoFreePlaySession.Contracts.cs:782`) match the
  exact module name. That is faithful for `partModule` (the original's filter also matches by name), so it is unchanged.
- `sim/Vessel/CraftSpawn.cs:113,231` call `EstimateDryMass` without the `CraftModuleMass.Bind` binder that `CraftResourceBuilder.cs:129` passes,
  so a Procedural Parts or TweakScale part spawns at its config dry mass on that path `[H]`. Slice F checks which spawn path the head uses
  before changing anything.
- `PartStagingEligibility` caches its flags per definition (`FlagsByDefinition`, `:154`). If a definition is classified before the provider is set,
  a DLL engine stays "not an engine" for that process `[H]`. The probe classified correctly after the provider was set. Slice F adds a regression
  test with the order reversed.

## Design

1. **One tank list for a definition with kept nodes:** `EditorPartResources.Of(definition, kept)`. Every reader in A1 to A7 takes its specs from it,
   with the entry's kept modules (`EditorAssemblyDraftEntry.KeptModules`, `draft.KeptModulesOf`) where it has them, and `null` for a fresh
   definition. With no provider it returns exactly `ParseResourceNodes(def.SourceNode)` (the first line of `Build`), so stock behaviour is unchanged
   bit for bit.
   - `PartCostRules.FullResourceValue(PartDefinition, unitCosts)` gets an overload with `kept`. `CostedPart` gets an optional
     `IReadOnlyList<ConfigNode>? Kept`, filled by `CostedPartOf` and `OfCraftText` (`CraftModuleMass.NodesOf`) and passed into `Compute`. The dry
     cost stays `cost - FullResourceValue`, which is the original's rule: a part's config cost includes full tanks. **Open point `[H]`:** RealFuels
     sets a tank part's cost itself (`IPartCostModifier`), and its config cost does not include its tanks. If so, `Dry` less a full RF tank goes
     to the 0 floor. Slice A measures `def.Cost` against the full-tank value for the booster and decides: subtract only config-listed resources and
     add the module's tank value on top, or read a cost from the provider (a new `ExternalPartScale.CostDelta`, out of this plan if needed).
   - `FacilityLimitRules`: the same `kept` into the fills map and `ResourceTonnes`.
   - Contracts editor observation: the same.
2. **One engine reader for a definition:** new `DemoEngineModule.TryParseDefinitionEngine(PartDefinition, bool runningSecondary, out
   StockEngineSpec?)` = `EngineModes.TryPickFor(def, EditorPartId, secondary, ...)` with a fixed id that no flight part has (`EditorPartId =
   "\u0001editor"`). `TryPickFor` already falls back to `EditorEngineStateOf` when the flight state is null and does not cache editor reads.
   B1 to B4 and B6 call it (B1 and B4 with the flight part id through `TryParseEngine` where an instance is known).
3. **Data-layer readers (A8, B7)** cannot reach the provider (ADR-002: `data/` has no `sim/` reference). Add a hook in `data/` like
   `ModuleSupport.ExternallyKept`: `PartInfoLines.ExternalEngine` (`Func<PartDefinition, (double maxThrustKn, double vacIsp, double seaIsp)?>?`) and
   `PartInfoLines.ExternalResources` (`Func<PartDefinition, IReadOnlyList<(string name, double max)>>?`). The `ExternalModules.Provider` setter fills
   them (`sim/World/ExternalModules.cs:98-105`) and clears them when the provider is cleared. Stock config readers stay first.
4. **B5:** `partModuleType = Engine` -> `ModuleUnlocked` over the engine family: a part counts when any module name satisfies
   `EngineModuleNames.IsEngine(name)` (stock names, or the family prefix that the provider supplies). The world gets a new
   `ModuleTypeUnlocked(string type)` callback that the session implements. Other types keep `"Module" + type`.
5. **B8/B9:** `IsStageAction` and `GetEngineModuleName` use `EngineModuleNames.IsEngine(name)` (name only, provider-aware), and the loader's
   thrust-limiter read takes the same names. Only if slice E finds that the kept module does not already carry `thrustPercentage`.

No change to the provider interface except the possible `CostDelta` (decided in slice A).

## Order of work

Slice A first (it settles the cost rule). B, C, D and E can then run in parallel (separate files). F last.

## Tests (install tier, realism set; new class `DllTanksAndEnginesTests` in `modhost/Tests`, `[Collection("NativeWorld")]`, `[Trait("Tier","Install")]`, `ModFact("RealSolarSystem","RealismOverhaul", Set="rss")`)

| Test | Before (measured) | After (expected) |
|---|---|---|
| `Jumping Flea` draft: `FacilityLimitRules.OfDraft` resource tonnes | 0 kg | 2,011 kg +/- 1 % (= `EditorPartResources.Of` with fills) |
| `Jumping Flea` draft: `CraftCostRules.OfDraft` with unit cost 1 | 0 units | 1,701 units +/- 1 % |
| `Jumping Flea` draft: editor contract observation resources (HTPB) | 0 | 1,701 units +/- 1 % |
| `Space Station Core` draft: cost units | 1,600 | 126,807 +/- 1 % (the live units) |
| `TryParseDefinitionEngine` over the 24 VAB crafts' entries | 0 engines (stock reader) | equal to `PartStagingEligibility.IsEngine` count per craft (`Jumping Flea` 1, `Ariane 5` 10, `FAR Shuttle 'Montauk'` 23) |
| Pad session `ExternalEngineStateTests` booster: `EngineReadouts()` row count | 0 `[P]` (by reading; slice B measures it first) | 1 row, max thrust 533.3 kN +/- 0.1 % |
| `PartInfoLines.EngineMaxThrustKn(solidBooster.sm.v2)` with the provider | null `[P]` | > 0, equal to the editor engine state's thrust |
| `ConfigRequirements` `PartModuleTypeUnlocked type=Engine`, stock install-free fixture with `liquidEngine` unlocked | false (the exact name `ModuleEngine`) | true |
| Stock regression: every changed reader with no provider returns the same numbers as before over the stock `Kerbal X` and `Aeris 4A` (install tier, stock install) | n/a | bit-identical cost, facility mass, readouts |

Quick tier plus the targeted classes. `ExternalEngineStateTests`, `RealFuelsFromDllTests` and `ProceduralPartsFromDllTests` (the `PartScale`
users) must stay green.

## Out of scope

- RO stock tanks that hold nothing by default, and stock crafts' `LiquidFuel`/`Oxidizer` amounts on RF tanks (data, not a reader).
- The RN/FASA crafts (their parts are not installed in this corpus).
- Effects and heat for DLL engines (RealPlume/RealHeat own them).

## Outcome (slices A and B)

**Slice A, the open cost question.** `solidBooster.sm.v2` (the Jumping Flea booster, stand-in `solidBooster_sm_v2`) has no `RESOURCE`
node in its config and a config cost of 200. Its full RealFuels tank is worth 2,110 cost units at HTPB 1.8585. So the config cost does not
include the tank, which is the plan's first branch: `Dry` keeps the config list, and the module's tank content is added on top
(`PartCostRules.FullContentValue`, `CostedPart.Kept`). The `ModuleFuelTanks` stand-in is an `IPartCostModifier`, but its `GetModuleCosts`
returned 0 at both `defaultCost` 0 and 200 on the pad stand-in, so no `CostDelta` is needed. `[H]` for a tank with a non-empty tank cost
modifier; the measurement is on the empty pad stand-in.

**Numbers (realism set, native host, measured 2026-12-15):**

| Reader | Before | After |
|---|---|---|
| Jumping Flea resource units, unit cost 1 (`CraftCostRules.OfDraft`) | 0 | 1,700.56 (booster HTPB 1,135.56 and mk1 pod CO2 515) |
| Jumping Flea facility resource mass (`FacilityLimitRules.OfDraft`) | 0 kg | about 2,010 kg (HTPB 1,135.56 at 1.77 kg/unit) |
| Jumping Flea editor observation HTPB (`ContractObservationOfDraft`) | 0 | 1,135.56 |
| Space Station Core resource units, unit cost 1 | 1,600 | within 1 % of 126,807 |

Corrections to the plan's figures: the booster's HTPB is 1,135.56 units, and the plan's 1,701 is the craft's priced units (1,700.56: HTPB,
the mk1 pod's CO2 515, and 50 units not attributed here). The 2,011 kg matches the HTPB alone at the realism set's density, 0.00177 t per unit.

**Not in this change:** `OfCraftText` (a saved craft's text) still reads the craft's own `RESOURCE` nodes. Jumping Flea's booster
carries `SolidFuel 140` there, not the RF tank's HTPB, so a saved-craft cost read differs from the draft cost. That is the craft writer
path (slice E's area) and is left as it is.

### Outcome of slices C to F (engines)

- C: `DemoEngineModule.TryParseDefinitionEngine` is the one definition engine reader (engine readout, EC rate, part-name engine check, plane jet check, contract part intake); jet flameout and jet air stay on the stock reader. Realism set: readout 1 row (solidBooster_v2, 533.3 kN) where the stock reader found 0 engines in every craft; definition reader equals the stager on every craft that loads (25 of 54; the rest miss catalogue parts).
- D: `PartInfoLines.ExternalEngine` (set by the provider) gives the catalogue card and the thrust/Isp sort a supplied engine's numbers; stock config reads first.
- E: `partModuleType = Engine` asks the session (`ContractWorldInfo.UnlockedPartModuleType`); the writer stages a supplied engine (Jumping Flea booster sqor -1 before, 1 after) and writes its thrust limit, which the loader reads back (none before, 0.5 after).
- F: the staging engine flag cache is keyed by `ExternalModules.ProviderGeneration`. A family-branch stager change was tried and reverted (test host grew to multiple GB).
- Checks on the combined branch: sln and godot 0 warnings; quick tier Data 1095, ModHost 776 (10 skipped), Sim 5588; Install tier Data 240 (12 skipped), Sim 732 (16 skipped); realism-set classes ExternalEngineState, RealFuelsFromDll, DllTanksAndEngines, DllEngineReaders 21 of 21 (9 min, no runaway).
- Open: the stager's family test still needs `Provider.SuppliesModule`, false for a DLL engine type no flight part has loaded (Aeris 3A AJE JetEngine: stager false, reader true, once; cause unknown). Ariane 5 and Montauk engine counts unchecked (parts not installed). No install-free test of the contract `Engine` path. A saved craft's cost (`OfCraftText`) still reads the craft's own stock RESOURCE nodes.
