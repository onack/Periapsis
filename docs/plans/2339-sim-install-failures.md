# Plan 2339: ten Sim Install-tier failures on main (29db0d3b)

**Status:** done. **Fixes:** none in known-bugs (the failures were not listed there).

## Problem

`dotnet test tests/Periapsis.Sim.Tests --filter "Tier=Install"` against the stock reference install failed 10 of 747 on `origin/main` 29db0d3b.

## Causes

None of the ten is a product regression. Three causes, each a test that measured something that has since changed on purpose:

1. **Config file order (plan 2332 slice A, 00b06c88).** `ConfigDatabase.Build` now sorts a folder's own files before its subfolders' files (the original's order).
   `ConfigDatabase625Tests.Stock_parts_equal_the_per_file_reader_down_to_the_node_text` built its reference list in whole-path text order, so the catalogue's part order
   differed (check: reverting the sort alone made that test pass and no other). Fix: the test's per-file reader sorts in the same folder-files-first order.
2. **Missing parts are refused (plan 2293, 62878b51).** A direct flight start of a craft naming parts the install does not hold throws `CraftPartsMissingException`, where
   plan 663 used to fly it without them.
   - `LeftPlane632Tests` (five cases: the small plane's EVA jump, the drawn wheel compression, the three walk-into-the-wheels speeds): the owner's small plane
     (`saves/Hard-/.../Untitled Space Craft.craft`) carries one `EngineerChip` and ten `restock-materialbay-radial-1`, all leaves. Fix: the test flies a copy without those
     blocks and their `link`/`sym` lines (the craft plan 632 measured; it throws if a kept part hangs from a dropped one).
   - `EvaHatchObstruction2170Tests.Few_hatches_of_the_installs_own_crafts_read_blocked`: seven `M3X *.craft` (Mk3 Expansion mod) in the install's `Ships` were refused.
     Fix: the survey leaves out craft with missing parts (43 stock craft, 42 crewed hatches). The bound was "a tenth of the hatches", met only because 12 clear hatches
     were on mod craft; it is now the five Mk1 crew cabin end faces plan 2170 recorded (5 of 42, the same five).
3. **The install's corpus shrank (no commit).** On 2026-12-11 (about 08:24, beside c6255d4a) the owner took the Mk2 Expansion mod's `M2X *.craft` out of the install's
   `Ships/SPH` (the folders' write time; 59 craft before, 50 now: 43 stock with `.loadmeta` plus the 7 M3X). Corpus counts moved with it:
   - `FuelLinesStruts336Tests.Every_stock_strut_keeps_its_target_through_the_editor_round_trip`: 107 struts -> 103 (18 of 50 craft).
   - `FuelLineCrossFeed084Tests.Corpus_every_stock_fuel_line_keeps_its_target_through_editor_load_write_and_build`: 30 lines in 13 files -> 29 in 12.
   - `ActionGroups375Tests.Corpus_flag_strings_round_trip_and_assigned_nodes_are_counted`: floor 220 crafts / 1,407 assigned -> 211 / 1,302.
   Fix: the expected numbers, with the reason at each.

## Outcome

See the hand-back of the branch for the test runs (the ten tests, the whole Sim Install tier, the quick tier).
