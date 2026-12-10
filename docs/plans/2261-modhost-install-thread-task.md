# Plan 2261 task: the mod host's install call

Companion to `2261-modhost-install-thread.md`. Done in this branch; measurements and outcome are in the plan.

## Steps taken

1. Worktree `C:/tmp/w2261-inst` (branch `2261-modhost-install-thread` from origin/main c2afd8b8, `godot/.nuget-local` copied in, `core.hooksPath` set). Baseline worktree `C:/tmp/w2261-base` (detached origin/main) for the unmodified harness run.
2. Read the cold-start entry, plans 2193 and 2238 and the install path (`NativeModuleProvider.InstallIfEnabled`, the constructor, `ModWriteOverlay.ModsRootFor`/`Seed`, `Boot.cs` load step).
3. Added temporary `[t2261]` timing lines to the install call and the constructor; built the Godot head.
4. Runs (all under `C:/tmp/w2261-runs/`, not in the repo): i1 (branch + timing, harness), b1 (origin/main, harness), p1 (branch + timing, player path: `-install` boot without `-harness`, so no protected install and no overlay copy; killed at 200 s).
5. Removed the timing lines again (the editor, because the shell guard refuses `git checkout --` on a file as a destructive step). `git diff --stat` is empty.
6. Checked the exception groups in b1's log (the top kinds are in the plan).
7. Known-bugs P2 entry rewritten for the measured result (the 4.3 s bullet replaced; the 174 bullet notes the count is not reproduced).

## Checks

- Godot build, `--no-incremental` (after the timing lines were removed): 0 warnings, 0 errors.
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: ModHost.Native 690 passed (8 skipped), Data 1,064 passed, Sim 5,471 passed; three `Passed!` lines, 0 failed.
- No code change, so no new test; the targeted install tests are unchanged.

## Not done

- A code change for the install call: nothing to move (83 ms on a player's path).
- Four alternating runs per side: no candidate change to compare.
- The `ZipStorer` codepage 437 registration (clear and cheap, left open for a follow-up with a test run).
- The `ExternalGui` null reference in the harness load (also on origin/main).
- The 174-exception count.
