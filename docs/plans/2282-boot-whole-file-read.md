# Plan 2282: boot whole-file read of the install's shared asset file

**Status:** built and measured; branch `2282-boot-whole-file-read` (not pushed). The cuts are real in code and tests but are not
visible in the main-thread allocation of a modded boot on this machine.
**Fixes:** none. Known-bugs cold-start entry keeps its open lines; its allocation bullet is rewritten to the numbers below.
**Task record:** `docs/plans/2282-boot-whole-file-read-task.md`.

**Correction (plan 2284):** the 11.3 GB and the time figures below are not a modded boot. Those runs had no mods enabled (a fresh
game-settings file, `Mods loaded: (no mods)`), and the `hub-enter-start` mark used was the second hub entry, after the scenario had
flown a craft and returned. The first hub entry of the same run was at 143 MB. The modded boot is about 5.4 GB on the main thread
(plan 2284). The "no measurable change" reading stands only for the no-mod window, where the cuts could not show; plan 2284's
attribution table has the numbers.

## Problem

Plan 2269 found that a modded boot reads `sharedassets9.assets` (526 MiB) whole through `SharedAssetBytes`, a six-second shared
array, and that the TypeTree parse copies about 596 MB of byte fields. Plan 2282 asked who reads the file during boot and why,
replaces the whole-file reads where the caller needs only some objects, cuts the TypeTree copies, and measures the result.

## Who reads the file, and why

Five boot callers of `SharedAssetBytes.Read`, all readers of the body data:

- `BodyElevationCatalog.Load`: height maps, launch-site decals, sea colours, procedural terrain, biomes (the boot's elevation load).
- `BodyCatalogue.BuildFromInstall`: the body catalogue.
- `BodyScienceReader.ReadFromDataDirectory`: science values.
- `StockBodyConfigGenerator`: warp limits, stored rotations, atmospheres.

Each reader reads `sf.RawBytes` at whole-file offsets, so each needed the file in memory. The file-backed `SerializedFile.Open`
reads only the metadata and an object at a time, which these readers cannot use as it is.

## Change

1. **`SerializedFile.OpenClasses(path, classIds)`** (`data/Scene/SerializedFile.cs`). Reads the metadata as `Open` does, then
   only the objects of the given classes, into one compact in-memory buffer. Each kept object keeps its path id, type and size;
   its position is congruent to its file position modulo 16, because the readers align on absolute positions. (A first version
   without this placed objects at arbitrary offsets and changed the names the readers read; three biome tests and `ReadBodies`
   failed. The modulo-16 placement fixed it.)
2. **`SerializedFile.BodyObjectClasses`** = GameObject 1, Transform 4, Material 21, MonoBehaviour 114, RectTransform 224. The
   five callers above use it. `SharedAssetBytes.cs` is deleted; nothing else used it.
3. **TypeTree views** (`data/Bundles/BundleFile.cs`). TypelessData and UInt8 arrays are `ArraySegment<byte>` views of the serialized
   node's own buffer instead of copies. `BundleTextures.StoredBytes` copies the bytes only for the object it decodes.

## What the projection holds (measured)

sharedassets9 holds 551,698,433 object bytes. The projection keeps 415,692,479 (396 MiB, 75%). Class sizes in the file:
MonoBehaviour (114) 395 MB of 1,249 objects; Mesh (43) 60 MB; Texture2D (28) 2 MB; the rest small. The MonoBehaviours the readers
need are the biome maps (script `73A9E6…`, 15 objects, 189 MB) and the scene-map scripts (`FD9AD6…`, 24 objects, 110 MB; `9FFCA0…`,
one object, 96 MB). Filtering by script id would save about 20 MB, so it was not done. Cutting the 396 MB needs lazy per-body
parsing of the maps, which is a separate change.

## Correctness

`SerializedFileClassProjectionTests` (Install tier): every body reader (`ReadBodies`, atmospheres, shells, warp limits, rotations,
height maps, launch-site decals, ocean colours, procedural terrain, biomes, science values) gives the same result on the
projection as on a whole-file parse. Offsets are excluded from the comparison, since they change by design. The projection
test and the related install-backed tests (`BodyTextureCatalogFileBacked461`, `SmallMoon*`, `BiomeWaterTests`, body, elevation,
stock, atmosphere, ocean filters) pass: 59 tests, 0 failures, with `PERIAPSIS_KSP_INSTALL` at the workshop's reference install.

## Measurements

Modded boot, `-harness hub`, native host (`PERIAPSIS_MODHOST_NATIVE=1`), the private copy of the modded install, fresh temp
`-saves`, `-content-settings` and `-game-settings` for each run, `--max-fps 30`, `--audio-driver Dummy`. Four runs of baseline
(origin/main, detached worktree) and four of the branch, alternated (B, R, B, R, ...), one launch at a time. The two builds
carry the same timing marks (`[t2282]`, `BootMarks2282`, removed from the branch before commit). The marks print at
`ReadyCore` (boot start) and at `EnterHub`; the first `EnterHub` after the modded load (the one near 150 to 265 s) is the reported
hub-enter-start. The earlier entry near 6 to 9 s is a first call before the load and is not reported.

| Run | Main-thread alloc (MB) | Cumulative GC pause (ms) | Time to hub-enter-start (ms) |
|---|---|---|---|
| B1 | 11286 | 33475 | 235333 |
| R1 | 11292 | 38596 | 263939 |
| B2 | 11281 | 29132 | 204572 |
| R2 | 11289 | 29264 | 195418 |
| B3 | 11288 | 33390 | 234351 |
| R3 | 11292 | 30842 | 205188 |
| B4 | 11296 | 25343 | 182508 |
| R4 | 11284 | 22595 | 155765 |

Means: baseline 11288 MB, 30335 ms, 214191 ms. Branch 11289 MB, 30324 ms, 205078 ms.
Differences: allocation +0.01 %; GC pause -0.04 %; time -4.3 %.

Reading the numbers, against the 15 % noise rule:

- **Allocation: no measurable change.** Every value is within 0.1 % of the mean on both builds. The plan 2269 attribution put
  the whole-file read (527 MB) and the TypeTree byte copies (about 596 MB) on the main thread. Their removal would be about 6 %
  of 11.3 GB. The counts do not show it. Either the reads and copies are not on the main thread in this run, or the saved bytes
  are smaller than the attribution. Not confirmed; the next step is a per-site probe on this build, not a guess.
- **GC pause: no change** (spreads 22.6 to 38.6 s on the branch, 25.3 to 33.5 s on the baseline; the means differ by 0.04 %).
- **Time to hub: -4.3 %, inside the run-to-run spread** (155 to 264 s on the branch, 183 to 235 s on the baseline). Noise.
- These times are about 1.6 to 2.4 times plan 2269's (95 to 124 s). The machine was shared with another agent's measurements.
  The absolute numbers are not comparable with plan 2269's table.

So the plan does not buy boot time or GC pause, and the allocation cut it was meant to show is not visible at main-thread level.
It is a smaller, correct read: the file is no longer kept whole for six seconds, and the TypeTree byte fields are views. Do not
report it as a boot-time fix.

## Open items

- The main-thread allocation sites are not re-attributed on this build. Plan 2269's per-site numbers were taken before these cuts;
  a probe on the branch would show whether the 527 MB read and the 596 MB copies still run on the main thread.
- The body readers still parse all 396 MB of the biome and scene maps at boot. Lazy per-body parsing would cut it; it changes
  when the readers run, so it needs its own plan.
- Kopernicus `CreateMap` pixel clones (about 416 MB, mod code), unchanged from plan 2269.
- `BundleFile.Read` still reads each bundle file whole with `ReadAllBytes` (about 110 MB, plan 2269's figure).
