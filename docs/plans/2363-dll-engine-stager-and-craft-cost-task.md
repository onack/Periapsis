# Plan 2363 task: the stager's DLL engine test, saved-craft cost, contract engine test

Companion to `2363-dll-engine-stager-and-craft-cost.md`. Read its Measurements, Causes and Design first.
Order: A first. Then B, C, D and E touch separate files and can run in parallel. B needs A merged into its branch.

## Rules for every slice

- Read `AGENTS.md`, `modhost/README.md`, and `docs/plans/how-to-implement-a-plan.md` Stage 3.
- Own worktree: `git -C <repo> worktree add -b 2363<x>-<slug> C:\tmp\w2363<x> origin/main` (or this plan's branch). Never edit or build the
  main checkout.
- Install-backed checks (A, B, D only): make your own corpus copy, `robocopy C:\tmp\ksp-rss-copy C:\tmp\2363<x>-rss /E /MT:16` (PowerShell).
  Set `PERIAPSIS_RSS_CORPUS` and `PERIAPSIS_KSP_INSTALL` to it, and `PERIAPSIS_MODHOST_NATIVE=1`. Never write to the shared copy, never use
  `KSP-modtest*`. Delete the copy before you report, as a command of its own: `Remove-Item C:\tmp\2363<x>-rss -Recurse -Force`.
- Provider fixture for realism tests: `DllEngineReadersTests.WithProviderOnPad` (`modhost/Tests/DllEngineReadersTests.cs`), `NativeWorld` collection,
  `[ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]`.
- A Sim test that sets `ExternalModules.Provider` carries `[Collection(SerialCollection.Name)]` with the reason. It restores the provider in `finally`.
- Licence header on new `.cs` files. No `==` on floats. No new warnings. Run the quick tier (`dotnet test Periapsis.sln --filter
  "Tier!=Install&Tier!=Slow"`, three `Passed!` lines) plus your targeted classes. Stop before committing. Report the files, the result lines, the
  warning count and the numbers asked for.

## Slice A: the editor engine cache keeps only its own provider's answers

**Files:** `sim/World/ExternalModules.cs` (`EditorEngineStateOf`, plus every other cache the `Provider` setter replaces and a provider call fills;
list each one you checked in the report). Test: new `tests/Periapsis.Sim.Tests/ExternalModulesCacheTests.cs` (serial collection).
**Change:** read `Provider` and `EditorEngineCache` together. After the provider call, store the state only if `EditorEngineCache` is still the same
object. Otherwise return the state without storing it.
**Tests (install-free):**
1. A fake provider whose `EditorEngineState` sets `ExternalModules.Provider = secondFake` (null engine state) before it returns a state. Then
   `EditorEngineStateOf(def, i)` with `secondFake` current returns null (before the fix: the first fake's state).
2. With no provider change, the second call does not call the provider again (call count 1).
**Acceptance:** both tests pass. Test 1 fails on `origin/main` (show it fail first, in the report).

## Slice B: the stager asks the definition reader for supplied engine candidates

**Files:** `sim/Presentation/PartCatalogue/PartStagingEligibility.cs` (`ReadFlags`). Tests: `tests/Periapsis.Sim.Tests/` (the staging
eligibility test class for this topic, or a new `PartStagingSuppliedEngineTests.cs`, serial collection), and
`modhost/Tests/DllEngineReadersTests.cs`.
**Change:** in `ReadFlags`, a definition with `EngineModuleNames.HasSuppliedEngineCandidate(def)` takes its engine flag from
`DemoEngineModule.TryParseDefinitionEngine(def, false, out spec) && spec is not null && spec.VacuumIspSeconds > 0` (OR'd with any stock engine
module). Its stage action follows that flag, unless every engine-family module says `stagingEnabled = False`. Other definitions are unchanged.
Leave the name-only `EngineModuleNames.IsEngine(name)` and its callers alone.
**Tests (install-free, fake provider):**
1. Candidate whose provider `SuppliesModule` is true but `EditorEngineState` is null: stager false (was true).
2. Candidate whose `SuppliesModule` is false but `EditorEngineState` gives a state with Isp > 0: stager true (was false).
3. A stock-only part: flags unchanged, and the provider is never asked (call count 0).
**Realism check:** `Definition_engine_reader_finds_every_engine_the_stager_finds` passes, 25 of 54 crafts loaded, Aeris 3A 1/1, Rocket-power VTOL
12/12. Report the test host's peak working set before and after (Task Manager or `dotnet-counters`). It must stay within 10 %; plan 2361 F's
earlier try grew to several GB.

## Slice C: a failed mod load is visible

**Files:** `modhost/Runtime/NativeModuleProvider.cs` (`LoadedLoader`). The boot report line that lists the loader failures, if one exists (find it
with `Failures` in `godot/Scripts` and `sim/`). Test: `modhost/Tests/` (the provider's own test class).
**Change:** a `public string? LoaderFailure { get; }` set when the catch block keeps an empty loader. The boot report shows it.
**Test (install-free):** a provider whose loader load throws (an override folder that makes `NativeModLoader.Load` throw, or a seam the class
already has) has `LoaderFailure` set and `SuppliesModule("ModuleEnginesX") == false`.
**Acceptance:** test passes. No behaviour change otherwise.

## Slice D: a saved craft's cost and launch mass use the draft's per-part rule

**Files:** new `sim/Career/CraftPartAmounts.cs`, `sim/Career/CraftCostRules.cs` (`OfCraftText`), `sim/Career/FacilityLimitRules.cs` (`OfCraftText`,
`ResourceTonnes` already takes `kept`), and the callers `sim/Presentation/DemoFreePlaySession.Funds.cs:55` and `DemoFreePlaySession.Facilities.cs:169,206`
(pass `ModuleSupport.For(catalogue)`). Tests: `tests/Periapsis.Sim.Tests/` (the craft cost test class), `modhost/Tests/DllTanksAndEnginesTests.cs`.
**Change:** `CraftPartAmounts.Of(CraftPart part, PartDefinition? def, ModuleSupport? modules)` returns `(Amounts, Kept)`:
- kept = `modules?.KeptNodesOf(part.ChildNodes)` plus the part's `RESOURCE`/`ATTACHNODE` nodes, as `EditorAssemblyDraftCraftLoader` builds it
  (`:288-294`), or null;
- amounts = null when the file has no `RESOURCE` node. Otherwise, for each spec in `EditorPartResources.Of(def, kept)`: the file amount of that
  name clamped to `[0, MaxAmount]`, else `MaxAmount`. File resources with no tank are dropped.
Both `OfCraftText` methods use it and pass `Kept` on (`CostedPart.Kept`, `ResourceTonnes(..., kept)`). `modules` is an optional last parameter
(default null), so the existing callers and tests still compile.
**Tests:**
1. Install-free: a fake provider whose `PartScale` gives a tank `HTPB 100` on a part whose config has none. The craft text holds `RESOURCE
   SolidFuel 140`. `OfCraftText` resources with unit cost 1 = 100 (was 140). Same craft with `RESOURCE HTPB 40`: 40. Facility mass follows.
2. Install-free, no provider: a stock craft whose `RESOURCE` amounts are below capacity gives the same cost as before.
3. Realism set (`DllTanksAndEnginesTests`): Jumping Flea `OfCraftText` resources at unit cost 1 = `OfDraft` = 1,700.56 (within 0.01).
   `FacilityLimitRules.OfCraftText` mass = `OfDraft` mass (within 0.001 t).
**Stock census:** with no provider, run `OfCraftText` over every `.craft` under the stock install's `Ships/` (reference install), before and after. Report
`<changed> of <total>`. Expected 0. List any craft that changes, with the part and resource.

## Slice E: install-free test of the contract engine check

**Files:** new `sim/Contracts/ContractPartModules.cs` (`AnyUnlockedWithModuleType(IEnumerable<PartDefinition> parts, Func<PartDefinition, bool>
unlocked, string type)`), `sim/Presentation/DemoFreePlaySession.Contracts.cs` (`UnlockedPartModuleType` calls it with `catalogue.Parts` and
`p => !p.HiddenFromCatalogue && PartAvailability.IsUnlocked(p)`). Test: new `tests/Periapsis.Sim.Tests/ContractPartModulesTests.cs` (serial
collection, because of the fake provider).
**Tests (install-free):**
1. Stock `ModuleEngines` part with an atmosphereCurve, unlocked: `Engine` true. Same part locked: false.
2. Part with only `ModuleEnginesFake` and no provider: false. With a fake provider whose `EditorEngineState` gives Isp 300: true.
3. Type other than `Engine` (`"ModuleScienceExperiment"`): false (today's behaviour; say so in the test name).
4. A hidden part (`HiddenFromCatalogue`) with an engine: false.
**Acceptance:** 4 tests pass in the quick tier, under 200 ms each. The session's behaviour is unchanged (the existing contract tests stay green).

## After the slices

The orchestrator runs the realism classes `DllEngineReadersTests`, `DllTanksAndEnginesTests`, `ExternalEngineStateTests` and
`RealFuelsFromDllTests` on the merged branch, plus the Install tier. Update the plan's Outcome with the numbers. On `docs/00-project-plan.md`, check
off the item this closes.
