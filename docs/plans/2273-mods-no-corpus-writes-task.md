# 2273 task: no corpus writes from the install-backed ModHost run

Plan: `2273-mods-no-corpus-writes.md`. Branch `2273-mods-no-corpus-writes` from `origin/main`.

## Brief

1. Private copy of the shared mod corpus, listed against a fresh snapshot.
2. Find where the test host lets a mod write into the corpus and route it to a per-run overlay. Do not change what mods read.
3. Prove it: snapshot the corpus (sizes and write times), run the install-backed ModHost tests against a private copy, show the snapshot unchanged and 0 "corpus changed" failures, with pass and fail counts.
4. Do not clean the shared copy's stray files; list them.

## Work

- Worktree `<repo>/../w2273-corpus` (`C:/tmp/w2273-corpus`); `godot/.nuget-local` copied in. The main checkout was not touched.
- Private copy: `C:/tmp/2273-modcopy` (robocopy of the shared copy, 13,195 files, deleted at the end).
- Snapshots of the private copy (path, length, write time) before and after each run: 13,195 entries each time. Changed: 0 in every executed run.
- Stray files in the shared copy (`C:/tmp/ksp-modtest-copy`), not touched: 723 log-like files (`PluginData`, `log`, `Logs`, `Settings`, `*.log`, `KSP.log`), of which 121 were written on 9 and 10 Dec by a run of commit `11bf2274` era code: 74 `GameData/ContractConfigurator/log/...`, 38 `Logs/Kopernicus/...` (incl. `Squad/`), `Logs/MiniAVC-V2.log`, 5 `GameData/KerbalEngineer/...`, `GameData/001_ToolbarControl/PluginData/ToolbarControl.cfg`, `GameData/TriggerTech/KerbalAlarmClock/Plugins/PluginData/settings.cfg`, `KSP.log`. The other 602 are older (Oct to Dec); largest groups: `GameData/*/PluginData` (418 in all), `ContractConfigurator/log` (89), `TriggerTech/KerbalAlarmClock` (87), `Logs` (39).
- Found: `CorpusCopy.IsAlive` let `Win32Exception` escape, which crashed the test host before any test ran (0 or 15 of 302 tests discovered). Fixed.

## Checks

| Check | Command | Result |
|-------|---------|--------|
| Install tier, private copy, after fix | `dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj --filter "Tier=Install"` with `PERIAPSIS_MOD_CORPUS=C:\tmp\2273-modcopy`, `PERIAPSIS_KSP_INSTALL=<install>` | Total 301: 292 passed, 8 skipped, 1 failed (Firespitter biplane wheel spec, known-bugs P2). 0 corpus-changed. Snapshot 0 changed. 42 min 33 s |
| Install tier, before fix | same command, earlier run | Total 301: 292 passed, 8 skipped, 1 failed. 0 corpus-changed. 1 h 3 min |
| Quick tier | `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` | three `Passed!`: Data 1064, ModHost.Native 690 (9 skipped), Sim 5471. 0 failed |
| ModHost test build | `dotnet build ... --no-incremental` | 0 warnings, 0 errors |
| Godot build | `dotnet build godot/Periapsis.Godot.csproj --no-incremental` | 0 warnings, 0 errors |

## Commit

Committed on `2273-mods-no-corpus-writes` as the brief asked, not pushed. The commit holds `modhost/Tests/CorpusCopy.cs`, `docs/plans/known-bugs.md` and the two plan docs. The copied `godot/.nuget-local` stays untracked.
