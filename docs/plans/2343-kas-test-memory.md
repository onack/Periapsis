# Plan 2343: KasFromDllTests runs in under a gigabyte of live heap

**Status:** done.
**Fixes:** (none listed in known-bugs) KasFromDllTests (48 tests, native mod host, modtest copy) grew its test host past 9 GB and was stopped.

## Problem

The class's live managed heap (after a full collection, measured at the end of every test) grew by about 300 MB a test: 837 MB after the first,
4.5 GB after the fourteenth, working set past 9 GB there. The same numbers on `ea153270` (plan 2337, where the class was reported to finish) and on
`origin/main` `cb011960`: the growth is older than both, not a regression between them.

## Cause

Every test loads the KAS DLLs again, into a new load context that is never unloaded, and makes a new world. The ended world stayed reachable, from
five places (found by walking the object graph from every static, load context and weak table key, test by test):

1. `NativePartHost.LightPrefabs`, a static `HashSet<Part>`, kept every light prefab of every world; through the part entry, the full prefab, its
   KAS modules, their event handlers and their world.
2. `Renderer.Live` and `Camera.Live` (every renderer and camera made) dropped destroyed ones only when read; a scaled-space renderer's fader held its world.
3. KAS's own static events (`KASAPI.KasEvents`) kept the handlers of the ended world's modules: a world ends without sending `OnDestroy` (plan 2003),
   which is where a mod removes them.
4. A mod singleton (`HighLogic.fetch`, KSPDev's `UISoundPlayer`) held a behaviour whose start mark pointed at the ended runtime, whose lists held every
   object of that world.
5. What is still held after 1 to 4 (KAS's `ControllerWinchRemote._instance` in each test's load context keeps its winch modules) kept each world's
   height and biome maps, about 190 MB, read again for every session.

## Fix

- `LightPrefabs` is a `ConditionalWeakTable` (membership only).
- `EngineRuntime.EndWorld` drops destroyed renderers and cameras from their registries, clears the start marks that point at it, and clears its own
  lists, so a behaviour a mod keeps holds only its own objects.
- Every `EventVoid`/`EventData` registers (weakly) with `PeriapsisEventHandlers`; a new `NativeWorld` prunes the handlers whose target is a destroyed
  engine object, what their `OnDestroy` would have removed.
- The KAS tests pass a shared `ElevationCatalog` (`InstallDataCache.ElevationFor`, keyed like the install data), as the head shares its own.

## Outcome

KasFromDllTests on the modtest copy (private copy, `PERIAPSIS_MODHOST_NATIVE=1`), live heap after each test's full collection:

| | after test 1 | after test 14 | after test 48 | peak working set | duration |
|---|---|---|---|---|---|
| before (`cb011960`, also `ea153270`) | 837 MB | 4,528 MB | not reached (stopped at 9.1 GB) | > 9 GB | |
| after | 845 MB | ~860 MB | 878 MB | 5.5 GB (during the first test's load) | 48/48 in 3 min 6 s |

Quick tier: three `Passed!` lines (Data 1073, Sim 5543, ModHost.Native 757). `dotnet build Periapsis.sln --no-incremental`: 0 warnings.

`[P]` Each test still keeps a few small objects of its world through KAS's singletons in its own load context (no longer the world's data). The peak
working set is the first test's load (install data, part catalogue, maps), before any world could be held.
