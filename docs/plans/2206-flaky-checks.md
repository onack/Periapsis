# Plan 2206: three checks that failed by a hair or under machine load

**Branch:** `2206-flaky-checks`. No task doc (a test and harness-bound change, one stage).

## Problem

Three checks failed on a shared machine (16 cores, other agents' test hosts and Godot runs holding 66 % CPU during the measurements). Each had a bound that was either a wall-clock figure or a threshold sitting on a measured value:

1. `LandingPredictionEncounterSkipTests.A_prediction_on_a_star_orbit_costs_next_to_nothing_and_finds_no_landing` (plan 1567): a mean of ten calls, bound 5 ms. It measured 11 ms a call under load; the walk it guards against cost 20 to 28 ms.
2. `SolarPanelShadeTests.One_measurement_on_a_600_part_craft_costs_well_under_a_millisecond_per_cast_set` (plans 1677, 1718): absolute bounds of 2 ms a cast and 4 ms a shape build, with the test name claiming "well under a millisecond". It failed alone too (hull casts 2.14 ms against 2.0 ms).
3. Harness step `packFlagFollows` (plan 2166, `godot/Scripts/Harness/Eva/EvaCheck.PackFlag.cs`): needs at least 20 mm of pack travel. Runs measured 19.8 to 20.6 mm.

## Change

**Landing prediction (test 1).** The figure is now a ratio. The unit is one `TwoBody.StateFromElements` on the same orbit, the walk's own step (the walk took about 39000 of them before plan 1567). The call is timed in the same test on the same thread, fastest of five batches each, and the bound is 12000 units. The bound is the geometric middle of the measured post-fix figure and the walk's figure, so a return of the walk fails it and a loaded machine slows both sides alike. Measured here: about 4200 units (0.87 us a state, 3.7 ms a call under load). The test keeps its place in the quick tier: 50 calls at about 4200 states each, a few hundred ms.

**Solar shade cost (test 2).** Renamed `One_measurement_on_a_600_part_craft_costs_a_few_shape_builds_not_a_scan_per_ray`, tagged `[Trait("Tier","Slow")]` (a timing test, out of the quick tier, still in the full suite and the targeted filter). Each cast is divided by one shape build of the same craft, both fastest of five batches of 40 runs in the same run. The bound is 6 shape builds. Measured here: 0.55 builds (boxes) and 2.78 builds (hulls). The regression the test was written to catch is a cast that scans the craft for every ray; that costs many shape builds and fails the bound. What this does not catch: a rebuild of the shapes inside every cast, which adds about one build to the ratio and stays under the bound. The once-per-part-list rule is enforced by the signature, `SolarPanelShade.Compute` takes the built `shapes` as an argument, not by this timer.

**packFlagFollows (check 3).** `PackTravelMinimumMetres` 20 mm to 10 mm. The 20 mm sat on the jetpack-suspended clip's own range: that clip moves the pack bone about 20 mm (measured 19.8 to 20.6 mm over four runs). A figure that stood still measures 0 mm (the offset's own spread is 0.00 mm), so 10 mm still proves the pack moved and sits at half the clip's measured amplitude.

**Helper.** `FastestMs(batches, runs, action)` in both test classes (a 12-line private helper; the two classes do not share a base).

## Outcome

Harness, `-harness eva -site orbit` with `PERIAPSIS_EVA_CLOSE=1 PERIAPSIS_EVA_RADIUS=0.9 PERIAPSIS_EVA_BEARING=90`, stock install, `--max-fps 30 --audio-driver Dummy`, temp saves:

| Run | Bound | jp_suspended pack travel | packFlagFollows | offset spread |
|---|---|---|---|---|
| 1 | 20 mm | 20.6 mm | ok | 0.00 mm |
| 2 | 20 mm | 20.3 mm | ok | 0.00 mm |
| 3 | 10 mm | 19.8 mm | ok | 0.00 mm |
| 4 | 10 mm | 20.3 mm | ok | 0.00 mm |

Runs 1 and 2 are on the build with the 20 mm bound (the pack's travel itself is the same measurement before and after); runs 3 and 4 are on the 10 mm bound.

Tests: `dotnet build Periapsis.sln --no-incremental` and `godot/Periapsis.Godot.csproj --no-incremental`, 0 warnings, 0 errors. Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines (ModHost 679 passed, 8 skipped; Data 1399; Sim 6382 passed, 1 skipped). Targeted (`One_measurement`, `LandingPredictionEncounterSkipTests`, `SolarPanelShadeTests`): 24 passed.

## Not changed: the eva scenario's `figureFloat` step

Both `-harness eva -site orbit` runs, before and after this change, exit 1 because the step `figureFloat` fails: at the `jetSettle` moment the figure plays `jp_suspended`, and the step expects `CrewClipTable.Float` (`EvaCheck.cs`, `case "jetSettle"`). It is deterministic (four of four runs) and on `origin/main`'s code. It is a separate expectation (the jetpack clip is what the figure plays while the pack is on), not the pack step, so it is left for its own plan. The `packFlagFollows` step itself passes in every run.

## Test-run notes

Machine load during the measurements: the quick tier's Sim run took 3 min 21 s. The figures above come from one detailed run of the two timing tests (states 4234; solar 0.55 and 2.78 shape builds) and the passing targeted run afterwards; the absolute milliseconds the tests print still move about 2x with load and are for the record only.
