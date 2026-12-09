# Plan 2200: mod NEEDS symbols from the mods' own hooks

**Status:** implemented in part; the install-backed oracle is still red (see Outcome).

## Problem

Plan 2199 left `PatchOracle669Tests` failing. Part of the gap is that our patcher only knows the NEEDS
names our own code sets. Some mods, KSP-Recall among them, add more names at run time through a static
`ModuleManagerAddToModList` hook in their own DLL. The game's ModuleManager adds those names to its
mod list, so a `:NEEDS[KSPRECALL-FUNDSKEEPER]` gate passes in the game and fails in ours. With those
gates closed, the patched parts lacked `FundsKeeper`, `StealBackMyFunds`, `AttachedOnEditor` and the
`Refunding` change.

The game's log lists five such names ("Mods added by assemblies:"): KSPRECALL-ATTACHED-ON-EDITOR,
-FUNDSKEEPER, -REFUNDING, -STEALBACKFUNDS, -PROCEDURALPARTS-AN.

Two node-level symptoms also showed up in the oracle:

- `Cache_format_is_as_documented` found 2 nodes whose name is a patch operator (`!EFFECTS`, `%DRAG_CUBE`)
  inside a ReStockPlus PART body.
- EDITOR_160's `bulkheadProfiles` line appears on 1,461 parts in ours, against 115 in the cache.

## Change

1. **Seam** (`data/Patch/Dialect/ModListAdditions.cs`, new). A static `Source` delegate the head sets; null
   means no names, so the data layer keeps no engine or host dependency. `PatchApplier.EnsureMods()` adds
   whatever the source returns for the folders that are present.
2. **Native host** (`modhost/Runtime/NativeModListNames.cs`, new). Runs each mod's
   `ModuleManagerAddToModList` through the native loader, saving and restoring
   `NativeModLoadContext.Current` and `BundlePrefabs.CurrentModAssemblies`. It loads all enabled mod DLLs
   before invoking the hook, as the game has them loaded. Results are cached per install. Failures are
   collected in `Failures`.
3. **Wiring** (`godot/Scripts/Boot.cs`). When `NativeModules.Enabled`, the head sets `ModListAdditions.Source`.
4. **Empty bracket in HAS** (`data/Patch/Dialect/PatchApplier.cs`). `~key[]` and `#key[]` now test only
   whether the key is present, whatever its value. The spec (`docs/40-patch-dialect.md`) says `~key[value]`
   "has not"; the empty bracket case is inferred from the EDITOR_160 cache evidence (one case, `[H]`).
5. **Oracle relocated** to `modhost/Tests/PatchOracle669Tests.cs`, which sets the seam around the build.
   The Data project keeps only `Plugin_data_folders_are_not_read`.
6. **Pinned count** `patchNames` is 2, not 0: the two nested nodes are `!EFFECTS` and `%DRAG_CUBE` inside
   ReStockPlus PART bodies. They are not top-level patch statements.

## Outcome

Measured on the mod copy (`PERIAPSIS_MOD_CORPUS`) against the stock install, 2026-12-09:

- **Names:** 4 of the game's 5 are collected from the mod's own hook (ATTACHED-ON-EDITOR, FUNDSKEEPER,
  REFUNDING, STEALBACKFUNDS). **PROCEDURALPARTS-AN is still missing.** Loading every enabled DLL before the
  hook did not add it. The likely cause is that KSPe's `Exists.ByName` reads loaded assemblies, and the native
  stand-ins do not satisfy the name `ProceduralParts`/`Scale`. Not yet traced.
- **Refunding:** the game removes `MODULE Refunding` from the parts through KSPCommunityFixes'
  `KSPRecall.cfg` LAST patch (`RefundingOnRecovery = true` in its `Settings.cfg`). Our output of that removal
  was not checked per part in this run; the Adapter_C125 part does not appear among the unequal parts in the
  output, which is weak evidence only. Not verified.
- **Bulkhead:** the empty-bracket HAS fix moved "parts equal as written" from 6 to 42 and "equal at the
  strictest level" from 94 to 919 of 1460 parts.
- **Remaining differences:** 541 of 1460 parts still unequal at the strictest level; 546 of 3386 files have
  an unequal node. Observed causes:
  - Mk2Expansion tailboom keeps `ModuleLiftingSurface` in ours. The `!MODULE[ModuleLiftingSurface]` in
    Mk2X_FAR_Compatibility is blocked by the plan 1649 `ModelPatchGuard`, which keeps aero modules from mod
    deletion. That is a deliberate divergence, not a bug, so the cache disagreeing is expected.
  - Firespitter `FS_copterCockpit`: the cache has the PART, ours has none. No patch found that removes it.
    Open.
  - Node order and field differences on the rest; not classified.
- **Oracle counts:** the 630/706 pins from 2026-10-26 are **not** re-pinned. The re-pin waits until the
  remaining differences are explained, as the plan requires.

Tests run:

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Quick tier (`Tier!=Install&Tier!=Slow`): Data 1399/1399, ModHost 679 passed 8 skipped, Sim 6383 passed
  1 skipped. 0 failures.
- `PatchOracle669Tests` with both env vars: 3 passed (`Cache_format_is_as_documented` now green), 2 failed
  (`Patched_parts_equal_the_cache_after_the_format_normalisations`, `Every_other_node_of_every_file_equals_the_cache_too`).
- `NativeModListNamesTests`: 2 passed.

## Fixes

No entry in `docs/plans/known-bugs.md` is closed by this plan. The open items above (PROCEDURALPARTS-AN,
the FS_copterCockpit cache difference, the remaining unclassified node differences) belong with the next
plan, not in known-bugs, until they are traced.
