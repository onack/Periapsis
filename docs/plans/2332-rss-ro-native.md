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

## Fixes

None yet (plan only).
