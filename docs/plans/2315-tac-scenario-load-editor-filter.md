# Plan 2315: TAC scenario load on a new game, and its editor filter

## Problem

With ThunderAerospace loaded, `Tac.TacLifeSupport.OnLoad` threw a `NullReferenceException` at the space-centre start, when the scenario was loaded
from an empty node (a new game has no saved one). The mod's own editor filter category (`TAC LS Items`, title from its `Editor Filter` setting)
never appeared in the VAB. Found by plan 2313's `editor-part-mods -mods-tac` check.

## Diagnosis

- The IL dump (`docs/analysis-tools/modil`, the mod's own DLL, read-only) of `Tac.TacLifeSupport.OnLoad`: the scenario base `OnLoad`, then
  `TacGameSettings.Load`, then, when `HighLogic.LoadedScene == 5` (`SPACECENTER` in the stub's `GameScenes`), `ldsfld Tac.TACEditorFilter::Instance`
  and `callvirt TACEditorFilter::Setup` with no null check.
- `TACEditorFilter.Instance` is set only in `TACEditorFilter.Awake`. The mod's addon is `TACEditorFilter@SpaceCentre` (plan 2311's census).
- In the host, `NativeModuleProvider.StartScene` loaded every scenario module (`Load(saved)`, so `OnLoad`) before `loader.StartAddons`. So `Instance`
  was still null. The stack trace in plan 2313's log has `OnLoad` as its top frame, which fits a null read in `OnLoad` itself. The member the
  original has set when `OnLoad` runs is that instance, from the space centre's addon, so the order is the difference.
- The filter itself is `PartCategorizer.PeriapsisCustomFilters()`, which `Setup` fills; `PartFilters()` reads it, so the filter follows `Setup`.

## Change

- `modhost/Runtime/NativeModuleProvider.cs`, `StartScene`: scenario modules are still created and `OnAwake`ed where they were. Their
  `Load(saved)` (persistent fields, then `OnLoad`) and the `_liveScenarios` / `ScenarioRunner.PeriapsisLoaded` bookkeeping move to after the
  scene's addons have started (`pendingScenarios`). `RestoreContracts` and `SupplyCareer` keep their place. Only `StartScene` changed; the Step and
  rails code, `NativeWorld.cs` and `TacLifeSupportFlightTests.cs` were not touched.
- `modhost/Tests/TacLifeSupportFromDllTests.cs`: new test `The_scenario_loads_from_an_empty_node_without_an_exception_and_the_editor_filter_registers`
  (space centre, no logged exception, the scenario is present, then the editor's `PartFilters()` holds the TAC filter).
- `docs/plans/known-bugs.md`: the TAC entry deleted (solved).

## Outcome

- Targeted run (`PERIAPSIS_MODHOST_NATIVE=1`, corpus copy of the mod install): `ModScenarioTests`, `TacLifeSupportFromDllTests`,
  `CrewMirrorTests`, `ModSettingsTests`: **17 passed, 0 failed, 0 skipped of 17**.
- Harness `editor-part-mods -mods-tac` with `-mods ModuleManager.4.2.3.dll,CommunityResourcePack,ThunderAerospace,REPOSoftTech`: **passed**. The
  VAB lists 46 TAC parts; the `TAC LS Items` filter is present (`tacFilterFound`), its button's tooltip is `TAC LS Items`, it accepts 46 of 46 TAC
  parts, and the filtered list shows the 46 TAC parts. No `NullReferenceException` in the run's log.
  - `editor-tac-parts.png` (the VAB's default Aero category, 69 parts; the TAC filter is not pressed yet).
  - `editor-tac-filter.png` (TAC LS Items pressed: "46 parts in TAC LS Items", the Food containers and HexCans listed, the TAC button lit in the
    side bar).
- Godot head build (`dotnet build godot/Periapsis.Godot.csproj --no-incremental`): **0 warnings, 0 errors**.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data **1067 of 1067**, Sim **5529 of 5529**, ModHost.Native
  **753 of 763 (10 skipped)**. Three `Passed!` lines. The new test is Install tier, so it is not in this count; it ran in the targeted run above.

## Not verified

- The mod's `Editor Filter` setting was not toggled off; the check ran with the default, on. The off case (no filter, parts still listed) was not run.
- The full modhost suite, and the Install tier, were not run. Other scenario modules' addons that read their scenario in `Awake` now see it unloaded
  (the order change); the classes that cover scenarios (`ModScenarioTests`, `DMagic`, `CrewMirror`) passed, but not every scenario mod was run.
