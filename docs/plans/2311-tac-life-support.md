# 2311-tac-life-support.md — TAC Life Support through the native mod host

## Goal

The life-support mod (folder `GameData/ThunderAerospace`, plugin `TacLifeSupport.dll`; dependency `GameData/REPOSoftTech`, plugin
`BackgroundResources.dll`) runs from its own DLLs in Periapsis as it does in the original game: crew use food, water, oxygen and charge and make
CO2, waste and waste water; its parts and tanks load with their resources; its toolbar button opens its window with each crew member's supplies;
crew go hungry and die when supplies run out, per the mod's settings page; drain is right under time warp and for unloaded vessels; values survive
save and load. Rates within 10 % of the mod's own numbers. No hand-written port (plan 1728): every gap is a native-host or core gap.

## Problem

Measured on 2026-12-12 on the private copy `C:/tmp/2311-modcopy` (`PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_MOD_CORPUS` set to it), with
throwaway probes in `modhost/Tests` (not committed). Outputs: `C:/tmp/2311-modcopy/probe-census.txt`, `probe-flight2.txt`, `modsigs-tac.txt`.

**What already works**

- **Config side, whole.** The patched database (`ConfigDatabase.Build` with mods `ModuleManager.4.2.3.dll, CommunityResourcePack, ThunderAerospace,
  REPOSoftTech`) adds the mod's resources and module to crewed command parts exactly as its patches say, including the `#$/CrewCapacity$`
  multiply: `mk1pod_v2` gets `LifeSupportModule` and Food 1.097, Water 0.725, Oxygen 111.038 (one seat); `mk1-3pod` gets Food 3.291 (three seats);
  `crewCabin` gets `LifeSupportModule`; the recyclers keep `TacGenericConverter` and their tanks. The resource definitions come from
  `CommunityResourcePack`. The `TACLSGlobalSettings` node reads whole (`FoodConsumptionRate = 1.6927083333E-05`, `MaxTimeWithoutFood = 1296000`, ...).
  The patch oracle (`PatchOracle669Tests`) passes but proves nothing here: the copy's `ModuleManager.ConfigCache` predates the mod (0 `LifeSupportModule`).
- **A flight starts.** A pad flight of `mk1pod.v2` with the mod set: the pod carries the patched tanks, the sim seats one crew member
  (`mk1pod.v2_100=<name>`), and the mod's scenario `TacLifeSupport`, its addons `TacStartOnce@MainMenu`, `TACEditorFilter@SpaceCentre`,
  `EngineersReportLifeSupportTests@EditorAny`, `InstallChecker@Instantly` and BackgroundResources' `UnloadedResources` scenario are found.
- **Host features the mod needs that exist already:** scenario modules saved in `modscenarios.cfg` (plan 1620), IMGUI windows (plan 1617), the
  stock toolbar stand-in (plan 1619), resource requests applied to the vessel's tanks (plan 1612), unloaded vessels mirrored as proto vessels with
  their resources (plans 1614, 1626), `Part.AddCrewmember`/`RemoveCrewmember`, `ProtoCrewMember.rosterStatus`, `KerbalRoster`, `CustomParameterNode`
  instances (plan 1629).

**Gaps, with evidence**

1. **Binding (stand-ins).** Census (`NativeLoadCensus`): `TacLifeSupport.dll` 70 types, **1 fails**; 500 methods, **36 fail**; 74 of 823 game
   references missing. `BackgroundResources.dll` 43 types, 0 fail; 313 methods, **28 fail**; 50 of 515 missing. The failing type is
   `Tac.LifeSupportModule` (it implements `IResourceConsumer`, which the stand-in lacks), so the part module the patches add never runs (the loader
   lists only `TacGenericConverter`; `ExternalPartCount` is 0). In the flight `Tac.InstallChecker.Start` throws `MissingMethodException`
   (`GameDatabase.get_PluginDataFolder`), `Tac.LifeSupportController.Start` throws `MissingFieldException` (`GameEvents.onCrewOnEva`; also missing
   `onVesselSwitching`, `onVesselSwitchingToUnloaded`, `onVesselTerminated`), and then its `FixedUpdate` throws `NullReferenceException` 10 frames in a
   row and is muted. After 60 s on the pad: Food 1.097, Water 0.725, Oxygen 111.038, CO2 0 — **nothing consumed**; no toolbar button, no window.
   The full list of missing members is in the task doc (slice A).
2. **No crew in the stand-ins.** The provider never puts a loaded vessel's crew into its stand-in parts (`protoModuleCrew` is only filled for an EVA
   person, `NativeModuleProvider.KisFlight.cs`), the stand-in `HighLogic.CurrentGame.CrewRoster` is empty, and unloaded vessels' proto parts carry no
   crew. Probe: stand-in vessel `GetVesselCrew().Count` = 0 while the sim has one person aboard. The mod counts crew to set its rates, so it would
   consume nothing even once it binds.
3. **No way back for crew death.** When the mod kills a crew member (`part.RemoveCrewmember`, `ProtoCrewMember.Die()`, optionally
   `StartRespawnPeriod`) nothing reaches the sim: `World` has `LoseAllCrew` (whole vessel) but no per-person loss driven by a provider.
4. **Unloaded vessels are one-way.** `NativeModuleProvider.MirrorUnloadedVessels` overwrites every proto resource amount from the sim on each mirror
   (plan 1626) and nothing reads changes back, so BackgroundResources' and the mod's drain of a vessel beyond load range is lost each mirror.
5. **Settings page is neither shown nor saved.** The stand-in makes one `CustomParameterNode` per type on first ask "not shown in our difficulty
   screen nor saved with the game" (`Stubs/Assembly-CSharp/DifficultyParameters.cs`, plan 1629). The mod's three pages (`TAC_SettingsParms`,
   `_Sec2`, `_Sec3`) hold its on/off switch, hibernate-instead-of-die and the consumption rates; `GameParameters.CustomStringParameterUI` (an
   attribute on them) is missing, so reading their attributes throws.

**Why this matters:** the mod is one of the most used gameplay mods; without these the mod loads but does nothing.

## Solution

Three independent slices, each in its own worktree, each on its own files (task doc has the exact lists):

- **Slice A — stand-in API (stubs only).** Add every member gap 1 lists so both DLLs bind and compile whole, with behaviour where the mod relies on
  it (`ProtoCrewMember.Die` sets the status Dead; `StartRespawnPeriod` sets Missing; roster lookups by name; `GameEvents` fields are real events; the
  toolbar's scene visibility and `Contains`; `PartResourceList.Remove`; `Vessel.RequestResource(Part,int,double,bool)` through the existing request
  path; `GameDatabase.PluginDataFolder`; `IResourceConsumer`; the animator family as inert types). Proof: a census test with 0 failed types, 0
  failed methods and 0 missing stand-in references for both DLLs, and a flight test where the controller starts with 0 exceptions and its toolbar
  button opens its window.
- **Slice B — crew and resources between the sim and the stand-ins (Runtime + sim).** Mirror each loaded vessel's crew into its stand-in parts and
  the roster (name, trait, status Assigned), and each unloaded vessel's crew into its proto parts; report a person who leaves a stand-in part dead or
  missing (status Dead or Missing, or gone from every part without an EVA) to the session, which removes them from the vessel's crew and records the
  loss with the respawn rule (`World.MissingCrewsRespawn`); read back unloaded proto resource amounts a mod changed and apply the difference to the
  vessel's tanks; make sure a loaded vessel's mod requests are applied under rails warp. Tested with the fixture mod (`modhost/Tests/TestMod`), so it
  does not wait for slice A.
- **Slice C — mod settings pages.** Add `CustomStringParameterUI`; enumerate every loaded mod's `CustomParameterNode` types with their fields and UI
  attributes; show them in the game's settings (new-game difficulty screen and the pause menu's settings) as a page per mod section; save them per
  game in `<game>/modsettings.cfg` (beside `modscenarios.cfg`, same load and save points in `Boot.ModScenes.cs`) and load them before the flight starts, so the mod's `CustomParams<T>()` reads the player's values. Proof with the
  fixture mod's own settings node and with the mod's three pages (title, fields, defaults) on the copy.

**Integration (orchestrator, after the three merges, not an implementer slice):** `modhost/Tests/TacLifeSupportFlightTests.cs` (install tier, needs
the corpus) flies a lone `mk1pod.v2` and checks: per-second use against `TACLSGlobalSettings` over 600 s within 10 % (Food 1.6927e-5, Water
1.1188e-5, Oxygen 1.7135e-3 per person; CO2 1.4801e-3, Waste 1.5394e-6, WasteWater 1.4248e-5 made; charge 0.014167 per person plus 0.02125 per
vessel); under 1,000x rails warp the charge runs out near 8,470 s (300 / 0.035417) and the person dies about 7,200 s later (`MaxTimeWithoutElectricity`),
within 10 %, and the sim's vessel then has no crew and the roster lists them missing or dead per the setting; a save and resume in between keeps the
mod's per-person times (its scenario node) and the tank amounts. Harness: `-harness editor-part-mods -mods-window-sweep` with the mod set opens the
mod's window and lists the crew member.

## File Changes Summary

| Slice | Files |
|---|---|
| A | new `modhost/Stubs/Assembly-CSharp/LifeSupportMembers.cs` (members of partial classes); edits to the non-partial stub classes it must extend: `Internal.cs` (`InternalModel`, `InternalSeat`), `StockParts.cs` (`KerbalEVA`), `CareerContracts.cs` (`KerbalRoster` only), `Toolbar.cs` (`ApplicationLauncher`, `ApplicationLauncherButton`), `Contracts.cs` (`DictionaryValueList` only); new `modhost/Stubs/UnityEngine.AnimationModule/Animator.cs`; new `modhost/Tests/TacLifeSupportFromDllTests.cs` |
| B | `modhost/Runtime/NativeModuleProvider.cs` (`MirrorUnloaded` and the loaded-vessel mirror call sites only), new `modhost/Runtime/NativeModuleProvider.Crew.cs`, `sim/World/ExternalModules.cs`, `sim/World/World.cs`, `sim/Presentation/DemoFreePlaySession.ExternalModules.cs`, `modhost/Tests/TestMod/TestModules.cs`, new `modhost/Tests/CrewMirrorTests.cs`, new `tests/Periapsis.Sim.Tests/ExternalCrewLossTests.cs` |
| C | `modhost/Stubs/Assembly-CSharp/DifficultyParameters.cs`, new `modhost/Runtime/NativeModuleProvider.ModSettings.cs`, new `sim/World/ExternalModSettings.cs`, `sim/Save/GameFolder.cs`, new `godot/Scripts/Ui/ModSettingsPage.cs` (+ its `.cs.uid`), `godot/Scripts/Boot/StartMenu.cs`, `godot/Scripts/Ui/PauseMenu.cs`, `godot/Scripts/Hub/Boot.ModScenes.cs`, `godot/Scripts/Harness/Boot/ModesCheck.cs`, new `modhost/Tests/TestMod/TestSettings.cs`, new `modhost/Tests/ModSettingsTests.cs` |

No file is in two slices. Slice A must not touch `DifficultyParameters.cs` (C adds `CustomStringParameterUI`) nor any `Runtime/` file; slice B must
not touch `Stubs/`; slice C must not touch `ExternalModules.cs` (its contract is a separate interface in its own file).

## Implementation Order

All three in parallel. Merge in any order; then the orchestrator writes and runs the integration test above and the harness check, and fixes what
the seams show (expected: the death path — A's `Die` sets the status that B reads — and the rate check).

## Verification

- A: `TacLifeSupportFromDllTests` (census whole; controller start, toolbar button, window open, 0 exceptions).
- B: `CrewMirrorTests` (fixture module sees the vessel's crew, a fixture "kill" reaches the sim, an unloaded drain is applied), `ExternalCrewLossTests`.
- C: `ModSettingsTests` (fixture node listed, edited, saved, reloaded; the mod's three pages listed on the copy), `-harness modes` screenshot of the page.
- Every slice: quick tier, its targeted tests, `godot/` build with 0 new warnings, and `ModLoadCensusTests`, `ModScenarioTests`, `ModToolbarTests`,
  `KisInventoryFromDllTests` (crew records of EVA persons) where its files touch them.

## Risk / Trade-offs

- Slice B changes what every mod sees (crew in every stand-in part). KIS reads the EVA person's crew record; mirrored pod crew must not duplicate
  the person who is out (a person on EVA is in the EVA part only).
- Write-back of unloaded resources must not fight the sim's own background processes (our solar/converter rails model, if any acts on the same
  vessel): apply only the mod's change since the last mirror, never an absolute amount.
- Death is irreversible in a save; the owner test list gets an item to compare starvation timing with the original.

## Future Enhancements

- The editor's build-aid window (crew manifest from the editor's crew assignment) and the rescue-contract fill (`FillRescuePart`) bind after A but
  get no data until the editor's crew assignment reaches `KSP.UI.BaseCrewAssignmentDialog` and contracts reach the stand-in; listed in the task doc.
- IVA helmet and animation calls bind as no-ops (no interior is drawn by the stand-ins).

## Outcome (plan 2312, branch `2312-tac-integration`, not pushed)

Done and verified:
- Test-leak fix: `NearFutureReactorTests` caches its data per root and mod selection; 12 of 12 pass.
- Mod settings are written at game creation (`BootFlow.NewGameRequested`, `ModHostLogs.cs` with its `.cs.uid` tracked). The Godot head builds with
  0 warnings and 0 errors (`--no-incremental`). `ModSettingsTests` pass in the Native host run.
- Host seams for TAC: the crewed-parts count is refreshed per step (`RefreshCrewedParts`); the vessel's `resourcePartSet` is built for each
  stand-in (TAC's food use read it and threw a NullReferenceException, `RSTUtils.Utilities.requireResourceID`); flight vessels are announced
  after one tick (TAC's first pass deletes a vessel with no frozen crew, and a delete at once raised the ArgumentOutOfRange in
  `checkDictionaries`); the same stand-in object is kept as the unloaded one at the move to rails (`NativeWorld.KeepAsUnloaded` and the
  `BeginHoldEmpty` hold). The last one did not stop TAC's deletion (see known-bugs).
- `DifficultyParams.MissingCrewsRespawn` now follows the session's difficulty: `ExternalModules.MissingCrewsRespawn` (set in
  `DemoFreePlaySession.Difficulty`), copied into the stand-in's difficulty each step.
- `TacLifeSupportFlightTests`: `no use on the pad` passes (food, water and oxygen unchanged over 600 s with the craft PRELAUNCH; the original
  deliberately does not consume there). The craft is a pod on a stock small fuel tank and a liquid engine, which lifts off under full throttle
  (SituationFLYING, verified by a probe). The three in-flight tests (rates within 10 %, power-out and death, save and resume) are skipped with
  the blocker in the file's `Blocker` constant, because TAC deletes the craft's record at the move to rails.

Derivation of the expected values (from the mod's `LifeSupport.cfg` `TACLSGlobalSettings`, not yet measured in flight):
- Per crew member over 600 s: food 1.6927083e-5 x 600 = 0.0101563; water 1.1188079e-5 x 600 = 0.0067129; oxygen 1.7135376e-3 x 600 = 1.028123.
- Electricity: ElectricityConsumptionRate 0.0141667 + BaseElectricityConsumptionRate 0.02125 = 0.0354167 charge a second. A lone pod with
  300 charge runs out after 300 / 0.0354167 = 8470.6 s.
- Death: MaxTimeWithoutElectricity 7200 s after the power-out, so 8470.6 + 7200 = 15670.6 s. This is the reading of the setting's name, not
  yet confirmed in the mod's logic or at runtime. If the runtime death time differs, read the mod's electricity-death check and correct this.

Not done in this plan:
- Step 5 (Godot harness flight with TAC, toolbar button and the Life Support Monitoring window, screenshot) was not run; the in-flight blocker
  would make its crew figures unreliable.
- The rails-stepping gap: the host does not step the mod for a craft on rails, so no consumption in flight.
- The owner item `[Periapsis + mods: TAC Life Support]` is in `owner-test-list.md`; the blocker is in `known-bugs.md`.
