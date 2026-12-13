# Plan 2337: KAS links again after the fairing model lookup

**Status:** done (diagnosis and fix in one branch).
**Fixes:** 20 of 48 `KasFromDllTests` failing on `origin/main` (native host, modtest corpus).

## Problem

From commit 5964354b (plan 2333, Procedural Fairings) on, 20 KAS tests failed: a `NullReferenceException` in
`KSPDev.ModelUtils.Hierarchy.FindTransformByPathInternal`, reached from `KASRendererTelescopicPipe.UpdateLinkLengthAndOrientation`
in `OnStart`, then "Unexpected exception when entering state: Linking" and "KAS did not accept the target part"; three winch tests failed
with "the cable renderer made no head model".

## Cause

Plan 2333 changed `Part.FindModelTransform` (`modhost/Stubs/Assembly-CSharp/World.cs`) so an object below the model root comes before the
root itself, because the fairing side has a mesh object named "model" below the "model" root. Of the stand-in changes since a636f3f0 it is the
only one on this path, and putting the root first again alone turns the failing KAS tests green (one telescopic test and one winch test
run each way), so no full bisect was run.

KAS asks for "model" meaning the root, and its parts have a mesh object of that name below it in both layouts. Measured with a temporary
log: TJ1 (legacy `mesh = model.mu`, root flattened by plan 2123) returned `KAS.TJ1/model/model`, the winch (MODEL blocks) returned
`KAS.W1/model/KAS/Parts/Winch1/Winch/model`. The pipe's and cable's path lookups from those objects threw or found nothing.

## Fix

`FindModelTransform` answers with the model root first again (the original's order, [P]: KAS works in the original on both layouts).
`FindModelComponent<T>(name)` now returns the first object of that name that has a `T`, root first, so a lookup for the fairing side's mesh
by the name "model" still finds the mesh [H: that the mod asks through `FindModelComponent`].

Dismissed on the way (each run, 20 still failing): naming the model database's prefabs by url (`ModelByUrlCore`), preferring the root
unless the match below carries a mesh (KAS's match carries one), naming the legacy-key root by its url (it is flattened away). Marking only
the flattened mesh-key holders as root-first left the three winch tests failing (MODEL-block layout).

## Open

`ProceduralFairingsFromDllTests` skip without a corpus holding the mod (the modtest copy has none), so the fairing side is not re-run here. If
it fails on such a corpus, the mod asks through `FindModelTransform` and needs another route than the lookup order.

## Outcome

See the commit message for the test counts.
