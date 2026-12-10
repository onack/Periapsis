# Plan 2242: ModDependenciesCacheTests flakes in the quick tier

**Status:** branch `2242-moddependencies-cache-flake` (from `origin/main` at plan 2241), not committed or pushed when this was written.

## Problem

`ModDependenciesCacheTests` (`modhost/Tests/`) failed now and then in the quick tier with a file-lock `IOException`, and passed when run alone. The test runs its cache round trip against `ModDependencies`, which keeps its memo and its cache file path in static fields.

## Diagnosis

The static state is shared by every test in the `Periapsis.ModHost.Native.Tests` assembly:

- `ModDependencies.Memo`, `_cacheFile` and `_dirty` are process-wide. `UseCacheFile` sets the path for the whole process; `ResetMemo` clears it.
- `ModDependencies.Read` is reached by every native mod load (`NativeModuleProvider`, `NativeModLoader.Load`). Its `SaveCache` writes the memo to whatever `_cacheFile` is set at that moment.
- The test class had no `[Collection("NativeWorld")]`, so it ran beside the `DisableParallelization` collection. Three more classes that load mods (`NativeModLoaderOrderTests`, `StandInGetTypesTests`, `ModDependencyPresenceTests`) also had no collection.

So a concurrent mod load could write into the test's cache folder while the test deleted or replaced its files, and the test's own `Directory.Delete` of its root could race a late `SaveCache` that recreated a folder under it. Its assertions on `HeadersRead` (a process-wide count) were exposed to the same overlap.

The production writer added to the problem: it used one fixed temp name (`<cache>.tmp`) for every write, so two writers shared one file, and its single `File.Move` replace gave up at the first sharing violation (a reader holding the old file open). The failure was swallowed in `SaveCache`, so the only visible symptom was the test's own file operation.

The test also used `Path.GetTempPath()` directly, against the AGENTS rule for test temp files.

## Fix

1. `ModDependenciesCacheTests`, `NativeModLoaderOrderTests`, `StandInGetTypesTests`, `ModDependencyPresenceTests`: `[Collection("NativeWorld")]`, so none of them runs beside another test that loads mods (the same rule as the other 90 mod-loading classes).
2. `ModDependenciesCacheTests`: roots its folders under `CorpusCopy.RunRoot` (the modhost test temp base, one run folder per process), not the system temp folder.
3. `ModDependencies.SaveCache`: a temp file name of its own per write, and up to four retries of the replace with a short back-off when a reader holds the old file. The temp file is removed in `finally`.

## Not changed

- The memo and the cache path stay process-wide: the boot needs them that way. The test isolation comes from the collection, not from a new scope object.
- No known-bugs entry existed for this flake; nothing to delete there.

## Evidence

See `2242-moddependencies-cache-flake-task.md` for the run counts.
