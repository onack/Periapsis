# Plan 2283: what FAR's Start allocates in the space-centre entry frame

**Status:** investigation and measurement; branch `2283-far-start-alloc` (from `origin/main` e02d9a9a). No product change is kept: the allocation is FAR's own voxel pool, and no stand-in feeds it. Not pushed.

**Fixes:** none. The known-bugs entry "Entering the space centre with mods" loses its open question "what FAR's Start allocates per part" (answered below) and keeps its open lines.

## Problem

Plan 2281 measured 169 MB of main-thread allocation in FerramAerospaceResearch's `Start` in the hub entry frame, and that allocation sets the budget gen2 pause (about 0.4 s). The open question was whether the allocation is FAR's own work or follows from what our stand-ins hand it (the part geometry).

## Finding

The per-behaviour split names one message. Run with `PERIAPSIS_FRAME_PROF=alloc PERIAPSIS_PART_LAPS=1` (the behaviour scopes of plan 1954):

| Behaviour `Start` in the hub frame | KiB allocated (main thread) |
|---|---|
| `FerramAerospaceResearch.FARSettingsScenarioModule` | **173,012** |
| (the other three FAR `Start` messages) | under 1 KiB each (not listed by the profiler) |

The `mod FerramAerospaceResearch Start` scope (173,013 KiB) is this one message. `FARSettingsScenarioModule.Start` is a scenario module's start: it calls `BuildCrossFlowDragCurves` (curves only, small), then `VehicleVoxel.VoxelSetup`.

`VehicleVoxel.VoxelSetup` (IL read with a scanner of our own, `C:/tmp/w2283-scan`, outside the repo) builds a stack of `VoxelChunk`s:

- the chunk count is the ceiling of a `FARVoxelSettings` value; `FARVoxelSettings` takes its values from the scenario's config node (`FARDifficultyPresetsConfig`, `ConfigNode.HasValue/GetValue`, `Int32.Parse`);
- each `VoxelChunk` constructor allocates a `PartSizePair[]` (IL constants 64 and 512) and fills it with `PartSizePair8Bit` or `PartSizePair4Bit` objects (one object per element).

The settings of the seeded save (`saves/editor-harness-game/modscenarios.cfg`) are FAR's defaults for this kind of game: `numVoxelsControllableVessel = 250000`, `numVoxelsDebrisVessel = 20000`, `useHigherResVoxelPoints = True`. The pool is built in the scenario's `Start`, before any part of the craft is read, so no part geometry enters it.

So the 169 MB is FAR's voxel pool for the controllable vessel's budget. It is the same allocation in the stock game, and the number of voxels is FAR's own resolution setting: a smaller pool would change FAR's voxel grid and so what FAR computes. That is not allowed here.

## Stand-ins checked

- `Mesh.vertices` / `triangles` (`modhost/Stubs/UnityEngine.CoreModule/Camera.cs`): the getter returns the stored array, with no copy. Unity copies on every read, so the stand-in allocates less than Unity, not more.
- `Renderer.bounds` (`Rendering.cs`): reads the mesh per call and a `GetComponent<MeshFilter>()`; no allocation in the pool path.
- `GeometryPartModule.Start` and `FARAeroPartModule.Start` (the per-part starts): no profiler scope of 1 KiB or more in the frame.

No stand-in allocates more than Unity would in the path that FAR's allocation runs in. No stand-in change is made, so no unit test is added.

## Measured frame (hub frame, `-harness boot`, the 58-mod set, `PERIAPSIS_MODHOST_NATIVE=1`)

| Run | Build | Hub frame ms | GC pause ms | Gen2 | Main-thread MB |
|---|---|---|---|---|---|
| base-3 (probe, `FRAME_PROF=alloc PART_LAPS=1`) | origin/main e02d9a9a + hub probe | 1,969 | 567 | 1 | 293 |

The earlier 2281 runs on fa482e41 gave the same shape: 1.4 to 2.3 s, GC pause 370 to 570 ms, 294 MB main-thread allocation.

**Timing pairs (3 alternating base/branch runs): not run.** The branch differs from the baseline only by these docs, so the pairs would measure the same build twice; the spread of identical builds is the 1.4 to 2.3 s above.

## Harness notes

- `-harness boot` needs `-pick-install <install>` (not `-install`), `-content-settings <file that does not exist yet>`, `-saves <dir>`, and a `-game-settings` file with the mod list (the seed `game.json`, `EnabledMods`). Without the mod list the frame has no FAR.
- The hub probe (`[t2281] hub-enter`, `frame-scope`) is the 2281 probe in `godot/Scripts/Boot.cs`, applied to the baseline worktree only; it is not committed here.

## What is left

- The gen2 pause is the budget of the pool allocation. Only a change in FAR's pool (a smaller voxel budget) or a change in when the scenario starts would move it, and the first changes FAR's result. Not attempted.
- Running the scene's Starts before the frame (2281's open item) is unchanged.
- The owner's frame (3 to 6 s) is not reproduced here.

## Verification

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental` on the baseline worktree: 0 warnings, 0 errors (`C:/tmp/w2283-base-build.log`). The branch has no product change, so the same build applies.
- The branch's diff is docs only: this plan, its task doc and `docs/plans/known-bugs.md`.
