# Plan 2218: the test suite takes minutes, not hours

**Branch:** `2218-test-suite-cut`. No task doc (tests and their fixtures; two small changes in `sim/Presentation`).

## Problem

The full suite on `origin/main` (dd29c1f0) took 75 minutes for the Sim tests, 5 minutes for the Data tests and 3 hours 20 minutes for the
native mod host's tests against the mod copy. The owner's goal (2026-12-10): cut the test time and remove tests that are not needed; the
share of tests removed does not matter.

Measured causes, largest first:

1. **The Sim tests ran one at a time.** `AssemblyInfo.cs` turned xUnit's parallelism off for the assembly, so 7,310 tests ran on one of 16
   cores (the sum of the test durations was 4,518 s, the wall time 75 minutes).
2. **Run in parallel, the test host stood still in garbage collections.** The Sim tests allocate about 280 GB over a run. With the
   workstation collector a parallel run paused 656 s of 1,081 s (42,000 young collections, each stopping every thread).
3. **Every flight session read the part models again.** A session made from data that was read serially (what `SharedElevation.Data` handed
   out, and what a request without `Data` reads for itself) resolves the ladder boxes, hatches and RCS directions of every part model of the
   install: 1.5 s of a 1.7 s session start, for a two-part craft as for a large one. A request with no `Data` at all cost 3.8 s.
4. **Tests that only measure or print.** Timing tables, censuses and reports with no assertion, some of them minutes long
   (`RoboticsPerf469Tests` cost table: 869 s in a loaded run).
5. Rows of theories and overlapping facts that check the same rule again (the slices' cut).

## Change

**Slices (19 commits, `Plan 2218: cut ...`).** Theory rows that repeat a rule, facts merged where they shared one expensive fixture, tests
that restated another test, and print-only tests. The wall-clock assertions went first (`Plan 2218: no wall-clock limits ...`).

**Restored after review of the slices' own "unsure" list** (each covered behaviour nothing else did):

- `ConfigContractScansatOfferTests`: the significant and exceptional offers (the file is back as on `main`).
- `ElectricalSystem076Tests`: the panel edge-on to the sun.
- `UnparsedConfigWarningsTests`: a clean database gives no warning.
- `HarnessStallSettingTests`: the `-5` row (a negative value is refused, not clamped).
- `UiScaleDefaultsTests`: the 120 dpi row (scale 1.25, the one row between 1 and 1.5).

Looked at and left cut: the `InstallFingerprint`/`EnabledModsSettings` cuts (added, removed and modified files, the counts, the
not-persisted rule and the indeterminate status are each still asserted by a fact that stays), `RoverDriving`'s full-overload torque fact
(it asserted zero torque for a craft with zero capacity in both cases, as its own comment said), and `CommNetSession429Tests`' merged facts
(they pass in the parallel runs, in whatever order the classes fall).
`docs/plans/1890-ignition-kick.md` named the deleted `IgnitionKick1890Tests`; it names `IgnitionKickTests` (the same tests) now.

**The Sim test classes run in parallel.** xUnit's default (one collection per class) with twice the core count in threads
(`xunit.runner.json`; the tests wait on shared reads about 45 % of the time). 26 classes that set process-wide state carry
`[Collection(SerialCollection.Name)]` with the reason beside it and run alone after the rest (`ExternalModules.Provider`,
`LocalizationDictionary.Ambient`, `FrameProfiler`, `ElectricalSystem.HomeBodyId`, `EngineModes.FileOrderFallback`, `PERIAPSIS_SAVES_ROOT`,
`ModelExtractCache`, `Console.SetOut`). The rule is in `AGENTS.md` ("The Sim test classes run in parallel").

Three things that only showed with classes side by side, all fixed at the cause:

- `FlightSessionBootstrap.Create` set the environment variable `PERIAPSIS_KSP_INSTALL` for the length of the call and put the old value
  back. Two calls at once read each other's root. The root now travels in an `AsyncLocal`
  (`DemoFreePlaySession.InstallRootForCreate`); the session reads `InstallRootSetting` (that value, else the variable).
- The site flattens are registered on the elevation sampler of a catalogue, and a catalogue is shared. Two sessions made at once both saw
  "no flatten yet", or one read the ground while the other had registered the first site of five. The registration is under the sampler's
  lock.
- `SurfaceSites346Tests` registered flattens on the run's shared catalogue by hand (in a serial run that depended on the order of the
  classes too). It loads its own catalogue.

**The server collector** for the Sim and Data test hosts (`System.GC.Server` as a `RuntimeHostConfigurationOption`; the
`ServerGarbageCollector` property did not reach the test host's runtimeconfig). Pauses fell from 60 % of the wall time to 7 %.

**One read of the part models for the run.** `SharedElevation.Data` reads the install data the way a head preloads it
(`BootstrapData.Fresh(root, parallel: true)`), which includes the part models; a session start with it is 0.4 s. 35 test files whose
requests had no `Data` pass `SharedElevation.Data(root)`, and `Plane355.SharedElevation` is the run's one catalogue instead of a second
copy. CPU time of a full Sim run: 3,650 s to 2,410 s.

**Tests made cheaper without losing what they check.**

- `EvaHatchObstruction2170Tests`: shared install data; the stock-craft census makes its sessions four at a time (568 s in a loaded run to 60 s).
- `PlaneAssistEnvelopeTests`: one plane per altitude, the four flown side by side (380 s to 111 s).
- `OceanTerrain709Tests`: a quarter of the grid points (still 1.9 million).
- `BundleSerializedVersion2031Tests` (Data): the bundles are read four at a time.
- `RoboticsPerf469Tests`: the per-step cost tables are gone; the test that 8 spinning rotors put all 192 blades in the rotor aero set stays.
- Rows: `SpaceObjectNearLaunchTests` one seed of three, `RunwaySeating611Tests` revert on one craft of two, `RoverSuspension341Tests` one
  moon site of two, `DebugTeleportLoss374Tests` two rows, the planner theories (`InnerPlanetTransferTests`, `MultiLapEncounterTests`,
  `SafeEncounterTests`) two rows of four each.

**Deleted because they assert nothing** (a table or a census printed to the test output): Data `AnimateGenericCensus193Tests`,
`EvaChuteCensus196Tests`, `HarvestingCensus208Tests`, `HibernationCensus197Tests`, `PartVariantsCensus209Tests`,
`PartVariantsCensus380Tests`, `ResourceConverterCensus195Tests`, the timed builds of `PatchApply660Tests` (its "stock install is left
untouched" assertions stay); Sim `AerisPitchTrim297Tests.Centre_of_mass_shift_by_craft`, `MoonSurface341Tests.Mesh_against_sampler_gap_per_level`,
`PartTitleCensusTests.Census_raw_names_of_the_modded_copy`, the two `InventoryPerf460Tests` cost tables, the `RoboticsPerf469Tests` cost
table, `EvaHatchObstruction2170Tests`' craft-text printer.

**The native mod host's tests** (`modhost/Tests`, 168 classes in one serial collection because they share the stand-in world).

- A flight session on the mod copy (1,485 parts) made from serially read data spent 16 to 20 s of 22 s reading the RCS directions of every
  part model. `InstallData.Read(root)` reads the install data the way a head preloads it, part models included, and waits for every read
  before it returns (so the mod selection and the module provider a read depends on are what stood when the test asked, as before); a
  session from it starts in about 2 s. 34 test files that make sessions use it.
- The server collector for the test host, as for Sim and Data.
- Cut: `ScansatFlightTests.Terrain_height_query_cost_is_measured` (a timing table; the height and biome tests beside it stay) and three of
  ten rows of `KisCarryClickTests` whose inputs the other rows cover.

**Tests that failed under the parallel load, fixed.** `JointStressSolverTests.The_sweep_allocates_nothing` takes the least of three rounds
(one round counted 1,784 bytes that were not the sweep's). The terrain workers run below normal priority and get little time while other
test projects fill every core: `TerrainBuildQueueTests`' waits (5 s, 10 s, 120 s) are guards against a hang of 10 minutes or more now, and
`TerrainChunkSchedulerTests.MeshCache_NeverExceedsCapacity_AndEvictsOldestFirst` flies its camera path again while nothing has been evicted
yet (one pass was over before a worker had built anything).

**Quick tier.** Tests that took 9 to 20 s there carry a tier now: `ModCompatibilityDocTests`' mod-copy census, `PartWindowModelTests`' two
install facts and `TurnDirection278Tests`' translate theory are `Install`; the planner theories, `Contracts742Tests`' rescue sweep,
`AlarmClockTests`' node alarm and `MoonTopple397Tests` are `Slow`.

## Outcome

Measured 2026-12-10 on the 16-core machine, install and mod copy set, other agents' work on the machine at times.

| | Before (`main`) | After |
|---|---|---|
| Sim tests, run alone | 75 min, 7,310 tests | 5 min 32 s, 6,277 tests |
| Data tests, run alone | 5 min, 1,855 tests | 2 min 7 s, 1,386 tests |
| Mod host tests with the mod copy | 3 h 20 min (2 h 30 min in a second run), 994 tests | 1 h 8 min, 990 tests |
| `dotnet test Periapsis.sln`, everything | 3 h 20 min | 70 min (4,223 s; 4,492 s the run before) |
| Quick tier, `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` | 232 s | 122 s |
| Quick tier, Sim alone | 3 min 24 s, 6,384 tests | 39 to 47 s, 5,460 tests |

Inside the whole-solution run the three hosts share the cores: Sim took 7 min 21 s and Data 4 min 5 s there. The run is as long as the mod
host's tests, which stay serial.

Tests removed: Sim 1,033, Data 469, mod host 4. Restored from the slices' cuts: the five listed above.

The last whole-solution run: Sim `Passed!` (6,271 passed, 6 skipped), mod host `Passed!` (982 passed, 8 skipped), Data one failure,
`TerrainBuildQueueTests.CancelledBeforeStart_IsSkipped` (a 5 s wait for a below-normal worker; the run before it was the 120 s prebake
wait). After the fixes above the Data tests passed three times in a row with the Sim tests running beside them (Sim `Passed!` again); the
whole-solution run with the mod copy was not repeated after that last Data-only change.
0 build warnings (`Periapsis.sln` with `--no-incremental`, and `godot/Periapsis.Godot.csproj`).

What is left, largest first:

- The mod host's tests are 68 of the 70 minutes. `KasFromDllTests` is 756 s (41 flights of about 18 s); four tests that load all sixteen
  mods take 140 to 190 s each (`ModSetEditorTests`, `PatchOracle669Tests`, `StandInGetTypesTests`, `NativeModListNamesTests`). Running the
  classes side by side needs the stand-in world's statics to be per-world first.
- `StandInGetTypesTests.Every_loaded_mod_assembly_lists_its_types_without_a_type_load_exception` failed in the baseline run on `main` and
  passed in all three runs here; nothing was changed for it.
- Sim: about 45 % of a parallel run is waiting on shared lazy reads; the slowest classes are in `tools/test-timings`.
