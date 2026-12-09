# Plan 2208: the oracle's open groups

**Status:** done for the causes that can be traced to a rule. Two of the 73 open groups of plan 2201 remain: one is the plan 1779 decision (a file that ends inside a block, owner's call), one is a single nose cone whose cause is not traced.

## Problem

Plan 2201 left `PatchOracle669Tests` with 73 labelled open differences among the 340 unequal parts (of 1,460 in both the database and the cache). The groups: 45 `__kop_star_count = 0` the cache does not hold, 20 T2 engine `TWEAKSCALEEXPONENTS` keeping a `-ignore` line the cache drops, 5 `ModuleParachute` vs `RealChuteFAR`, 1 `NodesCtr` rename, 1 ProceduralParts `UPGRADE` list, 1 nose cone `tags`. The 2201 tags rule also moved parts between equal and unequal.

## Change

1. **Applier (`data/Patch/Dialect/PatchApplier.cs`)**, three rules, each traced to the mod copy's patch files and the cache:
   - **Copies drop `-key` lines.** A `#@TYPE[name]/…` copy (`ApplyHashCopy`) takes its node without the `-key = value` lines, recursively (`DropMinusLines`). The TweakScale SRB preset in `030_ScaleBehaviors.cfg` keeps `-ignore`, and the T2 engines' copy of it has none in the cache. Plain nodes keep their `-` lines (the four top-level TweakScale nodes the cache keeps whole).
   - **`__` values written by a statement are temporaries.** `%__kop_star_count = 0` and `*=`/`#$…$` on it are removed after the last statement (`Written`, `RemoveTemporaries`); the cache holds no such key. A `__` value the file holds itself stays (nine `__OVERLOAD` keys in the stock `Prebuilt` parts).
   - **A body delete with a `:HAS` filter takes every match.** `!UPGRADE:HAS[~name__[X]] {}` inside `@UPGRADES` (ProceduralParts' `2TankRCS.cfg`) leaves one UPGRADE in the cache. A body delete without `:HAS` keeps the first-match rule: ReStock's `!MODEL {}` on `fairingSize1` removes the fairing's own MODEL, and the cache keeps the stock `AutoTruss` MODEL.
2. **Test (`modhost/Tests/PatchOracle669Tests.cs`)**
   - The plan 1729 classifier counts the cache's `RealChuteFAR` as guarded when ours keeps `ModuleParachute` (the rename the guard declines).
   - `OpenCauses` is down from 6 labels to 2.
   - An excluded top-level node that now equals the cache fails the test (`excludedNowEqual`), so the exclusion list cannot go stale.
   - The tags rule is counted both ways (`tagsMadeEqual`, `tagsMadeUnequal`) and pinned.
   - Pinned counts re-measured; nothing loosened.
3. **Spec (`docs/40-patch-dialect.md`)**: §5 (the body-delete rule), §10 (plan 2208 rules a to c), §11.7 (the residual with its numbers).

## Outcome

Measured on the modded copy (`PERIAPSIS_MOD_CORPUS`) against the stock install. Denominators: 1,461 cache entries, 1,536 database parts, 1,460 in both.

| | HEAD (plan 2201) | plan 2208 |
|---|---|---|
| Unequal parts at the strictest level | 340 of 1,460 | 275 of 1,460 |
| Intended (plan 1729 guard only) | 267 | 273 |
| Open, labelled | 73 | 2 |
| Unlabelled | 0 | 0 |

- **Set difference, not just the count:** the unequal lists of HEAD and of the plan 2208 tree were compared by key. 65 parts left the list (45 `__kop_star_count`, 20 T2 engines), none joined it. The 273 intended = 267 + 5 RealChuteFAR + 1 `proceduralTankRCS` (its `UPGRADE` list now matches; its remaining differences are drag keys, which the guard keeps).
- **Normalisations** (equal parts, cumulative, of 1,460; 2201 → 2208): as written 47 → 47; dictionary keys resolved 247 → 258; values before nodes 1,108 → 1,173; escapes and trim 1,120 → 1,185.
- **The tags rule, counted both ways:** 66 parts are equal only with the rule, 1 is equal only without it (the nose cone). Plan 2201 wrote 81 and 16; the net, 65 (405 to 340 at the time), is the same, but the split is not reproduced on this tree. The test pins 66 and 1.
- **Open, 2:**
  - 1 `NODE NodesCtr`: `NearFutureLaunchVehicles/Localization/ja.cfg` holds a `@PART[nflv-cluster-mount-lower-5-4]` block that the file ends inside. Plan 1779 drops such a block; the cache applies it (its first NODE is `Nodes_R2_12x_12`). Same mechanism as `FS_copterCockpit`. Left as it is: changing plan 1779 is an owner decision, and the mechanism is traced `[C]`.
  - 1 rocket nose cone `tags`: the source line is `tags = tags = #autoLOC_500153` (a doubled key). The cache keeps the value as written; our word rule resolves it. Cause not traced.
- **Excluded top-level nodes:** the four in `ExcludedNodes` still differ (asserted).
- **Mechanisms `[P]`:** that the game drops `-` lines when it copies a node, and that it removes `__` values a patch wrote, are read from the cache, not from the game's source. The evidence is the set of parts that changed (65), and the cache holds no `-` or `__` key from a copy or a patch anywhere.
- **Tried and not kept:**
  - A body delete with all matches for every `!`/`-`: 277 unequal instead of 275. The extra are five cache children that ours lacks, on three fairings (`MODEL`) and two Poodle engines (`FXModuleAnimateThrottle`); the cache keeps what the all-match version removed. Which statement deletes those nodes was not traced.
  - Plan 2201's plain-node `-` rule stays out: rule 1 above is limited to copies.
- **Checks:**
  - `dotnet build Periapsis.sln --no-incremental` and `godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
  - `PatchOracle669Tests` 3 of 3 (`PERIAPSIS_KSP_INSTALL`, `PERIAPSIS_MOD_CORPUS` set).
  - `PatchApply660Tests` and the other `Periapsis.Data.Tests` patch and dialect tests: 121 of 121.
  - Quick tier (`--filter "Tier!=Install&Tier!=Slow"`): ModHost 679 passed, 8 skipped; Data 1,399 passed; Sim 6,381 passed, 1 failed in `LargeCraft401Tests.FrameProfiler_logs_a_slow_frame_with_its_largest_scopes_after_the_warm_up` (a frame-time assertion: a 36 ms frame under load on a shared machine). That test passes when run alone (6 of 6 in its class).

## Fixes

No entry in `docs/plans/known-bugs.md` is closed by this plan. The open groups of plan 2201 are in its Outcome, and the two that remain are in §11.7 of `docs/40-patch-dialect.md`.
