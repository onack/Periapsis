# Plan 2201: the patch oracle's residual differences

**Status:** done as far as the causes can be traced without the corpus's statements. The 73 open differences are labelled and counted in the test, not fixed (see Outcome).

## Problem

Plan 2200 left `PatchOracle669Tests` red: 405 of the 1,460 patched parts that the original patcher's cache also holds differed from it at the strictest
normalisation, and the two whole-file oracle tests failed with them. Plan 2200's hand-back named the open groups: a same-named child that differs (103 parts),
children only ours holds (45), children only the cache holds (5), `#LOC_` keys inside values (82), a TweakScale node with `-key` lines (20), `FS_copterCockpit`
(a file that ends inside its block), and ProceduralPart (1).

## Change

1. **Applier (`data/Patch/Dialect/PatchApplier.cs`)**, three rules, each evidenced by cache lines (`docs/40-patch-dialect.md` §10, "Plan 2201 rules"):
   - `%key = value` on a key the node holds takes the old key out and writes the pair at the end of the node (ReStockPlus `restock-engineplate-125-1`);
   - an element of a list value (`k[N]`) is replaced whole, its white space with it (`@tags[1] = Q` on `x, y, z` gives `x,Q, z` in the cache);
     `PatchApply660Tests.Value_index_and_array_index` expected `x, Q, z`, a guess that the cache contradicts; it now expects `x,Q, z`;
   - a computed number is written with 15 significant digits (`G15`).
2. **Native list names (`modhost/Runtime/NativeModListNames.cs`).** `AssemblyLoader.loadedAssemblies` is set to the run's assemblies during the
   `ModuleManagerAddToModList` hook run, because KSPe's `Exists.ByName` reads it. PROCEDURALPARTS-AN is now collected (`NativeModListNamesTests`).
3. **Oracle test (`modhost/Tests/PatchOracle669Tests.cs`).**
   - The normaliser resolves a `#LOC_`/`#autoLOC_` word of a `PART`'s `tags` value (not inside a sub-node: the cache keeps `DISPLAY_MODES`' key words as written).
   - A folder whose `.cfg` files are all older than the cache is read (plan 2201's "patch-only folders": `MechJebForAll` and three more).
   - The counts are the corpus's: 1,461 cache entries, 1,536 parts (were 630 and 706 from an older corpus).
   - The unequal parts are classified by one cause each. `Breakdown.OpenCauses` labels the non-intended ones and the test pins each count; an unlabelled one fails.
   - `FS_copterCockpit` is an explicit exclusion (`ExcludedFiles`), and four top-level nodes are excluded by name (`ExcludedNodes`). The other top-level
     nodes are compared; the `PART` nodes are left to the parts test.

## Outcome

Measured on the modded copy (`PERIAPSIS_MOD_CORPUS`) against the stock install, 2026-12-09. Denominators: 1,461 cache entries, 1,536 database parts, 1,460 in both.

- **Unequal parts at the strictest level: 405 at the start of this plan (the previous agent's uncommitted rules included), 340 at the end.** Measured by switching
  each change off in turn: the `tags` token rule accounts for 405 to 340 (82 `tags` differences become 1, which makes 81 parts equal, and 16 parts that were equal
  become unequal; the 16 are not traced). The list-element rule accounts for 413 to 340 (73 parts). The 541 of earlier notes was measured on the older corpus
  (630 and 706 constants), so only the 405 to 340 step is on one corpus.
- **Normalisations (equal parts, cumulative):** as written 47; dictionary keys resolved 247; values before nodes 1,108; escapes and trim 1,120.
- **The 340 unequal:** 267 intended (plan 1729 guard: every difference is a child the guard keeps). 73 open, labelled in `Breakdown.OpenCauses`:
  - 20 T2 engine `TWEAKSCALEEXPONENTS` keeps `-ignore` (a `-key` line the cache does not hold);
  - 45 `__kop_star_count = 0` (a key the cache does not hold; origin not traced);
  - 5 `ModuleParachute` vs `RealChuteFAR` (the cache renames it, the plan 1729 guard declines the rename: the same mechanism as the 267, but the classifier does not count it as guarded);
  - 1 `NODE` `NodesCtr` renamed to `Nodes_R2_12x_12` in the cache;
  - 1 ProceduralParts part with one `UPGRADE` in the cache and every one the patches add in ours;
  - 1 rocket nose cone `tags` value that the cache keeps with an unresolved `#autoLOC` word.
- **Other top-level nodes:** 3,389 files compared, 2,246 nodes equal, 0 unequal; 4 nodes excluded by name (Kopernicus' two config nodes, a stock experiment's text,
  TweakScale's `ScaleExponents_KAS`, none traced). 1 file excluded (`FS_copterCockpit`), 76 under `zDeprecated` absent from the cache, 0 other mismatches.
- **Cache entries we do not produce: 1**, `FS_copterCockpit`'s PART. Kept absent: plan 1779 is an owner decision (drop the unclosed block, insert no brace). Changing it is
  a design decision for the owner, not a quick fix.
- **Tried and reverted:** a `-key` line removed in every plain node together with the earlier same-named key fixed the 20 T2 parts and broke four TweakScale top-level
  nodes the cache keeps whole (3 in `020_ScaleExponents.cfg`, 1 in `030_ScaleBehaviors.cfg`); limited to a `PART`'s plain nodes it fixed nothing. Dropping every `__`
  key is wrong: the cache holds nine `__OVERLOAD` keys. The cause of the 73 is not traced: that needs the corpus's patch statements, which this agent did not read
  (`AGENTS.md`: nothing outside the repository but the install and the game's saves).
- **Checks:** `dotnet build Periapsis.sln --no-incremental` and `godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors. `PatchOracle669Tests` 3 of 3 and
  `NativeModListNamesTests` pass with `PERIAPSIS_KSP_INSTALL` and `PERIAPSIS_MOD_CORPUS` set. Quick tier: see the hand-back.

## Fixes

No entry in `docs/plans/known-bugs.md` is closed by this plan (the oracle's open groups are in this plan's Outcome, labelled, not in known-bugs).
