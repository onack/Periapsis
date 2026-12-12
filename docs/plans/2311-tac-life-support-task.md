# Plan 2311 task: TAC Life Support through the native mod host

Companion to `2311-tac-life-support.md` (read its Problem first: the gaps and their evidence). Three slices for three implementers in parallel.
Each slice is complete on its own: it does not need another slice's code, and no two slices edit the same file.

## Rules for every slice (read before starting)

- Read `AGENTS.md`, `modhost/README.md` ("Binding rules", "Provenance") and `docs/plans/how-to-implement-a-plan.md` Stage 3.
- Your own worktree: `git -C <repo> worktree add -b 2311<x>-<slug> C:\tmp\w2311<x>-<slug> origin/main` (x = a, b, c). Never edit or build the main
  checkout. Copy `godot/.nuget-local` in only if you build `godot/` (slice C must); never commit it.
- Your own mod copy: robocopy the shared read-only copy `C:\tmp\ksp-modtest-copy` to `C:\tmp\2311<x>-modcopy` (never write to the shared copy, never use
  the owner's `KSP-modtest`). Its `GameData` must hold `ThunderAerospace`, `REPOSoftTech`, `CommunityResourcePack` and `ModuleManager.4.2.3.dll`; if the
  shared copy lacks the first two, copy them from `C:\tmp\2311-modcopy\GameData` (read only; do not change or delete `C:\tmp\2311-modcopy`).
  Set `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_MOD_CORPUS` and `PERIAPSIS_KSP_INSTALL` to your copy for every corpus test. Delete your copy before you report.
- Mod set for tests: `ModuleManager.4.2.3.dll, CommunityResourcePack, ThunderAerospace, REPOSoftTech` (with `ModSelectionScope.Set(new ModSet(...))`
  for the catalogue and `CorpusCopy.Provider(...)` for the provider; the throwaway probe that measured the gaps used exactly that, with
  `NearFutureReactorTests.Fly(provider)` for a pad flight of `mk1pod.v2`).
- Names in `Stubs/` are loader literals (a compiled mod binds to them); everything else uses `docs/06-terminology.md` (no game title, no crew species).
  Licence header on every new `.cs` file. No `==` on floats. No new build warnings. A test restores every process-wide value it sets
  (`ExternalModules.Provider = null` in `Dispose`, `ModSelectionScope`).
- Check member shapes with `docs/analysis-tools/modsigs <dll>` (field vs property, static, exact types): a wrong shape is still a
  `MissingFieldException`/`MissingMethodException`. `C:\tmp\2311-modcopy\modsigs-tac.txt` is that tool's output for `TacLifeSupport.dll`.
- Tests: the quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`, three `Passed!` lines) plus your targeted tests with the
  corpus set. Do not run the whole Install tier.
- Stop before committing. Report: files changed, tests run with their result lines and numbers, warnings count, anything not done.

## Slice A — stand-in members (stubs only)

**Goal.** `TacLifeSupport.dll` and `BackgroundResources.dll` load every type and compile every method against the stand-ins, and the mod's controller
starts in a flight with 0 exceptions and its toolbar button opens its window.

**Files you may edit:** anything under `modhost/Stubs/` **except** `modhost/Stubs/Assembly-CSharp/DifficultyParameters.cs` (slice C's). Put members of
partial classes in a new file `modhost/Stubs/Assembly-CSharp/LifeSupportMembers.cs`; extend non-partial classes in the file that defines them
(`Internal.cs`, `StockParts.cs`, `CareerContracts.cs`, `Toolbar.cs`, `Contracts.cs`, `Converters.cs`, `UniLinq.cs`, `World.cs` as needed). New file
`modhost/Stubs/UnityEngine.AnimationModule/Animator.cs`. New test `modhost/Tests/TacLifeSupportFromDllTests.cs`. Nothing in `modhost/Runtime/`, `sim/`,
`godot/`.

**Members to add** (the census's list, `C:\tmp\2311-modcopy\missing-union.txt`; skip `GameParameters+CustomStringParameterUI`, slice C adds it).
Behaviour where it matters:

- `IResourceConsumer` (interface; `Tac.LifeSupportModule` implements it: look up its members with `modsigs`, likely `GetConsumedResources()` returning
  `List<PartResourceDefinition>`), `IResourceBroker`, `ResourceBroker` (`.ctor`), `ResourceConverter` (`.ctor(IResourceBroker)`), `BaseConverter.ConvertRecipeToUnits`,
  `ModuleResourceConverter.ConvertByMass`. Read the published modding API reference for what they do; a converter's own maths can stay as the
  existing `Converters.cs` does it.
- `GameEvents.onCrewOnEva` (`EventData<FromToAction<Part,Part>>`), `onVesselSwitching` and `onVesselSwitchingToUnloaded` (`EventData<Vessel,Vessel>`),
  `onVesselTerminated` (`EventData<ProtoVessel>`): real event objects like the other `GameEvents` fields, so a fresh world clears them.
- `GameDatabase.PluginDataFolder` (property getter): the GameData folder's parent path (what the original gives: the install root), from the same
  place `GameDatabase.root` is taken.
- `ProtoCrewMember.Die()`: status `Dead`. `StartRespawnPeriod(double)`: status `Missing` and the respawn time stored. `RegisterExperienceTraits(Part)`,
  `UnregisterExperienceTraits(Part)`: no-op. `GameParameters.DifficultyParams.MissingCrewsRespawn` (field, default `true`).
- `KerbalRoster`: indexer by name (null when absent), `Exists(name)`, `Kerbals(KerbalType, params RosterStatus[])` (filter; no statuses = all of the type).
  Also make the class `partial` and add a public `AddCrewMember(ProtoCrewMember)` if the original API has one (check the API reference); do not
  change how existing members behave.
- `Vessel.crewedParts`, `ProtoVessel.crewedParts` (fields: count of parts with crew, kept current where the stand-in already counts crew or computed on
  read if they are properties in `modsigs`), `ProtoVessel.vesselID` (field, Guid, the same id `Vessel.id` has), `Vessel.UpdateResourceSets()` (no-op),
  `Vessel.RequestResource(Part,int,double,bool)` and `PartSet.RequestResource(Part,int,double,bool)` (through the existing resource-request path that
  `Part.RequestResource` uses), `Part.SetupResources()` (no-op), `Part.Splashed` getter, `PartResourceList.Remove(string)`, `PartResourceList.IsValid`
  (true), `ProtoPartSnapshot.craftID`, `ProtoPartSnapshot.partPrefab` (the part's prefab the loader already keeps per definition, or null),
  `ProtoPartSnapshot.temperature`, `ProtoPartResourceSnapshot.Save(ConfigNode)` (writes name, amount, maxAmount, flowState).
- `ApplicationLauncher.Contains(button, out bool)`, `DetermineVisibility(button)`, `ApplicationLauncherButton.VisibleInScenes` (setter; store it and
  let the existing scene filter use it if one exists).
- `ScreenMessages.upperCenter/upperLeft/upperRight/lowerCenter` (`RectTransform` fields), `ScreenMessagesText` (a component).
- `CelestialBody.radiusAtmoFactor`, `CelestialBody.GetSolarPowerFactor(double)` (published meaning: the solar flux factor at a distance; use the inverse
  square of distance over the home body's distance if nothing better exists, label `[H]`), `ModuleDeployablePart.useCurve`,
  `ModuleDeployableSolarPanel.powerCurve`, `temperatureEfficCurve`.
- `DictionaryValueList<,>.ContainsKey`, `UniLinq.Enumerable.Cast`, `FinePrint.Utilities.StringUtilities.ShortKerbalName` (first word of the name),
  `Contracts.Templates.RecoverAsset` (type only), `KSP.UI.BaseCrewAssignmentDialog.GetManifest(bool)`, `VesselCrewManifest.GetCrewableParts()`,
  `PartCrewManifest.GetPartCrew()` (empty results), `KerbalEVA.lampOn`, `Kerbal.crewMemberName`, `rosterStatus`, `helmetTransform`, `ShowHelmet`,
  `SetVisibleInPortrait`, `Animators`, `InternalModel.Initialize(Part)`, `SpawnCrew()`, `InternalSeat.allowCrewHelmet`, `Part.CreateInternalModel()`
  (no-ops or defaults: no interior is drawn).
- `UnityEngine.AnimationModule`: `Animator`, `AnimatorOverrideController`, `AnimatorStateInfo`, `RuntimeAnimatorController` with the members in the list
  (inert: store what is set, return defaults).

**Test** `TacLifeSupportFromDllTests` (`[Collection("NativeWorld")]`, `[Trait("Tier","Install")]`, skip attribute like `KpbsCorpusFact` when the corpus has
no `GameData/ThunderAerospace/TacLifeSupport/Plugins`):
1. Census (copy `KpbsFromDllTests`): for both DLLs `Error` null, `TypesFailed` 0, `MethodsFailed` 0, `StandInMissing` 0, except members of
   `GameParameters+CustomStringParameterUI` (slice C's): assert the only remaining misses start with that name, and print them.
2. Flight: pad flight of `mk1pod.v2` with the mod set (as `NearFutureReactorTests.Fly`); step 10 s; assert `provider.Loader.Failures` is empty,
   the loader has `LifeSupportModule`, `ExternalPartCount` is 1, 0 exceptions logged by the provider (count `Log` kind `Exception`), a toolbar button
   from the mod is listed (`provider.ToolbarButtons()`), pressing it (`ToolbarPress`) opens a window (`provider.GuiWindows()` gains one whose title holds
   the mod's window title from its localisation file). Print the window's text lines. Do not assert consumption: crew reach the stand-ins in slice B.

**Harness check:** none required (the change is only visible with slice B's crew). Optional: `-harness editor-part-mods -mods-window-sweep` with
`-mods ModuleManager.4.2.3.dll,CommunityResourcePack,ThunderAerospace,REPOSoftTech -install <your copy>` and the usual flags; report the mod's rows.

**Acceptance:** the test passes on your copy; `ModLoadCensusTests`, `ModToolbarTests`, `ModScenarioTests`, `KisInventoryFromDllTests` still pass with the
corpus; quick tier green.

## Slice B — crew and resources between the sim and the stand-ins (Runtime + sim)

**Goal.** A mod running in the host sees each vessel's crew where the original shows it, a crew member the mod kills is lost in the sim, and a mod's
change to an unloaded vessel's resources reaches the sim.

**Files you may edit:** `modhost/Runtime/NativeModuleProvider.cs` (only `MirrorUnloaded` and the places where a loaded vessel's parts are mirrored each
step, to call your new code), new `modhost/Runtime/NativeModuleProvider.Crew.cs`, `sim/World/ExternalModules.cs`, `sim/World/World.cs`,
`sim/Presentation/DemoFreePlaySession.ExternalModules.cs`, `modhost/Tests/TestMod/TestModules.cs`, new `modhost/Tests/CrewMirrorTests.cs`, new
`tests/Periapsis.Sim.Tests/ExternalCrewLossTests.cs`. Nothing under `modhost/Stubs/` (use only members that exist there today:
`Part.protoModuleCrew`, `AddCrewmember`, `RemoveCrewmember`, `ProtoCrewMember.name/trait/type/rosterStatus`, `KerbalRoster.GetNewKerbal`, `Remove`,
`Crew`, `ProtoPartSnapshot.protoModuleCrew`/`protoCrewNames`, `HighLogic.CurrentGame.CrewRoster`). Not `godot/`.

**Work:**
1. **Loaded crew.** The session already knows each vessel's crew (`World` vessel entry `Crew`: part instance id to names; `World.Roster` for trait
   and status). Pass it to the provider with each vessel's state (add a crew map to the per-step vessel state record in `ExternalModules.cs`, built in
   `DemoFreePlaySession.ExternalModules.cs` where that state is built). In the provider, keep one `ProtoCrewMember` per name (in the stand-in roster,
   made with `GetNewKerbal` then named, trait set, status `Assigned`) and make each stand-in part's `protoModuleCrew` match the map (add and remove
   only on change; do not rebuild each step). A person on EVA is in the EVA part only (keep the KIS path in `NativeModuleProvider.KisFlight.cs` working).
   Only vessels that are stand-ins get crew (no new stand-in vessels are made for crew alone).
2. **Unloaded crew.** Give `ExternalUnloadedPart` the part's crew names; in `MirrorUnloaded` put them into the proto part's `protoModuleCrew` and
   `protoCrewNames` (same `ProtoCrewMember` objects as step 1).
3. **Loss back to the sim.** After each provider step, a crew member whose status became `Dead` or `Missing`, or who left every stand-in part without
   an EVA or a transfer the session made, is reported once (new provider member, e.g. `TakeCrewLosses()` returning vessel key and name, default empty
   in the interface). The session removes the name from that vessel's crew and records the loss through `World` (add a public per-person method next to
   `LoseAllCrew`, using the existing `LoseCrewMember`/`MarkMissing` rules so `MissingCrewsRespawn` and the respawn delay apply). Post a message like the
   other crew-loss messages.
4. **Unloaded resources back.** In `MirrorUnloaded`, before overwriting a proto resource's amount, compare it with the amount the provider wrote
   last time; a difference is the mods' change. Report it (new provider member, e.g. `TakeUnloadedResourceChanges()`: vessel key, part id, resource,
   delta) and have the session add the delta to that vessel's tank, clamped to 0 and max. Never write absolute amounts back.
5. **Rails warp.** Check whether a loaded vessel's resource requests from a stand-in module are applied while the session is on rails warp (fixture
   module asking a fixed rate per second, warp 100x for 100 s). If not, apply them; if yes, say so in the report with the numbers.

**Fixture:** add to `modhost/Tests/TestMod/TestModules.cs` a part module that, each `FixedUpdate`, records `vessel.GetVesselCrew().Count` and part crew
names in public statics, requests a configurable resource at a fixed rate (`part.RequestResource`), and on a public static flag kills its first crew
member as the mod does (`part.RemoveCrewmember(c)`, then status `Dead`); and a scenario or vessel module that on a flag subtracts a fixed amount from
an unloaded vessel's proto resource. Look at how existing fixture modules are found in tests (`NativeRuntimeTests`, `ModScenarioTests`).

**Tests:** `CrewMirrorTests` (quick tier: fixture only, no install) — crew count and names seen by the module equal the sim's; a kill reaches the sim
(vessel crew empty, roster entry lost or missing per `MissingCrewsRespawn`); an unloaded drain of 5 units appears in the sim's tank; the warp check.
`ExternalCrewLossTests` (sim, no install) — the new per-person loss honours respawn and leaves other crew aboard. Run also `KisInventoryFromDllTests`,
`KerbalStandInTests`, `NativeFlightWorldTests`, `VesselModuleTests` with your corpus copy.

**Harness check:** none (no visible change without slice A). State it in the report.

**Acceptance:** the tests above pass; no existing modhost or sim test changes result; quick tier green; 0 new warnings.

## Slice C — mod settings pages (shown, saved, loaded)

**Goal.** A mod's `GameParameters.CustomParameterNode` pages appear in the new-game difficulty screen and in the pause menu's difficulty view, edits
reach the mod's `CustomParams<T>()`, and they are saved with the game and loaded when it resumes.

**Files you may edit:** `modhost/Stubs/Assembly-CSharp/DifficultyParameters.cs`, new `modhost/Runtime/NativeModuleProvider.ModSettings.cs` (a
`partial class NativeModuleProvider` part), new `sim/World/ExternalModSettings.cs`, `sim/Save/GameFolder.cs`, new `godot/Scripts/Ui/ModSettingsPage.cs`
(commit its `.cs.uid`), `godot/Scripts/Boot/StartMenu.cs`, `godot/Scripts/Ui/PauseMenu.cs`, `godot/Scripts/Hub/Boot.ModScenes.cs`, new
`modhost/Tests/TestMod/TestSettings.cs`, new `modhost/Tests/ModSettingsTests.cs`. Not `sim/World/ExternalModules.cs` (define your own interface).

**Work:**
1. Stub: add `GameParameters.CustomStringParameterUI` (attribute, `.ctor(string)`, named `autoPersistance`, `lines`, `title`, `toolTip`; check shapes with
   `modsigs` on `TacLifeSupport.dll`) beside the other UI attributes. Keep plan 1629's one-instance-per-type rule.
2. Contract `sim/World/ExternalModSettings.cs`: an interface (e.g. `IExternalModSettings`) the provider implements and the head finds with
   `ExternalModules.Provider is IExternalModSettings`: list the pages (mod section, title, game modes) with their fields (id, kind bool/int/float/string/
   enum, label, tooltip, min, max, step, current value), set a value, save all to text, load from text. Records only, no engine types.
3. Provider part: find every non-abstract `CustomParameterNode` subclass in the loaded mod assemblies (the loader knows them), make its instance through
   the existing `CustomParams(Type)`, read fields with the UI attributes (`CustomParameterUI`, `CustomIntParameterUI`, `CustomFloatParameterUI`,
   `CustomStringParameterUI`), set values by reflection, save/load as one `ConfigNode`-format text with a node per type (type full name) and a value per
   field (invariant culture). Load must run before scenario modules load (the mod reads its settings in `OnLoad`/`Start`).
4. Save: `GameFolder` gets read/write of `modsettings.cfg` beside `modscenarios.cfg` (same pattern). `Boot.ModScenes.cs` loads it where it loads the
   scenarios (before them) and saves it where it saves them.
5. UI: `ModSettingsPage` builds rows (check box, slider with value, text field) through `UiKit`/`UiTheme` like the existing difficulty rows; a tab or
   section per mod section with the page title. `StartMenu` shows it in the difficulty page when the provider has pages (a new game saves the edited
   values into the new game's `modsettings.cfg`); `PauseMenu` shows it with the in-game difficulty view and applies edits at once. Icons with
   tooltips for compact controls (AGENTS.md).

**Fixture:** `TestMod/TestSettings.cs`: a `CustomParameterNode` subclass with one bool, one int range, one float range and one string field.

**Tests:** `ModSettingsTests` — quick tier with the fixture: pages listed with the right kinds, limits and defaults; set, save to text, new provider,
load, values equal; invalid text leaves defaults. Install tier with your corpus copy: the mod's three pages (`Tac.TAC_SettingsParms`, `_Sec2`, `_Sec3`)
are listed with every field and its default; print them; the rate fields' defaults equal `TACLSGlobalSettings` in `LifeSupport.cfg` within 1e-9
(relative) if the pages hold rates.

**Harness check:** `-harness modes` (the new-game screens) with `-mods ModuleManager.4.2.3.dll,CommunityResourcePack,ThunderAerospace,REPOSoftTech
-install <your copy>`, fresh `-saves`/`-content-settings`/`-game-settings`, `--max-fps 30 --audio-driver Dummy --log-file <out>/godot.log`, never
`-foreground`; add a screenshot of the difficulty page with the mod's settings shown to that check (`ModesCheck.cs` is yours to edit for this, add it
to your file list) and look at it before reporting.

**Acceptance:** tests pass; screenshot shows the three pages' rows readable at 1920x1080; `godot/` builds with 0 new warnings; quick tier green.

## Integration (orchestrator, after the three merges)

Write `modhost/Tests/TacLifeSupportFlightTests.cs` as the plan's Integration paragraph says (rates within 10 % over 600 s; power-out death timing
under warp within 10 %; save and resume keeps the mod's per-person state and the tanks). Wire `GameParameters.DifficultyParams.MissingCrewsRespawn` to
the game's `GameDifficulty.MissingCrewsRespawn` in the provider (one line where the game state is supplied). Run the harness window check. Add to
`docs/plans/owner-test-list.md` under the mods section: `[Original + mods: TAC Life Support]` time from launch to the "out of electricity" death of a lone
one-seat pod at 1,000x warp, to compare with ours.

## Not in scope

The editor's build-aid window data (editor crew manifest), rescue-contract part fill, IVA helmets and animations (bind as no-ops only).
