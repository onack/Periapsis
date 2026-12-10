# Plan 2269 task: boot allocations (delegation record)

**Branch:** `2269-boot-allocations` (from `origin/main` 9b25d6d0), worktree `C:\tmp\w2269-alloc`. Not pushed.
**Plan:** `docs/plans/2269-boot-allocations.md` (attribution table, measurements, open items).

## Done

- Attribution by probe on the main thread (allocation counters around each bundle, texture and stream site).
- Cut 1: one copy per node in `UnityFsContainer.Nodes` (`data/Bundles/BundleFile.cs`).
- Cut 2: lazy bundle-texture decode with Color32 made on first pixel read (`modhost/Stubs/UnityEngine.CoreModule/Rendering.cs`,
  `modhost/Runtime/BundlePrefabs.cs`).
- Tried and dropped: lazy per-range container reads (no change in allocation at hub start or heap at hub end).
- Four alternating runs of baseline and branch, mean and spread recorded in the plan doc.

## Checks

- Quick tier, `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three Passed! lines, Data 1064/1064,
  ModHost.Native 690 passed with 8 skipped (tests that need an install, run without `PERIAPSIS_KSP_INSTALL`), Sim 5471/5471.
- Targeted: `modhost/Tests/Periapsis.ModHost.Native.Tests.csproj` filtered to BundleTexture, ModBundle, RailPictureFile,
  TextureStandIn, KerbalFigureStandIn and ScanIconsBundle: 31 passed, 0 skipped with `PERIAPSIS_KSP_INSTALL` and
  `PERIAPSIS_MOD_CORPUS` set to the shared read-only copy (`C:/tmp/ksp-modtest-copy`); 12 skipped without them.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Boot to the hub reached with exit 0 in every timing run on both builds.

## Not done / for the owner

- Remaining allocation sites are listed in the plan doc (shared asset file read, TypeTree parse copies, Kopernicus pixel
  clones). Each needs a decision or its own plan; none is in this branch.
- Boot time and GC pause are not improved by this branch in measured runs. Do not report it as a boot-time fix.
- Temporary probe and marks code is removed from the branch. The probe source is not kept; its per-site table is in the plan doc.
