# Plan 2332 task: the real-scale planet set and the realism overhaul through the native mod host

Companion to `2332-rss-ro-native.md` (read its Findings first). Slice 0 lands first; after it, slices in the same step of the plan's
"Order of work" can run in parallel. No two slices edit the same file unless said.

## Rules for every slice (read before starting)

- Read `AGENTS.md`, `modhost/README.md` ("Binding rules", "Provenance") and `docs/plans/how-to-implement-a-plan.md` Stage 3.
- Own worktree: `git -C <repo> worktree add -b 2332<x>-<slug> C:\tmp\w2332<x> origin/main`. Never edit or build the main checkout. Copy
  `godot/.nuget-local` in only if you build `godot/`; never commit it.
- Own corpus copy: `robocopy C:\tmp\ksp-rss-copy C:\tmp\2332<x>-rss /E` (PowerShell). Never write to `C:\tmp\ksp-rss-copy`, never use the owner's
  playing install. Set `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_RSS_CORPUS`, `PERIAPSIS_KSP_INSTALL` to your copy. Slices that must also check the
  modtest set (A, I, J) make a second copy of `C:\tmp\ksp-modtest-copy` and point `PERIAPSIS_MOD_CORPUS` at it. Delete every copy before you report
  (`Remove-Item C:\tmp\<name> -Recurse -Force`, its own command).
- Mod set for the realism tests: every folder of the copy's `GameData` except `Squad` and `SquadExpansion` (`ModSelectionScope.Set(new ModSet(...))`;
  the harness takes the same list as `-mods A,B,...`).
- Stand-in names are loader literals; everything else uses `docs/06-terminology.md`. Licence header on new `.cs` files. No `==` on floats.
  No new warnings. A test restores every process-wide value it sets. Check member shapes with `docs/analysis-tools/modsigs <dll>`.
- Tests: quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`, three `Passed!` lines) plus your own targeted tests with
  the corpus set. Harness runs: `--max-fps 30 --audio-driver Dummy --log-file <out>/godot.log`, fresh temp `-saves`, `-content-settings`,
  `-game-settings`, `-harness-stall 600` (the set loads slowly), never `-foreground`.
- Stop before committing. Report: files changed, tests and their result lines, warnings count, numbers measured.

## Slice 0 — the realism corpus fixture

**Files:** new `modhost/Tests/RssCorpus.cs`; `modhost/Tests/CorpusGuard.cs`.
**Change:** `RssCorpus.Root()` returns `PERIAPSIS_RSS_CORPUS` when it holds `GameData/RealSolarSystem` and `GameData/RealismOverhaul`, else null;
`RssCorpusFactAttribute`/`RssCorpusTheoryAttribute` (copy `ModCorpusFact`'s shape) skip with "no realism corpus (PERIAPSIS_RSS_CORPUS)" when
null; `RssCorpus.ModFolders()` lists the `GameData` folders less `Squad`/`SquadExpansion`. `CorpusGuard` snapshots and checks this root too.
**Test:** new `RssCorpusLoadTests` (`[Trait("Tier", "Install")]`): the census over the realism `GameData` (reuse `NativeLoadCensus`) prints the
per-DLL table and asserts only that `RealSolarSystem.dll`, `RealFuels.dll` and `RealismOverhaul.dll` are counted (numbers change as stand-ins land).
**Check:** with the variable unset the class reports Skipped; with it set it passes and prints the table of the plan's finding 3.

## Slice A — config file order: a folder's files before its subfolders

**Files:** `data/Content/ConfigDatabase.cs` (the sort at line 152, and any other place that orders cfg files for patching, e.g. line 269);
new test `tests/Periapsis.Data.Tests/ConfigFileOrderTests.cs` (quick tier); new `modhost/Tests/RssBodySystemTests.cs` (Install, `[RssCorpusFact]`).
**Change:** compare relative paths segment by segment: at the first differing position, a path that has no further `/` (a file of this folder)
comes before one that continues into a subfolder; names compare ordinal ignore-case as now. Evidence of the original's order: the shipped
`ModuleManager.ConfigCache` of the realism copy (files of `RealSolarSystem/` before `RealSolarSystem/Compatibility/`).
**Tests:** `ConfigFileOrderTests`: `a/z.cfg` before `a/b/c.cfg`; `a/B.cfg` vs `a/b/` case rule; three-level case. `RssBodySystemTests`: the patched
database's `Kopernicus` node holds 35 `Body` nodes (the cache's count), one named `Kerbin` with `cbNameLater = Earth`.
**Must also run:** `PatchOracle669Tests` on the **modtest** copy before and after (equal count must not fall; report both), and on the realism
copy (report the new equal count; finding 4 was 349 of 640).

## Slice C — the real bodies read whole (after A)

**Files:** `modhost/Bodies/KopernicusBodies.cs`, `modhost/Bodies/KopernicusSurfaces.cs` only if a test shows a gap; test `modhost/Tests/RssBodySystemTests.cs`
(after A merged; else a new `RssBodiesTests.cs`).
**Change:** make the catalogue match the system node: `cbNameLater` is the body's name the player sees and the save uses (the original renames
after load; decide with the save code whether the catalogue name or only the display name changes, and say which in the report); bodies the
system deletes are dropped, not "kept" (the `stock body ... is not in the system node; kept` branch must not keep 17 stock bodies beside 35 real ones:
keep it only when the home body would go). Fix whatever the tests below show.
**Tests (Install, `[RssCorpusFact]`):** home body radius 6,371,000 m within 1 km, `gravParameter` 3.986e14 within 0.1 %; Moon orbits Earth at a
semi-major axis 3.84e8 m within 1 %; Earth orbits the Sun at 1.496e11 m within 1 %; Neptune present at about 4.5e12 m; 35 bodies, no stock name
left except `Kerbin`'s if the rename keeps it internally.
**Harness:** `-harness loading` with `-mods <all>`: log line `planet pack: 35 bodies`, menu body radius 6371000; record load time, longest frame,
working set (compare with the plan's finding 5).

## Slice H — launch site (after C)

**Files:** wherever the sim places the space centre from the home body's `PQSCity` (find it from `KopernicusSurfaces` and the site code); test class
`RssLaunchSiteTests` (Install).
**Change:** the pad stands where the set puts it (`RealSolarSystem/RSSKopernicus/Earth/Earth.cfg`'s space-centre city: Cape Canaveral, latitude about
28.6 N) on the real-size home body; the set's extra sites from `RealSolarSystem/LaunchSites.cfg` are listed if the sim reads extra sites already.
**Test:** pad latitude/longitude within 0.01 degree of the config's; pad altitude above the terrain under it within 1 m.
**Harness:** `-harness launch` with the slice-F/G craft once those land; until then `pad-idle` with a one-part pod craft (`part = mk1pod.v2_1`):
altitude must not drift.

## Slice E1 — stand-ins for the fuel and engine mods

**Files:** new `modhost/Stubs/Assembly-CSharp/RealismEngineMembers.cs` (partials); non-partial classes extended in the file that defines them
(`Engines.cs` for `ModuleEngines`, `GameUi.cs`/`StockParts.cs` as needed). Only this slice edits `ModuleEngines` and `XKCDColors`.
Test `modhost/Tests/RealFuelsFromDllTests.cs` (Install, `[RssCorpusFact]`).
**Members (census lines for RealFuels, SolverEngines, RealismOverhaul):** `ModuleEngines.TimeWarping()`, `Flameout(string, bool, bool)`,
`UnFlameout(bool)`, `independentThrottle`, `independentThrottlePercentage`, `throttleResponseRate`, `ignitionThreshold`, `getMaxFuelFlow(Propellant)`;
every `XKCDColors` colour property (generate the full list from the census, not one by one); `Part.thermalMass`, `radiatorMax`,
`skinInternalConductionMult`, `HasModuleImplementing<T>()`; `GameEvents.onPartActionUIShown`, `onPartDestroyed`, `onVesselUnloaded`,
`onSplashDamage`; `KSP.UI.Screens.ProtoStageIcon`/`ProtoStageIconInfo` (`DisplayInfo`, `RemoveInfo`, `SetMessage`, colours, progress);
`Vessel.OnPreAutopilotUpdate`; `ConfigNode.SetNode(string, ConfigNode, int, bool)`; `ModuleResource.Load(ConfigNode)`; `DragCubeList.ResetCubeWeights()`,
`DragCubeSystem.RenderProceduralDragCube(Part)`.
**Test:** census for `RealFuels.dll` and `SolverEngines.dll`: 0 missing among the listed members; a pad flight (`NearFutureReactorTests.Fly`
pattern) of the overhaul's booster logs no muted `ModuleEnginesRF`/`ThrottleFloorHandler`.

## Slice F1 — the stand-in engine's numbers reach the sim (provider side)

**Files:** `sim/World/ExternalModules.cs` (one new provider member only), `modhost/Runtime/NativeModuleProvider*.cs` (a new partial file
`NativeModuleProvider.Engines.cs`); test `modhost/Tests/ExternalEngineStateTests.cs` (quick: fixture mod) and an `[RssCorpusFact]` case.
**Change:** `IExternalModuleProvider.EngineState(partId, moduleIndex)` → `ExternalEngineState?` (`MaxThrustKn`, `MinThrustKn`, the ISP curve keys,
propellant names and ratios, `Ignited`, `FlameOut`, `IgnitionsLeft` when the module has one) read from a stand-in module whose type derives from
`ModuleEngines`, **after** the mod's own code set it (`ModuleEngineConfigs` runs on load). Default implementation returns null.
**Test:** fixture DLL subclass of `ModuleEngines` that sets `maxThrust` in `OnStart`: state reports it. Corpus: the overhaul's booster reports
`MaxThrustKn` 533.3418 within 0.1 % (the cache's `Castor-30XL`).

## Slice F2 — the sim burns a DLL engine (sim side; parallel with F1 against a fake provider)

**Files:** `sim/Craft/DemoEngineModule.cs`, `sim/Craft/ActionCatalogue.cs`, `sim/Craft/CraftDeployStates.cs`, `sim/Craft/AnimateGenericDeploy.cs`
(the engine-name checks), a new `sim/Craft/EngineModuleNames.cs`; test `tests/Periapsis.Sim.Tests/ExternalEngineTests.cs` (quick).
**Change:** one predicate `EngineModuleNames.IsEngine(name)`: the two stock names, or a name the provider supplies whose state (F1's interface)
is not null. Thrust, ISP and propellants come from the state when present; a `FlameOut` state stops thrust. Interface as in F1 (agree the record's
shape from the plan text; F1 owns the file).
**Test:** a fake provider supplying `ModuleEnginesRF` with 533 kN and a solid propellant: the pad craft lifts off; `FlameOut` stops it.

## Slice G — DLL tanks in a craft spawned from a file

**Files:** the flight spawn path that builds a vessel's resources from a craft (`CraftResourceBuilder` / `FlightSessionBootstrap`; follow
`EditorPartResources` of plan 1868, reuse it, do not copy it); test `tests/Periapsis.Sim.Tests/ExternalTankSpawnTests.cs` (quick, fake provider) and an
`[RssCorpusFact]` case in `RealFuelsFromDllTests` (after E1, else in a new `RealFuelsTankTests.cs`).
**Change:** a part whose provider gives resources (`ExternalModules.PartScale`) spawns with them, the same list the editor shows.
**Test:** the overhaul's booster spawned from a one-part `.craft` has more than 0 kg of propellant, its tank volume 12,824.8 L as the mod sizes it.
**Harness:** `-harness launch -craft <one-part booster craft>` with all mods: `tanks` > 0 in `Craft diag`, and with F1+F2 merged, altitude rising.

## Slice D — the planet mod's runtime classes

**Files:** stand-ins the `Kopernicus.Templates` static constructor and `MainMenuFixer.Awake` reach (find them from the stack; the NRE is a null a
stand-in returns); make `PQSMod.OnVertexBuildHeight`, `PQSCity.OnUpdateFinished`, `PQSCity2.OnUpdateFinished`, `SunFlare.OnDestroy` virtual;
test `modhost/Tests/KopernicusRuntimeTests.cs` (Install, `[RssCorpusFact]`).
**Test:** entering the space centre with the set: 0 `TypeInitializationException` for `Kopernicus.Templates`; `RuntimeUtility.LateUpdate` not muted.

## Slice J — the burst mod's rewritten copies

**Files:** the native loader's DLL list (`modhost/Runtime/NativeModLoader*.cs`); test `modhost/Tests/RetooledAssemblyTests.cs` (quick: two fixture
DLLs of one assembly name).
**Change:** when `X.zRetooled.dll` and `X.dll` define the same assembly name, load one (find which the original uses: the burst mod writes the
`zRetooled` copy for the original's loader to pick up instead; state the evidence in the report) and do not log a `FileLoadException`.
**Test:** one loaded, no error. Re-run the realism census (slice 0) and report the per-DLL lines; run the modtest census to show no change there.

## Slice I — patch residuals against the cache (after A)

**Files:** `data/Patch/` only; test additions to `PatchOracle669Tests` as an `[RssCorpusFact]` sibling class `RssPatchOracleTests`.
**Change:** find why heat shield `mass` and `Ablator` are x1.6 of the cache's (likely a patch that runs once in the original and twice here, or an
order case slice A did not cover) and why localisation tags with appended text stay unresolved (`#roTinyTimDesc Plume configured by RealPlume.`;
the cache has the resolved text: the original resolves `#` tags before patching or the patch reads the resolved value; establish which from the
cache). Fix the cause, not the parts.
**Test:** `RssPatchOracleTests` asserts the equal count is at least the new number (report it; 349 of 640 before A); the modtest oracle does not fall.

## Slice E2 — stand-ins for the planet set and the joint mod

**Files:** new `modhost/Stubs/Assembly-CSharp/RealismWorldMembers.cs`; `FloatingOrigin`, `FlightGlobals`, `Vessel`, `PQ`, `CommNet` stand-ins in
their own files (not `ModuleEngines`/`XKCDColors`: E1's). Test `modhost/Tests/RealSolarSystemFromDllTests.cs` (Install).
**Members:** `FloatingOrigin.fetch`, `threshold`, `thresholdSqr`, `SetSafeToEngage(bool)`; `FlightGlobals.getMainBody()`; `Vessel.precalc`,
`skipGroundPositioning`; `CollisionEnhancer.framesToSkip`; `PQ.subdivision`; `PQS.VertexBuildData.buildQuad`; `CommNetParams.enableGroundStations`,
`occlusionMultiplierAtm`/`Vac`; `DestructibleBuilding.OnLoaded`; `ProtoTargetInfo.FindTarget()`; `Orbit.UpdateFromUT`, `Orbit.vel`, `OrbitDriver.reverse`,
`OrbitDriver.vel`; `CelestialBody.position` setter; `Component.SendMessage(string, SendMessageOptions)` and `(string, object)`; `IModuleInfo.GetDrawModulePanelCallback()`.
**Test:** a pad flight with the set: `RSSRunwayFix`, `RSSWatchDog`, `KJRManager`, `HSClobberer`, `VesselModuleRotationRO` not muted.

## Slice E3 — heating-mod stand-ins (load only)

**Files:** new `modhost/Stubs/Assembly-CSharp/FlightIntegratorMembers.cs`; test `modhost/Tests/RealHeatFromDllTests.cs` (Install).
**Members:** `FlightIntegrator` fields and methods of the census (`backgroundRadiationTemp*`, `atmosphericTemperature`, `convectiveCoefficient`,
`density`, `dynamicPressurekPa`, `externalTemperature`, `spd`, `staticPressurekPa`, `SetSkinThermalMass`, `CalculateDragValue_*`, `Precalc*`,
`ThermalIntegrationPass`, `ThermoPrecalculate`, `UnifySkinTemp`, `UpdateConvection`, `SmoothVelocity`), `OcclusionCone` statics,
`VesselPrecalculate.SetLandedPosRot()`, `IAnalyticTemperatureModifier`, `ModuleAnimateHeat`, `ModuleAblator.ablativeAmount`.
**Scope:** the DLLs load and compile with 0 missing among these; heating behaviour through `ModularFlightIntegrator` is a later plan.
**Test:** census lines for `RealHeat.dll` and `ModularFlightIntegrator.dll`: methods compiled = methods defined.
