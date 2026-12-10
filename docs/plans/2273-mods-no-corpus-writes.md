# 2273: the install-backed ModHost run must not write into the mod corpus

**Status:** fixed on branch `2273-mods-no-corpus-writes`, committed on the branch, not pushed. The write leak the brief describes did not reproduce on current `origin/main`; the crash that hid it is fixed.
**Fixes:** nothing in known-bugs; the run's one failing test is new to known-bugs (P2).

## Goal

A ModHost install-backed run against the mod corpus writes nothing into the corpus, and the plan-1659 guard reports no "corpus changed" failure.

## Problem

Plan 2255 reported 312 ModHost failures with "the mod corpus was changed during this run" on the shared copy `C:\tmp\ksp-modtest-copy`. The copy then held stray files from that run: 74 ContractConfigurator logs, 38 Kopernicus logs under `Logs/`, `MiniAVC-V2.log`, 5 KerbalEngineer files, a `KSP.log`, a ToolbarControl config and a KerbalAlarmClock settings file, all dated 9 and 10 Dec. 723 log-like files in all sit in the shared copy.

## Diagnosis

- **The write path (not reproduced).** The brief's premise was that a test host lets a mod write into the corpus. The 312-failure run was on commit `11bf2274`. Current `origin/main` routes provider, world and loader writes through `ModWriteOverlay`, and the corpus guard in `modhost/Tests/CorpusGuard.cs` snapshots the corpus at load and after every test. On a private copy (`robocopy` of the shared copy, 13,195 files) a full install-tier run changed 0 of 13,195 entries (sizes and write times, before and after). No corpus-changed failure appeared in any run that executed (see Outcome). The 9 and 10 Dec strays were written by an earlier build, before the current overlay rules. No routing change was made, because no escaping write was found.
- **The defect that hid the run (fixed).** With `PERIAPSIS_MOD_CORPUS` set, the test host crashed before running any test. `CorpusCopy`'s static initialiser (run by the corpus guard's module initialiser) cleans up stale `run-<pid>` folders under `C:\tmp\periapsis-tests`. `IsAlive(pid)` reads `Process.HasExited`, which throws `Win32Exception` (access denied) when a PID now names a process this user cannot open. `IsAlive` caught only `ArgumentException` and `InvalidOperationException`, so the exception escaped the initialiser: `TypeInitializationException`, "Test host process crashed", 0 tests run. Whether it fired depended on which PIDs the stale folders held, which is why the same command discovered 302, 15, 0 or 301 tests on different runs. The earlier "312 corpus changed" run is a separate event (plan 2255 records it at `11bf2274`).

## Solution

- `modhost/Tests/CorpusCopy.cs`: `IsAlive` treats `Win32Exception` as alive (the process exists; the folder is kept). This is test-only code; nothing a mod reads or writes changes.

Rejected: rerouting mod writes. No write escaped the overlay in any executed run, so a change there would be a guess. Deleting the shared copy's strays: the orchestrator decides (brief).

## File Changes Summary

| File | Change |
|------|--------|
| `modhost/Tests/CorpusCopy.cs` | `IsAlive` catches `Win32Exception` and reports the process alive |
| `docs/plans/known-bugs.md` | new P2 entry: the Firespitter biplane gear wheel spec test fails (one failure of the install run) |
| `docs/plans/2273-mods-no-corpus-writes.md` | this plan |
| `docs/plans/2273-mods-no-corpus-writes-task.md` | task brief and checks |

## Outcome

Numbers are from the worktree at `bf11ed47` plus this branch's change.

- **Full install tier on the private copy, with the fix** (`dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj --filter "Tier=Install"`, `PERIAPSIS_MOD_CORPUS` and `PERIAPSIS_KSP_INSTALL` set): **Total 301, Passed 292, Skipped 8, Failed 1** (42 min 33 s). The failure is `FirespitterWheelFromDllTests.Biplane_gear_wheel_collider_gives_its_wheel_spec`, the same test that failed in the baseline run before the fix. The corpus snapshot: **0 entries changed** (13,195 files, before and after). **0 "corpus was changed" messages.**
- The same run before the fix: Total 301, Passed 292, Skipped 8, Failed 1, 0 corpus-changed (1 h 3 min). The forward-slash form `C:/tmp/...` of the corpus variable crashed discovery the same way until the fix (see Diagnosis).
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): three `Passed!` lines. Data 1064 passed, ModHost.Native 690 passed and 9 skipped (699), Sim 5471 passed. 0 failed.
- Build: `godot/Periapsis.Godot.csproj` 0 warnings, 0 errors. The ModHost test project built with `--no-incremental` at 0 warnings.

## Still open

- The 312-failure run's write path is not reproduced on current `origin/main`. If a corpus-changed failure returns on a shared-copy run, the guard names the file; reroute that path through `ModWriteOverlay`.
- The shared copy `C:\tmp\ksp-modtest-copy` still holds its 723 stray log-like files (list in the task doc). The orchestrator decides whether to clean them.
- The Firespitter test: known-bugs P2.
