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

## Fixes

Slice 0 and slice A: see Outcome above.
