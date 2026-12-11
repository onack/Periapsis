# Plan 2284: boot allocation attribution (which run, which thread, which site)

**Status:** measured; branch `2284-boot-alloc-attribution` (not pushed). No product change: the probe was temporary and is removed.
**Fixes:** none. Known-bugs cold-start entry: its allocation bullet is rewritten to the numbers here (open items only).
**Task record:** `docs/plans/2284-boot-allocation-attribution-task.md`.

## Problem

Plan 2269 measured about 5.7 GB of main-thread allocation at hub-enter-start on a modded boot. Plan 2282 measured 11.3 GB with
`-harness hub` and said that removing about 1.1 GB of attributed allocation changed nothing. The two numbers disagree by a factor
of two. This plan settles which number measures what, and attributes the main-thread allocation by site.

## Answer: the two numbers measure different runs

| | Plan 2269 | Plan 2282 |
|---|---|---|
| Scenario | `-harness boot` | `-harness hub` |
| Mod set | 58 mods enabled (`EnabledMods` in the run's game settings; `Mods loaded:` lists them) | none: a fresh game-settings file has no enabled set, so the log says `Mods loaded: (no mods)` |
| Which `EnterHub` is counted | the first, at the end of the boot (the modded load) | the second, after the scenario has flown a craft and come back to the hub (`space centre: hub entered, 1 vessel(s) kept`) |
| Main-thread allocation at that mark | 5,441 to 5,454 MB (this plan, four runs on current main) | 11,287 MB (second hub entry); 143 MB at the first hub entry |
| Start point | `GC.GetAllocatedBytesForCurrentThread()` on the main thread since thread start (about 23 MB before `ReadyCore`) | same |
| Threads counted | main thread only | main thread only |

So the two numbers are not comparable. Plan 2282's reading that its first `EnterHub` came "near 150 to 265 s after the modded load"
was wrong: its runs had no mods enabled, the first hub entry was at 143 MB (a 6 s boot, as the log shows), and the 11.3 GB is the
flight the hub scenario ran afterwards. The 1.1 GB that plan 2282 removed (the body readers' whole-file read and the TypeTree copies) is modded-boot work. The 11.3 GB
mark sits after a no-mod boot of 143 MB and a flight, so those cuts could not move it: plan 2282's measurement was not a test of its
change, and its "changed nothing" reading was the expected outcome for the wrong window.

Plan 2269's figure on current main agrees with its own branch: 5,441 to 5,454 MB here (four runs, spread 13 MB) against 5,672 MB
mean on plan 2269's branch (four runs). The difference is -4 %, inside the 15 % noise rule. Plan 2282's change (the class-projected
body readers) is part of current main, so the 2269 branch and current main are not the same code; the comparison is by scenario.

## Runs

All runs: `PERIAPSIS_MODHOST_NATIVE=1`, `--max-fps 30`, `--audio-driver Dummy`, `--log-file <run>/godot.log`, fresh `-saves`
folder, fresh `-game-settings` (a copy of plan 2269's game.json for the mod runs, a missing file for the no-mod run), no
`-content-settings` file (the scenario refuses one that already exists), `-pick-install` (boot) or `-install` (hub), install copy
`C:\tmp\2284-modcopy` (private robocopy of the shared read-only modded copy, deleted at the end). Never `-foreground`. One launch at a time.

| Run | Scenario | Mods | Main MB at boot-to-hub mark | Main MB at second hub entry | GC pause at boot-to-hub (ms) | Result |
|---|---|---|---|---|---|---|
| boot-3 | boot | 58 | 5,444 | - | 6,345 | passed |
| boot-4 | boot | 58 | 5,454 | - | 6,318 | passed |
| boot-5 | boot | 58 | 5,446 | - | 4,887 | passed |
| boot-6 | boot | 58 | 5,441 | - | 4,452 | passed (type sampling on) |
| hub-1 | hub | none | 143 | 11,287 | 949 (first), 29,661 (second) | scenario FAILED at its pad-click check (the same check failed on plan 2282's B1); allocation unaffected |

boot-1 and boot-2 failed at launch (argument errors: `-harness boot` takes `-pick-install`, and the content settings file must not
exist yet); no measurement came from them. Timings are from runs that overlapped the install-tier test run (`wfull-*`, started 07:45,
dozens of dotnet test hosts active), so GC pauses and times are inflated and not comparable with plan 2269. Allocation counts
are not affected by machine load. No Godot process was running at any launch (checked before each one); plan 2283's runs were not checked during them.

## Lap breakdown, boot scenario (boot-6, main thread)

Laps are `GC.GetAllocatedBytesForCurrentThread` deltas between marks. The marks are the boot's own `BootTimeline` steps plus the
load-step points added for this plan.

| Lap (from, to) | Main MB | Pause at end (ms) |
|---|---|---|
| process start to head's boot start | 0.0 | 1 |
| head's boot start to settings read | 8.6 | 1 |
| settings read to display applied | 0.3 | 1 |
| display applied to first frame | 24.2 | 36 |
| first frame to menu done | 685.4 | 1,438 |
| menu done to mod host install call done | 5.7 | 1,482 |
| install call to request and data preload done | 0.0 | 1,489 |
| preload done to session task (`FlightSessionBootstrap.Create`) done | 0.0 | 4,264 |
| session task done to LoadModScenarios done | 0.0 | 4,264 |
| LoadModScenarios done to hub-enter-start | 4,698.6 | 4,887 |
| **Total to hub-enter-start** | **5,441** | |

The session task runs on workers, so the main thread allocates nothing while it waits; the 2.8 s of GC pause in that wait comes from
worker allocation (about 560 gen0 collections with no main-thread allocation). The 4.7 GB lap is the main thread's work between the
end of the session task and the hub, where the space-centre scene, the body textures and the mods' scene start run.

## Attribution by site (probe, main and worker split by thread id)

Sizes in MB, from `GC.GetAllocatedBytesForCurrentThread` deltas inside each site (inclusive; `BuildFromInstall` contains `OpenClasses`).
The "main" and "worker" columns are the thread the site ran on; the per-site thread list printed by the probe is not reliable
(its first entry is blank) and is not used.

| Site | Calls | Main MB | Worker MB | Runs on |
|---|---|---|---|---|
| `UnityFsContainer.Nodes` (decompressed node copies) | 14 | 1,089 | 1,079 | both |
| `BundleTextures.Decode` (texture decode, RGBA and Color32) | 58 | 840 | 1,262 | both |
| `BodyCatalogue.BuildFromInstall` (contains `OpenClasses`) | 2 | 399 | 399 | both (one call each) |
| `SerializedFile.OpenClasses` (contained above) | 7 | 399 | 2,396 | both; most on workers |
| `BodyScienceReader.ReadFromDataDirectory` | 1 | 0 | 399 | worker |
| `BundleFile.ReadAllBytes` (bundle file bytes) | 14 | 110 | 109 | both |
| `TypeTreeFile.Parse` | 14 | 31 | 0.3 | main |
| `SerializedFile.Open` (metadata) | 67 | 4 | 40 | both |
| `CelestialBodyReader.ReadBodies` | 2 | 0 | 0 | - |

Not probed: the 685 MB menu lap and about 2.97 GB of the main-thread total that no site accounts for (5,441 minus the 2,473 MB of
main-thread probe sites). The sampled type breakdown below says what kind of objects that is.

## Top 15 main-thread allocations (site or type, MB)

Sampled from the runtime's `GCAllocationTick` events on the main thread (about one sample per 100 KB, boot-6, 5,418 MB in all, which
matches the 5,441 MB lap to 0.4 %). These are allocation types, not call sites: a type says what was allocated, not who allocated it.

| # | Main-thread allocation | MB | Runs on | Who |
|---|---|---|---|---|
| 1 | `System.Byte[]` | 2,876 | main (mostly inside the sites above and the unprobed remainder) | node copies, bundle bytes, decode buffers |
| 2 | `UnityEngine.Color32[]` | 1,257 | main | texture pixel arrays (`GetPixels32` and the lazy Color32 path) |
| 3 | `System.Char[]` | 310 | main | text parsing (config and patch text) |
| 4 | `Enumerator[System.String]` | 237 | main | string enumerators (config and key lookups) |
| 5 | `System.String` | 151 | main | strings from the config and the catalogues |
| 6 | `System.Single[]` | 66 | main | float arrays (body and terrain data) |
| 7 | `RuntimeTypeCache` | 58 | main | reflection (type caches) |
| 8 | `System.String[]` | 38 | main | string arrays |
| 9 | `Periapsis.Data.Scene.BiomeWeight[]` | 36 | main | biome map weights (the body readers) |
| 10 | `Entry[System.String,System.String][]` | 25 | main | dictionary growth (string to string) |
| 11 | `OfTypeIterator<ConfigNode>` | 24 | main | config node iteration (`OfType`) |
| 12 | `Enumerator[ConfigElement]` | 22 | main | config element iteration |
| 13 | `System.Collections.Generic.List<string>` | 17 | main | lists of strings |
| 14 | `ArraySelectIterator<string,string>` | 16 | main | LINQ `Select` over strings |
| 15 | `System.Int32[]` | 15 | main | int arrays |

The byte and Color32 arrays (4.1 GB together) are most of the main-thread allocation. The probe sites that account for them are
`UnityFsContainer.Nodes` (1.09 GB), `BundleTextures.Decode` (0.84 GB) and the body readers on the main thread (0.40 GB). The rest of
the byte arrays and all the Color32 arrays come from code that is not probed (texture pixel clones on the main thread are the
likely source of the Color32 arrays; plan 2269 named Kopernicus `CreateMap` `GetPixels32` clones as about 416 MB of that).

## The second hub entry (hub-1): what the 11.1 GB is

Between the first and second hub entries the main thread allocated 11,144 MB. The type sampling for that window is dominated by
the Godot node tree, not by boot work:

| Type | MB |
|---|---|
| `<Collect>d__141` (an iterator) | 2,874 |
| `<GetEnumerator>d__53[Godot.Node]` (iterator over `Godot.Collections.Array<Node>`) | 2,426 |
| `Node[WeakReference<IDisposable>, Byte]` (Godot's disposal table) | 1,564 |
| `Godot.Collections.Array` | 1,157 |
| `WeakReference<IDisposable>` | 988 |
| `Godot.Collections.Array<Node>` | 965 |
| `System.Byte[]` | 562 |

So the second number is a per-frame node-tree walk during the flight the scenario runs (child enumeration through Godot's collections).
The walker was not identified (the iterator names are compiler-generated, and the probe records types, not stacks). It is a
frame-cost question for the hub and flight, not a boot question, and it is separate from the boot allocation.

## Changes

None to the product. The probe (`GC` lap and site counters in `data/` and the boot steps in `godot/`, plus an `EventListener` on the
runtime's allocation ticks) was temporary, is removed from the branch, and is kept as a patch record at `C:\tmp\2284-probe.patch`
(outside the repository). The cheapest candidate cut (the body readers' 0.40 GB on the main thread) would change when the readers run,
not what they read, so it is a plan of its own. No A/B measurement was needed, since nothing was cut.

## Open items

- The main thread's remaining ~2.97 GB is not attributed to call sites. The sampled types say it is mostly byte arrays and Color32
  arrays. A stack-level probe (an allocation sampler with stacks, or a probe at the pixel-clone and node-copy sites in modhost) is the
  next step.
- The second hub entry's 11.1 GB is a per-frame node-tree walk (Godot child enumeration). Find its caller with a stack-level probe on
  the hub scenario's flight.
- `-harness hub` with mods was not run; the 2269 and 2282 mod sets are not combined in one measurement.
- Hub-1 failed its own pad-click check (the same failure as plan 2282's B1). The allocation numbers do not depend on it, but the
  scenario should be fixed before it is used for a frame-cost comparison.
- GC pauses at the boot-to-hub mark ranged 4.5 to 6.3 s across four runs of the same build, and a worker's allocation causes most of
  them (the session wait: about 560 gen0 collections with no main-thread allocation). That is a worker-allocation question.
