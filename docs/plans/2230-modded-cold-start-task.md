# Plan 2230 task: the stock colour maps decoded ahead

Plan: `2230-modded-cold-start.md`.

- [x] Measure the modded cold start with `-harness loading`, the native host on and 46 mod folders (baseline `origin/main`, one run; branch, three runs).
- [x] Find the largest main-thread unit of the mod start: the `Loading the surface map` units (`ScaledSpaceTextures.For`, the BC7 decode).
- [x] `ScaledSpaceTextures.WarmStockMaps` (one worker, in mod-start order), called from `NativeModuleProvider.InstallIfEnabled`; `For` waits for the decoded pixels and makes the texture on the calling thread.
- [x] `ScaledSpaceTexturesTests` (2 tests).
- [x] Known-bugs entry narrowed (colour-map sentence removed; Laythe's remaining wait and the install call's cause written down).
- [x] Quick tier (`dotnet test Periapsis.sln --no-build --filter "Tier!=Install&Tier!=Slow"`): Data 1405 passed, Sim 6384 passed (1 skipped), ModHost 681 passed (8 skipped); targeted `ScaledSpaceTexturesTests` 2 and `NativeModDefaultTests` 6 pass.
- [x] `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors; `godot/Periapsis.Godot.csproj`: 0 warnings, 0 errors.
- [x] Commit on the branch (no push).
- [ ] Not done: BC7 row-parallel decode (would remove Laythe's 1.9 s wait); the install call's overlay copy is harness-only by code reading, not measured for a player start.
