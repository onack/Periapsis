# Task: find the per-frame node walk and keep its list (plan 2285)

Context: `docs/plans/2284-boot-allocation-attribution.md` (the 11.1 GB hub-flight window and its open item).

Steps done:

1. Located the walks: recursive iterators `Collect` in `godot/Scripts/SpaceCentreNodes.cs` and `SurfaceObjectNodes.cs` (both over `GetChildren()`).
   The space-centre one is reached from `TryRayCast` -> `Meshes` -> `Collect`, and `Boot.cs` wires `TryRayCast` as the vessel's `GroundProbe`.
2. Probe (temporary, not committed): `GC.GetAllocatedBytesForCurrentThread` around the `GroundProbe` lambda, reported through `FrameProfiler`
   under `PERIAPSIS_FRAME_PROF=alloc` in `-harness pad-idle`: 18 calls in 300 frames, about 100 KiB a call.
3. Change: `SpaceCentreNodes.Meshes` keeps its walked list keyed by facility; invalidated by `MeshesChanged()` at each holder or tree change;
   not stored while a building runs. Miss and busy counters (temporary) showed 2 misses and 6 busy walks in 300 frames.
4. Measured: pad-idle baseline 177.3 KiB/frame against branch 176.5 KiB/frame (one pair). The `launch` A/B and the hub-flight
   profile were not done (see the plan's Open list).
5. Checks: godot head builds with 0 warnings on both worktrees; quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`).

Not done here: the `launch` A/B, a flight-window profile for the 11.1 GB, a `SurfaceObjectNodes` cache.
