# Plan 2260: the modded space-centre frame's gen2 GC, and what allocates before it

**Status:** branch `2260-hub-frame-gc` (from `origin/main` fe272d77), not pushed. Investigation only: no product code changed. Measured in the harness with the mod copy `C:/tmp/ksp-modtest-copy`, `PERIAPSIS_MODHOST_NATIVE=1`, one launch at a time. What was tried and rejected is below, so the next plan starts from the numbers.

## Problem

`docs/plans/2258-mod-scene-start-frame.md` left the modded space-centre entry (`EnterHub`, one frame) with a gen2 GC pause of 0.5 to 0.9 s, and the mods' Start work in the same frame (FerramAerospaceResearch 0.8 to 1.0 s, KerbalEngineer 0.6 to 0.8 s). The goal was to find what allocates enough to trigger that gen2, cut it or move it, and find what in our stand-ins makes the two Starts slow.

## What the frame and the load are made of (measured)

Method: the boot harness (`-harness boot -boot-load editor-harness-game/persistent`, seed saves and game settings from the 2258 runs, `--max-fps 30`, `--audio-driver Dummy`, fresh `-saves`/`-content-settings`/`-game-settings` per run, `--log-file` in the run folder). Temporary instrumentation (never committed; the patch is outside the repo at `C:/tmp/w2260-trace.patch`):

- a GC `EventListener` (keyword `GC`, verbose): every `GCStart` with its `Reason`, `Depth`, the OS thread, and the gen2 count;
- allocation sampling (`GCAllocationTick_V4`, main thread only), summed by type name, dumped at the start and the end of `EnterHub`;
- marks (`[t2260]`) at `EnterHub`, `EnterModScene`'s bodies and activation, `StartScene`'s addons, its tick and the level events; a `GC.GetAllocatedBytesForCurrentThread` and `CollectionCount` at each;
- per-load-step allocation in `LoadingScreen.Advance` (no step over 20 MB or 150 ms: the load's allocation is not in the step bodies);
- counters for the colour-map decodes, the body texture reads, the render-texture readbacks and the stubs' `GetComponentsInChildren`.

**The gen2 is a budget collection on the main thread inside the tick.** In every baseline boot (origin/main, marks only) the GC events show one `GCStart` with `Depth=2`, `Reason=0` (AllocSmall: the generation's allocation budget was used up), on the main thread, inside `world.Tick` (`scene-tick-start` to `scene-tick-end`). Its pause is 0.56 to 0.68 s (the total pause before and after the tick differs by that much). The heap at the hub's start is 2.5 to 2.6 GB live, the tick brings it down to 2.6 GB after the collection (`heapMB` is the managed size after the tick's collection).

**What the tick allocates (main thread, sampled, the frame's own).** About 300 MB in `EnterHub` (the tick is about 270 MB of it):

| Type (sampled, hub frame) | MB |
|---|---|
| `FerramAerospaceResearch.FARPartGeometry.PartSizePair8Bit` | 142.7 |
| `System.String` | 35.9 |
| `FARPartGeometry.PartSizePair[]` | 32.4 |
| `System.Byte[]` | 23.1 |
| `Entry[String,Object][]` | 9.0 |
| `System.Reflection.AssemblyName` | 6.2 |

Those are the mods' own allocations (FAR's part-geometry voxelisation). The input to them comes through our stand-ins, and that input was not measured (see "What is left").

**Before the hub, the boot load allocates about 7.7 GB on the main thread** (7,770 to 7,790 MB at `EnterHub`'s start in every run) and 7 to 9 s of GC pause; the process allocates about 25 GB in total by the hub. Main-thread sampled types, the whole load (one run):

| Type | MB |
|---|---|
| `System.Byte[]` | 4,597 |
| `UnityEngine.Color32[]` | 1,825 |
| `System.Char[]` | 308 |
| `Enumerator[System.String]` | 237 |
| `System.String` | 168 |

Most of the 4.6 GB and the 1.8 GB are not explained yet. Checked and ruled out as their source:

- the colour-map decodes (`ScaledSpaceTextures`): all on worker threads (`main=False`), about 1 GB in total over the load, and they count toward the process's gen2 budget but not the main thread's sample;
- the body texture reads (`BodyTextureCatalog.ReadPixelBytes`): on workers, 205 MB;
- the render-texture readbacks (`PeriapsisRgbaTopDown`, the IVA screen list): 38 to 128 px textures, a few tens of KB, not the source;
- `GameObject.GetComponentsInChildren<T>` in the stubs: called tens of times per type in the hub window, with summed Stopwatch ticks of at most about 12,000 per type (about 1 ms at the usual 10 MHz timer). Not a cost of FAR's or KER's Start.

**The per-load-step view:** `LoadingScreen.Advance` logged no step with more than 20 MB or 150 ms, so the load's allocation is spread over the loading frames (about 2 MB a frame), not in one step.

## Tried, measured, and not kept

Each row is the branch built with the same marks; `EnterHub` in ms, the tick's gen2 pause in ms.

| Change | `EnterHub` | Tick gen2 | Result |
|---|---|---|---|
| baseline (origin/main, marks only), six boot runs | 2,695 to 3,163 (mean 2,891; runs 2,695, 2,707, 2,739, 2,926, 3,113, 3,163) | one budget gen2 in every run, 561 to 683 ms (three runs measured) | reference |
| `GC.Collect()` as the last loading step (named as "Entering the space centre"), `gc-t1` | 2,715 | still one budget gen2 (AllocSmall) about 0.7 s after the collection, 759 ms | the induced collection moves the pause into the loading screen but does not remove the tick's gen2: the tick's 270 MB is more than the budget a full collection leaves |
| `GCSettings.LatencyMode = SustainedLowLatency` around `EnterHub` (`gc-t2`) | 2,527 | still one blocking gen2 (AllocSmall), 528 ms | not removed; one run, the mode is set for the whole frame |

The collection and the latency mode were removed from the branch again. Neither changed what the tick does, and neither is kept.

## FAR and KER Start: what the stand-ins cost

- The Start cost is the mods' own: FAR's 142 MB of part-geometry pairs and about 700 main-thread JIT compiles in the frame (plan 2258 counted them; the JIT part is already moved to a worker by plan 2258).
- Our component lookups are not the cost: `GetComponentsInChildren<T>` is a walk over the object's children, called tens of times per type in the window.
- Not measured: how many vertices and triangles our stubs hand FAR per part (`Mesh.vertices`/`triangles` return the stored arrays, so they are cheap to read, but their size sets FAR's voxel count), and FAR's own per-part loop. This is the open question for "what in our stand-ins makes FAR slow": the input size, not the lookup.

## What is left

1. **The main-thread allocation before the hub: 4.6 GB `byte[]` and 1.8 GB `Color32[]`, unattributed.** It is the largest single cost of the modded load (7 to 9 s of GC pause before the hub, and it sets how often the budget collections run). Next measurement: counters at `BodyTextureCatalog.ReadPixelBytes` and `ReadDecoded` on the main thread (the decoded `Texture2D` path, not the colour maps), `SceneTextureStream`, `RenderTexture.PeriapsisPixels` (a new buffer per render texture object: count the sizes), and `Texture2D` creation in the stubs.
2. **The live heap, 2.5 GB at the hub's start.** It sets the length of a budget collection's pause (0.5 to 0.8 s). The composition is not known: a type census of the live heap is needed (no tool in the repo does one).
3. **FAR's input.** The per-part voxel input our stubs give FAR (vertex and triangle counts per part, the bounds) against FAR's `PartSizePair8Bit` count.
4. **The tick's allocation** (270 MB): either FAR's own (above), or it is reduced by the input in 3.

A fix that moves the tick's collection out of the hub frame has to move the budget too: a full collection before the hub does not do it (measured above). The cheaper route is to allocate less, in (1) and (3).

## Verification

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: see the hand-back (no product code changed).
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): see the hand-back.
- Harness runs listed above: logs in `C:/tmp/w2260-runs/<run>/` (not in the repo). Baseline runs with the marks: `base-t2`, `base-t3`, `base-t8`, `base-t10`, `base-t11`; branch-side experiments `gc-t1`, `gc-t2`.
- The temporary instrumentation is not in the commit; `git diff origin/main` lists only the two plan docs and `docs/plans/known-bugs.md`.
