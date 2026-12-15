# Plan 2363: the stager's DLL engine test, a saved craft's cost with DLL tanks, and the contract engine check

**Status:** diagnosed, plan written, not implemented. **Branch:** `2363-dll-engine-stager-and-craft-cost`.
**Set measured:** the realism set (RSS/RO, a private copy of `C:\tmp\ksp-rss-copy`, `PERIAPSIS_RSS_CORPUS` and `PERIAPSIS_KSP_INSTALL` set to it,
`PERIAPSIS_MODHOST_NATIVE=1`), native host. Base: `origin/main` 74477442 (plan 2361's outcome).
**Follows:** plan 2361, whose Outcome left three open items (its "Open:" line): the stager's engine family test, a saved craft's cost, and no
install-free test of the contract `partModuleType = Engine` check.

## Problem

1. **Stager vs definition reader.** The stager (`PartStagingEligibility.FlagsOf` -> `ReadFlags`) calls a part an engine when a MODULE name is
   stock or `EngineModuleNames.IsEngine(name)`: the name starts with `ModuleEngines` and `ExternalModules.Provider.SuppliesModule(name)`. The
   definition reader (`DemoEngineModule.TryParseDefinitionEngine` -> `EngineModes.TryPickFor` -> `ListModesFor`) calls it an engine when the
   provider's editor part gives an engine state (`ExternalModules.EditorEngineStateOf` -> `NativeModuleProvider.EditorEngineState`: the module
   instance `is ModuleEngines` and comes from a mod assembly). These are two different questions about the same part. In one plan-2361 run the
   Aeris 3A's AJE jet (`JetEngine`, patched by AJE to `ModuleEnginesAJEJet`) read stager false, definition reader true.
2. **Saved-craft cost.** `CraftCostRules.OfCraftText` prices a part from the craft file's own `RESOURCE` nodes when it has any. The realism set's
   `Jumping Flea.craft` (a stock-authored file) gives the booster `SolidFuel 140`. Under RealFuels the booster's tank is the DLL's `HTPB 1,135.56`.
   The draft (`OfDraft`, plan 2361 A) prices HTPB. The saved file prices SolidFuel. So the launch charge (`CostOfCraftText` at launch,
   `DemoFreePlaySession.Facilities.cs:219`) differs from the editor's total for the same craft. `FacilityLimitRules.OfCraftText` (launch mass check,
   `Facilities.cs:169/206`) has the same split from `FacilityLimitRules.OfDraft`.
3. **No install-free test of the contract engine check** (`DemoFreePlaySession.UnlockedPartModuleType`, plan 2361 E). Only the realism-set
   install tests reach it.

## Measurements

### 1. Stager vs definition reader (realism set, 2026-12-15)

`DllEngineReadersTests.Definition_engine_reader_finds_every_engine_the_stager_finds`, run on the private copy: **passed**. 25 of 54 crafts load
(the rest miss RO/RN catalogue parts, as in 2361). Definition reader = stager on every part of every loaded craft. Aeris 3A: definition 1,
stager 1. Totals per craft: Albatross 3 2/2, FAR SkyEye 6/6, Rocket-power VTOL 12/12, Two-Stage Lander 9/9, Jumping Flea 1/1, and so on.
The stock reader finds 0 in every craft.
Second run, both 2361 classes (`DllEngineReadersTests` + `DllTanksAndEnginesTests`): see "Second run" below.

**So, as of 74477442, no realism craft stages wrongly.** The stager and the definition reader agree on all 25 loadable crafts. The one mismatch in
plan 2361 did not come back. The mismatch was not seen on main, so the causes below come from reading the code. They are `[P]`, not `[C]`.

### Causes (from the code)

- **A. Two questions, not one** `[C: read]`. The stager asks for a type name (`NativeModLoader.Resolve(name, force: true)`: `_modules[t.Name]`,
  every non-abstract `PartModule` type of every loaded DLL). The definition reader asks for a module instance made on an editor part. They agree only
  while the type loads, its editor part builds, and the instance derives from `ModuleEngines`. They can disagree both ways:
  - stager true, reader false: the type resolves but the editor part throws in `WithEditorPart`, or the type has an engine-family name but does not
    derive from `ModuleEngines`;
  - stager false, reader true: `SuppliesModule` answers false while an engine state for the same definition is still held (cause B).
  Plan 2361's Problem statement put it down to "no flight part has loaded it yet". That is wrong: `SuppliesModule` does not depend on flight parts.
  It loads the loader on first use (`LoadedLoader()`, synchronous) and looks the name up.
- **B. The editor engine cache can hold another provider's answer** `[P]`. `ExternalModules.EditorEngineStateOf` takes `Provider`, then
  `EditorEngineCache.GetOrCreateValue(definition)`, asks the provider, and writes the answer into whatever `EditorEngineCache` is current at that
  moment. A provider set in between (`Provider` setter: `EditorEngineCache = new()`) gets the old provider's state in its new cache. Callers off the
  main thread can be in that window: the catalogue card (`PartInfoLines.ExternalEngine`), the async stage analysis, and a previous test's session.
  `PartStagingEligibility.FlagsOf` does not have the hole, because it takes the generation before it reads. The definition reader can then answer
  true from a stale state while the stager answers false from the current provider. That is the shape seen once. In the game the provider is
  set once at boot (`NativeModuleProvider.InstallIfEnabled`) and again only on a mod-set change, so this is mainly a test-process hazard. A boot
  window exists too.
- **C. Loader failure is permanent per provider** `[C: read]`. If `LoadedLoader` throws, it keeps an empty `NativeModLoader`. Every
  `SuppliesModule` is then false for the life of that provider. With an empty loader both readers say false together, so this does not explain the
  mismatch. It is noted because a dependency that fails to load once (AJE needs SolverEngines) turns every DLL engine into a non-engine with no
  sign beyond the log line.

### 2. Saved-craft cost: the right source

Plan 2361 A measured Jumping Flea: draft HTPB 1,135.56 for the booster, priced units 1,700.56 for the craft. Saved file: `SolidFuel 140` on
the booster (the craft's own `RESOURCE` node).

The draft path already settles the rule. `EditorAssemblyDraftCraftLoader.ReadLaunchSettings` (`:1039-1063`) reads the file's `RESOURCE`
amounts into `ResourceFills` (`{SolidFuel: 140}`). `CraftCostRules.CostedPartOf` then walks `EditorPartResources.Of(def, kept)`, the tanks the
part really has (`HTPB 1,135.56`). For each tank it takes the fill of that name, clamped to capacity, or full when there is none. A file resource
the part has no tank for (SolidFuel) is dropped.

The original behaves the same way `[P]`: RealFuels' `ModuleFuelTanks` rebuilds the part's resources from its tank definition on load, so a stock
`SolidFuel` node in a stock-authored craft does not survive into the RF part. A craft RF saved itself carries `RESOURCE HTPB`, which the same rule
reads as the fill.

**Decision:** a saved craft is priced, and its launch mass taken, by the draft's per-part rule:
- tanks = `EditorPartResources.Of(def, kept)`, with kept = the craft part's kept module nodes as the loader keeps them
  (`ModuleSupport.KeptNodesOf(part.ChildNodes)` plus the part's `RESOURCE`/`ATTACHNODE` nodes);
- amount per tank = the file's `RESOURCE` amount of that name, clamped to `[0, MaxAmount]`, else `MaxAmount`;
- file resources with no tank are ignored.

With no provider, `EditorPartResources.Of` is the config list. Stock craft then change only where a file names a resource its config has no tank
for, and the draft already ignores that today. The cost check (slice B) measures it over the stock `Ships` crafts and must show 0 changed.

Rejected: keeping the file's nodes as they are (two costs for one craft); loading a full `EditorAssemblyDraft` inside `OfCraftText` (needs a
`PartCatalogue`, does the whole attach and staging pass just to read prices).

### 3. Contract engine check

`UnlockedPartModuleType` is a private method of the session. It walks `TechParts`, keeps parts that are unlocked and not hidden, and asks
`TryParseDefinitionEngine`. It has no install-free test. Move the loop into a pure static that takes the parts and the unlock test, so a
fake-provider test can drive it.

## Design

- **Slice A (cache race):** `EditorEngineStateOf` keeps the provider it read with its cache. It reads `(provider, cache)` together, and stores a
  state only if `ReferenceEquals(EditorEngineCache, cache)` still holds after the provider call. Otherwise it returns the state and does not
  store it. The same fix applies to any sibling cache in `ExternalModules` that is replaced in the `Provider` setter and filled after a provider
  call (the implementer lists each one checked).
- **Slice B (one engine question):** for a definition with `EngineModuleNames.HasSuppliedEngineCandidate`, the stager's engine flag is the
  definition reader's answer (`TryParseDefinitionEngine(def, false, out spec) && spec.VacuumIspSeconds > 0`). Stock names still decide alone. The
  flag stays cached by `ProviderGeneration`, as plan 2361 F made it. Only candidate definitions call the editor part, once per definition per
  provider (cached in `EditorEngineCache`). Plan 2361 F's attempt grew the test host to several GB because it built editor parts for every
  definition, not just candidates. The slice must report the host's peak working set on the realism class (before/after, within 10 %).
  `EngineModuleNames.IsEngine(name)` (name only) stays for the callers that have no definition (`ActionCatalogue`, `CraftDeployStates`).
- **Slice C (loader failure visible):** when `LoadedLoader` falls back to an empty loader, `NativeModuleProvider` exposes it (`LoaderFailed`, plus
  the message), so the boot report and a test can assert it. No retry (the original does not retry either).
- **Slice D (saved craft = draft rule):** one helper `CraftPartAmounts.Of(CraftPart part, PartDefinition? def, ModuleSupport? modules)` used by
  `CraftCostRules.OfCraftText` and `FacilityLimitRules.OfCraftText`. Both pass `Kept` through so `FullContentValue`/`ResourceTonnes` see the DLL
  tanks. Callers in the session pass `ModuleSupport.For(catalogue)`.
- **Slice E (contract test):** `ContractPartModules.AnyUnlockedWithModuleType(IEnumerable<PartDefinition>, Func<PartDefinition,bool> unlocked,
  string type)`, called by the session. Install-free tests with a fake provider (`EditorEngineState` returns a state for a `ModuleEnginesFake`
  module) in `[Collection(SerialCollection.Name)]`.

## Acceptance

- Realism set: definition reader = stager on 25 of 25 loadable crafts after B. Aeris 3A 1/1, Jumping Flea 1/1, Rocket-power VTOL 12/12.
- Jumping Flea saved-craft cost resources with unit cost 1 = draft's 1,700.56 (within 0.01). `FacilityLimitRules.OfCraftText` mass = `OfDraft`
  mass (within 1 kg, about 2,010 kg resource share).
- Stock `Ships` crafts: `OfCraftText` cost and mass unchanged for every craft, with the denominator reported.
- Install-free: race test (A), candidate stager tests (B), loader-failed flag (C), craft-text tests with a fake provider tank (D), contract tests
  (E). All in the quick tier.

## Not measured

- The one-off 2361 mismatch did not come back. Cause B is the mechanism that fits it, from reading the code. The race test in slice A forces that
  interleaving. Nothing showed it happening in a real run.
- Ariane 5 and Montauk engine counts: their parts are not in this copy (as in 2361).
- Whether the original keeps a craft `RESOURCE` the part has no tank for on a stock part `[H]`. The draft already drops it, and slice D's stock
  census checks whether any stock craft hits that case.
- No harness run: nothing here draws differently.

## Second run

`DllEngineReadersTests` + `DllTanksAndEnginesTests` together (9 tests, 4.9 min): 9 of 9 passed. Aeris 3A definition 1, stager 1; 25 of 54
crafts loaded; Jumping Flea draft resources 1,700.56; Space Station Core 126,807.15; staging flag no provider false, provider set true. The
mismatch did not come back in either run (2 of 2 clean).

## Outcome

Merged: slices A, C, D, E. **Slice B was implemented (87492930) and reverted** before merge.

- A: the editor engine cache stores an answer only while it is still the current provider's cache. The race test also passes on `origin/main` single-threaded (the window between the two reads holds no user code), so it guards the rule rather than reproducing the one-off mismatch.
- B, reverted: with the stager asking the definition reader for supplied-engine candidates, `DllEngineReadersTests` on the realism set crashed the test host before any test finished (alone, and with the other mod classes; 40 min timeout, "Test host process crashed"). The same six classes without B: 24 of 24 in 9 min 33 s. This is the second time a stager change here ran the test host away (plan 2361 F). B needs a new attempt that measures the test host's working set first; no RSS/RO craft stages wrongly today (diagnosis above: 25 of 25 agree).
- C: `NativeModuleProvider.LoaderFailure` is set when the mod load falls back to an empty loader (2 of 2 tests).
- D: `CraftPartAmounts` prices and weighs a saved craft by the draft's rule (both `OfCraftText`). Realism set: Jumping Flea saved-craft units 1,700.56 = draft; mass 3.3157 t = draft (the 39.5 kg gap was the draft's dry-mass overrides, now in `DryTonnes`). Stock census: 5 of 50 `Ships` crafts change, all because the saved `maxAmount` exceeds the config tank (capacity clamp); every changed craft now equals its draft cost and mass. Clamp kept (orchestrator decision: launch charge matches the editor); original's behaviour on the owner test list.
- E: `ContractPartModules.AnyUnlockedWithModuleType`, 4 install-free tests.
- Checks on the merged tree (A, C, D, E): sln and godot 0 warnings; quick tier Data 1095, ModHost 778 (10 skipped), Sim 5604 (with B; B's 4 tests removed by the revert); Install tier Data 240 (12 skipped), Sim 733 (16 skipped); realism mod classes (ExternalEngineState, RealFuelsFromDll, DllTanksAndEngines, DllEngineReaders, ExternalModulesCache, NativeModuleProviderLoader) 24 of 24.
