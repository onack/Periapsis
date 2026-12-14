# Task 2335: mod-aware tests

Plan: `docs/plans/2335-mod-aware-tests.md` (decisions 1 to 5, the table of classes and folders).

Every slice: work in your own worktree under `C:\tmp`, build with `dotnet build Periapsis.sln` (0 new warnings), run the quick tier
`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` (three `Passed!` lines) plus the slice's own check. Mod-corpus checks set
`PERIAPSIS_MOD_CORPUS=C:\tmp\ksp-modtest-copy` and `PERIAPSIS_RSS_CORPUS=C:\tmp\ksp-rss-copy` (read-only; never write there) and
`PERIAPSIS_MODHOST_NATIVE=1`. Do not run the whole Install tier in a slice; slice 9 is the orchestrator's.

## Slice 1 — shared `ModCorpora` (lands first)

- [x] New `tests/Shared/ModCorpora.cs` (licence header): `ModCorpora.Sets` (list of `(Name, Variable)`: `modtest`/`PERIAPSIS_MOD_CORPUS`,
  `rss`/`PERIAPSIS_RSS_CORPUS`), `ModCorpora.Present()`; `ModTier` moved here from `tests/Periapsis.Data.Tests/InstallTier.cs`, extended:
  looks through the present sets in order, then the reference install; optional `set` argument pins one set; a folder entry counts if it is
  a directory **or a file** in `GameData`. `ModFactAttribute`/`ModTheoryAttribute` moved here, with a `Set` property.
- [x] Skip text exactly: `mod-skip: missing GameData/<a>, GameData/<b> in every set (modtest: present|unset, rss: present|unset)`, listing
  the folders missing from the set that lacks the fewest.
- [x] Link the file into `tests/Periapsis.Data.Tests`, `tests/Periapsis.Sim.Tests`, `modhost/Tests` csproj files
  (`<Compile Include="..\..\tests\Shared\ModCorpora.cs" Link="Shared\ModCorpora.cs" />`, path relative to each csproj). Keep the namespace
  `Periapsis.Testing` so the 17 existing `ModFact` users compile unchanged.
- [x] Install-free tests `ModCorporaTests` (Data tests): scratch `GameData` trees under `TestTemp.Root`; folder present → root found; file
  entry counts; pinned set ignores the other set; skip text names exactly the missing folder. Restore every environment variable they set
  (`[Collection(SerialCollection.Name)]` in Sim; in Data use a scope that restores in `Dispose`).
- **Check:** quick tier; `dotnet test tests/Periapsis.Data.Tests --filter ModCorporaTests`; existing `ModFact` classes still discovered (run
  `--filter "FullyQualifiedName~TweakScalePatchTests"` with the modtest variable set: passes).

## Slice 2 — `CorpusGuard` and `RssCorpus` on the sets

- [x] `modhost/Tests/CorpusGuard.cs`: `Roots()` = every present set's root from `ModCorpora`. `CorpusUnchangedTests` facts become
  `[ModFact]` with no folders (any present set).
- [x] `modhost/Tests/RssCorpus.cs`: `Root()` = `ModTier.Root(Set: "rss", "RealSolarSystem", "RealismOverhaul")`; delete
  `RssCorpusFact`/`RssCorpusTheory`; `RssBodySystemTests`, `RssCorpusLoadTests` use `[ModFact("RealSolarSystem", "RealismOverhaul", Set = "rss")]`.
- **Check:** `--filter "FullyQualifiedName~RssCorpusLoadTests|FullyQualifiedName~CorpusUnchangedTests"` with both variables set: passes;
  with `PERIAPSIS_RSS_CORPUS` unset: the RSS ones report Skipped with `mod-skip: missing GameData/RealSolarSystem`.

## Slices 3 to 7 — replace the per-mod gates (one group per slice, table row "Needs" column is the folder list)

For each class: add `internal static readonly string[] Needs = { ... };`, replace the gate attribute on every test with
`[ModFact(<same literals>)]` (or `[ModTheory]`), replace `ModRoot()!`/`XxxFromDllTests.ModRoot()` reads with
`ModTier.RootRequired(Needs)`. Delete the per-mod attribute class when its last user is gone. Do not change test bodies otherwise.

- [x] **Slice 3:** KAS, KIS (`KasCorpusFact`, `KisCorpusFact`: `KasFromDllTests*.cs`, `Kis*Tests.cs`, `KerbalFigureStandInTests.cs`).
- [x] **Slice 4:** TAC, TweakScale, KSPE, KPBS, Procedural Parts, Procedural Fairings, Hangar Extender, Oracle (`TacCorpusFact`,
  `TweakScaleCorpusFact`, `KspeHierarchyTests.CorpusFact`, `KpbsCorpusFact`, `ProceduralPartsCorpusFact`, `ProceduralFairingsCorpusFact`,
  `HangarExtenderCorpusFact`, `OracleFact` → `ModFact(Set = "modtest")` for `PatchOracle669Tests`).
- [x] **Slice 5:** `ModCorpusFact` users A to F (AlarmClock … FlightHook in the table).
- [x] **Slice 6:** `ModCorpusFact` users G to Z (KerbalActuators … WheelColliderPrewarm). The census classes (`ModLoadCensusTests`,
  `ModAssemblyTypesTests`, `ModScenarioTests`, `ModSetRoundTripTests`, `BundleTextureTests`, `RestrictedBinaryFormatTests`,
  `StandInGetTypesTests`) pin `Set = "modtest"` with folders `DMagicOrbitalScience` (the marker the old gate used). Then delete
  `ModCorpusFactAttribute` and `DMagicFromDllTests.ModRoot()`.
- [x] **Slice 7:** the silent passes: `EveOverlayTests` (`BoulderCo`), `PlanetPackTests` (`OPM`, `Kopernicus`), `TweakScaleSrbThrustTests`
  (`TweakScale`) from `[Fact]` + early return to `[ModFact]`; classes tagged `[Trait("Tier", "Install")]` if not already.
- **Check per slice:** build; quick tier; `--filter` on the slice's classes with `PERIAPSIS_MOD_CORPUS` set: same pass count as on
  `origin/main` (run it there first in a second worktree and report both); with the variable unset: every one Skipped with a `mod-skip:`
  reason naming its folders. Report the counts.

## Slice 8 — `ModGateShapeTests` (install-free, runs on GitHub)

- [x] `modhost/Tests/ModGateShapeTests.cs`: reflect over the test assembly; for every class with `Trait Tier=Install` and a static
  `Needs` field, every `[Fact]`/`[Theory]`-derived attribute on its methods is `ModFact`/`ModTheory` and names the same folders as `Needs`
  (order-insensitive). No attribute type named `*CorpusFact*` remains. Negative control: a nested fixture class with a mismatch is
  reported by the checker method (call the checker on it directly; keep it out of discovery).
- **Check:** `--filter ModGateShapeTests` passes; temporarily breaking one `Needs` makes it fail (say so in the report, revert).

## Slice 9 — `tools/ModCoverage`

- [x] New console `tools/ModCoverage/ModCoverage.csproj` (`net8.0`, not in the test projects) + `Program.cs` (licence header): argument =
  results folder. Reads every `*.trx` (System.Xml), groups `UnitTestResult` by class (from `TestDefinitions`), counts passed/failed/skipped,
  parses `mod-skip: missing ...` from skip messages; reads `ModCorpora`-named variables and lists each present set's `GameData` entry
  names (names only, no paths). Writes `<folder>/mod-coverage.md` with the sections of plan decision 2 and prints the one summary line.
- [x] Add it to `Periapsis.sln`. A unit test is not needed beyond: `tests/Periapsis.Data.Tests/ModCoverageTests.cs` feeding a tiny
  hand-written `.trx` (in the test, under `TestTemp.Root`) and asserting the summary line — only if the tool's parse is a library method;
  keep `Program.cs` thin.
- **Check:** run `ModAssemblyTypesTests` and `RssCorpusLoadTests` with `--logger trx --results-directory C:\tmp\w2335-cov\r1`, then the tool;
  paste the written summary line.

## Slice 10 — docs

- [x] New `docs/plans/needs-mod-run.md`: purpose (open items only, delete when run), the line format, section "Sets per machine" with this
  machine's `modtest` and `rss` folder names from the slice-9 output, and the first items: `HangarExtenderFromDllTests`,
  `ProceduralFairingsFromDllTests` (other machine), `KpbsConverterTests`, `KpbsFromDllTests`, `ModelObjectVisibilityTests` (needs
  `PlanetaryBaseInc`).
- [x] `docs/43-mod-compatibility.md`: new section 6 "Testing across mod sets and machines" holding all the rules (plan's draft text,
  decisions 1 to 4, the class-to-folders table from the plan, the `ModCoverage` commands, the merge-rule table, `needs-mod-run.md`, odd/even
  plan numbers). This is the one home of these rules.
- [x] `docs/plans/orchestrator-guide.md`: plan-number paragraph says "odd/even, see docs/43 section 6"; "read `needs-mod-run.md` at
  session start". Pointers only, no copy of the rules.
- [x] `modhost/README.md`: one line pointing to docs/43 section 6. `docs/00-project-plan.md`: check the item with numbers.
- [x] Do **not** edit `AGENTS.md`; the one-line reference is in the plan for the owner.

## Slice 11 — orchestrator's acceptance (not a delegate's)

- [ ] On the merged branch: the whole Install tier with both variables, `--logger trx`, then `ModCoverage`. Expect: no class fails that
  passed on `origin/main` before; the five skips named in the plan (Hangar Extender, Procedural Fairings, three KPBS) and the realism-only
  ones as expected. Record the summary line in the plan's Outcome.
