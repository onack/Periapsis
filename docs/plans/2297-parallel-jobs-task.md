# Plan 2297 task: IJobParallelFor indices on worker threads (record)

Companion to `2297-parallel-jobs.md`. Branch `2297-parallel-jobs` (worktree `C:/tmp/w2297-jobs`, from `origin/main` 0cf5be56). The baseline is a
detached worktree of the same commit (`C:/tmp/w2297-base`, built, no change). Private mod copy `C:/tmp/2297-modcopy` (a robocopy of
`C:/tmp/ksp-modtest-copy`), run folders `C:/tmp/2297-runs/` (B1 to B3, X1 to X3, SS).

## Steps taken

1. Read `AGENTS.md`; read plan 2295 from `origin/main` (the local `main` was behind it). The stand-in is `Unity.Jobs.IJobParallelForExtensions.Schedule`
   in `AeroGeometry.cs`; the NativeArray stand-in is `Jobs.cs`.
2. `JobParallelRun.Run` in `Jobs.cs` (`Parallel.For`, batches for `innerloopBatchCount > 1`, the serial fallback behind `PERIAPSIS_JOBS_SERIAL=1`,
   exception rethrow). `Schedule` calls it. `PinnedArrays.Address` takes a lock.
3. Tests `modhost/Tests/JobParallelForTests.cs` (14 new cases). First run: 24 passed. Then the three nullable warnings in the new test file were
   removed (a generic `WithSerialVariable<T>` and `string?` parameters); re-run 24 passed, no warnings.
4. Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines (Data 1,067; ModHost.Native 723 with 9 skipped;
   Sim 5,484).
5. `dotnet build godot/Periapsis.Godot.csproj --no-incremental` on the branch and the baseline: 0 warnings, 0 errors.
6. Copied the mod set privately with robocopy (PowerShell: Git Bash rewrote `/E`; the first attempt wrote nothing). Byte totals match.
7. Harness: six loading runs, alternating B1, X1, B2, X2, B3, X3, one launch at a time, no frame cap, fresh run folders (`saves`, settings created by
   the harness). Then one `scansat-flight` run on the branch with `-craft C:/tmp/2297-runs/SS/scan.craft` (the scanner craft of
   `ScansatFlightTests`, written to that folder), `-site orbit -orbit-alt 100000`, `--max-fps 30`.
8. Known-bugs cold-start entry: the planetary-start paragraph rewritten to the open items only (the two stub pixel loops).

## Command shape (one run)

`godot.windows.editor.double.x86_64.llvm.mono.console.exe --path <worktree>\godot --audio-driver Dummy --log-file <run>\godot.log -- -harness loading
-loading-menu-wait 10 -install C:/tmp/2297-modcopy -mods <59 folders> -saves <run>\saves -content-settings <run>\content-settings.json
-game-settings <run>\game-settings.json -out <run>`, with `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_MENU_SCENE=on`, `PERIAPSIS_QUALITY=0`,
`PERIAPSIS_MOD_START_UNITS=1`. Never `-foreground`. The planetary unit is the log line `mod start: unit Starting the planetary system ... ms`; the
load is the line `Starting Loading harness': ready in N ms`.

## Not done

- The `IJobParallelForExtensions.Run` stub (an empty member; see the plan's "Not changed").
- A three-run comparison for the scansat-flight run: one run only (it is a check of the biome maps, not a timing).
- The owner's own Godot editor was not attached to or touched. No process was stopped other than the harness runs this agent started.
