# Plan 2282 task: boot whole-file read (delegation record)

**Branch:** `2282-boot-whole-file-read` (from `origin/main` 00353aa3), worktree `C:\tmp\w2282-read`. Baseline worktree `C:\tmp\w2282-base` (detached, origin/main, measurement marks only). Not pushed.
**Plan:** `docs/plans/2282-boot-whole-file-read.md` (who reads the install file, the cut, the measurements).

## Done

- `SerializedFile.OpenClasses(path, classIds)` (`data/Scene/SerializedFile.cs`): metadata as `Open` reads it, then only the
  objects of the given classes, copied into one compact in-memory buffer. Kept objects are placed at a position congruent
  to their file position modulo 16, because the readers align on absolute positions.
- `SerializedFile.BodyObjectClasses` = GameObject 1, Transform 4, Material 21, MonoBehaviour 114, RectTransform 224.
- Every caller of `SharedAssetBytes.Read` on the boot path now uses `OpenClasses`: `BodyElevationCatalog.Load`,
  `BodyCatalogue.BuildFromInstall`, `BodyScienceReader.ReadFromDataDirectory`, `StockBodyConfigGenerator` (warp limits,
  rotations, atmospheres). `data/Scene/SharedAssetBytes.cs` deleted (no other user). AGENTS.md's plan-461 rule updated.
- TypeTree parse (`data/Bundles/BundleFile.cs`): TypelessData and UInt8 arrays are `ArraySegment<byte>` views of the
  serialized node's own buffer instead of copies. `BundleTextures.StoredBytes` copies the bytes only for the object being
  decoded. `modhost/Tests/BundleTextureTests.cs` reads `ArraySegment<byte>?`.
- Test `tests/Periapsis.Data.Tests/SerializedFileClassProjectionTests.cs` (Install tier): every body reader gives the same
  result on the projection as on a whole-file parse (offset positions excluded, they change by design).

## Found on the way

- The first projection version broke the readers that align on absolute positions (`ReadBodies` name "Eloo" vs "Eeloo",
  three biome tests failed). Fixed by the modulo-16 placement above; the tests pass.
- Class projection alone does not cut much: in sharedassets9, MonoBehaviours (class 114, 1,249 objects) are 395 MB of the
  527 MB. Biome maps (script 73A9E6..., 15 objects, 189 MB) and the two scene-map scripts (FD9AD6..., 110 MB; 9FFCA0..., 96 MB)
  are what the readers need, so the projection holds 396 MiB. The remaining size is data the elevation and biome readers
  parse at boot; cutting it needs lazy per-body parsing (open).

## Checks

- Install-backed: `SerializedFileClassProjectionTests` plus `BodyTextureCatalogFileBacked461`, `SmallMoon*`, `BiomeWaterTests`,
  body/elevation/stock/atmosphere/ocean filters: 59 total, all pass, with `PERIAPSIS_KSP_INSTALL` set to the workshop's
  reference install (read-only).
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors (with the measurement marks in place;
  the marks are removed before commit).

## Measurement

See the plan doc. Run folders `C:\tmp\2282-runs\{B,R}<n>`, one launch at a time, `-harness hub` with a private copy of the
modded install at `C:\tmp\2282-modcopy` (deleted at the end). Marks: `[t2282]` lines from `BootMarks2282` (both worktrees,
removed before commit).
