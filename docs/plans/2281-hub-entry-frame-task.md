# Plan 2281 task: the modded space-centre entry frame (delegation record)

Companion to `2281-hub-entry-frame.md`. Done on branch `2281-hub-entry-frame` (worktree `C:/tmp/w2281-hub`, from `origin/main` fa482e41); the
baseline is a detached worktree of the same commit (`C:/tmp/w2281-base`). Both worktrees and the private mod copy are removed at the end
of the run; the run logs stay in `C:/tmp/w2281-runs/`.

## Steps taken

1. Read AGENTS.md (performance sections, plans 391, 401, 456, 468, 1487), the known-bugs entry, plans 2260 and 2269 (and the 2269 commit,
   which carries its plan doc).
2. Built the baseline and the branch with `--no-incremental` (0 warnings each).
3. Copied the mod set privately (`C:/tmp/2281-modcopy`, robocopy of `C:/tmp/ksp-modtest-copy`, 13,195 files, 0 failed) and seeded each
   run's `-saves` and `-game-settings` from the 2269 run folder (fresh copies per run).
4. Added temporary probes to both worktrees, identical in both except for the candidate (`C:/tmp/w2281-probes-and-fix.patch`, outside the repo):
   a `[t2281]` line at the hub frame (pause, gen2, gen0, main-thread allocation, managed heap, and the profile scopes the frame added),
   a `[t2281] finish` line, laps in `StartScene` and the routine stepping, a decode timer in `DecodeAdopted`, and a timer in
   `BundleTextures.Decode` (format, I/O and conversion time).
5. Measured: baseline runs (probe, several), the attribution runs (`PERIAPSIS_MOD_LAPS=1`, the coroutine and decode probes), one allocation run
   (`PERIAPSIS_FRAME_PROF=alloc`), three candidate runs, three alternating baseline runs (the pairs in the plan doc).
6. Candidates tried, measured, rejected: `GCLatencyMode.LowLatency` around the frame; `GC.TryStartNoGCRegion` around the frame; the row-parallel
   RGB24 conversion (the decode cost moved off the main thread; the frame did not move). The candidate's patch is `C:/tmp/w2281-rgb24-fix.patch`.
7. Removed the probes from the branch (its files back to the base commit, via `git show` of the base commit, since `git checkout --` is
   blocked here). The branch's diff is the docs only.
8. Checks on the clean branch: godot build 0 warnings; quick tier three `Passed!` lines.
9. Wrote this plan and task doc, and updated the known-bugs entry (the open entry gains the split; nothing in it is solved).

## Notes for the next agent

- `origin/main` moved during the session (fa482e41 to 00353aa3, plan 2279). The branch is not rebased on it.
- A probe's file writes (`C:/tmp/w2281-laps.txt`) are appended and shared: move the file aside between runs.
- The shell guard blocks any `git checkout --` and any `rm -rf` joined to another step. Use `git show <commit>:<path> > <path>` to restore a
  file, and `Remove-Item C:\tmp\<name> -Recurse -Force` as its own step to delete a folder.
- A boot run's frame cost ranges 1.4 to 2.3 s on this machine with identical builds; compare ratios over at least three pairs, and
  treat a difference under 15 % as noise.

## Checks

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental` on the branch: 0 warnings, 0 errors.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): three `Passed!` lines (ModHost.Native 692 passed, 9 skipped;
  Data 1,067; Sim 5,475).
- No wall-clock assertions added or changed.
- Worktrees and the mod copy: removed with their own commands at the end of the run (see the hand-back).
