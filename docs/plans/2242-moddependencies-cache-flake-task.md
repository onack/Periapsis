# Plan 2242 task: ModDependenciesCacheTests flake

Companion to `2242-moddependencies-cache-flake.md`. Done on branch `2242-moddependencies-cache-flake`.

1. Found the test (`modhost/Tests/ModDependenciesCacheTests.cs`) and the production cache (`modhost/Runtime/ModDependencies.cs`). The only production caller is the boot (`godot/Scripts/Boot/BootFlow.Mods.cs`) and `NativeModuleProvider`, which reads the memo.
2. Listed the modhost classes that reach `ModDependencies.Read` or `NativeModLoader.Load` without `[Collection("NativeWorld")]`: `NativeModLoaderOrderTests`, `StandInGetTypesTests`, `ModDependencyPresenceTests` (the test itself also lacked it). Other mod-loading classes were already in the collection.
3. Added `[Collection("NativeWorld")]` to those four classes.
4. `ModDependenciesCacheTests.NewRoot` now uses `CorpusCopy.RunRoot`, not `Path.GetTempPath()`.
5. `ModDependencies.SaveCache`: unique temp name per write, retry of the replace (up to four retries, 20 ms steps) on `IOException`, temp removed in `finally`.
6. Checked the other temp users in the assembly (`GameDatabaseFilesTests`, `NearFutureReactorTests`, `ModHintTriggerTests`): none touches this class's folders, so they were left alone.
7. Reproduction: the flake did not recur in the local runs (see 8), so the before-state was not reproduced in this session; the mechanism is the shared static state described in the plan.
10. Not part of this plan, found while running the quick tier: `GameSettingsValuesTests.Every_numeric_or_flag_field_that_the_install_names_holds_the_install_value` fails on this machine. The install it finds (`PERIAPSIS_KSP_INSTALL`, the reference install) has no `settings.cfg` in its root, and the stub's `ReadInstallSettings` returns null for it, so the assertion at its line 114 fails. It failed the same way before this change. Left as is.
8. Pass counts (after the change, 0 build warnings and 0 errors on `Periapsis.ModHost.Native.Tests` with `--no-incremental`):
   - `ModDependenciesCacheTests` alone: 2 of 2 passed (one run).
   - `Periapsis.ModHost.Native.Tests` quick tier, five runs: `ModDependenciesCacheTests` passed in all five; the project's total was 681 passed, 8 skipped, 1 failed each time, the failure being `GameSettingsValuesTests.Every_numeric_or_flag_field_that_the_install_names_holds_the_install_value` (see 10).
   - Full `Periapsis.sln` quick tier, two runs: Data 1406 of 1406 passed (both runs); Sim 6384 passed, 1 skipped (both runs); modhost 681 of 690 (both runs, the same one failure).
   - The flake itself did not recur in those runs, and was not reproduced before the change either (the pre-change modhost run also passed the class).
9. `known-bugs.md` had no entry for this flake; nothing deleted.
