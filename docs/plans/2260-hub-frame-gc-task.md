# Plan 2260 task: the modded space-centre frame's gen2 GC and the load's allocation

Companion to `2260-hub-frame-gc.md`. Done on branch `2260-hub-frame-gc` in worktree `C:/tmp/w2260-gc` (from `origin/main` fe272d77); the baseline was a detached worktree of `c2afd8b8` (the 2258 merge), removed after the measurement.

## Steps taken

1. Read `2258-mod-scene-start-frame.md` and `2253-enterhub-frame.md`, and the `EnterHub` / `StartScene` / `ModStartSteps` code they name.
2. Built both trees with `--no-incremental` (0 errors; the instrumented builds had one unused-field warning in the temporary file only).
3. Added temporary instrumentation (not committed; kept as `C:/tmp/w2260-trace.patch` outside the repo): a GC event listener with the reason, depth and thread of each collection, main-thread allocation sampling by type, marks at the hub entry and the scene start, a per-load-step allocation log, and counters for the decodes, the texture reads, the render-texture readbacks and the stubs' component lookups.
4. Measured the baseline (six boot runs with marks, three with the counters): one budget gen2 (AllocSmall, main thread) in the tick every time; 7.7 GB allocated on the main thread before the hub; the tick allocates about 270 MB, of which FAR's part-geometry pairs are 142 MB.
5. Tried, measured, and removed: a full collection as the last loading step; `GCSettings.LatencyMode = SustainedLowLatency` around `EnterHub`. Neither removed the tick's gen2 (details in the plan doc).
6. Ruled out as the main-thread allocator: the colour-map decodes (worker threads), the body texture reads (worker threads), the render-texture readbacks (tens of KB), the component lookups (about 1 ms in total).
7. Removed every temporary change: the branch's tracked files are back at `origin/main` and the diff of the branch is the two plan docs and `docs/plans/known-bugs.md`.

## Checks

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: see the hand-back.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): see the hand-back.
- No wall-clock assertions added or changed.
- Worktrees removed with their own commands; the baseline worktree and the instrumented copies are gone.
