# Plan 2347: Procedural Parts decoupler test failed only in the full modhost Install tier

**Fixes:** `ProceduralPartsFromDllTests.Placed_decoupler_sits_on_its_parent_node_with_no_offset` failing ("the hand's node is still the config's") in the
whole modhost Install tier while passing alone.

## Cause

`PatchOracle669Tests.Load` (used by `RssPatchOracleTests`) and `RssBodySystemTests.Patched` each saved `ModListAdditions.Source`, set it to
`NativeModListNames.Names`, built a database and put the saved value back. The two classes are in no shared collection, so xunit runs them side by side
(in the trx both start in the same millisecond). Interleaved, one saves the other's value and puts it back last: `Source` stays set to the native names
for the rest of the process. Every later config build then adds the mods' own mod-list names (KSP-Recall's flags), so the Procedural Parts catalogue in
`ProceduralPartsFromDllTests` was patched differently and the decoupler's config node already sat where the module puts it (0.1 = 0.1).

Bisect (PERIAPSIS_MODHOST_NATIVE=1, private copies of the modtest and realism corpora): full tier 1 failed of 381; `RssBodySystemTests` +
`RssPatchOracleTests` + three PP tests fails; either RSS class alone with PP passes; `VesselModuleTests` and TweakScale were innocent.

## Fix

`ModListAdditions.Scope(source)` sets the source on the current call path only (`AsyncLocal`), `ModListAdditions.Current` is what `PatchApplier` reads
(the scope, else the process-wide `Source` the head sets at boot). Both tests build inside a scope and never write the static. No timing involved.
