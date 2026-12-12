# Plan 2313: TAC in the editor, and keyed test caches in modhost/Tests

## Problem

1. **Test caches.** Many `modhost/Tests` classes cached install data in a static `_data ??=`, keyed only by the install root. A test that
   set `ModSelection.Loaded` (through `ModSelectionScope`) left a catalogue for later tests that read a different mod set. Plan 2312 fixed
   `NearFutureReactorTests` by keying on root and mod set; the same keying was missing elsewhere.
2. **TAC in the editor.** With ThunderAerospace loaded, the TAC parts should appear in the editor's parts list with their Food, Water,
   Oxygen and Waste resources, and the mod's "Editor Filter" (`autoLOC_TACLS_00057`, the TAC/LS filter category) should work as in the original.

## Approach

1. New helper `modhost/Tests/InstallDataCache.cs`: `InstallDataCache.For(root, read?)` returns the cached `BootstrapData`, keyed by
   `root + "|" + (ModSelection.Loaded?.ToText() ?? "*")`, under a lock. Every static cache in `modhost/Tests` now assigns from it
   (`_data = InstallDataCache.For(root)`), or takes it into a local. The Fresh(parallel: false) sites pass a reader to keep their read mode.
   Not changed: `NearFutureReactorTests.cs` (on branch 2312), the Firespitter tests (they re-read on every test, so nothing is stale), and
   instance-field caches (xunit makes a new instance per test).
2. TAC editor check: not started (see Outcome).

## Outcome

**Test caches (done, partly proven).**

- Files converted: 17 (B9AnimationFromDllTests, B9JetEngineTests, B9PartSwitchFromDllTests, DeployableEnginesFromDllTests,
  KerbalActuatorsFromDllTests, ModSetRoundTripTests, NativeFlightWorldTests, NearFutureCapacitorTests, NearFuturePropulsionFlightTests,
  NearFutureSolarFromDllTests, SmokeScreenEffectsTests, SystemHeatFromDllTests, DMagicSeismicTests, EditorShipTests,
  FlightComputerModsTests, KisEditorContainerTests, ScansatFlightTests, plus KasFromDllTests and KasFromDllTests.Resume.cs).
- Build of `modhost/Tests`: 0 errors, 0 warnings.
- Proof run (`PERIAPSIS_MODHOST_NATIVE=1`, corpus copy of the mod install): the 20 changed classes plus `TacLifeSupportFromDllTests` and
  `CrewMirrorTests`, one invocation: **101 passed, 2 failed, 0 skipped of 103** (14 min 17 s). Both failures are in
  `FlightComputerModsTests` (`The_pod_modules_run_in_flight_and_their_toolbar_buttons_open_windows`, `After_the_editor_the_flight_autopilot_menu_opens`):
  `Single` finds no MechJeb toolbar button.
- Those two tests call `NearFutureReactorTests.Fly`, which still has the root-only cache on this branch (the 2312 fix is not here).
  Run alone, `FlightComputerModsTests` passes **4 of 4**, which points to the cross-class interaction. This is not yet proven by a fixed
  run: applying the 2312 keying to `NearFutureReactorTests` and re-running is the confirming step, after 2312 merges (or on that branch).
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data **1067 of 1067**, Sim **5529 of 5529**, ModHost.Native
  **753 of 763 (10 skipped)**. Three `Passed!` lines.

**Proof run, rebased (branch on origin/main 24fec88c).** `NearFutureReactorTests` now uses `InstallDataCache.For` too. One invocation,
all converted classes + `NearFutureReactorTests` + `FlightComputerModsTests` + `TacLifeSupportFromDllTests` + `CrewMirrorTests`:
**105 passed, 0 failed of 105** (12 min 3 s). The earlier 2 failures went away with the NearFutureReactor keying.

**TAC in the editor: harness check run, editor filter not registered.** New `-mods-tac` check (`godot/Scripts/Harness/Editor/EditorCheck.LifeSupport.cs`,
dispatched in `EditorCheck.PartMods.cs`), run with `-mods ModuleManager.4.2.3.dll,CommunityResourcePack,ThunderAerospace,REPOSoftTech` on the
fresh copy: the VAB lists 507 parts, **46 TAC parts**, and each of Food, Water, Oxygen, Waste is carried by listed TAC parts (14, 7, 14, 7
respectively). Screenshot `C:/tmp/2313-out/tac1/editor-tac-parts.png` shows the VAB with only the stock categories in the icon bar.
Failed checks: the mod's editor filter is absent (`providerFilters` empty), so no TAC button and the category press did nothing. The log shows
`Tac.TacLifeSupport.OnLoad` throwing a `NullReferenceException` at the space-centre start, with the scenario loaded from an empty node (a new game
has no saved one). Logged as a known-bugs entry; no host fix made in this plan.

## Not verified

- Whole modhost suite: only the converted classes and the TAC/crew classes were run, not all of `modhost/Tests`.
- The TAC editor filter category itself: it never appeared, so its Editor Filter behaviour (on and off) and its picture were not checked.
- The `Tac.TacLifeSupport.OnLoad` cause: not identified; the host seeds an empty node, and the mod's member that is null is unknown.
