# Plan 2295 task: CPU trace of the planetary start (record)

Companion to `2295-injector-trace.md`. Branch `2295-injector-trace` (worktree `C:/tmp/w2295-trace`, from `origin/main` 5b1d0fb3); the baseline
is a detached worktree of the same commit (`C:/tmp/w2295-base`, built, no change). The private mod copy `C:/tmp/2295-modcopy` (a robocopy of
`C:/tmp/ksp-modtest-copy`, 9.4 GB), the run folders `C:/tmp/2295-runs/`, the sampler `C:/tmp/2295-tools` and both worktrees are removed at the
end of the run, each with its own command.

## Steps taken

1. `dotnet tool install dotnet-trace --tool-path C:\tmp\2295-tools` (10.0.750501). `collect --profile cpu-sampling` is refused on this host;
   the run used `--providers Microsoft-DotNETCore-SampleProfiler:0x0:5,Microsoft-Windows-DotNETRuntime:0x10:5` (the JIT keyword, so the
   methods get names).
2. The traced run (`t3`) attached to the engine child of the launched console wrapper, found by parent process id. An earlier attempt picked
   the owner's editor process by name; see the plan doc.
3. `dotnet-trace convert --format speedscope` on `t3/trace.nettrace` (157 MB; the converter warns of a "potentially broken trace", the main
   thread's events are complete). The main thread is the profile holding the `Kopernicus.Injector.Awake` events (profile 0, 502,898 events).
   Exclusive and inclusive time per frame over the Awake window were computed with two PowerShell scripts in the session scratchpad.
   `dotnet-trace report topN` failed with "Read past end of stream" on the same file.
4. Stand-in experiments on the branch and baseline, one launch at a time, each with fresh temp roots (table in the plan doc):
   B1 base, E1 base + `DOTNET_TC_CallCountingDelayMs=0`, T1 branch (AggressiveOptimization on `NativeArray` accessors), X1 branch
   (`IJobParallelFor.Schedule` on `Parallel.For`, reverted). The branch was reverted to `origin/main` for the commit.
5. Checks on the final branch state: `dotnet build godot/Periapsis.Godot.csproj --no-incremental` 0 warnings, 0 errors. Quick tier
   `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: `Passed! 709/9 skipped (ModHost.Native)`, `1067 (Data)`, `5480 (Sim)`,
   0 failed.

## Command shape (one run)

`godot.windows.editor.double.x86_64.llvm.mono.console.exe --path <worktree>\godot --audio-driver Dummy --log-file <run>\godot.log -- -harness loading
-loading-menu-wait 10 -install C:\tmp\2295-modcopy -mods <59 folders> -saves <run>\saves -content-settings <run>\content-settings.json
-game-settings <run>\game-settings.json -out <run>`, with `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_MENU_SCENE=on`, `PERIAPSIS_QUALITY=0`,
`PERIAPSIS_MOD_START_UNITS=1` (and the extra variable in E1/T1-style runs). Never `-foreground`. The planetary unit is the log line
`mod start: unit Starting the planetary system ... ms`.

## Not run

- Three alternating baseline/branch runs for each variant: only the single runs above. A shipped fix needs them (plan 2295's brief); none was
  shipped.
- `dotnet-trace report`, speedscope of the whole run, or a second trace of the branch: not needed for the attribution.
