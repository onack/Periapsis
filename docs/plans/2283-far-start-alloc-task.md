# Task: attribute FAR's Start allocation in the hub entry frame (plan 2283)

Context: `docs/plans/2281-hub-entry-frame.md`, known-bugs "Entering the space centre with mods".

Steps done:

1. Named the message: the per-behaviour allocation scope (`PERIAPSIS_PART_LAPS=1` with `PERIAPSIS_FRAME_PROF=alloc`) gives `FARSettingsScenarioModule.Start` = 173,012 KiB; the other FAR `Start` messages are under 1 KiB.
2. Read the IL of that message's call tree with a scanner outside the repo (`C:/tmp/w2283-scan`): `VehicleVoxel.VoxelSetup` -> `VoxelChunk` constructors (a `PartSizePair[]` per chunk, one object per element).
3. Checked the settings of the seeded save (`modscenarios.cfg`: voxel budgets 250000 and 20000, higher-resolution points on).
4. Checked the stand-ins on the path: `Mesh.vertices`/`triangles` (no copy), `Renderer.bounds`, the per-part starts (no allocation).

Acceptance:

- The allocation is named, with its size and the message. Done (173,012 KiB, one message).
- A stand-in change, if any, keeps FAR's computation identical and allocates no more than Unity. None found: no stand-in is on the pool's path, so no change and no unit test.
- Hub frame timing: one baseline run with the probe (1,969 ms, GC 567 ms, 293 MB). The alternating pairs were not run because the branch has no product change.
- Docs: plan, task doc, known-bugs open question answered.
