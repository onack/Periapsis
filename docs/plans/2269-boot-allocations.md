# Plan 2269: boot allocations on the main thread before the space-centre hub

**Status:** measured; branch `2269-boot-allocations` (not pushed).
**Fixes:** none. Known-bugs cold-start entry keeps its open lines and gains the allocation measurement below.

## Problem

A modded cold start (test3 set, native host) allocates about 7.8 GB on the main thread between the start of
`ReadyCore` and the hub, with 6 to 7 s of cumulative GC pause by the time the hub is entered (plan 2260 measured the
allocation, ruled out the colour-map and render-texture readback paths). Plan 2269 attributes the allocation per call
site, cuts the large sites that do not change what mods see, and measures the result against an unchanged baseline.

## Attribution (probe, final branch code, one boot)

Counters were `GC.GetAllocatedBytesForCurrentThread` deltas on the main thread around each site. Sizes in MB, as
measured by the probe (the probe ran once on the final branch code; the per-site numbers are from that run).

| Site | Calls | MB | State after this plan |
|---|---|---|---|
| `SharedAssetBytes.Read`: whole 527 MB `sharedassets9.assets` read into a kept array | 1 | 526.6 | open (plan 461 pattern: file-backed read not done) |
| `UnityFsContainer.Nodes`: decompressed node copies, one copy per node | 20 | 1093.9 | was about 1.6 GB (decompressed stream plus a copy of each node); cut to one copy per node |
| `TypeTreeFile.Parse` of the serialized files (eager object fields) | 20 | 596.3 | open |
| `BundleFile.Read` file bytes (`ReadAllBytes`) | 20 | 110.7 | open |
| `PngCodec.Decode` / `ImageConversion.LoadImage` (stub decode of pixel data) | 244 | 4.0 / 5.8 | now run on first pixel read, not at load |
| `Texture2D.PeriapsisLoadRgba` (small textures) | 245 | 1.0 | unchanged |
| Kopernicus `CreateMap` `Texture2D.GetPixels32` clones (mod code, semantic copy) | many | about 416 (earlier probe) | open, mod code |
| Texture decode to RGBA plus Color32 materialisation for every bundle texture | 244 | about 1,500 decode and 1,050 Color32 before the cut | deferred to first pixel read (`PeriapsisAdoptLazy`) |

Not attributed here: `BaseLevelBlocks` copy (about 107 MB, a copy of a texture's base level).

## Changes on the branch

1. **One copy per node** (`data/Bundles/BundleFile.cs`, `UnityFsContainer.Nodes`). The decompressed stream is no longer
   built and then copied out node by node; each block is decompressed once and its bytes are copied into the node
   arrays that overlap it. The node bytes are identical (same offsets, same sizes, bounds checked as before).
2. **Lazy bundle textures** (`modhost/Stubs/UnityEngine.CoreModule/Rendering.cs`, `modhost/Runtime/BundlePrefabs.cs`).
   `Texture2D.PeriapsisAdoptLazy` takes a decoder that runs on the first pixel read, `HasPixels` query or size-dependent
   read. The decoded RGBA is kept and the Color32 array is made only when a pixel is read. The pixels a mod sees are
   the ones `PeriapsisLoadRgba` gives; `PeriapsisHasPixels` and `PeriapsisVersion` answer as before. The
   `TexturesDecoded` and `TexturesUndecoded` counters count decodes that have run.

Tried and dropped: a lazy per-range container read (decompress a block only when a texture's stream asks for it).
The boot reached the hub, but the allocation at hub start was the same (5,655 against 5,660 MB) and the heap at hub
end was not lower (2,738 against 2,629 MB), so the change was reverted to keep the diff small.

## Measurements

Four runs of each build, alternated (baseline, branch, baseline, branch, ...), one at a time, fresh run folders, the
same saves and install copy (a private robocopy of the shared read-only modded copy). The `[t2269]` marks were in both
builds during the runs and are removed from the branch.

| Metric | Baseline (4 runs) | Branch (4 runs) |
|---|---|---|
| Main-thread allocation at hub-enter-start (MB) | 7780, 7780, 7827, 7795 (mean 7795) | 5675, 5667, 5678, 5668 (mean 5672) |
| Cumulative GC pause at hub-enter-start (ms) | 6199, 6438, 6366, 6891 (mean 6474) | 6629, 6376, 7017, 7544 (mean 6892) |
| Time to hub-enter-start (ms, from `ReadyCore`) | 95238, 109245, 114045, 123987 (mean 110629) | 104643, 120053, 129928, 241880 (mean 149126; mean of first three 118208) |
| `EnterHub` (ms, one frame) | 2699, 4110, 3057, 3735 (mean 3400) | 2348, 2371, 3643, 5066 (mean 3357) |

Reading the numbers:

- Main-thread allocation is down about 2,120 MB (27 %) and is stable across runs (spread under 15 MB on the branch).
- The GC pause is not reduced. The pause spread on both builds (about 1.3 s) is larger than any difference between them.
  The allocation cut lowered the number of bytes allocated but not the live set the collector walks: heap at
  hub-enter-start was 2.4 to 5.1 GB on the branch against 3.9 to 7.2 GB on the baseline, with no consistent order.
- Boot time and `EnterHub` show no consistent change. The fourth branch run took 242 s to reach hub-enter-start where the
  other runs took 105 to 130 s. Nothing in the log explains it; it is recorded as measured, not dropped. Without it the
  branch mean is 118 s against 111 s for the baseline, which is noise on this machine.

So: the allocation cut is real and measured; it does not yet buy boot time or GC pause. The large live sets are the
open items below.

## Open items

- `SharedAssetBytes.Read` keeps the whole 527 MB shared asset file in an array for six seconds after its last use.
  Plan 461's file-backed open (`SerializedFile.Open`) is the fix and would remove the largest single allocation.
- `TypeTreeFile.Parse` copies every object's fields eagerly (596 MB over 20 bundles).
- Kopernicus `CreateMap` clones pixel arrays through `GetPixels32` (about 416 MB). This is mod code; the stub could hand
  out a view, but the semantics of the copy are the mod's, so the change needs a decision.
- The live set after boot is still about 2.6 GB at hub-enter-end on both builds; what holds it was not identified here.
- A stand-in gap seen in the probe log: the `ZipStorer` type initialiser throws (already in the known-bugs cold-start
  entry as the codepage 437 gap).
