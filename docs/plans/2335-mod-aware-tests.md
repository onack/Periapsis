# Plan 2335: mod-aware tests across machines with different mod sets

**Status:** plan written, waiting for approval. No code changed.
**Task doc:** `docs/plans/2335-mod-aware-tests-task.md`.

## Problem (owner, 2026-12-13)

Two computers push to `main`, each with its own mod copies. This one has the modtest copy (`PERIAPSIS_MOD_CORPUS`, 62 entries in
`GameData`) and the realism copy (`PERIAPSIS_RSS_CORPUS`, plan 2332). The other computer has mods this one lacks (Procedural Fairings,
plan 2333; Hangar Extender, plan 2340). Today an Install-tier mod test finds its mod or reports Skipped, and nothing records which mods
a run covered. So:

1. a change is merged after a run that skipped the tests that matter, and nobody sees it;
2. a change from one machine breaks tests only the other machine can run (2026-12-13: the full modhost Install tier here failed all 20
   `KasFromDllTests` after a stand-in change was merged on top of the other machine's fairings commit);
3. both machines took plan number 2333 the same night.

## What exists today (measured 2026-12-13 on `origin/main` ab0b0cb4)

**Two mechanisms, not one.**

- **Data and Sim tests: `[ModFact(folders)]` / `[ModTheory(folders)]`** (plan 2091, `tests/Periapsis.Data.Tests/InstallTier.cs`,
  `ModTier`). Declarative: names the `GameData` folders, skips with "no mod root holds GameData/X", looks in `PERIAPSIS_MOD_CORPUS` and then
  the reference install. 17 files use it (CommunityTechTree, DMagicOrbitalScience, FerramAerospaceResearch, KerbalEngineer, ReStock,
  TweakScale, ContractConfigurator + packs, Near Future LV/Propulsion/Exploration). It does not know `PERIAPSIS_RSS_CORPUS`.
- **ModHost tests: one hand-written gate attribute per mod.** 82 files in `modhost/Tests` carry `Tier=Install`; the mod ones use
  `ModCorpusFact`, `KasCorpusFact`, `KisCorpusFact`, `KpbsCorpusFact`, `TacCorpusFact`, `TweakScaleCorpusFact`, `ProceduralPartsCorpusFact`,
  `ProceduralFairingsCorpusFact`, `HangarExtenderCorpusFact`, `OracleFact`, `RssCorpusFact`/`Theory`, a private `CorpusFact`
  (`KspeHierarchyTests`), each with its own `ModRoot()` and skip text.

**Three defects in the modhost gates:**

- **`[ModCorpusFact]` gates on the wrong folders.** It checks only that the corpus holds `DMagicOrbitalScience/Plugins` *or*
  `PlanetaryBaseInc/BaseSystem/Plugins` *or* `ProceduralParts/Plugins` (`DMagicFromDllTests.ModRoot`). About 45 classes use it while
  needing other folders (TriggerTech, MechJeb2, JSI, SCANsat, SystemHeat, Firespitter, …). A corpus with DMagic but without, say,
  `TriggerTech` makes `AlarmClockModTests` **fail**, not skip. This is exactly what the other machine's differently-shaped copy hits.
- **Three classes gate with plain `[Fact]` and an early return**, so they report Passed without running: `EveOverlayTests` (BoulderCo),
  `PlanetPackTests` (OPM), `TweakScaleSrbThrustTests` (TweakScale).
- **No run says what it covered.** A `.trx` lists Skipped tests, but nothing lists which mod folders the machine had, and skip texts vary.

## Table: Install-tier mod test classes, the folders they need, and this machine's corpora

M = modtest copy `C:\tmp\ksp-modtest-copy`; R = realism copy `C:\tmp\ksp-rss-copy`. "Gate" is what the attribute checks today;
"Needs" is the folders the class actually loads (its `Folders` arrays and `GameData` paths). yes = the corpus holds every needed folder.

| Class(es) | Gate today | Needs (GameData folders) | M | R |
|---|---|---|---|---|
| AlarmClockModTests | ModCorpusFact | 000_Harmony, 000_ClickThroughBlocker, 001_ToolbarControl, TriggerTech | yes | no |
| B9AnimationFromDllTests | ModCorpusFact | B9AnimationModules | yes | no |
| B9JetEngineTests, SmokeScreenEffectsTests | ModCorpusFact | B9AnimationModules, SmokeScreen (+ B9_Aerospace, Firespitter) | yes | no |
| B9PartSwitchFromDllTests | ModCorpusFact | B9PartSwitch | yes | no |
| BurstStandInTests | ModCorpusFact | 000_KSPBurst | yes | yes* |
| ContractConfiguratorTests | ModCorpusFact | 000_Harmony, ContractConfigurator, SCANsat | yes | no |
| CustomBarnKitFromDllTests | ModCorpusFact | ModuleManager.4.2.3.dll, CustomBarnKit | yes | no |
| DMagicFromDllTests, DMagicLaserFlightTests, DMagicSeismicTests, FlightHookTests, NativeFlightWorldTests | ModCorpusFact | DMagicOrbitalScience | yes | no |
| DeployableEnginesFromDllTests | ModCorpusFact | DeployableEngines, NearFutureAeronautics | yes | no |
| EditorDllActionTests | ModCorpusFact | DMagicOrbitalScience, NearFutureElectrical | yes | no |
| EditorShipTests, VesselModuleTests | ModCorpusFact | CommunityCategoryKit, DynamicBatteryStorage, NearFutureElectrical | yes | no |
| EveOverlayTests | plain [Fact], early return | BoulderCo | yes | no |
| FarChuteAndLaunchTests, FarFlightTests, FarFlightWindowTests, FarReentryTests | ModCorpusFact | FerramAerospaceResearch, ModularFlightIntegrator, KSPCommunityFixes, ModuleManager.4.2.3.dll | yes | no (MM 4.3.0) |
| FerramAerospaceFromDllTests | ModCorpusFact | same as FAR above | yes | no (MM 4.3.0) |
| FirespitterFromDllTests, FirespitterPartsFromDllTests, FirespitterWheelFromDllTests, WheelColliderPrewarmTests | ModCorpusFact | Firespitter | yes | no |
| FlightComputerModsTests | ModCorpusFact | 000_Harmony, 000_ClickThroughBlocker, 001_ToolbarControl, MechJeb2, KerbalEngineer | yes | no |
| MechJebFuelFlowJobTests | ModCorpusFact | 000_Harmony, 000_ClickThroughBlocker, 001_ToolbarControl, MechJeb2 | yes | no |
| HangarExtenderFromDllTests | HangarExtenderCorpusFact | FShangarExtender, 000_Harmony, 000_ClickThroughBlocker, 001_ToolbarControl | **no** | no |
| KasFromDllTests (5 partial files) | KasCorpusFact | KAS | yes | no |
| KisCarryClick, KisEditorContainer, KisGroundItem, KisInventoryFromDll, KisInventoryGuiIl, KisLiveCargoMass, KisTab, KerbalFigureStandIn | KisCorpusFact (checks KAS/Plugins) | KIS, KAS | yes | no |
| KerbalActuatorsFromDllTests | ModCorpusFact | WildBlueIndustries | yes | no |
| KerbalChangelogWindowTests | ModCorpusFact | KerbalChangelog | yes | yes* |
| KpbsConverterTests, KpbsFromDllTests, ModelObjectVisibilityTests | KpbsCorpusFact | PlanetaryBaseInc | **no** | no |
| KspeHierarchyTests | private CorpusFact | TweakScale | yes | no |
| ModBundleTests | ModCorpusFact | FerramAerospaceResearch, DynamicBatteryStorage, SystemHeat, SCANsat | yes | no |
| ModGuiWindowTests, ModToolbarTests, NearFutureCapacitorTests, NearFutureReactorTests | ModCorpusFact | NearFutureElectrical | yes | no |
| ModLoadCensusTests, ModAssemblyTypesTests, ModScenarioTests, ModSetRoundTripTests, BundleTextureTests, RestrictedBinaryFormatTests, StandInGetTypesTests | ModCorpusFact | the whole modtest set (census of every mod present) | yes | no |
| ModSetEditorTests | ModCorpusFact | 000_Harmony, ReStock | yes | no |
| ModuleManagerLoaderTests | ModCorpusFact | ModuleManager.4.2.3.dll | yes | no (4.3.0) |
| NativeModListNamesTests | OracleFact | 999_KSP-Recall | yes | no |
| NearFutureColorChangerFromDllTests | ModCorpusFact | NearFutureSpacecraft | yes | no |
| NearFuturePropulsionFlightTests | ModCorpusFact | NearFuturePropulsion | yes | no |
| NearFutureSolarFromDllTests | ModCorpusFact | NearFutureSolar | yes | no |
| PatchOracle669Tests | OracleFact | any GameData + ModuleManager.ConfigCache (asserts modtest numbers) | yes | partly (3 facts fail, plan 2332) |
| PlanetPackTests | plain [Fact], early return | OPM, Kopernicus | yes | no |
| ProceduralFairingsFromDllTests | ProceduralFairingsCorpusFact | ProceduralFairings, ProceduralFairings-ForEverything, ROUtils, KSPCommunityFixes, ModuleManager.4.2.3.dll | **no** | no |
| ProceduralPartsFromDllTests | ProceduralPartsCorpusFact | ProceduralParts, ROUtils, KSPCommunityFixes, ModuleManager.4.2.3.dll | yes | no |
| RasterPropMonitorTests | ModCorpusFact | 000_Harmony, B9_Aerospace, JSI | yes | no |
| RssBodySystemTests, RssCorpusLoadTests | RssCorpusFact | RealSolarSystem, RealismOverhaul | no | yes |
| ScansatFlightTests | ModCorpusFact | SCANsat | yes | no |
| SharedLibraryModsTests | ModCorpusFact | 000_ClickThroughBlocker, 001_ToolbarControl | yes | yes* |
| SystemHeatFromDllTests | ModCorpusFact | SystemHeat, NearFutureElectrical | yes | no |
| TacEvaSuit, TacLifeSupportFlight, TacLifeSupportFromDll, TacRecyclersFlight, TacUnloadedCraftFlight | TacCorpusFact | ThunderAerospace, REPOSoftTech | yes | no |
| TweakScaleFromDllTests | TweakScaleCorpusFact | TweakScale, ModuleManager.4.2.3.dll | yes | no |
| TweakScaleSrbThrustTests | plain [Fact], early return | TweakScale | yes | no |
| CorpusUnchangedTests | ModCorpusFact | any corpus | yes | yes (once gated on "any") |

`*` = the realism copy holds the folders, but today the gate looks only at `PERIAPSIS_MOD_CORPUS`, so with the realism copy only in
`PERIAPSIS_RSS_CORPUS` these tests do not run on it. After this plan they still run on the modtest copy only, unless the class says
otherwise (see decision 1, "pinned set").

**Summary.** About 75 mod-gated test classes in `modhost/Tests` plus 17 `ModFact` files in Data/Sim. This machine satisfies all but three
groups: **Hangar Extender, Procedural Fairings and KPBS** (`PlanetaryBaseInc`) are in neither copy here, so those 5 classes skip here and
can only be run on the other machine (KPBS on neither, as far as known). The two RSS classes run only on R. Three classes silently pass
without their mod.

## Decisions

### 1. One declaration: `[ModFact("Folder", ...)]` everywhere, over named mod sets

- **Move `ModTier`, `ModFactAttribute` and `ModTheoryAttribute` to one shared source file** `tests/Shared/ModCorpora.cs`, linked
  (`<Compile Include>`) into the Data, Sim and ModHost.Native test projects, so all three use the identical code. The Data project's
  `InstallTier.cs` keeps only the install attributes.
- **Mod sets are a list, not hard-coded variables:** `ModCorpora.Sets` = `("modtest", "PERIAPSIS_MOD_CORPUS")`, `("rss",
  "PERIAPSIS_RSS_CORPUS")`. A future set is one line. A set is "present" when its variable names a folder with `GameData`.
- **`[ModFact("KAS")]`** runs when **the first present set, in list order, holds every named folder** (then the reference install, as
  today), and `ModTier.RootRequired("KAS")` returns that root. A folder name may be a file (`ModuleManager.4.2.3.dll`): check
  `Directory.Exists || File.Exists`.
- **Pinned set:** `[ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]` looks only in that set. Tests that assert numbers of one
  set (the census, the patch oracle, the RSS body tests) pin it. `[RssCorpusFact]` becomes `ModFact(... Set = "rss")`.
- **Skip text, fixed format** (the coverage tool parses it): `mod-skip: missing GameData/<a>, GameData/<b> in every set (modtest: <present|unset>, rss: <present|unset>)`.
  It names exactly the folders missing from the nearest set, so the reader sees "missing GameData/ProceduralFairings".
- **The per-mod attributes go.** Every `KasCorpusFact`, `KisCorpusFact`, …, `ModCorpusFact` use is replaced by `[ModFact(<the Needs
  column above>)]`; each class's `ModRoot()` becomes `ModTier.RootRequired(<same folders>)`. The class keeps its folder list in one
  `internal static readonly string[] Needs` that both the attribute (C# attributes take constant arrays, so the attribute repeats the
  literals) and `RootRequired` use; a quick-tier test checks they agree (decision 5).
- **Plain-`[Fact]` early returns** (`EveOverlayTests`, `PlanetPackTests`, `TweakScaleSrbThrustTests`) become `[ModFact]`.
- `CorpusGuard.Roots()` reads `ModCorpora.Sets` (every present set), not the two hand-named roots.

### 2. A per-run coverage report: `tools/ModCoverage`

A small `net8.0` console (cross-platform, ADR-015; no `.ps1`/`.sh` pair needed because it is `dotnet run`), run after the tests:

```
dotnet test Periapsis.sln --filter "Tier=Install" --logger trx --results-directory <out>
dotnet run --project tools/ModCoverage -- <out>
```

It reads every `.trx` under `<out>` and the present sets (`ModCorpora.Sets` env vars), and writes `<out>/mod-coverage.md`:

- the commit (`git rev-parse --short HEAD`) and machine-neutral facts only (no paths, no user names: the set names and their
  `GameData` folder **names**);
- per set: present or unset, and its folder names;
- per test class: ran (passed/failed counts) or skipped, and for skipped classes the missing folders from the `mod-skip:` text;
- a last section **"Not covered here"**: the folder sets whose classes skipped, one line each, ready to paste into the needs-run file
  (decision 3).

It reads results; it never decides pass or fail. Two minutes of work for the reader, zero for the test run.

### 3. The merge rule (each machine, agents and orchestrators)

**What a change can affect** — by the paths in `git diff --stat origin/main`:

| Paths touched | Mod tests that can break | Run before push |
|---|---|---|
| `modhost/Stubs/**`, `modhost/Runtime/**`, `modhost/Game/**`, `data/Content/**`, `data/Config/**` (patching), `sim/Presentation/FlightSessionBootstrap*`, `sim/**/External*` | **all** mod tests | the whole Install tier with every set this machine has (both variables set in one run), then `ModCoverage` |
| one mod's own test class or its stand-ins only (e.g. `modhost/Stubs/*/KAS*`, `KasFromDllTests*`) | that mod's classes (the table's row) | `--filter` on those classes, then `ModCoverage` on that output |
| `godot/**`, docs, `sim/` code outside the above | none of the mod tests | quick tier + targeted, as today |

When in doubt, it is the first row.

**When the relevant tests need a mod this machine lacks:** add a line to **`docs/plans/needs-mod-run.md`** in the same branch:

```
- [ ] <commit or plan NNN>: run <TestClass, ...> (Tier=Install) on a set with GameData/<Folder>, ... — from the modtest/rss machine, 2026-12-13
```

The machine that has the folders, at its next orchestrator start (`git pull` then read the file), runs those classes on the current
`main`. On a pass it **deletes the line** (the file holds open items only, like `known-bugs.md`) and names it in its own commit; on a
failure it deletes the line and opens a plan or a `known-bugs.md` entry with the failing names. Its top section, **"Sets per machine"**,
holds each machine's set names and folder names (from `ModCoverage`'s output, no paths), updated by each machine when its copies change,
so the other machine can tell without asking what can be run where.

The merge commit body (or the plan's Outcome) carries the `ModCoverage` summary line: `mod coverage: 71 classes ran, 5 skipped (missing
FShangarExtender, ProceduralFairings, PlanetaryBaseInc)`.

### 4. Plan numbers: odd and even

Both machines took 2333 the same night. **Rule: this machine (the modtest + RSS machine) takes odd numbers, the other machine even
numbers**, each the next free number of its parity above the largest on `origin/main` after a fetch. No coordination, no network
step, no reserved stubs. Each machine names its parity once in its local, untracked orchestrator settings (the orchestrator guide's
section on plan numbers says where); the guide's "number plans one by one, with no gaps" becomes "one by one within your parity". A
collision found at push time (only possible if the rule is broken) renumbers the later plan, as today. The odd/even choice is the
owner's to swap if the other machine prefers.

### 5. CI on GitHub

CI has no install and no mods, so it can never run a mod test. It can check the **shape**: a quick-tier, install-free test
(`ModGateShapeTests`, in ModHost.Native tests) reflects over every test method in classes tagged `Tier=Install` and fails when one uses
a gate other than `ModFact`/`ModTheory`/`InstallFact`/`InstallTheory`, or a plain `[Fact]` in an Install class whose body reads
`PERIAPSIS_MOD_CORPUS` (by the class's own `Needs` field being present), or when a class's `Needs` field and its attribute's folders
differ. It runs on GitHub with the rest of the install-free suite. **Running the mod tests stays manual**, on the machines that have
the mods, under decision 3.

## Where the rules live: `docs/43-mod-compatibility.md` (owner, 2026-12-13)

The testing rules go into the existing mod-support doc, **`docs/43-mod-compatibility.md`**, as a new **section 6, "Testing across mod sets
and machines"** (after section 5), not into a new AGENTS.md section. Section 6 holds: how a test declares its mods (decision 1), the
class-to-folders table above (kept current there, not in this plan), the coverage report (decision 2), the merge rule and
`needs-mod-run.md` (decision 3), and the plan-number parity (decision 4). The orchestrator guide and `modhost/README.md` point to it.

**AGENTS.md gets one line only** (owner edits it in; this plan does not edit AGENTS.md), under "Build & test" after "Install-backed tests":

> **Mod tests and the two machines' mod sets:** `docs/43-mod-compatibility.md` section 6 (`[ModFact]`, coverage report, merge rule, plan-number parity; plan 2335).

The draft of section 6's core text (slice 10 writes it into `docs/43`):

> **Mod tests name their mods (plan 2335).** A test that reads a mod uses `[ModFact("<GameData folder>", ...)]` /
> `[ModTheory]` (`tests/Shared/ModCorpora.cs`) and `ModTier.RootRequired(<same folders>)`; never a per-mod gate attribute or a plain
> `[Fact]` that returns early. The mod sets are `PERIAPSIS_MOD_CORPUS` (modtest) and `PERIAPSIS_RSS_CORPUS` (rss); a test runs on the
> first set holding every folder, or on the one it pins (`Set = "rss"`), and otherwise reports `mod-skip: missing GameData/<folder>`.
> Two machines with different mods push to `main`: a change under `modhost/Stubs`, `modhost/Runtime`, `modhost/Game`, `data/Content`,
> `data/Config` or the session bootstrap runs the whole Install tier with every set the machine has, then
> `dotnet run --project tools/ModCoverage -- <results>`, and quotes its summary line in the commit. Classes it reports skipped for a
> missing folder go on `docs/plans/needs-mod-run.md`; the machine that has that folder runs them and deletes the line. Plan numbers:
> this machine odd, the other even (orchestrator guide).

## Out of scope

- Making both machines' copies identical (owner's call; the plan only makes the difference visible).
- KPBS (`PlanetaryBaseInc`) missing from the modtest copy here: recorded as a needs-run item, not fixed.
- The KAS failure of 2026-12-13 itself: a separate fix plan; this plan makes such a break visible before the push.

## Outcome

Slices 1 to 11 done on branch `2335-mod-aware-tests`, not pushed. Slices 5 to 7 did not compile on the branch as handed over
(four files still named `RssCorpusFact`/`TacCorpusFact` or lacked `using Periapsis.Testing`); fixed here.

**Verification (slice 5 to 7, Install tier, `modhost/Tests`, `PERIAPSIS_MODHOST_NATIVE=1`, both copies, `PERIAPSIS_KSP_INSTALL` set):**
- origin/main (3aa8b19f, newer than the branch's base): 370 total, 350 passed, 2 failed, 18 skipped.
- branch: 372 total, 347 passed, 2 failed, 23 skipped.
- Both failures are on both sides, not caused by slices 5 to 7: `ProceduralPartsFromDllTests.Placed_decoupler_sits_on_its_parent_node_with_no_offset`,
  `ModLoadCensusTests.Every_corpus_dll_is_counted_with_its_denominators`.
- Per class, nothing that passed on main fails on the branch. Two real changes, both correct:
  - `NuclearThermalEngineFromDllTests` (5 tests): on main they passed without running (the gate was on DMagic, then a silent return).
    On the branch they skip with `mod-skip: missing GameData/KerbalAtomics, GameData/CryoTanks`, because the modtest copy here lacks those packs.
    Not in this plan's table before this run; added to `docs/43` section 6 and `docs/plans/needs-mod-run.md`.
  - `EveOverlayTests`: 4 to 6 passes (the two extra were silent passes on main).
- Both mod variables unset (branch, 372 tests): 9 passed, 363 skipped, 0 failed. Every skip is `mod-skip:` except one test with an
  owner-decision skip (`AlarmClockModTests.The_stock_alarm_clock_disabler_turns_ours_off`, plan 1807), which is an explicit Skip.
- Earlier run with `--blame-hang-timeout` off stalled after about 355 log lines (no progress for over 30 minutes). Run with
  `--blame-hang-timeout 120s` finished in 1 h 7 min. Which test hangs was not identified.

**Coverage (slice 11 summary, branch run, before the gate-shape and `Set` edits):** `mod coverage: 80 classes ran, 6 skipped (missing
CryoTanks, FShangarExtender, KerbalAtomics, PlanetaryBaseInc, ProceduralFairings, ProceduralFairings-ForEverything)`.
The 6 skipped classes are the five the plan named plus NuclearThermal. The commit label shows the working tree's HEAD (`6355891a`) because the tool runs `git rev-parse` in the current directory.

**Other items**
- Slice 8: `ModGateShapeTests` (3 tests) passes; breaking one `Needs` makes it fail (checked, then reverted).
  Its first run found three real gate defects, fixed: two plain `[Fact]` tests in classes with `Needs` (`ModBundleTests`,
  `ModuleManagerLoaderTests.Timing_manager_...`) are now `[ModFact]`. `EditorShipTests`'s SCANsat test names one folder more than `Needs`.
  The shape check allows a superset (a test may name extra folders, never fewer). This loosens the plan's "same folders" rule: owner decision.
- Slice 9: `tools/ModCoverage` added to `Periapsis.sln`. Its `GameData` token and set listing were checked on the three-class trx run.
- Slice 10: `docs/plans/needs-mod-run.md` (sets per machine, the five classes from the plan, NuclearThermal, the ProceduralFairings
  note from the task); `docs/43-mod-compatibility.md` section 6 with the rules and the class table; orchestrator guide and `modhost/README.md` pointers.
  `AGENTS.md` untouched; the one-line reference is for the owner. `docs/00-project-plan.md` has no 2335 item to tick.
- Quick tier: three `Passed!` lines (Data 1084, Sim 5538, ModHost.Native 757 passed, 10 skipped).
- Warnings: `dotnet build Periapsis.sln --no-incremental`: 0 Warning(s), 0 Error(s).
- Not done: slice 11's whole-tier acceptance on the merged result (orchestrator's); ModCoverage unit test (optional); a commit on the
  other machine's side (plan numbers, even parity).
