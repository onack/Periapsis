# Plan 2285: node-walk allocation in the space centre (ground probe)

**Status:** partly measured. Branch `2285-node-walk-alloc` (not pushed). One product change: the site's mesh list is cached.
**Fixes:** the "per-frame node-tree walk" open item of plan 2284 is narrowed: the walk is the launch-clamp ground probe, and its
allocation is now kept. The 11.1 GB hub-flight window of plan 2284 is NOT reproduced here (see Open).
**Task record:** `docs/plans/2285-node-walk-alloc-task.md`.

## Problem

Plan 2284 found 11.1 GB of main-thread allocation between the first and second hub entries of `-harness hub` with no mods, with the
types `<Collect>d__` (an iterator), `<GetEnumerator>d__[Godot.Node]` and Godot's disposal table. Those are the shapes of a recursive
node walk over `GetChildren()`.

## Caller

`SpaceCentreNodes.Meshes(facility)` walks the site (or one facility) with a recursive iterator `Collect` over `GetChildren()`, and
`TryRayCast` passes the result to `MeshRayCast`. `Boot.cs` wires `TryRayCast` as `_vessel.GroundProbe`, and `VesselNodes.cs` calls
`GroundProbe` for each launch clamp that is unfolded or waiting for the ground (the clamp test is skipped when nothing moved).
`Hub/FacilityPicker.SetHovered` calls `Meshes(name)` too, on hover (hub only).

Measured with a temporary probe around the `GroundProbe` lambda (`GC.GetAllocatedBytesForCurrentThread` deltas, reported through
`FrameProfiler`, `PERIAPSIS_FRAME_PROF=alloc`, `-harness pad-idle`, 300 frames, Kerbal X on the pad):

| Quantity | Value |
|---|---|
| Ground probe calls in the run | 18 (0.04 a frame) |
| Allocation per call | about 100 KiB (1,802 KiB over 18 calls) |
| Share of the frame's allocation | 7.3 KiB of about 186 KiB a frame (about 4 %) |

So on the pad the walk is a real per-call cost, but a small share of the frame's allocation.

## Change

`SpaceCentreNodes.Meshes` keeps the walked list per key (whole site or one facility), stored only when no building is running
(`_tree` and `_propTree` both null: a building's meshes arrive over frames). The list is dropped when `_meshVersion` changes, which
`MeshesChanged()` does at every point the site's holders or trees change: a holder removed (rebuild), a retiring holder freed
(`SwapIn` and the rebuild path), a facility or prop holder added, a tree finished or failed. Nothing else changes the hierarchy under
the holders; visibility is read by `MeshRayCast` each cast and is not part of the list.

`SurfaceObjectNodes.Meshes` (the surface objects, a different scene) is not changed: nothing on the pad or in the flight it measured
calls it.

## Measurements

Allocation is `alloc.KiB-per-frame` (mean over the run), frame time is `frameTimeMeanAfterWarmupMs`. Runs are one launch at a time.

| Run | Build | Scenario | KiB/frame | Mean frame after warm-up (ms) |
|---|---|---|---|---|
| A1 | baseline (`origin/main` 2597d0b9) | pad-idle | 177.3 | 10.34 |
| B1 | branch | pad-idle | 176.5 | 9.27 |
| B1' | branch with miss counters | pad-idle | 167.7 | not recorded (counter run) |

Cache counters in B1' (300 frames): the cache was missed 2 times and the busy (building) walk ran 6 times. That is 8 walks of about
100 KiB, about 2.7 KiB a frame, so the cache removes most of the walks that occur on the pad.

**Reading:** the change saves about 2 to 3 KiB a frame on the pad (under 2 % of 177 KiB), which is inside the 15 % noise rule. The
pad-idle scenario does not show the walk as a per-frame cost. The `launch` scenario A/B (three alternating runs) was NOT run: the
coordinator asked for it and it is the open item below.

## Open

- The 11.1 GB of plan 2284 is still unattributed. `-harness hub` (no mods) fails its own pad-click check before any flight
  (`hub-alloc2`: "a pad click with a vessel in the world must open the craft list"), so it does not reproduce that flight. A
  flight-window profile needs a scenario that flies and returns without that check failing.
- `launch` A/B (three alternating runs against `C:/tmp/w2285-base`) not measured.
- A `SurfaceObjectNodes.Meshes` cache is not made (no measured caller).
