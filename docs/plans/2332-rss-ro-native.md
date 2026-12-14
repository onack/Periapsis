# 2332-rss-ro-native.md — the real-scale planet set and the realism overhaul through the native mod host

**Status:** plan only (investigation done, nothing implemented). Branch `2332-rss-ro-native`.

## Goal

A player with the realism mod set (below) starts a game in Periapsis and gets what the original gives with that set: the real Sun, Earth,
Moon and planets at real size and distance, a launch from the set's own launch site, the overhaul's parts with the fuel mod's propellants,
tank types, ignitions and ullage, the aero mod's aerodynamics and the heating mod's re-entry heat. Everything runs from the mods' own DLLs
and configs through the native host (plan 1728: no hand-written per-mod port; a gap is a native-host or core gap).

## The mod set and its corpus

The set is **separate from the modtest set** (`C:\tmp\ksp-modtest-copy`). It is its own install: the orchestrator's shared read-only copy
`C:\tmp\ksp-rss-copy` (never written to; never the owner's own playing install). Folders: `000_ClickThroughBlocker`, `000_Harmony`,
`000_KSPBurst`, `000_SerializationFix`, `001_ToolbarControl`, `AJE`, `CommunityResourcePack`, `EngineGroupController`,
`FerramAerospaceResearch`, `KerbalChangelog`, `KerbalJointReinforcement`, `Kopernicus`, `KSPCommunityFixes`, `KSPTextureLoader`,
`ModularFlightIntegrator`, `RealChute`, `RealFuels`, `RealHeat`, `RealismOverhaul`, `RealPlume`, `RealSolarSystem`, `ROUtils`, `RSS-Textures`,
`SmokeScreen`, `SolverEngines`, plus stock, `ModuleManager.4.3.0.dll` and its `ModuleManager.ConfigCache` (the original's own patch output for
this set: the oracle).

**Test corpus decision: a variable of its own, `PERIAPSIS_RSS_CORPUS`.** The existing mod tests keep `PERIAPSIS_MOD_CORPUS` on the modtest
copy. With `PERIAPSIS_MOD_CORPUS` pointed at the realism copy, `DMagicFromDllTests.ModRoot()` returns null (no DMagic, KPBS or Procedural Parts
folder), so every `[ModCorpusFact]` test reports Skipped — that is correct and stays so. New realism tests use `[RssCorpusFact]`/`[RssCorpusTheory]`
(slice 0), which report Skipped unless `PERIAPSIS_RSS_CORPUS` names a folder holding `GameData/RealSolarSystem` and `GameData/RealismOverhaul`,
and live in classes tagged `[Trait("Tier", "Install")]`. One variable per corpus means one test run can never read the wrong set, and the
orchestrator can run both sets in one Install-tier run. The corpus guard (`CorpusGuard`, plan 1659) must snapshot that root too (slice 0).

## Findings (2026-12-13, private copy `C:\tmp\2332-rsscopy`, `PERIAPSIS_MODHOST_NATIVE=1`, all 25 mod folders passed with `-mods`)

Runs: `-harness loading` (new game, hub, assembly building, Kerbal X, save and resume), `-harness launch` of a one-part craft (the stock
`solidBooster.v2` as the overhaul rewrites it), `ModLoadCensusTests` and `PatchOracle669Tests` pointed at the copy by a temporary edit of
`ModRoot()` (reverted, not committed).

### 1. The real planets never appear: 0 bodies from the system node (blocks everything)

`planet pack: 0 bodies from the system node, 0 new ()`; the menu draws `Kerbin (radius 600000 m)`; the flight is on the stock home body.

**Cause [P, strong]: our config file order is not the original's.** `ConfigDatabase.Build` (`data/Content/ConfigDatabase.cs:152`) sorts the
files by their whole relative path (`/`-separated, ordinal ignore-case). `/` (0x2F) sorts before every letter, so a folder's subfolders come
before its own later files: `RealSolarSystem/RSSKopernicus/Earth/Earth.cfg` before `RealSolarSystem/RSSKopernicusSettings.cfg`. Both are
`@Kopernicus:FOR[RealSolarSystem]`; the settings file ends with `!Body,* {}` (delete every stock body), meant to run **before** the per-body files
add the real ones. In our order it runs after them and deletes all 35. The original's order is files of a folder first, then its subfolders:
the shipped `ModuleManager.ConfigCache` lists `RealSolarSystem/CometDefs.cfg`, `RealSolarSystem.cfg`, `ScienceDefs.cfg` before
`RealSolarSystem/Compatibility/...`, and it holds **35** `Body` nodes in the system node. Changing the order can move results for the
modtest set too, so slice A runs the patch oracle on both corpora before and after.

### 2. Rocket engines make no thrust and tanks hold nothing (blocks flight)

The one-part booster: `Craft diag: dryMass=750,00kg totalMass=750,00kg thrust=61,3N TWR=0,0083 tanks=0`, altitude 9.95 m for 30 s. The
original's patched part (cache): `ModuleEngineConfigs` `configuration = Castor-30XL`, `maxThrust = 533.3418` (kN), `ModuleFuelTanks` `volume = 12824.8`.

- **Engines.** The overhaul replaces `ModuleEngines`/`ModuleEnginesFX` with `ModuleEnginesRF` (a subclass from the fuel mod's DLL, via
  `SolverEngines.ModuleEnginesSolver`) and sets its numbers at runtime from `ModuleEngineConfigs`. The sim's engine rule only knows the two stock
  names (`DemoEngineModule.cs:148`, `:229`; `ActionCatalogue.cs:114`; `CraftDeployStates.cs:311`), so the part is not an engine to the sim. In the
  stand-in, `ModuleEnginesRF.FixedUpdate` and `.Update` are muted after 10 frames (`ModuleEngines.TimeWarping()`, `XKCDColors.get_LightMauve()` missing).
- **Tanks.** The fuel mod's `ModuleFuelTanks` makes the part's RESOURCE nodes at runtime. The editor already takes a DLL's tanks
  (`EditorPartResources`, plan 1868, Procedural Parts), but a craft spawned straight from a file (the `launch` harness) gets the config's
  resources only: none.

### 3. Missing stand-in members, by mod (load census, `NativeLoadCensus`)

Types ok/defined, methods ok/compiled, references present/total:

| DLL | types | methods | refs | notes |
|---|---|---|---|---|
| `Kopernicus.dll` | 641/641 | 9796/9823 | 3102/3168 | 3 overrides of non-virtual stand-ins (`PQSMod.OnVertexBuildHeight`, `PQSCity(2).OnUpdateFinished`, `SunFlare.OnDestroy`) |
| `RealFuels.dll` | 114/116 | 934/1059 | 1013/1102 | 83 members missing |
| `SolverEngines.dll` | 61/61 | 304/318 | 444/491 | 44 |
| `RealismOverhaul.dll` | 78/79 | 294/344 | 812/968 | 138 (Harmony `AccessTools` among them) |
| `RealSolarSystem.dll` | 20/20 | 100/117 | 296/332 | 31 (`FloatingOrigin`, `PQ.subdivision`, CommNet params) |
| `ROUtils.dll` | 89/89 | 268/296 | 453/507 | 51 (drag cube API) |
| `RealHeat.dll` | 9/9 | 42/44 | 68/92 | 23 (`FlightIntegrator` fields, `OcclusionCone` statics) |
| `ModularFlightIntegrator.dll` | 13/13 | 236/268 | 116/132 | 16 (`FlightIntegrator` thermal passes) |
| `RealChute.dll` | 92/93 | 540/620 | 591/605 | 13 |
| `FerramAerospaceResearch.dll` | 308/308 | 2213/2217 | 1455/1458 | close to whole |
| `KSPCommunityFixes.dll` | 321/321 | 1409/1860 | 2195/3683 | patches the game's own code by Harmony; most of it has no target in a stand-in |
| `KSPTextureLoader.dll` | 568/568 | 1884/1942 | 597/681 | Burst/jobs (`JobsUtility`) |
| `*.zRetooled.dll` (KSPBurst, Kopernicus, Kopernicus.BurstPQS, KSPTextureLoader) | 0 | 0 | — | `FileLoadException: Assembly with same name is already loaded`: the burst mod's rewritten copies sit beside the originals |

In the pad flight, **muted** (threw 10 frames running): `ModuleEnginesRF.FixedUpdate`/`.Update`, `RealFuels.ThrottleFloorHandler.Update`
(`Vessel.OnPreAutopilotUpdate`), `RealismOverhaul.HSClobberer.FixedUpdate`, `RealismOverhaul.VesselModuleRotationRO.FixedUpdate`,
`RealSolarSystem.RSSRunwayFix.FixedUpdate` (`FloatingOrigin.fetch`), `RealSolarSystem.RSSWatchDog.Update` (`FlightGlobals.getMainBody()`),
`Kopernicus.RuntimeUtility.RuntimeUtility.LateUpdate` (`Kopernicus.Templates` type initializer: `NullReferenceException`, also from
`MainMenuFixer.Awake`), `KJRManager.FixedUpdate` (`Vessel.precalc`), FAR's `FlightGUI.FixedUpdate`/`LateUpdate`. Most frequent throws:
`ProtoStageIconInfo` type missing (20), `XKCDColors.get_LightMauve`, `ModuleAblator.ablativeAmount`, `ProtoTargetInfo.FindTarget`,
`GameEvents.onPartActionUIShown`, `IModuleInfo.GetDrawModulePanelCallback` (RealChute's part info), `Component.SendMessage(string, SendMessageOptions)`,
`ModuleResource.Load`, `IAnalyticTemperatureModifier`, `ModuleAnimateHeat`.

### 4. Patch results against the original's cache (`PatchOracle669Tests` on this corpus)

`cache PART entries 640; database parts 734: 640 in the cache, 94 absent from zDeprecated folders`. Of the 640, **349 equal** after the oracle's
normalisations (stock 343 of 628, mod 6 of 12); 206 differ in a child, 5 in child order. By kind: `description` 150 parts, `title` 113 (ours keep a
localisation tag with text appended, `#roTinyTimDesc Plume configured by RealPlume.`, where the cache has the resolved text), `RESOURCE:Ablator` /
`CharredAblator` 23 (heat shields: ours 18.75, cache 11.71875 = x0.625), `mass` 19 (`HeatShield0` 0.0078125 vs 0.0048828125, the same x0.625),
`EFFECTS` 17, `ModuleCommand` 7, `ModuleEngineConfigs` 2, `ModuleFuelTanks` 1. Some of these may be the file-order cause of finding 1; slice A
re-measures. The stock `Kerbal X` is refused (`liquidEngine2` not installed): correct, the overhaul deletes it and the cache has no `liquidEngine2` either.

### 5. Load time and memory

| | stock (same build) | realism set |
|---|---|---|
| start menu ready | 2.0 s | 26.2 s (patching 14.5 s: 2,910 cfg files, 0 parse failures, 11,374 statements, 9,702 applied of which 8,172 matched nothing, 1,672 gated by `:NEEDS`; body catalogue 16.8 s and part catalogue 18.6 s on their own threads) |
| new game to hub | 25.0 s | 39.1 s, longest frame 4.8 s, 48 of 351 frames over 100 ms |
| assembly building | 3.6 s | 6.3 s (673 parts in the catalogue) |
| pad flight, working set / managed heap | — | 4,221 MiB / 1,144 MiB |

These numbers are with the **stock** bodies (finding 1). The set's textures are modest (`RSS-Textures` 111 files, 286 MB; largest `EarthHeight.dds`
16 MB, biome maps 8 MB), so the plan 461 rule (open, never keep whole) is not yet under pressure; re-measure after slice C.

### 6. Real scale and doubles

Neptune's orbit is about 4.5e12 m: a double resolves about 1 mm there, and the floating origin is at the active vessel, so no new precision work is
expected. Not yet measured in a run (finding 1 blocks it); slice C's test asserts the sizes, slice H the pad.

## Order of work (what blocks play first)

1. **Slice 0** — the corpus fixture (every other slice's tests need it). Tiny; lands first.
2. **Slice A** — file order (the planets). Then **slice C** — the real bodies read whole (names, sizes, orbits), and **slice H** — launch site.
3. **Slice E1** + **slice F1/F2** + **slice G** — engines and tanks: a rocket that lifts off.
4. **Slice D** — the planet mod's runtime (`Templates`), **slice J** — duplicate rewritten DLLs (load time, noise).
5. **Slice I** — patch residuals (heat shields, localised text).
6. **Slice E2**, **E3** — remaining stand-ins (planet set runtime, joint mod, aero window, heating).

Out of this plan (a backlog stub each, written when the above land): RealHeat's heating model through `ModularFlightIntegrator` (it replaces the
game's flight integrator; needs a design of its own), ignition/ullage as gameplay (they come with F2 if the DLL calls `Flameout`, else a plan),
RealPlume/SmokeScreen visuals, AJE jets.

## Slices

Exact files, changes and checks are in `2332-rss-ro-native-task.md`. Every slice is small enough for one implementer, touches its own files, and
is tested against a **private** copy of `C:\tmp\ksp-rss-copy`.

## Outcome: slices 0 and A (branch `2332a-rss-corpus-file-order`, not pushed)

**Slice 0.** `modhost/Tests/RssCorpus.cs` (`PERIAPSIS_RSS_CORPUS`, `RssCorpusFact`/`RssCorpusTheory`, `RssCorpus.ModFolders()` without `Squad`/`SquadExpansion`);
`CorpusGuard` snapshots and checks the realism root too; `RssCorpusLoadTests` (Install). With the variable unset both realism test classes report Skipped;
with the realism copy set, `Realism_census_counts_the_realism_dlls` passes (the census table is in its output).

**Slice A.** `ConfigDatabase.CompareRelativePaths`: at the first differing segment a file of the folder sorts before a subfolder; names ignore case.
Tests: `tests/Periapsis.Data.Tests/ConfigFileOrderTests.cs` (5 facts, all pass); `modhost/Tests/RssBodySystemTests.cs` (passes on the realism copy).

- **Bodies.** The patched system node holds **33** direct `Body` children, not 35. The plan's 35 counted every `Body` node of the cache; two are asteroid
  spawn `Locations` (`Body { body = Sun }` and `Body { body = Kerbin }`) inside the asteroid nodes. The cache's system-level names are the same 33 the database
  now holds. Kerbin (`name = Kerbin`, `cbNameLater = Earth`) is present. Before this change the same database had 0 bodies (finding 1, the game log; this
  test was not run against the old order).
- **Patch oracle, realism copy** (`PatchOracle669Tests`, `PERIAPSIS_MOD_CORPUS` = private realism copy): of the 640 cache parts, equal with values trimmed 349 before, **354 after**;
  stock 343 of 628 -> 348 of 628; mod 6 of 12 unchanged; unequal 291 -> 286. Three oracle facts fail on this corpus before and after (they assert modtest numbers).
- **Patch oracle, modtest copy:** of 1460 cache parts, equal 1185 before and **1185 after**; stock 402 of 490 and mod 783 of 970, both unchanged; unequal 275 both.
- **Quick tier** (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1073 of 1073 passed, Sim 5530 of 5530, ModHost.Native 754 passed, 10 skipped, 0 failed (three `Passed!` lines).
- **Warnings:** `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors. `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- **Full modhost Install tier on the modtest copy** (`Tier=Install`, `PERIAPSIS_MOD_CORPUS` = `PERIAPSIS_KSP_INSTALL` = private copy, `PERIAPSIS_MODHOST_NATIVE=1`): **329 passed, 0 failed, 10 skipped of 339**, 43 min.
- **Open:** the first full run failed 286 of 339 because the private modtest copy was emptied during the run (only `GameData/ModuleManager.4.2.3.dll`, the one file the process held, survived). Every failure was the corpus guard's "mod corpus was changed" message. The rerun on a fresh copy did not reproduce it. The deleting code was not identified; it is not in the changed files (the changes only read the corpus). Most likely the owner's clean-up of `C:\tmp` that day, which ran while the copy was in use.

## Outcome: slice E1 (stand-ins for the fuel and engine mods)

Branch `2332e1-engine-standins`, not pushed. Census numbers are the modhost census (`NativeLoadCensus.Run`) over the realism copy, all 52
DLLs, `PERIAPSIS_E1_OUT` written by `RealFuelsFromDllTests`.

| DLL | Stage | types ok | methods compiled | stand-in refs present | MISSING rows naming it | uncompiled method lines |
|---|---|---|---|---|---|---|
| RealFuels.dll | before (plan baseline) | n/a | 934/1059 | 1013/1102 | 129 (RF or SE) | 192 (three DLLs) |
| RealFuels.dll | after E1 | 116/116 | 1144/1188 | 1055/1103 | 48 | 44 |
| SolverEngines.dll | before | n/a | 304/318 | 444/491 | (in the 129) | (in the 192) |
| SolverEngines.dll | after E1 | 61/61 | 314/318 | 488/492 | 4 | 4 |
| RealismOverhaul.dll | before | n/a | 294/344 | 812/968 | (not split out) | (in the 192) |
| RealismOverhaul.dll | after E1 | 78/79 | 296/344 | 817/968 | 151 (mostly UI, not E1) | 49 |

The "before" row is the plan's baseline; its method denominators (1059 for RealFuels) are not the ones the census gives now (1188), so the
comparison is approximate. Rows naming RealFuels or SolverEngines: 129 before, 52 after (the census's own `MISSING` lines, a row per member).
A member this slice adds is no longer missing for those two DLLs (test 1 asserts it for every listed prefix).

Tests:
- `RealFuelsFromDllTests` (on `C:\tmp\2332e-rsscopy`, a private copy): 2 of 2 pass. Test 1 is the census check. Test 2 is the overhaul booster
  (`solidBooster.v2`) on the full realism set, 30 steps of 0.02 s from the pad: `ModuleEnginesRF` is loaded and absent from the muted list.
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: Data 1067/1067, Sim 5530/5530, ModHost.Native 754 passed, 10 skipped,
  0 failed. Three `Passed!` lines.
- modhost Install tier (`--filter "Tier=Install"`, `PERIAPSIS_MOD_CORPUS` and `PERIAPSIS_KSP_INSTALL` on the private copy `C:\tmp\2332e-modcopy`): 329
  passed, 10 skipped, 0 failed, 339 total, 49 min.
- `modhost/Tests` build `--no-incremental`: 0 warnings, 0 errors. `godot/Periapsis.Godot.csproj` `--no-incremental`: 0 warnings, 0 errors.

What was needed beyond the first stand-ins (found by the pad test, not by the census):
- `FloatCurve.fCurve` (the stock field; the curve's keys in a stock AnimationCurve). Kept equal to `Curve` on every key change (`Converters.cs`).
- `PartResourceList.GetAll(List<PartResource>, int)` and `Remove(int)` (fuel tank code path, `RealismEngineMembers.cs`).
- The `VesselValues` fields and the `ModuleAnimateHeat`, `IAnalyticTemperatureModifier`, `IAnalyticPreview` stand-ins. Slice E3 lists the last three
  too: the merge must keep one definition of each.

Not done in E1 (left for other slices, the census still lists them): RealFuels GUI members (`Texture2D.get_whiteTexture`,
`PartListTooltipMasterController`, `UIPartActionResource*`), `Part.RequestResource` and `TransferResource` used by the ullage code, `PhysicsGlobals`
analytic values, `FlightIntegrator.isAnalytical` and `Vessel.perturbation` (E3), `ModuleAblator.ablativeAmount`, `FlightGlobals.getMainBody()`.
The RealFuels ullage module and the fuel-tank module still mute on those, so the fuel tanks of a DLL craft are not yet live.

Test skip: `RealFuelsFromDllTests` uses slice 0's `[RssCorpusFact]` (switched over at the merge).

## Outcome: slices C and H (branch `2332c-rss-bodies-launch-site`, not pushed)

**Slice C (the real bodies read whole).** `KopernicusBodies.Apply` drops the stock bodies the system node leaves out (15: Mun, Minmus, Duna, Ike, Eve,
Moho, Dres, Jool, Laythe, Vall, Tylo, Bop, Pol, Eeloo, Gilly) instead of keeping them; the only exception is the stock home body `Kerbin`, kept when
the system does not write it (`KopernicusBodies.HomeBodyName`). The planned count of 35 is 33 (Outcome of A). Name decision: the catalogue keeps the
internal name `Kerbin` (the stock data refers to it) and shows `Earth` through `displayName` from the planet pack's `Properties`; `cbNameLater` is not
used for the save or the catalogue name. Tests `RssBodySystemTests` (4 facts): 33 bodies, no stock-only name; home body radius 6,371,000 m within 1 km,
`mu` within 0.1 % of 3.986e14, shown as Earth; Moon orbits Earth at 3.84e8 m (1 %), Earth orbits the Sun at 1.496e11 m (1 %), Neptune at 4.5e12 m (5 %).
Before the change the catalogue held 48 bodies (33 + 15 kept stock).

**Slice H (launch site).** The sim's pad was fixed at the stock geodetic place. Now `BodyRecord.SpaceCentre` (keys `spaceCentreLatitude` and
`spaceCentreLongitude`, written by `KopernicusBodies` from the body's `SpaceCenter` node) and `DemoFreePlaySession.PadGeodetic(body)` give the pad:
Cape Canaveral, 28.608389 N, -80.604333 E on the realism set; the stock body keeps the stock constants. `ResolvePadBodyFixedPosition`, the site flatten
(`CreateSpaceCentreSiteFlatten` takes the place), the new-game sun time and the harness sun time use it. The runway threshold and far end turn with the
pad (`TurnToPad`, a rotation about the body's centre, identity on the stock body), so the site keeps its shape. `RssLaunchSiteTests` (3 facts): pad
within 0.01 degree of the configured place; pad on the set's terrain at the install's height above it (1 m); runway distance from the pad equal to the
stock site's to 1 %.
Not done: the stock surface sites that the set does not have (KSC2, the island airfield, the mobile pads) are still placed at their stock positions on
the realism Earth; the set's `LaunchSites.cfg` sites are not read (the sim has no such list).

**Tests and checks.**
- RSS copy (`PERIAPSIS_RSS_CORPUS` = `PERIAPSIS_KSP_INSTALL` = private copy, `PERIAPSIS_MODHOST_NATIVE=1`): `RssBodySystemTests` 4 of 4 and
  `RssLaunchSiteTests` 3 of 3 pass (7 of 7 after the fixes below; the first run had 1 failure, the 48-body count, fixed by the drop rule).
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1073 of 1073, Sim 5530 of 5530, ModHost.Native 754 passed,
  10 skipped, 0 failed (three `Passed!` lines), run before the last xUnit2029 fix.
- Warnings: `dotnet build Periapsis.sln --no-incremental` showed 1 warning (xUnit2029, `Assert.Empty` in `RssBodySystemTests`), fixed by
  `Assert.DoesNotContain`; the rebuild after the fix was not repeated. `godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Harness `pad-idle` on the realism set (25 mod folders, `-sun-elevation 60`, a one-part pod craft `mk1pod.v2_100`): altitude 6.615 m at the start and
  6.602 m at the end (no drift). The log: `33 bodies from the system node, 31 new`, `15 stock bodies ... dropped`, `KSC site flatten registered ...
  geodetic 28,608389, -80,604333`. Picture: `C:\tmp\w2332c-run\pad\out\harness-pad-idle.png` (outside the repo). Sun is up and the pad is lit.
  **Open, seen in that picture:** Kopernicus shows its "not able to load the custom planetary system" warning dialog (an exception in the planet
  pack's runtime, slice D's area, not handled here), and the radar readout says 7 m while the sea-level readout says 1,006 m; the Cape is about 3 m
  above sea level. Not explained yet; the planet surface warnings also list the RSS height maps of Ceres, Moon, Callisto, Europa and Ganymede as not read.
- Full modhost Install tier on the modtest copy (`Tier=Install`, `PERIAPSIS_MOD_CORPUS` = modtest copy, `PERIAPSIS_RSS_CORPUS` = RSS copy):
  **not completed.** The run stalled at about 23 minutes of test time (log frozen at 20:31) with its test host at about 19.6 GB working set, and it
  had one failure in view: `ProceduralPartsFromDllTests.Placed_decoupler_sits_on_its_parent_node_with_no_offset` ("the hand's node is still the
  config's"). Not investigated; not known to relate to this change. The stop was denied by the permission check, so the process still runs.
- Not verified: `-harness loading` (planet pack load time, longest frame, working set), a flying launch with a craft, the ground height under the pad
  (the test asserts it is not the datum only), and a second screenshot with the sun at a different elevation.

## Outcome: slices F1 and F2 (branch `2332f-dll-engine-thrust`, not pushed)

**F1 (provider side).** `IExternalModuleProvider.EngineState(partId, moduleIndex)` (default null) and the record `ExternalEngineState`
(`sim/World/ExternalModules.cs`); the native host implements it in `modhost/Runtime/NativeModuleProvider.Engines.cs` for an engine-family
module whose type comes from a DLL assembly (not the stand-in's own). `moduleIndex` is the MODULE node's index in the part definition, the
same count as the native host's `ConfigIndex`. Realism copy, the overhaul booster (`solidBooster_v2`): maxThrust 533.3418 kN (within 0.1 %),
atmosphere curve 294.4 (time 0) and 200 (time 1), propellant HTPB ratio 1, flameout false.

**F2 (sim side).** `sim/Craft/EngineModuleNames.cs` (new): the stock names, or an engine-family (`ModuleEngines*`) module the provider
supplies. `EngineModes.ListModesFor` / `TryPickFor` (reached through `DemoEngineModule.TryParseEngine`) list the part's engines in file order
with the supplied ones read from their state; a flamed-out state gives zero thrust. The `ActiveEngines` call sites pass the part instance id.
`ActionCatalogue` and `CraftDeployStates` use `EngineModuleNames.IsEngine`. `AnimateGenericDeploy` already matched by prefix (no change).
`DemoFreePlaySession.RefreshSuppliedEngines` (after the provider tick, `DemoFreePlaySession.cs`) re-reads the thruster each step while the
primary vessel holds a part a provider can supply an engine for: the module loads after the craft is built, so the spawn-time thruster is
not the engine's. Stock craft are untouched (the scan is by definition, and no provider means no scan).

**Numbers.**
- `ExternalEngineTests` (quick, 6 of 6): a supplied engine burns 533 kN within 0.1 %; no provider, and a flamed-out state, give no thrust;
  a pad craft of the engine and 2 t of SolidFuel rises more than 10 m in 5 s at throttle 1; the flamed-out pad stays within 0.5 m.
- `ExternalEngineStateTests` on the realism copy (2 of 2): the provider reports 533.34 kN; the sim's thruster for the booster reads 533,341.8 N.
- The booster has no tank until slice G, so the provider flames it out after the first tick (no propellant); the corpus thrust test therefore
  reads the thruster before any step.

**Tests and checks.**
- Realism copy (`PERIAPSIS_RSS_CORPUS`, `PERIAPSIS_MODHOST_NATIVE=1`, private copy `C:\tmp\2332f-rsscopy`): `ExternalEngineStateTests` 2 of 2,
  `RealFuelsFromDllTests` 2 of 2.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1073 of 1073, Sim 5537 of 5537, ModHost.Native 756 passed,
  10 skipped, 0 failed (three `Passed!` lines).
- Warnings: `dotnet build Periapsis.sln --no-incremental` 0 warnings, 0 errors; `godot/Periapsis.Godot.csproj --no-incremental` 0 warnings, 0 errors.
- No stand-in was touched, so no modtest-copy Install class was run. No harness run is named for F1 or F2.

**Not done (open).**
- The fixture-DLL quick test the task doc names for F1 (a DLL subclass of `ModuleEngines`) is not written: no native fixture-DLL setup exists
  to reuse. The realism-copy case covers the same path.
- `IgnitionsLeft` is always null (no ignition count is read). `MinThrustKn` is carried but the sim has no minimum-thrust field.
- The editor's stager and the part-info paths still name only the stock modules (`PartStagingEligibility.StageActionModuleNames` and
  `EngineModuleNames` there; `DemoFreePlaySession.PartInfo`, `PlaneType`, `Landing`, `DebrisBurn`, `Contracts`). A DLL engine is therefore not
  auto-staged in the editor and is not listed in part info. These files were outside F1/F2's list; left for a follow-up.
- The per-step thruster refresh costs one `BuildThruster` a step for a craft that holds a candidate part. Not measured (no harness run).
- Found in slice E1: `RealFuelsFromDllTests` names the craft part `solidBooster.v2`, but the stock part is `solidBooster_v2`; the craft loads with
  no booster, so E1's pad flight flew an empty craft. Not changed here.
- The `ActionCatalogue` cache is per definition and its engine-action answer now depends on the provider; a catalogue read with no provider keeps it.

## Outcome: slice D (branch `2332d-planet-runtime`, not pushed; with the two symptoms of the slice C/H run)

**The Kopernicus dialog: part of the cause is fixed, and the dialog is still shown.** Cause chain, measured in `-harness pad-idle` on the realism
copy (`C:\tmp\2332d-run\pad1` before, `pad3` after; picture `C:\tmp\2332d-run\pad3\out\harness-pad-idle.png`):

1. [C, log] Kopernicus's injector calls `Assembly.GetTypes()` on every mod DLL (`MaterialLoader.BuildRegistry`, `ConfigParser.GetModTypes`). The
   first DLL types that failed were RealChute's implementer of `IModuleInfo`: `Method not found: 'Callback`1<Rect> IModuleInfo.GetDrawModulePanelCallback()'`.
   The stand-in `IModuleInfo` was empty (a [H] comment: "no members declared"), so an explicit implementation had nothing to bind to. Fixed: the interface
   declares `GetModuleTitle()` and `GetDrawModulePanelCallback()` (modsigs of RealChute, RealFuels, SolverEngines, FerramAerospaceResearch: `Final`
   interface implementations; `GetInfo` is `PartModule`'s own virtual).
2. [C, census] RealFuels' `ModuleEnginesRF` derives from the stock `ModuleEngines` stand-in, which did not implement `IModuleInfo` (the stock base does).
   Fixed: `ModuleEngines : IModuleInfo` with the two members (`Engines.cs`).
3. [C, log] `Could not load type 'UIPartActionThermalDisplay'` (RealismOverhaul, a part-window type it names). Fixed: stand-in class with the fields the
   realism set names (`World.cs`, modsigs).
4. [C, log] With the types loading, Kopernicus gets to the bodies and `Failed to load Body: Kerbin` (the set's Earth, the home body):
   `NullReferenceException` in `MuParser.SetFromString` for a `BUILTIN/<name>` value (Earth's `mainTex = BUILTIN/RockyGround`, `nearGrassTexture =
   BUILTIN/terrain_grass00_new`). The stand-ins answer the lookup with nothing: `GameDatabase.ExistsModel` is `default` (false,
   `KopernicusBodyMembers.cs`), `Resources.Load` returns null (plan 1625), so `Value` is null and `Value.name = objName` throws. **Open:** the dialog
   stays (the `KopernicusFail` window is in the JSON and the picture). See known-bugs (P1, "Kopernicus's home body fails in PostApply").

**Numbers.** The census (`NativeLoadCensus`) before this slice showed `RealChute.dll` 92/93 and `RealismOverhaul.dll` 78/79 types loading (slice E1's
table had RealFuels 116/116). After it, the test asserts 0 failing types for RealChute, RealFuels, SolverEngines, FerramAerospaceResearch and
RealismOverhaul. `*.zRetooled.dll` (the burst mod's rewritten copies, slice J) load no types at all, and `Kopernicus.BurstPQS.dll` cannot find its
`BurstPQS` assembly; both are outside this slice and the test does not cover them.

**The altitude (1,006 m sea level, 7 m radar at the Cape pad): cause found, not fixed.** [P, code + numbers] `TryGetPrimaryAltitudes`:
sea level is `|r| − R`, radar is `|r| − contact`, where contact is the elevation sampler's ground. The sampler's home map is the stock
`kerbin_height_new` (`BodyElevationCatalog.HomeElevationMapName`, bound from the install's assets), not the set's Earth height map (by the pattern of
the other bodies' warnings, `RSS-Textures/PluginData/EarthHeight.dds` [H]; the sampler has no planet-pack height map for the home body). The pad
flatten (`CreateSpaceCentreSiteFlatten`, `pinned=natural`) takes the map's height at the Cape: about 999 m above R. The radar reads 7 m above the pad
deck, which matches 1,006 − 999. The Cape is about 3 m above sea level. `RssLaunchSiteTests.The_pad_is_on_the_sets_terrain_at_the_height_above_it_the_install_gives`
passes because its check only says the ground is not the datum. Fix (not in D): the home body's elevation from the planet pack's height map, with its
scale and offset from the body's PQS node, and a pad test against the set's ground. Recorded in known-bugs (P2).

**Tests and checks** (`PERIAPSIS_RSS_CORPUS` = `PERIAPSIS_KSP_INSTALL` = `C:\tmp\2332d-rsscopy`, `PERIAPSIS_MODHOST_NATIVE=1`):
- New `modhost/Tests/KopernicusRuntimeTests.cs` (Install, `[RssCorpusFact]`): `Injector_read_dlls_load_every_type` (RealChute, RealFuels, SolverEngines,
  FerramAerospaceResearch, RealismOverhaul load every type). Its first version failed on RealFuels (`1 of 116 types did not load: ... ModuleEnginesRF ...
  does not have an implementation`) after the `IModuleInfo` change alone; the `ModuleEngines` change then fixed it. Before any change the harness log
  carried RealChute's exception (cause 1).
- The four realism classes (`KopernicusRuntimeTests`, `RssBodySystemTests`, `RssLaunchSiteTests`, `RssCorpusLoadTests`): 9 of 9 pass after the `ModuleEngines`
  fix. The thermal display stand-in came after that run; the final `KopernicusRuntimeTests` passes 1 of 1, and the other three classes were not run again.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1073 of 1073, Sim 5538 of 5538, ModHost.Native 757 passed, 9 skipped,
  0 failed (three `Passed!` lines).
- Modtest copy (`C:\tmp\2332d-modcopy`, a private copy of `C:\tmp\ksp-modtest-copy`): the modhost Install classes whose names touch the parts the
  stand-ins now cover (B9, Kas, Procedural, Restock, Engine, Fairing, Firespitter, Kopernicus, Harmony, Kis). **Not completed:** after about 15 min the run
  had written no result line (its log showed skips only), and its test host's memory went up and down between 2 and 5 GB; it was not stopped
  (stopping it needs the owner's go-ahead). The baseline on `origin/main` was not run. Open: the rerun of this filter, and the full modhost Install tier.
- Harness `pad-idle` on the realism copy (`--max-fps 30 --audio-driver Dummy --log-file`, `-sun-elevation 60`, `-site pad`, a one-part pod `mk1pod.v2_100`,
  low quality, fresh `-saves` and settings files): altitude 6.6024 m, the dialog present, the log lines above.
- `dotnet build godot/Periapsis.Godot.csproj` 0 warnings, 0 errors (incremental, after the last source change). **Not run:** `--no-incremental` builds of the
  sln and godot (the modtest run holds the test project's binaries).

**Not done (open, and why):**
- The Kopernicus dialog (cause 4): the built-in models the planet pack names are not in the install, so no stand-in answer is correct without a decision
  on placeholders (the plan 1758 precedent for KAS's model is an empty object, logged once). Owner's call, or a follow-up slice.
- The altitude (see above).
- `-harness loading`, a flying launch and the second screenshot (the sun at another elevation): not run.
- A stuck test host of 28.9 GB from another session (started 13 Dec 23:51) is on this machine; not mine, not touched.

## Outcome: slice D, second part (branch `2332d-planet-runtime`, not pushed): the dialog and the sea level

**The Kopernicus dialog is gone.** [C, log + IL tokens] The `MuParser` that failed was not a texture: the IL of `MuParser.SetFromString` shows a
`BUILTIN/` branch that strips the prefix, picks a loaded `GameObject` by name with a predicate, and sets `Value.name`. The value is the realism set's ground
stations (`RSS_CommNet_Stations.cfg`: `model = BUILTIN/Dish`, 60-odd `City2` mods on the home body), not `mainTex`; nothing of that name was loaded, so
`Value` was null. Orchestrator's decision (the plan 1758 precedent): `StockSystemPrefab.MakeBuiltinModelPlaceholders` makes one empty, inactive object per
distinct `BUILTIN/<name>` value in the `Kopernicus` configs, kept across scenes, before the planetary system spawns. No game content is copied. Harness
`pad-idle` on the realism copy: no `Failed to load Body` line in the log, `externalWindows` empty (the `KopernicusFail` window was listed before).

**The pad is at sea level.** [C, test + harness] Two causes, both fixed:
1. `KopernicusSurfaces.Read` skipped every stock-named body, so the realism set's Earth (named `Kerbin`) and Moon (`Mun`) kept the stock maps. A
   stock-named body now gets the pack's terrain when its `Template` drops `PQSMod_VertexHeightMap` (`removePQSMods`, or `removeAllPQSMods = true`) and
   the pack gives a height map; only the terrain is taken (biomes and colour as before). The elevation catalogue then registers it with
   `BodyElevationSampler.ReplaceStoredMaps`: the stored maps and the stock launch-site decals of that body are not read (`UsesStoredMaps` false). The stock
   install has no pack, so nothing changes there.
2. The pack's height maps are loose DDS files (`RSS-Textures/PluginData/*Height.dds`), and the texture source read bundles only: "16 of the set's height
   maps not read". `TextureSource.LoadLooseHeight` reads uncompressed 8/16-bit luminance or 32-bit colour DDS; `EarthHeight.dds` is 4,096 x 2,048 16-bit
   luminance, and `HeightMapTerm` keeps the 16 bits (8 bits would be steps of 77 m with the Earth's deformity of 19,606 m). Row order: the file's first row
   is the south [C: read north first, the pad sat on -3,967 m, the sea off the west coast at 28.6 S]. The census line now says 16 height maps (was 0).

Numbers: `RssLaunchSiteTests` (now asserts the pad under 50 m above sea level and `UsesStoredMaps` false) measures the pad 2.2 m above sea level (was
1,004.8 m). Harness `pad-idle`: sea level 3 m, radar 3 m, altitude 2.985 m start, 2.972 m end (was 1,006 m and 7 m).

**Tests and checks** (`PERIAPSIS_MODHOST_NATIVE=1`):
- Realism copy (`PERIAPSIS_RSS_CORPUS` = `PERIAPSIS_KSP_INSTALL` = a private copy): `RssLaunchSiteTests` 3/3, `KopernicusRuntimeTests` 1/1,
  `RssBodySystemTests` 4/4, `RssCorpusLoadTests` 1/1.
- Modtest copy (private copy of `C:\tmp\ksp-modtest-copy`), one class at a time: `KopernicusBodyCountTests` 2/2, `KopernicusStandInTests` 69/69,
  `KopernicusStarHookTests` 7/7, `KopernicusSunBodyTests` 8/8, `PlanetPackTests` 13/13, `KopernicusStarStartupTests` 9/9 (new
  `Builtin_model_names_get_one_inactive_placeholder_each`). All passed, so no `origin/main` baseline was needed.
- Stock install (read-only), every Data/Sim/ModHost test whose name has Elevation, Terrain, SiteFlatten, SurfaceQuery or LaunchSite, Install tier included:
  Data 194/194, Sim 83/83, ModHost 21 passed, 4 skipped.
- Quick tier: Data 1073/1073, Sim 5538/5538, ModHost.Native 757 passed, 10 skipped (three `Passed!` lines). `--no-incremental` builds of the sln and
  `godot/`: 0 warnings.

**Not done / seen:**
- The pad reads "Splashed, Launch Pad" in the harness picture, and the sea is drawn right up to the pad: the Cape's ground is at the datum, the body is a
  sea body, and the pad deck is about 3 m above it. Recorded in known-bugs (P2).
- The picture's sky is a low sun although `-sun-elevation 70` was passed: the flag did not take on this run (not investigated).

## Outcome: slice G (DLL tanks at the spawn; branch `2332g-dll-tanks` on `473c19ba` rebased onto `origin/main` fb3724e3, not pushed)

**Goal check (second pass, 2026-12-14): met.** On the realism copy the overhaul booster spawns with 12,824.8 units of HTPB (23,573 kg in the
inventory) and burns 533,341.8 N for 119.7 s until the tank is empty, then stops thrusting. The first pass's text below is kept as it was
written; its diagnosis was wrong in one point, corrected here.

**What calls `AddTank`, and why the resource was missing.** Nothing in the instance's path needs to: the original makes the resource once, on the
part's prefab, while the game loads (the tank module's load in the loading scene adds its predefined tanks' resources), and every instance is a
copy of that prefab, resources included. Measured in the native host: the prefab held 1 resource (HTPB) after its load. Two host deviations lost
it: (1) `NativePartHost.Create` copied the prefab's module fields but not its resources (only the config's `RESOURCE` nodes, and the overhaul
removes the booster's); (2) the host then loads each instance module from its config node (plan 1633), which the original never does to an
instance, and `ModuleFuelTanks.OnLoad` outside the loading scene runs `CleanResources`, which removed HTPB (stack trace through
`PartResourceList.Remove(int)`). Fix in `modhost/Runtime/NativeWorld.cs`: after the instance modules' loads, a part left with **no resource at all**
takes its prefab's (`AddPrefabResources`, a saved `RESOURCE` node giving capacity and amount), when no saved module node was loaded or the craft saved
`RESOURCE` nodes (the original's craft loader adds those after the modules). Narrow on purpose [P]: a part the mods leave some resources (Procedural
Parts, TweakScale, B9 tanks) keeps exactly those. The
first pass's reading that "the flight tick calls `AddTank` through a path not yet identified" was wrong: no tick path is involved, and the
thermal/insulation null reference is not on the resource's path. No flight-integrator stand-in was needed for the burn and none was added.

**Second-pass numbers (private realism copy, `PERIAPSIS_MODHOST_NATIVE=1`).**
- `ExternalEngineStateTests.The_overhaul_booster_burns_its_own_tank_at_533_kN_until_the_fuel_is_gone` (new, `[RssCorpusFact]`; craft: a
  `probeCoreHex.v2` on the booster with `istg = 0`, because a lone booster has no command part and the session holds its throttle at 0 and refuses the
  stage press, plan 727): HTPB 12,824.8 -> 0; thrust 533,341.8 N from the first step; thrusting 119.7 s of 119.7 s; highest altitude 10 -> 10,244 m
  (unguided, it tips over and falls back, so the check is the climb); not thrusting 1 s after empty. Pass. The task doc named `RealFuelsFromDllTests`
  for this case; it sits in `ExternalEngineStateTests` to share that class's pad fixture.
- `RealFuelsFromDllTests` 2 of 2, `ExternalEngineStateTests` other 2 pass.
- Modtest copy (private), the classes whose part build the change reaches: `B9PartSwitchFromDllTests`, `B9JetEngineTests`,
  `ProceduralPartsFromDllTests`, `TacLifeSupportFlightTests`, `TacEvaSuitFlightTests`, `TweakScaleFromDllTests`, `TweakScaleSrbThrustTests`,
  `FuelLineLookupTests`: 56 of 56 (`origin/main` 3aa8b19f: ProceduralParts + TweakScale + B9Jet 29 of 29, the same). This also passes the
  `Placed_decoupler_sits_on_its_parent_node_with_no_offset` failure seen in slice C.
- Quick tier: Data 1073 of 1073, Sim 5543 of 5543, ModHost.Native 756 passed, 10 skipped (three `Passed!` lines).
- Warnings `--no-incremental`: `Periapsis.sln` 0 warnings, 0 errors; `godot/Periapsis.Godot.csproj` 0 warnings, 0 errors.
- No stand-in changed in this pass. No harness run (the task doc's `-harness launch` check was not run).
- Still muted during the burn (the burn does not depend on them): `ModuleFuelTanks.FixedUpdate` (null reference, the insulation path),
  `UllageModule.FixedUpdate` (missing field, `Vessel.perturbation`), and `ModuleEnginesRF.FixedUpdate` (index out of range, after the first 30 frames).
  Left open: these are slice E3's thermal members and the ullage module.

**Goal check (first pass): NOT met.** On the realism copy the overhaul booster does not burn from its tank: at spawn it has **0 units** of propellant,
its thrust is 0 N, and the test that would check the burn (`The_overhaul_booster_burns_its_own_tank_at_533_kN_until_the_fuel_is_gone`) is
not in the branch. Cause and what is left are below.

**Spawn path (done, tested).** `CraftResourceBuilder.ResourcesForSpawn`: a craft part with no saved `RESOURCE` nodes, under a provider, takes
`EditorPartResources.Of(definition, CraftModuleMass.NodesOf(...))` (the list the editor shows; reused, not copied). `BuildInventory` and
`CraftAssembly`'s resource mass both use it, so the spawned tanks and the wet mass agree. A craft that saved resources keeps them; no provider
keeps the config's. `tests/Periapsis.Sim.Tests/ExternalTankSpawnTests.cs` (5 quick facts with a fake `ModuleFuelTanks` provider: 400 units
spawn; no provider gives none; saved amounts win; wet mass 2,500 kg = 500 kg dry + 2,000 kg fuel at 5 kg/unit; a pad session holds the tank).

**Why the booster still has no tank (the blocker, [P] from the census and the dumps).** The overhaul's `ModuleFuelTanks` holds its tank in
memory after its start: `tankList` has one `FuelTank` (HTPB, volume 12,824.8, `started = True`), but `Part.Resources` stays empty, and
`FuelTank.AddTank(1.0)` called by hand does add a resource. So the resource is created by some call of the module that the editor-part start
and the first physics step do not make. The step itself now runs (`FixedUpdate` ran clean once these members existed) until
`CalculateInsulation` reads the thermal integrator, and the flight's own step raises a null reference there. The thermal members of that path
(`FlightIntegrator`, the analytic temperature, `Part.heatConductivity`, `Part.RequestResource(int, double, ResourceFlowMode, bool)`) are
slice E3's area and need the flight integrator's real state; the flight tick calls `AddTank` through a path not yet identified.
A deliberate test (adding `FixedUpdate` to the editor part's start) did not create the tank and was reverted.

**Stand-ins added (`modhost/Stubs/Assembly-CSharp/RealismTankMembers.cs` and the files of their classes):** `BaseFieldList<,>` indexer setter;
`BaseEventList.GetByIndex`; `PartResource._flowState`, `_flowMode`; `ListExtension.AddUniqueRange` (both `IEnumerable` and `IList` overloads);
`UniLinq.Enumerable.First(source, predicate)`; `Part.ResetSimulationResources()`, `thermalMassReciprocal`, `heatConductivity`,
`analyticInternalInsulationFactor`, `RequestResource(int, double, ResourceFlowMode, bool)`; `FlightIntegrator.isAnalytical`,
`timeSinceLastUpdate`; `PhysicsGlobals` `ConductionFactor`, `SkinInternalConductionFactor`, `AnalyticLerpRateInternal`, `AnalyticLerpRateSkin`,
`ThermalConvergenceFactor` (all `[H]`, neutral values). These remove the tank module's throws at its start (`OnAwakeRF`, `set_Item`, `AddTank`'s fields)
and at its physics step up to the insulation's null reference; they are not all the members the module lists.

**Flight-side engine rule (F2 leftover, done).** `PartStagingEligibility.FlagsOf`: `Engine` and `StageAction` use `EngineModuleNames.IsEngine(name)`,
so a DLL engine is auto-staged in the editor. `DemoFreePlaySession`: `IsEnginePart`, `PartInfo` (both engine reads), `Landing` and `DebrisBurn`
read the engine with `DemoEngineModule.TryParseEngine(def, part.PartInstanceId, ...)` (the flight's engine state, through `EngineModuleNames`),
so a DLL engine is listed in part info and counted. `PlaneType` and `Contracts` have no flight part instance and still read stock engines only.

**Item 1 (F1/F2 note).** `RealFuelsFromDllTests` names `solidBooster_v2` (the stock name), and asserts `ExternalPartCount == 1` after the steps
(the native host makes a part on the session's first step, so the assert is after the 30 steps, not before).

**Numbers.**
- `RealFuelsFromDllTests` on the private realism copy (`C:\tmp\2332g-rsscopy`, `PERIAPSIS_RSS_CORPUS` = `PERIAPSIS_KSP_INSTALL` = that copy,
  `PERIAPSIS_MODHOST_NATIVE=1`): **2 of 2 pass**. The booster's engine loads and is not muted in 30 frames.
- Census (`PERIAPSIS_E1_OUT`): `ModuleFuelTanks` `OnAwakeRF`, `FuelTank.AddTank`, `FixedUpdate` no longer throw at the start; still listed as
  uncompiled: `Vessel.perturbation` (`UllageModule`), `UIPartActionResourceEditor` fields, `Upgrade.entryCost`, `Part.RequestResource` callers, the
  thermal members above (the `FixedUpdate`'s null reference at `CalculateInsulation` in flight).
- Booster on the pad after spawn: `fuel at spawn: 0` units, `tanks 0`, `Craft diag` thrust 0 N (the flight's tank never reaches the inventory,
  so the sim has nothing to burn). Burn numbers: not measured (no tank).
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1073 of 1073, Sim 5543 of 5543, ModHost.Native 756 passed, 10
  skipped, 0 failed (three `Passed!` lines).
- Warnings: `dotnet build Periapsis.sln --no-incremental` 0 warnings, 0 errors; `godot/Periapsis.Godot.csproj --no-incremental` 0 warnings, 0 errors.

**Not done / open.**
- The burn at 533 kN until empty (the goal check above): blocked on the tank module's resource creation (the thermal and ullage members, slice E3 and
  the ullage module). Next step: identify the call that runs `FuelTank.AddTank` for a part at its start (the census lists its callers' members),
  and give the thermal path a flight integrator that answers, then re-run this slice's burn test.
- The data-layer `CraftMassEstimate.EstimateWetMass` (the launch readout) still reads instance `RESOURCE` nodes only, so a hand-written craft's
  DLL tanks show 0 in that estimate while the spawn holds them.
- `DemoFreePlaySession.PlaneType` and `Contracts` read stock engines only (no flight instance there).
- Each `ModuleEngines` query in `ListModesFor` for a DLL engine is uncached (it reads the flight state every call); not measured.
- The stand-in list is partial (see above); the modtest Install tier was not run (the stand-ins and `IsEngine` touch shared modhost code).

## Outcome: slice E3, first part (the booster's burn runs the fuel mod clean; branch `2332e3-thermal` on slice G `9de17f6c`, not pushed)

**Goal check: met.** During `ExternalEngineStateTests.The_overhaul_booster_burns_its_own_tank_at_533_kN_until_the_fuel_is_gone` (realism copy) no
`ModuleFuelTanks.FixedUpdate`, `UllageModule.FixedUpdate` or `ModuleEnginesRF.FixedUpdate` throw is muted; the test now asserts it. Before: all three muted
(the burn itself ran only because the muted engine never flamed out). Causes found from the throw sites and the DLLs' IL (method bodies read with
`System.Reflection`, tokens resolved; no source), each fixed on our side:
- `ModuleFuelTanks.FixedUpdate` NRE: the module finds its flight integrator in `Vessel.vesselModules` at its start, and the host never filled that list.
  `NativeWorld.EnsureVesselModules` now adds each attached module to it.
- `UllageModule.FixedUpdate`: missing `Vessel.perturbation` and `TimeWarp.MaxPhysicsRate` (new `modhost/Stubs/Assembly-CSharp/FlightIntegratorMembers.cs`).
  `perturbation` is written by the host each step (`NativeModuleProvider.Perturbation`: change of `obt_velocity` over the step less gravity) [P].
- `ModuleEnginesRF.FixedUpdate` (index out of range "after 30 frames"): `ModuleEngines.UpdatePropellantStatus` was empty, so each propellant read 0 of 0
  and the thrust-curve ratio was NaN; `FloatCurve.Evaluate(NaN)` then threw. The refresh now fills `totalResourceAvailable`/`Capacity` from the vessel's
  pool, and `Evaluate(NaN)` returns NaN.
- Once the engine step ran, three more host faults stopped the burn (they were hidden while it was muted): the vessel's air temperature was 0 K (the
  solver's intake density infinite; now the body's temperature at the altitude, floor `PhysicsGlobals.SpaceTemperature`, written to
  `atmosphericTemperature` and `externalTemperature`); `ModuleEngines.Flameout`'s third flag was read as "un-ignite" (it is the effect flag; the solver
  flames an engine out on the step it lights and clears it next step); an empty `FloatCurve`'s `minTime`/`maxTime` were 0 (now `float.MaxValue`/`MinValue`,
  so the mod's "has keys" test is false; its empty throttle curve gave a throttle target of 0).

**Thrust against pressure.** The flat 533 kN was the nameplate (`ThrustForceNewtons`); the sim already applies a fixed mass flow with Isp from the
atmosphere curve. Measured `AppliedThrustNewtons`: 364,185 N at the pad (533,342 x 200 / 294.4 = 362,325 expected, 0.5 %), 408,817 N at 2.0 km, 484,454 N at
7.5 km, peak 501,228 N. The test asserts the pad value within 10 % and growth over 10 %. Burn 116.0 s of 116.1 s, HTPB 12,824.8 -> 0, highest 9,698 m.

**Checks.** Realism copy: `ExternalEngineStateTests` + `RealFuelsFromDllTests` 5 of 5 (`KopernicusRuntimeTests` is not on this branch). Modtest copy
(private), one class at a time: `VesselModuleTests` 4/4, `FarFlightTests` 13/13, `B9JetEngineTests` 1/1, `FarReentryTests` + `TweakScaleSrbThrustTests`
10/10 (all pass, so no `origin/main` comparison was run). Warnings `--no-incremental`: `Periapsis.sln` 0, `godot` 0. Quick tier: Data 1073/1073, Sim 5543/5543, ModHost.Native 756 passed, 10 skipped (three `Passed!` lines).

**Not done.** The task doc's census members for `RealHeat.dll`/`ModularFlightIntegrator.dll` (`FlightIntegrator` fields and methods, `OcclusionCone`,
`VesselPrecalculate.SetLandedPosRot`, `ModuleAblator.ablativeAmount`) were not added; the census lines were not re-run. Still muted in the burn:
`SolverEngines.DeferredEngineExhaustDamage.FixedUpdate` (missing method). Not rebased onto `origin/main` (slice G not there yet).

## Outcome: slice E3, second part (heating and flight-integrator mods bind whole; branch `2332e3b-flight-integrator` on `fd22158e`, not pushed)

**Goal check: met.** New `modhost/Tests/RealHeatFromDllTests.cs` (Install, realism copy), census per DLL. Before -> after:
`RealHeat.dll` methods failed 2/44, refs missing 24/92 -> 0/44, 0/92; `ModularFlightIntegrator.dll` 32/268, 16/132 -> 0/268, 0/132;
`SolverEngines.dll` 4/318, 4/492 -> 0/318, 0/492. Types failed 0 in all three, no blocked method.
- `FlightIntegratorMembers.cs`: `FlightIntegrator` air-state fields (`backgroundRadiationTemp`, `...Exposed`, `atmosphericTemperature`, `externalTemperature`,
  `convectiveCoefficient`, `density`, `dynamicPressurekPa`, `staticPressurekPa`, `spd`) and protected virtual no-op steps (`SetSkinThermalMass`,
  `Precalc{Conduction,Convection,Radiation}`, `UnifySkinTemp`, `UpdateConvection`, `ThermalIntegrationPass`, `ThermoPrecalculate`, `SmoothVelocity`,
  `CalculateDragValue_{Spherical,Cylindrical,Conic,Cube}`); `OcclusionCone` with its 14 shock multipliers [H: 1 neutral]. Nothing writes the fields yet:
  heating through the flight-integrator mod is a later plan.
- `FlightIntegrator.cs`: `VesselPrecalculate.SetLandedPosRot`, `StartEasing`, `StopEasing` (no-ops; the census listed the easing pair too).
- The exhaust-damage step's missing method was `Part.AddSkinThermalFlux(double)` (now joins the part's one heat flux [P]); with it the solver's last three gaps
  (`ModuleResourceIntake.disableUnderwater`, `.FixedUpdate()`, `VectorExtensions.IsSmallerThan`) were added so the DLL compiles whole.
  `DeferredEngineExhaustDamage.FixedUpdate` is no longer muted in the booster burn; `ExternalEngineStateTests` now asserts it.
- `ModuleAblator.ablativeAmount`: no census line of these DLLs references it; not added (its type is not known from any binding).

**Checks.** Realism copy (private): `RealHeatFromDllTests` 3/3, `ExternalEngineStateTests` + `RealFuelsFromDllTests` 5/5 (the test host exits 255 after
the last test, as it did before this change; every test reports Passed). Modtest copy (private), one class at a time, all pass, so no `origin/main` run:
DeployableEngines 1/1, EngineProbe 11/11, NuclearThermalEngine 5/5, SmokeScreenEffects 2/2, FarChuteAndLaunch 9/9, FarFlightWindow 1/1, FarStandIn 6/6,
FerramAerospaceFromDll 12/12. Warnings `--no-incremental`: `Periapsis.sln` 0, `godot` 0. Quick tier: Data 1073/1073, Sim 5543/5543, ModHost.Native 756
passed, 10 skipped. Still muted in the burn (other slices): `VesselModuleRotationRO`, `KJRManager`, `HSClobberer`, `RSSRunwayFix`, `AdjustableCoMShifter`,
`RSSWatchDog`, FAR flight GUI, Kopernicus runtime, SmokeScreen `ReadSizeCurve`.

## Outcome: slice J (branch `2332J-retooled-copies`, not pushed): the burst mod's rewritten copies

**Which copy the original uses.** [C, log] The realism corpus's own `KSP.log` (the original's run) lists both files of each pair, and each
`*.zRetooled.dll` declares `KSPAssemblyDependency 'KSP' V1.13.0`, which the plain copies do not. Its loader then reports
"has not met dependency 'KSP' V1.13.0" for `KSPBurst.zRetooled`, `KSPTextureLoader.zRetooled`, and for the retooled `Kopernicus` and
`Kopernicus.BurstPQS` (their `KSPAssembly` name is the plain one's), so it does not start them: the plain copy is the one used. Both copies of each pair
have the same assembly name and version (`KSPBurst` 1.7.4.15, `Kopernicus` 1.0.257.0, `Kopernicus.BurstPQS` 1.0.0.0, `KSPTextureLoader` 1.0.47.0).

**Change.** `NativeModLoader.NeedsNewerGame` / `GameVersionNeeded` read a DLL's `KSPAssemblyDependency("KSP", ...)` attributes from its metadata; a
DLL naming a game version above the one the host presents (`HostGameVersion`, `Versioning` 1.12.5) is not loaded and is reported once as
"not loaded: it needs game version 1.13.0 ..." (the original's rule, not a file-name rule). The runtime list already kept the plain copy by the
plan 1806/1832 tie rule; the census (`NativeLoadCensus.Run`) loaded every file and threw `FileLoadException` for the four copies. It now leaves them out
too and lists them in `LastNotStarted`.

**Numbers.** Realism census (`RssCorpusLoadTests`, private copy): before, 52 rows with 4 `FileLoadException` rows of 0 types; after, 48 rows,
`TOTAL dlls loaded 48/48; types 5665/5702; methods 57849/58798`, 4 not started (`KSPBurst.zRetooled.dll`, `Kopernicus.BurstPQS.zRetooled.dll`,
`Kopernicus.zRetooled.dll`, `KSPTextureLoader.zRetooled.dll`, each "needs game version 1.13.0"). Plain copies: `KSPBurst.dll` 58/58 types, 172/173
methods; `Kopernicus.dll` 641/641, 9796/9823; `Kopernicus.BurstPQS.dll` 9/43, 11/17 (its `BurstPQS` dependency is absent in the original too);
`KSPTextureLoader.dll` 568/568, 1884/1942. Modtest census (`ModLoadCensusTests`, private copy): its one retooled copy (`KSPBurst.zRetooled.dll`) is
left out, 117/117 DLLs counted (118 files), 0 `FileLoadException` rows; the other rows are unchanged.

**Tests.** `RetooledAssemblyTests` (quick, 3: two DLLs of one assembly name written with the metadata writer; one loaded, no `FileLoadException`, the
1.13.0 copy reported), `PluginDataDllsTests` 16/16 together with it; `RssCorpusLoadTests` 1/1 (realism copy); `ModLoadCensusTests` 4/4 and
`KspBurstToolchainTests` 1/1 (modtest copy). Quick tier: Data 1073/1073, Sim 5538/5538, ModHost.Native 761 passed, 9 skipped. `--no-incremental`
builds of the sln and `godot/`: 0 warnings.

## Outcome: slice I (branch `2332i-patch-residuals`, not pushed): patch residuals against the cache

Three causes in `data/Patch`, each pinned by the realism set's cache (`docs/40` §4, corrected in place):

- **`!=` is a power.** It was read and skipped. The heat shield patches write `mass = diameter`, `@mass != 2`, `@mass *= density` (and the same for
  `Ablator`'s `maxAmount`); skipping the power gave diameter × density, x1.6 of the cache for the 0.625 m shield (0.0078125 against 0.0048828125 =
  0.625² × 0.0125). Not a patch run twice and not an order case: one statement not applied.
- **A `^=` edit reads a whole localisation key as its text.** The cache holds `A small solid fueled booster ... Plume configured by RealPlume.` for
  `%description = #roTinyTimDesc` then RealPlume's `@description ^= :$: Plume configured by RealPlume.:`. So the original reads the resolved value; the
  realism cache keeps a key it cannot resolve (`#LOC_CRP_LithiumHydride_Title`) as written, so we do too (active language, then `en-us`). Values that are
  only set or copied keep the key (the display resolves a whole key; same result). This was also the cause behind the modtest oracle's plan 2201
  "tags rule": with the fix, 0 parts need it (66 before).
- **`#text $path$` is a template.** `@title = #Lunar-rated Heat Shield ($heatShieldDiameter$m)` is `Lunar-rated Heat Shield (0.625m)` in the cache (20 parts);
  only values starting `#$` were templates before.

Measured (`PERIAPSIS_MODHOST_NATIVE=1`, private copies):
- **Realism copy, `RssPatchOracleTests`** (new, `[RssCorpusFact]`, Install tier, sibling of `PatchOracle669Tests` in its file): equal **354 of 640 before,
  448 after** (stock 348 -> 442 of 628, mod 6 of 12). The `description` (149 parts), `title` (113), `RESOURCE:Ablator`/`CharredAblator` (23) and `mass` (19)
  rows are gone. The test asserts at least 448. Left: `MM_PATCH_LOOP` 68, `ModuleLiftingSurface` 59, drag values 52-57, `ModuleCargoBay` 17,
  `ModuleControlSurface` 15, `EFFECTS` 11, `ModuleCommand` 7 and smaller rows (the test prints each with an example).
- **Modtest copy, `PatchOracle669Tests`:** 1185 of 1460 equal before and after (stock 402 of 490, mod 783 of 970); 3 of 3 pass. `tagsMadeEqual` is 0 now
  (was 66; assertion updated with the reason). Every other node: 0 unequal, unchanged.
- Unit tests: `PatchApply660Tests` (power, localised `^=`, text template; the old "`!=` is skipped" assertion now expects the power), `PatchDialect659Tests`.
  Quick tier: Data 1076/1076, Sim 5538/5538, ModHost.Native 757 passed, 10 skipped (three `Passed!` lines). `--no-incremental` sln build: 0 warnings.

## Outcome: slice E2 (branch `2332e2-realism-world-members`, not pushed)

**Stand-ins.** New `modhost/Stubs/Assembly-CSharp/RealismWorldMembers.cs`: every member the task doc lists (`FloatingOrigin.fetch`/`threshold`/
`thresholdSqr`/`SetSafeToEngage`, `FlightGlobals.getMainBody()`, `Vessel.precalc`/`skipGroundPositioning`, `CollisionEnhancer.framesToSkip`, `PQ.subdivision`,
`PQS.VertexBuildData.buildQuad`, the three `CommNetParams` fields, `DestructibleBuilding.OnLoaded`, `ProtoTargetInfo.FindTarget()`, `Orbit.UpdateFromUT`/`vel`,
`OrbitDriver.reverse`/`vel`) plus what the five behaviours needed beyond the list (found by the pad test): `ModuleAblator.ablativeAmount`/`useAblator`/
`ablativeFlowMode`/`ablativeID`, `Part.skinSkinConductionMult`, `Part.GetConnectedResourceTotals(int, ResourceFlowMode, ...)`, `VesselPrecalculate.isEasingGravity`,
`OrbitDriver.updateUT`, `FlightGlobals.speedMode`, `CelestialFrame.LocalToWorld`/`Rotation`, `QuaternionD.swizzle`, `CelestialBody.getRFrmVelOrbit`,
`VesselAutopilot.Enabled`, `VesselSAS.targetOrientation`, `Vector3d.IsZero()`, `VectorExtensions.Zero`, `Vessel.SetPosition(Vector3d)`. Elsewhere:
`CelestialBody.position` gets a setter (moves the transform, `World.cs`), `Component.SendMessage(string, object)` (`Objects.cs`), `Rigidbody.AddTorque(Vector3,
ForceMode)` (Force applied, other modes not: [H], `Physics.cs`), the scene's floating origin is made with the map view (`NativeWorld.cs`), and a vessel adds
a plain `VesselPrecalculate` in its `Awake`. Six classes made `partial` (one word each; `FlightIntegrator.cs` only on its `VesselPrecalculate` line).
`Component.SendMessage(string, SendMessageOptions)` and `IModuleInfo.GetDrawModulePanelCallback()` were already there (E1, D).

**Numbers** (census over the realism copy, methods failed / defined): `RealSolarSystem.dll` 17/117 -> 7/117 (refs missing 36 -> 23 of 332),
`RealismOverhaul.dll` 49/350 -> 33/350 (137 -> 113 of 969), `KerbalJointReinforcement.dll` 19/114 -> 18/114 (17 -> 14 of 399).

**Pad flight** (overhaul booster, full realism set, 30 steps of 0.02 s): `RSSRunwayFix`, `RSSWatchDog`, `KJRManager`, `HSClobberer`,
`VesselModuleRotationRO` are no longer in the muted list (all five were before). Still muted: the fuel mod's ullage and tank `FixedUpdate` and the
solver's `DeferredEngineExhaustDamage` (slice E3's members, not on `main` yet), FAR's `FlightGUI.FixedUpdate`/`LateUpdate` (its settings load throws
`KeyNotFoundException` on `AtmosphericConfiguration` first: a FAR config cause, not a missing member) and SmokeScreen's `ReadSizeCurve`
(`ParticleSystem.SizeOverLifetimeModule` missing). The task doc's E2 does not name the last two; left open.

**Not done:** the joint mod's own joint work still does not compile (`Part.isLaunchClamp`, `Part.physicsMass`, `PartJoint.SetUnbreakable`,
`PhysicsGlobals.JointForce`, `GameEvents.onRoboticPartLockChanged`): its `FixedUpdate` runs but reinforces nothing. The community fixes' floating-origin
members (`offset`, `TerrainShaderOffset`, ...) were left out on purpose (they would switch on its patches in the modtest set).

**Tests.** `RealSolarSystemFromDllTests` (Install, `[RssCorpusFact]`, private realism copy): 2 of 2 pass. On a private modtest copy:
`VesselModuleTests` 4/4, `NativeVesselMotionTests` 7/7, every `Kopernicus*` class 96 passed 1 skipped, `SmokeScreenEffectsTests` 2/2,
`VesselMainBodyTests` 1/1. `KasFromDllTests` was stopped twice at 10 GB working set (the 8 GB rule) before a result; not compared with `origin/main`.
Quick tier: Data 1073/1073, Sim 5538/5538, ModHost.Native 757 passed 10 skipped (three `Passed!` lines). `--no-incremental`: sln and godot 0 warnings.

## Outcome: slice E2 leftovers (branch `2332e2b-leftovers`, not pushed)

**Joint mod.** `Part.isLaunchClamp()` (a `LaunchClamp` module), `Part.physicsMass` (set to the dry mass when the host makes a flight part, [H] not
refreshed as resources drain; the mod waits for the root's to be non-zero), `PartJoint.SetUnbreakable(bool, bool)` and `SetBreakingForces(float, float)`
(the break force and torque of the joint's physical joints; unbreakable keeps the old values and gives them back), `PhysicsGlobals.JointForce` ([H]
unlimited: not a `Physics.cfg` key), `GameEvents.onRoboticPartLockChanged` and `onPartJointSet` (nothing raises them), and, found by the census once
those were in, `IJointLockState.IsJointUnlocked()`, `CModuleStrut.jointRoot`/`jointTarget`/`strutJoint` and `ConfigurableJoint.slerpDrive`. Census:
`KerbalJointReinforcement.dll` methods failed 18/114 -> 4/114 (refs missing 14 -> 2 of 399); `KJRManager.Start` no longer throws. Left out on purpose,
as in E2: `GameEvents.onFloatingOriginShift` and `PartJoint.Joint`, which the community fixes also reference (its docking-port and robotics drift
patches would start running on the modtest set); they keep the ground-joint module and `KJRManager.UpdatePartJoint` uncompiled.

**What "reinforces" does here: nothing physical.** The mod's reinforcement is extra joints between parts of one vessel and stiffer, unbreakable part
joints. In our sim a vessel is one rigid body: a mod joint reaches the sim only as a link between two vessels (`NativeModuleProvider.SyncVesselLinks`,
plan 2310's KAS pattern skips a pair whose parts are on one vessel). So its `FixedUpdate` runs without throwing and has no effect on the flight;
`SetUnbreakable`/`SetBreakingForces` change a link's break force only for a part joint between two vessels (a KAS-style joint). No physics was added.

**Aerodynamics window.** Not a config nor a patch result (the cache's `FARAeroData` holds index 1, and the mod fills a default for every body anyway):
the mod's addon scan over every loaded assembly threw `Could not load type 'JetBrains.Annotations.PublicAPIAttribute' from assembly
'UnityEngine.CoreModule'` (the realism set's chute mod carries it), so the mod never read its settings and its body table stayed empty
(`LoadAeroDataFromConfig` reads index 1: `KeyNotFoundException`; the stress templates and difficulty presets were empty too). Fix: `PublicAPIAttribute`,
`CanBeNullAttribute` and `StringFormatMethodAttribute` in the core-module stand-in (the burst package references the last two). The pad flight: no
aerodynamics exception left, `FlightGUI.FixedUpdate`/`LateUpdate` not muted. Measured first and ruled out: two more space-centre frames before a direct
flight (no change; reverted).

**Smoke.** `ParticleSystem.SizeOverLifetimeModule` (`enabled`, `separateAxes`, `size`), `MinMaxCurve.mode`/`curve`/`curveMultiplier` and
`ParticleSystemCurveMode`. `SmokeScreen.dll` compiles 179 of 179 methods.

**Tests.** New `JointReinforcementStandInTests` (4, install-free). `RealSolarSystemFromDllTests` (private realism copy) 2/2, now also asserting the
flight window and the size reader are not muted and no body-table or `KJRManager` exception. Private modtest copy: `FarChuteAndLaunchTests` 9/9,
`FarFlightTests` 13/13, `FarFlightWindowTests` 1/1, `FarReentryTests` 9/9, `FarStandInTests` 6/6, `FerramAerospaceFromDllTests` 12/12,
`SmokeScreenEffectsTests` 2/2. `KasFromDllTests` passes the 8 GB rule on neither side: the branch was stopped at 8.7 GB with 23 passed 0 failed, the base
(b34ba715) at 9.0 GB with 19 passed 0 failed. Quick tier: Data 1073/1073, Sim 5538/5538, ModHost.Native 762 passed 9 skipped. `--no-incremental`: sln
and godot 0 warnings.

## Next slices (diagnosis 2026-12-14 on `origin/main` d9f88cf4, branch `2332-next-slices`, plan only)

Measured on a private realism copy (`PERIAPSIS_RSS_CORPUS` = `PERIAPSIS_KSP_INSTALL` = the copy, `PERIAPSIS_MODHOST_NATIVE=1`).

**Corrections to the leftovers named in the brief.** The fuel mod's ullage and tank `FixedUpdate` and the solver's `DeferredEngineExhaustDamage` are no
longer muted: slice E3 (8f22ea71, 4631174d) is on `main`, and `ExternalEngineStateTests` (which asserts all three unmuted) passes 3 of 3 on the copy. The
joint mod's `UpdatePartJoint`/ground joint stay uncompiled on purpose (E2 leftovers), and the joint mod has no physical effect in a sim whose vessel is one
rigid body, so a player cannot see it.

**The patch oracle's 192 unequal parts (`RssPatchOracleTests`, 448 of 640 equal), by cause.**
- **Intended, not a defect:** `MODULE:ModuleLiftingSurface` 59, `maximum_drag` 57, `minimum_drag` 52, `angularDrag` 52, `MODULE:ModuleCargoBay` 17,
  `MODULE:ModuleControlSurface` 15, `MODULE:ModuleParachute` 5, `sound_parachute_*` 5. [C, code + trace] These are the plan 1729 guard
  (`data/Mods/ModelPatchGuard.cs`, `PatchApplier.GuardOf`): FAR's `@PART[x]:NEEDS[FerramAerospaceResearch|NEAR]:FOR[FerramAerospaceResearch]` blocks
  delete the stock aero modules and zero the drag keys, and the guard holds those statements back because our aerodynamics flies the craft from them. A
  fixture of the same block without a plugin folder applies the delete and the zero (checked by a scratch test, not committed).
- **`MM_PATCH_LOOP` 68 (83 of 734 patched parts still hold the node): a defect, slice M below.**
- Small, left open: `EFFECTS` 11 (RealPlume, at least partly the same loop), `ModuleCommand` 7 (the `RESOURCE` display keys `varyTime`/`useSI`/... of a
  later patch), `ProceduralChute` 3 (`SIZE` `bottomNode*`), `__kop_star_count` 5 (a planet-pack helper key left on solar panels), `node_stack_*` 2,
  `manufacturer` 2, `ModuleEngineConfigs` 2, `ModuleFuelTanks` 1, `tags` 1.

### What a player of the set still notices, first noticed first

1. **Assembly building: every overhaul engine shows no thrust, so the stage readout's delta-v and thrust-to-weight are 0** [P, code read; slice K's test
   measures it]. `EngineModes.ListModesFor` takes a DLL engine (`ModuleEnginesRF`) only from `ExternalModules.EngineStateOf(partId, …)`, and
   `NativeModuleProvider.EngineState` looks only in the flight parts (`_parts`); an editor entry has none, so the engine is dropped while
   `PartStagingEligibility.IsEngine` (name rule) still counts the part as an engine.
2. **Launch: every overhaul solid booster follows the throttle, can be shut down, and counts as an engine that lights by itself** [C, code + cache].
   The cache's `ModuleEnginesRF` of `solidBooster_v2` has `throttleLocked = True`, `allowShutdown = False`; `EngineModes.DllEngineSpec` builds the
   `StockEngineSpec` without them, and `StampEngineSpool`, the locked-engine scan and `DebrisBurn` parse the config only (`TryParseStockEngine`), which
   finds no stock engine on the part. At throttle 0 a staged booster gives no thrust (`ExternalEngineStateTests` passes only because it sets throttle 1).
3. **Flight: the three reaction wheels of the set have 1e12 kN·m of torque** [C, oracle + count] (`sasModule`, `advSasModule`, `asasmodule1-2`; the cache
   has 10.6 for `asasmodule1-2`), and multi-plume engines get only their first plume processed: `MM_PATCH_LOOP` is not implemented (slice M).
4. **Engines as gameplay:** limited ignitions and ullage. `IgnitionsLeft` is always null and no test shows the fuel mod's own ignition count or an ullage
   failure reaching the sim through `FlameOut` [H]. Minimum thrust (`ExternalEngineState.MinThrustKn`) is carried and unused (the sim has no minimum
   thrust; this set's corpus has no throttleable liquid rocket with a non-zero minimum among the 640 cache parts, so it is not measured).
5. **Aerodynamics:** by decision our stock-module model flies the craft (plan 1729 guard); FAR runs from its DLL (window, settings) but its forces are not
   the sim's. Wings and fins fly on the stock lift numbers the overhaul leaves.
6. **Heating:** the heating and flight-integrator mods bind whole (E3) but nothing writes the `FlightIntegrator` fields; re-entry heat is the sim's own
   model with the overhaul's temperatures and (since slice I) its ablator amounts.
7. **Map and sites:** the set's `LaunchSites.cfg` sites are not read; the stock extra sites (KSC2, island airfield, mobile pads) sit at their stock places on
   Earth. Start menu 26 s, new game to hub 39 s (finding 5, not re-measured).
8. Data-layer launch readout (`CraftMassEstimate.EstimateWetMass`) reads instance `RESOURCE` nodes only (a DLL tank weighs 0 there; the editor's stage
   analysis uses `EditorPartResources` and is right); `PlaneType` and `Contracts` read stock engines only.

### Slice K — the editor reads a DLL engine's numbers (stage delta-v and thrust-to-weight)

**Cause.** As item 1: no provider answer for a part that is not a flight part.

**Change.**
- `sim/World/ExternalModules.cs`: on `IExternalModuleProvider` add
  `ExternalEngineState? EditorEngineState(PartDefinition definition, int moduleIndex) => null;` (default member, beside `EngineState`), and a static
  `ExternalModules.EditorEngineStateOf(PartDefinition definition, int moduleIndex)` that returns `Provider?.EditorEngineState(...)`, cached per definition
  and module index in a `ConditionalWeakTable<PartDefinition, Dictionary<int, ExternalEngineState?>>` cleared when `Provider` is set (the engine's numbers
  of the default configuration do not change during a session).
- `modhost/Runtime/NativeModuleProvider.Engines.cs`: implement `EditorEngineState` with `WithEditorPart(definition, null, host => …)`: pick the module whose
  config index equals `moduleIndex` exactly as `EngineState` does (same DLL-assembly test), and return `EngineStateOf(engine)` after the host's modules have
  started (the throwaway part's `use` callback runs after `UpdateModules`). [H] the engine-config module has set `maxThrust` by then; if the install test
  reads 0, do not call module methods by hand from the provider: stop and report it (the fix is then in how `WithEditorPart` starts modules).
- `sim/Craft/EngineModes.cs` `ListModesFor`: when `ExternalModules.EngineStateOf(partInstanceId, moduleIndex)` is null, use
  `ExternalModules.EditorEngineStateOf(definition, moduleIndex)`; build with `DllEngineSpec` as now. (A flight part before its first provider step then gets
  the editor numbers instead of none: same engine, so the spawn-time thruster is right sooner.)
- No change to `EditorStageAnalysis` (it already reaches `ListModesFor` through `ActiveEngines.BuildThruster`).

**Tests.**
- Quick (`tests/Periapsis.Sim.Tests/ExternalEngineTests.cs`, extend its fake `RfEngine` provider with `EditorEngineState` returning the same 533.3418 kN
  state and `EngineState` returning null for an editor id): `EditorStageAnalysis.Analyse` of a one-stage draft (the fake engine part + a 2 t SolidFuel tank)
  gives delta-v > 0 and thrust-to-weight equal to 533,341.8 N / (m·g0) within 1 %; with a provider whose `EditorEngineState` is null, delta-v is 0 (the
  negative control: today's behaviour).
- Install (`modhost/Tests/ExternalEngineStateTests.cs`, `[ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]`, Tier Install): the provider's
  `EditorEngineState(solidBooster_v2, its ModuleEnginesRF index)` reports 533.34 kN within 0.1 % and the atmosphere curve keys 294.4/200; then
  `EditorStageAnalysis.Analyse` of a draft `probeCoreHex.v2` on `solidBooster_v2` (stage 0) gives a stage delta-v within 5 % of
  `Isp_vac · g0 · ln(m0/m1)` with the HTPB mass from `EditorPartResources` (print the numbers).
- Quick tier and `ExternalEngineStateTests`, `RealFuelsFromDllTests` on the realism copy; on a private modtest copy `B9JetEngineTests`,
  `TweakScaleSrbThrustTests`, `EngineProbeTests` (they reach `ListModesFor`).

**Outcome: slice K (done).** The editor reads the DLL engine's numbers from a throwaway editor part, and the stage readout now has a delta-v and a
thrust-to-weight for the overhaul booster. The install test read the numbers, so no STOP and no hand-called module method.
- Code: `ExternalModules.EditorEngineStateOf` (cached per definition and module index, cache replaced in the `Provider` setter),
  `IExternalModuleProvider.EditorEngineState` (default null), `NativeModuleProvider.EditorEngineState` (via `WithEditorPart`), and the fallback in
  `EngineModes.ListModesFor` (flight state first, then the editor's).
- Install (`ExternalEngineStateTests.The_editor_reads_the_overhaul_booster_engine_for_its_stage_delta_v`, RSS copy): maxThrust 533.34 kN (within 0.1 %),
  Isp keys 294.4 (vacuum) and 200 (sea level), within 0.1 %. Draft probe core on `solidBooster_v2`, stage 0: HTPB 22,700 kg, dry 827 kg; stage delta-v
  9666.5 m/s against 9666.5 m/s expected (`Isp_vac · g0 · ln(m0/m1)`, within 5 %); thrust-to-weight 1.570 against 1.570 (within 1 %).
- Plan deviations, both measured: (1) the thrust-to-weight is at 1 atm, and a fixed mass flow gives the rated thrust times Isp(sea)/Isp(vacuum), so the
  expected value is 533,341.8 N × 200/294.4 over (m·g), not the rated thrust over (m·g) the plan wrote; the sim's readout is the right one (the same
  rule the install test of E3 asserts at the pad). (2) The probe core's part name is `probeCoreHex_v2` (underscore), not `probeCoreHex.v2`.
- Quick (`ExternalEngineTests`, 8 of 8): the stage of a bare engine (no tank of its own) and a 2 t SolidFuel tank: TWR 19.30 against 19.30 (within 1 %,
  the readout's sea-level thrust over m0 = 2600 kg); delta-v above 0 and within 5 % of 260 s · g0 · ln(2600/600) = 3739 m/s. The negative control (no
  editor state, no flight state) gives delta-v 0 and TWR 0. The fixture's engine config must have no RESOURCE block of its own: the flight pad fixture has
  one, and the first draft of this test counted its 2 t as well (TWR 10.9 against 20.9).
- Not run: `B9JetEngineTests`, `TweakScaleSrbThrustTests`, `EngineProbeTests` (they need a private modtest copy, not set up in this run).
- Counts: `ExternalEngineStateTests` 4 of 4, `RealFuelsFromDllTests` 2 of 2 (RSS copy, native host on). Quick tier: Sim 5545 of 5545 (run alone:
  the solution-level run printed no Sim line), ModHost.Native 765 of 775 (10 skipped), Data 1087 of 1087. Build `--no-incremental`: 0 warnings, 0
  errors; `godot/Periapsis.Godot.csproj`: 0 warnings.

### Slice L — a DLL engine keeps its throttle lock and shutdown rule

**Cause.** As item 2.

**Change.**
- `sim/World/ExternalModules.cs` `ExternalEngineState`: add init-only `public bool ThrottleLocked { get; init; }` and
  `public bool AllowShutdown { get; init; } = true;` (properties, so no caller changes).
- `modhost/Runtime/NativeModuleProvider.Engines.cs` `EngineStateOf`: set them from `engine.throttleLocked` and `engine.allowShutdown` (stand-in fields,
  `modhost/Stubs/Assembly-CSharp/Engines.cs:104`/`:106`).
- `sim/Craft/EngineModes.cs` `DllEngineSpec`: pass `ThrottleLocked: state.ThrottleLocked, AllowShutdown: state.AllowShutdown` to the `StockEngineSpec`.
- `sim/Presentation/DemoFreePlaySession.cs`: in `StampEngineSpool` (the `TryParseStockEngine(def, IsSecondary(...), out var spec)` call, about line 10563)
  and in the locked-engine scan above it (about line 10513) use `DemoEngineModule.TryParseEngine(def, part.PartInstanceId, <same secondary flag or false>,
  out var spec)`; the same in `DemoFreePlaySession.DebrisBurn.cs` (about line 115) with the debris part's instance id. `ActiveEngines` line 375 already
  uses `TryParseEngine` and then sees the lock. `PartActions.EngineAllowsShutdown`/`EngineThrottleLocked` (`sim/Presentation/PartActions.cs:1673`) use
  `EngineSpecOf(partName)` with no instance: give `EngineSpecOf` the part instance id where the caller has one and use `TryParseEngine`; leave it as is
  where there is none.
- Cost: `TryParseEngine` for a definition with no supplied-engine candidate is the cached `ListModes` (no change for stock craft).

**Tests.**
- Quick (`ExternalEngineTests`, fake provider): a state with `ThrottleLocked = true` staged at throttle 0 gives `AppliedThrustNewtons` > 0 after 1 s (today 0);
  the same engine is not lit by a throttle-up without a stage press (the `ActiveEngines` auto-light set excludes it); with `AllowShutdown = false` the part
  actions offer no shutdown.
- Install (`ExternalEngineStateTests`, realism copy): a copy of the existing burn test with `Throttle = 0.0` at the stage press burns HTPB to 0 at a
  pad thrust within 10 % of 362 kN (the existing test's pad value), and `ExternalEngineState.ThrottleLocked` is true for `solidBooster_v2`.
- Quick tier; `ExternalEngineStateTests`, `RealFuelsFromDllTests` (realism); private modtest copy `TweakScaleSrbThrustTests`, `B9JetEngineTests`,
  `DeployableEnginesFromDllTests` if present (any DLL engine).

**Outcome: slice L (done; branch `2332l-throttle-lock` on slice K `ba9f0a02`, not pushed).** A DLL engine keeps its throttle lock and shutdown rule.
- Code: `ExternalEngineState` gets init properties `ThrottleLocked` and `AllowShutdown` (true by default); `NativeModuleProvider.EngineStateOf` reads
  the module's `throttleLocked` and `allowShutdown`; `EngineModes.DllEngineSpec` passes them to the `StockEngineSpec`; `DemoFreePlaySession`'s locked-engine
  scan and `StampEngineSpool` read the engine with `TryParseEngine` (instance id and the secondary flag), so a supplied locked engine spools to full.
  `DebrisBurn` already used `TryParseEngine`, so it is unchanged.
- Deviations, both measured: (1) the plan named only `EngineSpecOf`, but `PartActions.IsEnginePartByName` was stock-only, so a DLL engine was not an
  engine in the part window at all (no Shutdown, Thrust limit or Activate action, and the shutdown executor refused it as "not an engine"). The check is
  now instance-aware, as `DemoFreePlaySession.IsEnginePart` already is (plan 2332 G). Without it the "no shutdown" test passes vacuously (its control
  offers no action). (2) The quick fixture needed a command part (plan 727: a lone engine has partial control and refuses a stage press, the booster
  test's note) and `physicsConfig` (`DemoFreePlayRotationTests.MinimalPhysics()`): without it the flat physics path leaves the applied-thrust register at
  zero while the tank drains (400 units to 316 in the first second, rated thrust 533 kN, altitude 105 m), so `AppliedThrustNewtons`, `IsThrusting` and
  `BurningEnginePartIds` read zero for a burning engine. The new fixture is staged only, so the existing quick tests keep their path.
- Quick (`ExternalEngineTests`, 11 of 11, 3 new): a locked engine is not lit by the throttle; a stage press with the throttle at zero keeps it above
  400 kN after 1 s (533 kN rated, 240/260 of it at sea level); the unlocked control gives no thrust at zero throttle; with `AllowShutdown = false` no
  Shutdown action after lighting, and with it on the action is there.
- Install (realism copy, `ExternalEngineStateTests`, new `The_overhaul_booster_is_throttle_locked_and_burns_its_tank_with_the_throttle_at_zero`):
  `throttleLocked` True, `allowShutdown` False for `solidBooster_v2`. A stage press at throttle zero burns the tank: first applied thrust 364,185 N
  against 362,200 N expected (533.34 kN x 200/294.4 at sea level, +0.6 %), peak 501,228 N on the climb, HTPB 12,824.8 to 0 in 116.1 s.
- Counts: quick tier Data 1087 of 1087, Sim 5548 of 5548, ModHost.Native 765 of 775 (10 skipped, as slice K). Realism copy: `ExternalEngineStateTests`
  and `RealFuelsFromDllTests` 7 of 7. Modtest copy (one class at a time): `B9JetEngineTests` 1 of 1, `TweakScaleSrbThrustTests` 1 of 1,
  `EngineProbeTests` 11 of 11, `DeployableEnginesFromDllTests` 1 of 1. Sim install tier, modtest copy as the install: `SrbFlight411Tests`,
  `SrbStaging411Tests`, `TwrWithSolidBoosters1519Tests` 8 of 8. Build `--no-incremental`: solution 0 warnings, 0 errors; `godot/Periapsis.Godot.csproj`
  0 warnings, 0 errors.
- Cost, not measured: `StampEngineSpool` now calls `TryParseEngine` for every engine part each frame, and for a DLL engine that is `ListModesFor`, which
  is not cached (it parses the definition's modules). Stock craft are unchanged (`ListModes` is cached). A per-frame cost for a DLL engine part is open:
  a cache keyed by the definition and module index, like `EditorEngineStateOf`, is the fix if a harness run shows it.
- Fixed (L2): `ListModesFor` keeps a DLL part's modes per definition and instance until `ExternalModules.FlightStateGeneration` changes (a provider
  step, a new provider); a flight-state-free read is not kept. Provider engine-state lookups for 60 steps of a lit, locked engine: 480 before, 60 after
  (one per provider step; a live flag cannot be kept longer, as flameout and ignition change in a step). Test `A_supplied_engine_is_read_from_its_provider_once_not_every_frame_of_an_idle_craft`.

### Slice M — `MM_PATCH_LOOP` (reaction-wheel torques, multi-plume engines)

**Cause.** [C, oracle + count] No code reads `MM_PATCH_LOOP` (`grep` finds it in no `.cs`): an edit statement whose body holds it runs once and leaves the
node on the part. The overhaul's reaction-wheel solver (`RealismOverhaul/RO_ReactionWheels.cfg`, `@PART:HAS[@LOG_SOLVER:HAS[#currentPrecision[>-16]]]`)
then stops after one step (solution 16, torque 0.0001 × 10^16 = 1e12 kN·m) on all 3 wheels the set has; RealPlume's per-plume loops (91 files use the node)
process one `PLUME` of a part.

**Rule** [P, Module Manager's own behaviour, MIT, github.com/sarbian/ModuleManager, `PatchApplier` edit patch]: when an edit statement (`@TYPE[...]`, top
level) has a plain `MM_PATCH_LOOP` node in its body, after applying the body to a target it applies it again while the target still matches the statement's
name pattern and `:HAS`; when it stops, every `MM_PATCH_LOOP` node is removed from the target. The body's own `MM_PATCH_LOOP {}` item is an ordinary insert
each round (so the node is there during the loop, gone after).

**Change.** `data/Patch/Dialect/PatchApplier.cs`, `case DialectOp.Edit:` of the top-level statement (about line 558): if `n.Children` contains a
`DialectNode` that is a plain node (not an operator) named `MM_PATCH_LOOP`, loop per target
`do { ApplyBody(e.Node, n.Children); } while (++rounds < 10_000 && NameMatches(sel.Name, e.Node) && (sel.Has is null || HasMatches(e.Node, sel.Has)));`
then remove every child node named `MM_PATCH_LOOP` from `e.Node`. Count rounds in the report (`PatchReport`: a `LoopRounds` total and a `LoopCapped`
list for a loop that hit the cap). Not for `+`/`$` copies or `%` (Module Manager loops edit patches only). Document the rule in `docs/40` §10 beside
the other operators (one paragraph, with the source cited as plan 1388 did).

**Tests.**
- Quick (`tests/Periapsis.Data.Tests/PatchApply660Tests.cs`): a part `v = 0` and `@PART[a]:HAS[#v[<5]] { @v += 1  MM_PATCH_LOOP {} }` gives `v = 5`, no
  `MM_PATCH_LOOP` node left; a loop with no `:HAS` stops after one round (the name still matches: the cap would hit; assert the cap's report entry and
  that no exception escapes, so the rule's behaviour without a `:HAS` is pinned) — if Module Manager runs such a patch forever, the cap is our deviation:
  say so in the test's comment; the reaction-wheel solver text copied in small form (`LOG_SOLVER`, `!=` power, `#diff[<0]`) reaches `currentPrecision = -16`.
- Install (`RssPatchOracleTests`, realism copy): raise `EqualAtLeast` to the measured count (expect at least the 68 loop parts minus those that differ in
  something else as well; print it), and assert `asasmodule1-2`'s `PitchTorque` within 1 % of the cache's 10.6147415375939 and no part holding `MM_PATCH_LOOP`.
- Modtest copy (private): `PatchOracle669Tests` must stay 1185 of 1460 or rise (the modtest set has RealPlume-style loops only if a folder uses them;
  print the loop count).

## Outcome: slice M (branch `2332m-patch-loop` on `origin/main` 5cf34175, not pushed)

`MM_PATCH_LOOP` is applied as docs/40 §10 states: `PatchApplier.ApplyEdit` for a top-level edit whose body holds the plain node (the loop is per target, capped at
10,000 rounds, `PatchReport.LoopRounds` and `LoopCapped`). Path statements (`@PART[a]/MODULE[b]`) were not changed; the measured residue is 0, so nothing asked for it.

- Realism copy, parts holding `MM_PATCH_LOOP`: **83 of 734 before, 0 of 734 after**; 159 loop rounds, 0 capped; `asasmodule1-2` `PitchTorque` 10.6147415375937 (cache 10.6147415375939).
- `RssPatchOracleTests` (equal of 640): **448 before, 512 after** (stock 442 to 503 of 628, mod 6 to 9 of 12). `EqualAtLeast` is 512.
- `PatchOracle669Tests` on the modtest copy: 1185 of 1460 before and after. Its loop count was not captured (passing-test output is hidden at normal verbosity).
- Tests: `PatchApply660Tests` 33 passed, 1 skipped (34 total, three new: the `:HAS`-stopped loop, the no-`:HAS` cap, the reaction-wheel solver). New install test
  `RssPatchOracleTests.Patch_loops_leave_no_node_and_the_reaction_wheel_torque_matches_the_cache` passes. Install-backed `RssPatchOracleTests` and `PatchOracle669Tests`: 5 of 5.
- Data Install tier (`tests/Periapsis.Data.Tests`, `PERIAPSIS_MOD_CORPUS` and `PERIAPSIS_RSS_CORPUS` set): 250 of 250.
- Quick tier, whole solution: Data 1090 passed, ModHost.Native 765 passed (10 skipped), Sim 5543 passed; three `Passed!` lines, 0 failed.
- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors.
- Deviation, stated in the code and docs/40: a loop with no `:HAS` runs to the 10,000-round cap. The rule as written does not say what Module Manager does there.

## Outcome: slice N (branch `2332n-ignitions` on `origin/main` 5b684bab, committed, not pushed)

Done as written, with two deviations (both stated in the code):

- **Flameout rule not changed.** The plan's "a flameout the mod set stands" broke the overhaul's booster: the booster's module sets `flameout` in its first
  step (no status line, so it is not a `Flameout(msg)` call), and the mod never clears it, so `The_overhaul_booster_burns_its_own_tank...` and
  `..._throttle_locked_...` read 0 N (three install tests failed with the rule in). `SyncStarvedFlameout` keeps plan 1686's write (`flameout = starved` on each
  lit engine). The mod's own flameout is still overwritten each step: the "ullage lasts one step" part of the problem is open. Next: find why the booster's
  module flames out at step 0 (its propellant is probably not yet in its view), then the rule can stand.
- **Lighting is a change, not a toggle.** `SyncWantedIgnition` calls `SwitchEngine` only when what the sim asks changes, and only when the engine's state
  differs from it, so a shut-down engine is not re-activated by the host.

What landed:
- `ExternalEngineState.Status` (sim/World/ExternalModules.cs); `NativeModuleProvider.EngineStateOf` reads `IgnitionsLeft` from the module's public
  `ignitions` field (cached per type; null when none or below 0) and `Status` from the stand-in's `status`. `NativeModuleProvider.ModulesOf` (internal, for tests).
- `NativeModuleProvider.cs` step loop: `_wantLit` (cleared with the part in `NativePart.Dispose`).
- `DemoFreePlaySession.ExternalModules.cs`: `DropEnginesTheModsShutDown` after `provider.Step` (primary vessel, lit-by-sim parts only, non-multi-mode):
  a supplied module with `Ignited == false` leaves the activated set, the thruster is rebuilt, `Status` (when set and not "Nominal") is posted once as the
  message body. `SuppliedEngineIndicesOf` memoises each definition's supplied-engine module indices.

Numbers:
- Realism copy (`PERIAPSIS_RSS_CORPUS` on `C:\tmp\2332nn-rss`): `ExternalEngineStateTests` 7 of 7 (the two new: `The_fuel_mods_ignition_count_is_read_and_a_stage_press_spends_one`,
  `An_engine_with_no_ignitions_left_is_not_lit_by_the_stage_press_and_leaves_the_activated_set`), `RealFuelsFromDllTests` 2 of 2. Together 9 of 9.
  The TinyTim booster lit at throttle 1 gives its thrust a few steps after the press (spool); the test steps until it does, and the burn is 146.6 kN x 202/222.
- Modtest copy (`PERIAPSIS_MOD_CORPUS` on `C:\tmp\2332nn-mod`), one class at a time: `B9JetEngineTests` 1 of 1, `TweakScaleSrbThrustTests` 1 of 1,
  `EngineProbeTests` 11 of 11, `DeployableEnginesFromDllTests` 1 of 1, `UnityEngineForwardTests` 3 of 3 (the last matches "Engine"),
  `NuclearThermalEngineFromDllTests` 0 run, 5 skipped (needs a corpus with its mod; skipped on the realism copy too).
- Quick tier, whole solution: Data 1090 of 1090; Sim 5552 of 5552 (the three new `ExternalEngineTests`); ModHost.Native 764 passed, 10 skipped, 1 failed:
  `CameraRasterTests.A_world_snapshot_shared_by_several_pictures_draws_what_a_fresh_scan_draws` ("picture 14 differs"). The class alone is 15 of 15, so this is
  an order-dependent failure in the full run; not investigated here (no change in this slice touches the raster).
- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors. `godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Quick tests added: `ExternalEngineTests` 3 (`...shuts_down_leaves_the_activated_set_and_its_status_is_posted_once`,
  `...keeps_lit_stays_lit_while_the_sim_holds_it`, `...relights_from_the_part_window_as_a_new_ignition`). The budget test
  `A_supplied_engine_is_read_from_its_provider_once...` now allows two provider lookups per step (was one): the shut-down check is the second.
- Owner-test-list: items (a) to (c) of slice N added under `[Original + mods: realism set]` in `docs/plans/owner-test-list.md`.
- Not done: multi-mode DLL engines are left as before (`DropEnginesTheModsShutDown` skips them); the part-window readout of ignitions left.

### Slice N2 — why the booster flames out at its first step, and the flameout rule that lets an ullage flameout stand (diagnosis 2026-12-14, `origin/main` e359a2d8)

Measured with throwaway probes on a private realism copy (`PERIAPSIS_MODHOST_NATIVE=1`), the probes deleted; the mods' IL read through reflection
(the engine-solver mod's `ModuleEnginesSolver`, the fuel mod's `ModuleEnginesRF`), no stand-in source of the original read.

**Cause** [C, probe + the mods' IL].
1. **The flameout at step 0 is the mods' own rule, not a missing input.** In the solver's `FixedUpdate` the order is `UpdateThrottle` →
   `UpdateFlightCondition` → `UpdateSolver` → `CalculateEngineParams`. The fuel mod's `UpdateThrottle` sets `currentThrottle = 0` while its private
   `ignited` is false, and `ignited` becomes true only later in the same tick (`UpdateSolver` → `IgnitionUpdate`). So on the ignition tick the engine
   solver runs at throttle 0 and is not running, and the solver's `CalculateEngineParams` then calls `Flameout(engineSolver.GetStatus(), false, true)`
   when `EngineIgnited && (currentThrottle > 0 || throttleLocked)`. A solid motor is `throttleLocked`, so it always takes this flameout; a liquid engine
   (not locked, throttle 0) does not. The status text is the solver's own, `Nominal`, which is why slice N saw "no status line". Ullage plays no part
   (`ullage = False` on the booster; `PressureOK` true, ullage probability 1).
2. **Nothing in the mods clears it while the engine burns.** `UnFlameout` is called only in the solver's not-running branch (`lastPropellantFraction <= 0`
   and propellant available and auto-restart), with the infinite-propellant cheat, and in the fuel mod's `IgnitionUpdate` when the engine is off or not
   throttled up. `ModuleEnginesRF.Activate` and `ModuleEnginesSolver.Activate` clear it only at activation (before the tick). From step 1 the solver
   runs (`combusting = True`, solver thrust 92 kN, Isp 200) with `flameout` still true. In these mods `flameout` does not stop thrust: thrust is
   `finalThrust`, written in the running branch whatever `flameout` says [P: the same order runs in the original with these DLLs, so the flag stays set
   there too; owner check below].
3. **`finalThrust` is always 0 in our layer**, so `finalThrust` could not be used as the "is it burning" signal: the solver writes
   `finalThrust = thrust × 0.001 × vessel.VesselValues.EnginePower.value`, and the stand-in's `EnginePower` is 0
   (`modhost/Stubs/Assembly-CSharp/ThermalAndVesselValues.cs:42`). With it set to 1 the booster's module reports `finalThrust` 91.8 kN from step 1.
   The original's vessel values are multipliers whose neutral value is 1 [P: the solver itself treats a `FuelUsage` of 0 as 1].
4. **Side finding, not the flameout cause:** the stand-in `ModuleEngines.RequestPropellant(double)` returns the request
   (`RealismEngineMembers.cs:153`), but the solver stores its result as `lastPropellantFraction` and shows ×100 as `propellantReqMet`: the booster read
   0.0023 (the tonnes asked for in one 0.05 s tick), not 1. With it returning 1.0 the readout is 100 and nothing else changed in the probe (the booster
   does not multiply thrust by the fraction). Fix it in the same slice, because the solver's auto-cutoff and auto-restart branches compare that fraction
   to 0.

**Rule** (what the sim reads as the mod's flameout): an engine is flamed out when its module's `flameout` is set **and** its `finalThrust` is 0 or less.
The booster's flag with 91.8 kN of `finalThrust` is not a flameout. An ullage failure (the fuel mod sets `ignited = false`, `reignitable = false`,
`ullageOK = false` and calls `Flameout("Vapor in feed line")`) gives throttle 0 and `finalThrust` 0 from the next tick, and stays there.

**Proof** (probe, with the three changes below applied, on the private copy):
- `ExternalEngineStateTests` 7 of 7. The booster burns its whole tank: rated 533.3 kN, applied 364,185 N at the pad, peak 501,228 N, 116.0 s burning
  of 116.1 s, HTPB 12,824.8 → 0. Throttle-locked at throttle 0 too. TinyTim: lit after 1 step, 133.5 kN applied. Refused ignition: 0 N, out of the
  activated set.
- Liquid engine (`liquidEngine3_v2` under a stock `fuelTank` with `RESOURCE` nodes Kerosene 400 and LqdOxygen 600 in the craft file, probe core on top): lit by the
  stage press, 22,488 N applied. After the ullage-failure state was forced by reflection (the four writes above): `FlameOut` true and 0 N applied from the
  next step, for every step measured (13 steps). After that the engine broke off at step 14 because of the probe craft's guessed part positions, which is
  not the rule.

**Change** (three files, no sim change).
- `modhost/Stubs/Assembly-CSharp/ThermalAndVesselValues.cs`: `EnginePower`, `FuelUsage` and `HeatProduction` are constructed with `1f` (were `0f`).
  Change the three summaries to "a multiplier, neutral 1 [P]". (`HeatProduction` multiplies the solver's heat flux; the fuel mod sets `heatProduction`
  to 0 itself, so no heat change for these engines.)
- `modhost/Stubs/Assembly-CSharp/RealismEngineMembers.cs:153`: `RequestPropellant(double request) => 1.0;`. The fraction met is always full here,
  because the sim does the draw and a starved engine is flamed out by the host. Update the summary to match.
- `modhost/Runtime/NativeModuleProvider.Engines.cs:72` (`EngineStateOf`): pass `engine.flameout && engine.finalThrust <= 0f` as the `FlameOut`
  argument (was `engine.flameout`). Comment: the solver mods leave `flameout` set on a throttle-locked engine from its ignition tick while it burns
  (slice N2); their thrust is `finalThrust`.
- `modhost/Runtime/NativeModuleProvider.cs`: replace `SyncStarvedFlameout` with the starved-set rule of slice N:
  `private readonly HashSet<ModuleEngines> _hostStarved = new();`. If `starved` and `engine.EngineIgnited`, set `flameout = true` and add the engine.
  Else if the engine is not starved and `_hostStarved.Remove(engine)` is true, set `flameout = false`. Otherwise leave `flameout` alone. It becomes an
  instance method (the set is per provider). Remove the engine from `_hostStarved` wherever `_wantLit` drops it (`NativePart.Dispose`). Rewrite its summary
  and the step-loop comment at 2708-2709 to say that a mod's own flameout now stands.
- Risks to name in the Outcome. An autopilot that reads the stand-in's raw `flameout` (MechJeb autostage) now sees a burning solid booster as flamed
  out for its whole burn, as [P] it would in the original. The stand-in `TimeWarping()` (`CurrentRate > 1`) makes the solver skip its tick under
  physics warp (`finalThrust` 0), so a locked booster's flag would read as a flameout then. Check `-harness launch` or a test at physics warp 2x. If
  the thrust drops, make `TimeWarping()` true only above the physics-warp range (`TimeWarp.CurrentRate > 4f` [H: the original's physics warp
  tops at 4x]) in the same slice.

**Tests** (`modhost/Tests/ExternalEngineStateTests.cs`, realism set, `[ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]`).
- The existing seven pass unchanged; they are the booster proof.
- New `A_liquid_engine_the_fuel_mod_flames_out_for_ullage_stays_out_and_gives_no_thrust`. Craft: `probeCoreHex.v2_100` at `0,1.5,0` linked to
  `fuelTank_1` at `0,0.6,0`, which carries `RESOURCE { name = Kerosene amount = 400 maxAmount = 400 }` and `RESOURCE { name = LqdOxygen amount = 600
  maxAmount = 600 }` and links `liquidEngine3.v2_2` at `0,-0.4,0` with `istg = 0`. Take the `attN` lines as in `BurnCraft`, and check the positions
  against the parts' attach nodes so nothing breaks off on the pad. Steps: 5 idle steps, then a stage press at throttle 1. Step until
  `AppliedThrustNewtons > 0` (60 steps at most), then 10 more, and assert thrust above 0. Force the ullage failure on the engine's `ModuleEnginesRF`
  (`provider.ModulesOf(id)`): by reflection `ignited = false`, `reignitable = false`, `ullageOK = false`, then
  `((ModuleEngines)m).Flameout("Vapor in feed line", false, true)`. Step 10 times; after each step assert `AppliedThrustNewtons < 1`,
  `EngineState(...).FlameOut` true and `Status == "Vapor in feed line"`. Negative control: on today's code it fails at the first step, because the host's
  `flameout = starved` clears the flag and `FlameOut` reads false.
- New quick check of the booster's flag (same file): after the TinyTim press, once thrust is above 0, the module's raw `flameout` is true and
  `EngineState.FlameOut` is false. That pins the rule's reason.
- Run: on the private realism copy `ExternalEngineStateTests`, `RealFuelsFromDllTests`. On a private modtest copy run `B9JetEngineTests`,
  `TweakScaleSrbThrustTests`, `EngineProbeTests`, `DeployableEnginesFromDllTests`, `UnityEngineForwardTests`, `FlightComputerModsTests` (MechJeb
  autostage reads `flameout`), then the quick tier.
- `docs/plans/owner-test-list.md`, `[Original + mods: realism set]`: in the original, does a burning solid motor's part window show a flameout, and
  does MechJeb's autostage drop a solid stage that is still burning?

#### Amendment N2a (2026-12-14): the sim must re-read a reported flameout

**Correction.** The written N2 change does not reach 0 N. The Haiku implementation in `C:\tmp\w2332n2` measured `FlameOut` true and the right status,
but the engine kept 22,488 N of applied thrust. The earlier probe's 0 N did not come from the rule. The sim reads `FlameOut` only in
`EngineModes.DllEngineSpec` (`sim/Craft/EngineModes.cs:225`, thrust 0 while flamed out), and that spec is built only when the thruster is rebuilt
(`RecomputeThrusterFromActivated`). Nothing rebuilds it when the mod's flameout changes, because `DropEnginesTheModsShutDown` drops an engine only on
`Ignited == false`, and an ullage failure leaves `EngineIgnited` true. In the probe, the craft's guessed part positions most likely made something else
rebuild the thruster: the engine broke off a few steps later. That is a probe artefact; the measurement is not evidence for the rule.

**Original's behaviour** (the fuel mod's IL, read for N2): after an ullage failure the engine stays activated (`EngineIgnited` true), gives no thrust
(its `ignited` is false, so the throttle is 0 and `finalThrust` is 0), and posts its message. Throttling to zero runs the "off" branch of
`IgnitionUpdate`, which sets `reignitable = true` and `UnFlameout`; the next throttle-up is a new ignition attempt that spends an ignition. So the sim must
**not** drop the engine from the activated set. It must give no thrust while the reported `FlameOut` is true, as a stock flameout does, and give thrust
again when it clears.

**Change** (in addition to N2; one file):
- `sim/Presentation/DemoFreePlaySession.ExternalModules.cs`:
  - Add a field beside `DropEnginesTheModsShutDown`: `private readonly HashSet<string> _modFlamedOut = new(StringComparer.Ordinal);`.
  - In the per-part loop of `DropEnginesTheModsShutDown`, also note `flamedOut` (any supplied module's state with `FlameOut: true`). After the module
    loop, `if (flamedOut ? _modFlamedOut.Add(partId) : _modFlamedOut.Remove(partId)) flameChanged = true;`.
  - When nothing was dropped, return only after `if (flameChanged) RecomputeThrusterFromActivated();`. When something was dropped, the existing rebuild
    covers it.
  - The rebuild re-reads the specs, because `MarkFlightStateChanged()` already ran after `provider.Step`. With no change the step allocates nothing and
    does not rebuild.
  - Update the method's summary: "a reported flameout gives no thrust until it clears; the part stays activated".
  - Clear the set where the session's flight is reset, if there is such a place; stale ids are harmless (they are only compared with lit parts).

**Test change**: in `A_liquid_engine_the_fuel_mod_flames_out_for_ullage_stays_out_and_gives_no_thrust`, assert `AppliedThrustNewtons < 1` from step 2
after the forced writes (`if (i >= 1)`). Step 1 still applies the previous thrust, because the provider steps after the sim's thrust for that tick.
Keep the `FlameOut` and status asserts on every step.

**Measured** with N2 (the Haiku diff of `C:\tmp\w2332n2`) plus this change, on a private realism copy:
- Ullage test: step 1 22,488.3 N, steps 2 to 10 0.0 N, `FlameOut` true, status `Vapor in feed line`, still `Ignited` (activated). Passes.
- `ExternalEngineStateTests` 10 of 10 with the step-2 assert. The booster burns at the pad (364,185 N, also at physics warp 2). The raw-flag test reads
  `flameout` true, `finalThrust` 93 kN, `FlameOut` false.
- Still to run by the implementer: the quick tier, the modtest-copy runs listed in N2, and a relight check. Throttle to 0 for one step, then back to 1:
  the mod's `IgnitionUpdate` re-ignites; with `ignitions` 0 it refuses and the N drop path takes the part out. Add that as an assertion if cheap.

## Outcome: slice N2 (branch `2332n2-flameout`, committed, not pushed; rebased onto `origin/main` bf3483cb)

Done as written in N2 plus Amendment N2a (the sim rebuilds the thruster when a lit engine's reported flameout starts or clears).

- Ullage test `A_liquid_engine_the_fuel_mod_flames_out_for_ullage_stays_out_and_gives_no_thrust`: step 1 applied 22,488 N (the previous thrust), steps 2 to 10
  below 1 N, `FlameOut` true and status `Vapor in feed line` on every step. Passes.
- Booster raw-flag test `The_overhaul_booster_keeps_its_raw_flameout_flag_...`: on its first burning step `finalThrust` reads 0 (the solver writes it a tick
  later), so the test samples from 10 steps after first thrust: `flameout` true, `finalThrust` 91 to 93 N, `FlameOut` false, applied 364 kN.
- Physics-warp test `The_overhaul_booster_burns_at_physics_warp_two_...`: passes (no flameout, thrust above 0.9 of the sea-level value over 200 steps).
- Install tests, one class at a time, on private copies (`PERIAPSIS_MODHOST_NATIVE=1`, realism copy for the RSS classes, modtest copy for the rest):
  `ExternalEngineStateTests` 10 of 10 (the seven existing and the three new); `RealFuelsFromDllTests` 2 of 2; `FlightComputerModsTests` 4 of 4;
  `B9JetEngineTests` 1 of 1; `TweakScaleSrbThrustTests` 1 of 1; `EngineProbeTests` 11 of 11; `DeployableEnginesFromDllTests` 1 of 1.
- Quick tier, whole solution (`Tier!=Install&Tier!=Slow`): three result lines, 0 failed: Data 1090 of 1090; ModHost.Native 765 passed, 10 skipped;
  Sim 5557 of 5557.
- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors. `godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Not measured here: the stock booster's `UnFlameout` path on a real relight (throttle to 0 then up, in Amendment N2a's last bullet). Left for the implementer's relight check
  with the owner-test-list item (slice N2, `[Original + mods: realism set]`).

## Next slices, second batch (diagnosis 2026-12-14 on `origin/main` 416ec762, branch `2332-next-slices-2`, plan only)

Items 4 and 7 of the ranked list. Read on the code and the shared realism copy's files (read only); no test was run for this diagnosis.

### Slice N — the fuel mod's ignition count and its flameouts reach the sim

**Cause** [C, code read].
1. `NativeModuleProvider.EngineStateOf` (`modhost/Runtime/NativeModuleProvider.Engines.cs:63`) passes `null` for `IgnitionsLeft`. The count is the fuel mod's
   own field (`ignitions` on its `ModuleEnginesRF`, set from the engine config's `CONFIG` when the config module starts; the cache has 225 `ignitions`
   keys, e.g. `TinyTim` 1, `liquidEngine3_v2` 1, `RO-RD-0124` 2, `nuclearEngine` 60), not a stand-in member, so nothing reads it.
2. The host's ignition sync overrules the mod every step (`modhost/Runtime/NativeModuleProvider.cs:2703-2710`): it calls `SwitchEngine` whenever the
   module's `EngineIgnited` differs from the sim's lit state, so an engine the mod switched off (no ignitions left, a failed ignition) is `Activate()`d
   again on the next step, and the stand-in's `Activate` (`modhost/Stubs/Assembly-CSharp/Engines.cs:213`) clears `flameout`; and it writes
   `e.flameout = starved` on every lit engine, wiping a flameout the mod set (ullage, "vapour in feed line") before the next tick.
3. The sim never reads `ExternalEngineState.Ignited` (no reader in `sim/`): its lit state is the vessel's `ActivatedPartIds` alone. `DllEngineSpec`
   zeroes thrust only on `FlameOut` (`sim/Craft/EngineModes.cs:225`), which item 2 clears.

**What the player sees today.** Every overhaul engine has unlimited ignitions; a relight after a throttle-to-zero always works; an ullage failure, if the
mod raises it, lasts at most one step and the engine keeps burning. **After the slice:** the original's rule (the mod decides): an engine whose ignition the
mod refuses or that the mod flames out stops giving thrust and goes dark (out of the activated set, so the stage readout and the part window show it off,
and a relight from the part window is a new ignition attempt that the mod counts); a starved engine still flames out as now (plan 1686).

**Change.**
- `modhost/Runtime/NativeModuleProvider.Engines.cs` `EngineStateOf`: `IgnitionsLeft` = the module's public instance field `ignitions` (an `int`) read by
  reflection, `FieldInfo` cached per module type in a static `ConcurrentDictionary<Type, FieldInfo?>`; null when the type has no such field or the value
  is below 0 (the fuel mod's "unlimited" [P]). Add an init property `Status` (`string?`) to `ExternalEngineState` (`sim/World/ExternalModules.cs:1358`,
  beside `ThrottleLocked`) and set it from the stand-in's `status` field (`RealismEngineMembers.cs`, what `Flameout(message, …)` writes).
- `modhost/Runtime/NativeModuleProvider.cs` step loop (2703-2710): keep a `Dictionary<ModuleEngines, bool> _wantLit` (what the sim asked for last step,
  per module, cleared with the part). Call `SwitchEngine(engine)` only when the wanted state (`lit && (multi is null || multi.PeriapsisRunning == engine)`)
  differs from `_wantLit[engine]` (first sight: differs from `engine.EngineIgnited`), then store it. So the host lights on the sim's off-to-on change and
  shuts on on-to-off, and the mod's own ignition result stands in between. Flameout: keep a `HashSet<ModuleEngines> _hostStarved`; when `starved` set
  `flameout = true` and add; when not starved and the engine is in the set, set `flameout = false` and remove; otherwise leave `flameout` alone.
- `sim/Presentation/DemoFreePlaySession.ExternalModules.cs`, right after `provider.Step(...)`/`MarkFlightStateChanged()` (line 941): new private
  `DropEnginesTheModsShutDown()`: for each part id in the primary vessel's `ActivatedPartIds` that was also in the `IgnitedParts` the step was given (not
  a held engine) and whose definition is not multi-mode (`EngineModes.TryReadMultiMode` false; multi-mode DLL engines are left as now and named in the
  Outcome), walk the definition's `MODULE` nodes as `EngineModes.ListModesFor` does (same module index count, same `EngineModuleNames.FamilyPrefix` and
  not `IsStock` test) and read `ExternalModules.EngineStateOf(partId, moduleIndex)`; if any read state has `Ignited == false`, remove the part from the
  activated set (`World.SetActivatedPartIds` + `RecomputeThrusterFromActivated()`, as `PartActions.ShutdownEngine` does, but without its
  `allowShutdown` check: the mod shut it, not the player) and post `state.Status` (if not empty) with `PostMessage` once per shut-down. Read the set
  once per step into a local; no allocation when no part is lit.
- Not in this slice: a part-window readout of the ignitions left (the original shows the mod's own field); ground-support ignition for `ignitions = 0`
  engines (54 cache configs; the mod's rule for 0 is [H] here: launch clamps); both go on `docs/plans/owner-test-list.md` (below).

**Tests.**
- Quick (`tests/Periapsis.Sim.Tests/ExternalEngineTests.cs`, fake `RfEngine` provider: make `Ignited` and a `Status` settable as `FlameOut` is,
  reuse the staged fixture of slice L with `physicsConfig` and the command part): stage, step 1 s (thrust above 0); set `Ignited = false`,
  `Status = "No ignitions"`; after one step the part is not in the primary `ActivatedPartIds`, `AppliedThrustNewtons` is 0 and the message list holds
  "No ignitions" once (two more steps: still once). Control: `Ignited = true` throughout keeps it lit. Relight: `ActionActivatePart` puts it back in
  the activated set.
- Install (`modhost/Tests/ExternalEngineStateTests.cs`, `[ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]`): a craft like `BurnCraft`
  with `TinyTim` under the probe core (its NGNC is in its own `ModuleFuelTanks`). After one idle step `provider.EngineState(TinyTim id, its
  ModuleEnginesRF index).IgnitionsLeft` is 1; stage press at throttle 1, two steps: `IgnitionsLeft` 0, `Ignited` true, thrust above 0 (within 10 % of
  146.6 kN × Isp(sea)/Isp(vac) = 146.6 × 202/222 at the pad); it burns its NGNC to 0. Second test: before the press set that module's `ignitions` to 0 (by
  reflection; if no test accessor reaches a flight part's modules, add `internal IReadOnlyList<PartModule> ModulesOf(string partId)` to the provider; the
  test project already sees internals if `InternalsVisibleTo` is there, else add it): after the press and 3 steps no thrust, the part is not in the
  activated set, and the status text (print it) is what the mod wrote. Negative control for the host change: on today's code this second test fails.
- Run: the quick tier; on the private realism copy `ExternalEngineStateTests`, `RealFuelsFromDllTests`; on a private modtest copy `B9JetEngineTests`,
  `TweakScaleSrbThrustTests`, `EngineProbeTests`, `DeployableEnginesFromDllTests` (the sync change touches every DLL engine: a Firespitter or B9 engine
  must still light on the stage press and stay lit).
- `docs/plans/owner-test-list.md`, `[Original + mods: realism set]`: (a) a liquid upper stage with 1 ignition, throttle to 0 in flight and back up: the
  original refuses the relight; (b) an ullage engine lit in free fall without settling: how often it fails; (c) an `ignitions = 0` first-stage engine on
  the pad with and without launch clamps.

### Slice O — the stock extra sites on the realism home body

**Correction to item 7** [C, measured on the copy's files]. The set's `RealSolarSystem/LaunchSites.cfg` is a `KSCSWITCHER` node, read only by the
switcher plugin, and **this set ships no such plugin**: no DLL under the copy's `GameData` holds the string `KSCSWITCHER` (ASCII or UTF-16 search of every
`.dll`), and `RealSolarSystem.dll` names none of `KSCSwitcher`, `LaunchSite`, `DefaultSite`. In the original with this install the node is inert and the space
centre stays where Kopernicus's `SpaceCenter` puts it (the Cape, slice H, `RssLaunchSiteTests`). Not reading it is the original's behaviour; nothing to do.

**Cause of the other half** [C, code + files]. The set's Earth template removes placed objects:
`RealSolarSystem/RSSKopernicus/Earth/Earth.cfg:14` `removePQSMods = PQSCity[IslandAirfield], PQSCity[Monolith00..03], PQSCity[Pyramids],
PQSCity[Randolith], PQSCity[UFO], PQSCity2, …` (and `RSSKopernicusSettings.cfg:16` `removeLaunchSites` names Desert/Woomerang/Island_Airfield, whose
objects are those same removed mods [P]). We read `removePQSMods` only for the height map (`modhost/Bodies/KopernicusSurfaces.cs:184`
`RemovesStockHeightMap`); the surface-object records (`SurfaceObjectCatalogue.ReadInstall`, the install's `sharedassets9.assets`) are used unfiltered by
the flattens (`FlightSessionBootstrap.cs:151`), the anomalies (`FlightSessionBootstrap.cs:359` `SurfaceObjectReader`), the drawn objects and spawn
markers (`godot/Scripts/Boot.cs:1051` `SurfaceObjectSource.Open`, read by `Boot.Surface.cs`, `SurfaceObjectNodes.cs:86`), and the two craft pickers list
every `SurfaceSites.LaunchSites` entry unconditionally (`godot/Scripts/Editor/VesselEditor.cs:539`, `godot/Scripts/Hub/Boot.Hub.cs:443`).

**What the player sees today.** On Earth: the island airfield, the four mobile pads and the monoliths, pyramids and UFO stand at their stock directions
(scaled out to the real radius), are offered as launch sites and anomalies, and level the ground under them. **After:** as in the original with the set,
they are gone: not drawn, not levelled, not anomalies, not offered. `KSC2` is not in the list and stays (a `PQSCity` the set does not remove) [P];
whether the original offers it as a site is an owner check (below).

**Mapping** [P, docs/17 §2–§4]: the record family `IsStaticObject = true` (`0C1973EC`, direction vector) is the `PQSCity` type, `false` (`D112EBFB`,
geodetic) is `PQSCity2`. A token `PQSCity[Name]` removes the static record `Name` on that body, `PQSCity2[Name]` the geodetic one, a bare `PQSCity` or
`PQSCity2` every record of that family on the body (exact type, as Kopernicus compares the mod's type [P]); `removeAllPQSMods = true` removes all.
Other tokens are ignored here.

**Change.**
- `data/Scene/StockBodyConfigGenerator.cs`: const `RemovedSurfaceObjectsKey = "removedSurfaceObjects"` beside `SpaceCentreGroundKey`.
- `modhost/Bodies/KopernicusBodies.cs`: in the body build (beside `ApplySpaceCentre`, line 210) a new `ApplyRemovedSurfaceObjects(b)`: from the
  `Template` node, the `removePQSMods` tokens that are `PQSCity`/`PQSCity2` with or without `[Name]` (trimmed, comma list), or `*` when
  `removeAllPQSMods = true`; write them joined by `,` under the key. Nothing written when there are none.
- `sim/Bodies/BodyRecord.cs`: `public IReadOnlyList<string>? RemovedSurfaceObjects { get; init; }`; `sim/Config/BodyCatalogueConfig.cs` (beside
  `SpaceCentre`, line 253) parses the key into it.
- New `sim/Presentation/SurfaceObjectRemovals.cs` (static): `bool IsRemoved(SurfaceObjectRecord r, BodyRecord body)` (the mapping above) and
  `IReadOnlyList<SurfaceObjectRecord> Apply(IReadOnlyList<SurfaceObjectRecord> records, IEnumerable<BodyRecord> bodies)` (returns the same list object
  when no body removes anything, so stock runs allocate nothing new).
- Apply it at every reader: `FlightSessionBootstrap.cs:151` (the flattens; the bodies in scope there), `:359` (`SurfaceObjectReader`, with
  `session.World.Bodies`); `data/Scene/SurfaceObjectSource.cs` `Open(installRoot, Func<SurfaceObjectRecord, bool>? keep = null)` filters `Records`,
  and `Boot.cs:1051` passes `r => !SurfaceObjectRemovals.IsRemoved(r, <the record's body from _session.World.Bodies>)`.
- `sim/Presentation/SurfaceSites.cs`: overload `LaunchSitesFor(bool runway, IReadOnlyList<SurfaceObjectRecord>? records, int homeBodyId)` keeping only
  sites whose `ObjectName` has a record on the home body (null records: all, as now); both pickers call it with `_surfaceSource?.Records` (the editor
  gets the list from `Boot`, which owns the source; add a setter on `VesselEditor` if it has none). `BuildStationLaunchSites` already leaves out a site
  with no record, so it follows the filtered source unchanged.

**Tests.**
- Quick (`tests/Periapsis.Sim.Tests/`, a test class named by topic, e.g. `SurfaceObjectRemovalsTests.cs`): records `IslandAirfield` (static),
  `KSC2` (static), `KSC` (static), `Cove_Launch_Site` (geodetic) on body 1, and `IslandAirfield` on body 2; body 1 with `PQSCity[IslandAirfield],
  PQSCity2`: kept `KSC`, `KSC2`, body 2's `IslandAirfield`; `Apply` with no removals returns the same instance. `BodyCatalogueConfig` round trip of the
  key. `LaunchSitesFor(false, filtered, 1)` holds `KSC2` only; `LaunchSitesFor(true, filtered, 1)` is empty.
- Install (`modhost/Tests/RssLaunchSiteTests.cs`, realism copy): the home body's `RemovedSurfaceObjects` holds `PQSCity[IslandAirfield]` and
  `PQSCity2`; `SurfaceObjectRemovals.Apply(SurfaceObjectCatalogue.ReadInstall(root), bodies)` on the home body has no `IslandAirfield`, `Pyramids`,
  `UFO`, `Monolith00`..`03` and no geodetic record, and keeps `KSC` and `KSC2` (print the kept and removed names with counts against the unfiltered
  total). Stock control (`tests/Periapsis.Sim.Tests/SurfaceSites346Tests.cs` or the data test): the stock catalogue's bodies remove nothing, the count is
  unchanged (45 static, 10 geodetic).
- Harness: `-harness tracking` (or the scenario that photographs the tracking station's site markers) on the realism copy: only the pad, runway and
  KSC2 markers on Earth; and the stock install unchanged.
- `docs/plans/owner-test-list.md`, `[Original + mods: realism set]`: is `KSC2` standing on Earth and offered as a launch site; are the island airfield and
  mobile pads gone.

## Outcome: slice O (branch `2332o-surface-removals` on `origin/main` 5b684bab, not pushed)

**Built as written**, with the two readers the slice names and one more: `FlightSessionBootstrap` (the flattens and the anomaly reader), `Boot.cs` (the
drawn source, `SurfaceObjectSource.Open(root, keep)`), `Boot.Surface.cs` (the station markers read the filtered source, unchanged), and both pickers
(`VesselEditor.LaunchSites`, `Boot.Hub.OpenCraftPicker`) through `SurfaceSites.LaunchSitesFor(runway, records, homeBodyId)`. The editor gets
`SurfaceRecords` and `HomeBodyId` as `init` callbacks from the hub (its only construction site). Files: `data/Scene/StockBodyConfigGenerator.cs`
(`RemovedSurfaceObjectsKey`), `modhost/Bodies/KopernicusBodies.cs` (`ApplyRemovedSurfaceObjects`, beside `ApplySpaceCentre`), `sim/Bodies/BodyRecord.cs`,
`sim/Config/BodyCatalogueConfig.cs`, new `sim/Presentation/SurfaceObjectRemovals.cs`, `data/Scene/SurfaceObjectSource.cs`, `sim/Presentation/SurfaceSites.cs`.

**Measured** (realism copy `ksp-rss-copy` as `2332o-rss`, `PERIAPSIS_MODHOST_NATIVE=1`; home body id 5, the Earth template):
- Surface objects in the install: 20 on the home body. Kept: 4 (`KSC`, `KSC2`, `Anniversary1`, `Anniversary2`). Removed: 16 (`IslandAirfield`, `Pyramids`,
  `UFO`, `Randolith`, `Monolith00`, `Monolith01`, `Monolith02`, `Cove_Launch_Site`, `GlacierLake_Launch_Site`, `MahiMahi_Launch_Site`,
  `Crater_Launch_Site`, and five `CommNetDish` records). `Monolith03` is not among the home body's records in this copy.
- The five `CommNetDish` records are geodetic, so the bare `PQSCity2` token takes them. The mapping says that is the rule [P]; whether the
  original shows them on Earth with this set is not checked. Flagged here, not on the owner list.
- Stock install: its bodies remove nothing (`Apply` returns the same list instance), 45 static and 10 geodetic records, all kept.
- Launch list: with these filtered records (`KSC2` kept, the four mobile pads and the island runway gone), `LaunchSitesFor` offers `KSC2` only and no
  runway. Shown by the quick test on a fixture; the picker on the realism copy is not run (see the harness note).

**Tests.**
- Quick, new: `SurfaceObjectRemovalsTests` (`tests/Periapsis.Sim.Tests/SurfaceObjectRemovalsTests.cs`), 5 facts: apply keeps and drops by body and
  token, no removals returns the same list, the bare and named tokens by family, the `BodyCatalogueConfig` key round trip, the launch list on the
  filtered records. All 5 pass.
- Install, stock: `The_stock_bodies_remove_nothing_and_the_stock_records_are_all_kept` (same file; the file's 6 tests pass, 1 of them install-tier).
- Install, realism: `The_home_body_drops_the_surface_objects_its_template_removes` (`modhost/Tests/RssLaunchSiteTests.cs`). `RssLaunchSiteTests`
  5 of 5 pass on the realism copy.
- Quick tier, `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines: Data 1090 passed, 0 failed; Sim 5554 passed,
  0 failed; ModHost.Native 765 passed, 0 failed, 10 skipped (no realism corpus in the quick tier).
- `dotnet build Periapsis.sln --no-incremental`: 0 errors, 0 warnings. `godot/Periapsis.Godot.csproj --no-incremental`: 0 errors, 0 warnings.

**Harness: not run.** The `tracking` scenario is the one that draws the station's launch markers (`Boot.Tracking.cs` through
`BuildStationLaunchSites`, plan 484), but this machine has no double-precision Godot editor binary (`GODOT_BIN` is unset and no built editor was found),
and building the engine is a separate multi-hour job. The check is open: run `tracking` on the realism copy and look for pad, runway and `KSC2` markers
on Earth only.

**Owner check** (`docs/plans/owner-test-list.md`, `[Original + mods: RSS/RO set]`, slice O): is `KSC2` on Earth and in the launch list, and are the island
airfield and the mobile pads gone.

## Fixes

Slice 0 and slice A: see Outcome above.

Slice D: removed from known-bugs "Realism set: Kopernicus's home body fails in PostApply, so the planet pack shows its warning" (P1) and "Realism set: the
home body's ground is Kerbin's elevation map, so the Cape pad reads 1,006 m sea level" (P2).
