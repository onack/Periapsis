# Plan 2292 task: the planetary system's start (record)

Companion to `2292-planetary-start.md`. Branch `2292-planetary-start` (worktree `C:/tmp/w2292-planet`, from `origin/main` 3ed5c7d8); the
baseline is a detached worktree of the same commit (`C:/tmp/w2292-base`). The private mod copy `C:/tmp/2292-modcopy` (robocopy of
`C:/tmp/ksp-modtest-copy`, 13,195 files), the run folders `C:/tmp/w2292-runs/` and the two worktrees are removed at the end of the run.

## Steps taken

1. Read AGENTS.md (performance sections), plan 2291 (on `origin/main`; the local `main` checkout is behind) and the known-bugs entry
   "A modded cold start".
2. Found the unit: `SpawnPSystemSteps` in `modhost/Runtime/NativeModuleProvider.cs`, the `PlanetarySystem` step with index 2 of 3, text
   "Starting the planetary system" (`godot/Scripts/Hub/Boot.ModScenes.cs`).
3. Probes (temporary, identical in both worktrees, never committed): per-addon time and allocation in `NativeModLoader.StartAddons`
   (PSystemSpawn only); stage time and allocation in `SpawnPSystemSteps`; a `Probe2292` class (begin/end counters, dump) with wrappers on
   `Texture2D` pixel methods, the `Object.Instantiate` clone helper, `Object.FindAll`, `Object.FindObjectsOfType<T>` and
   `GameObject.AddComponent` (by type name); a GC probe (pause, collection counts) over the stage.
   The first probes wrote to the engine's console (`Console.Error`), which the run's log does not keep: they were moved to a file
   (`C:/tmp/w2292-runs/probe.txt`). The baseline worktree got the same files copied from the branch.
4. Build fixes on the way: a conditional-expression type error in the `GetPixel` probe (`Color r` typed).
5. Runs (`-harness loading -loading-menu-wait 10`, the 58-mod set from the 2291 seed `game.json`, `--audio-driver Dummy`, `--log-file` per run,
   fresh `-saves`, `-content-settings`, `-game-settings` per run, no fps cap, installs `C:/tmp/2292-modcopy` through `-install`, one launch at a time):
   b1 (baseline), p1 to p6 (branch with the probe versions above). Table in the plan doc. p2 exited with code 1 while its harness JSON says
   `passed: true`; not investigated.
6. Found the cause: the Awake of `Kopernicus.Injector` (`StartAddons` for PSystemSpawn), with 3,651 components added inside it. The probes
   cut 15 `GetPixels32` copies (2.5 to 3.0 s) and ruled out GC (43 ms), components, searches and clones. About 22 to 25 s is not attributed.
7. Decided not to change product code: the frame is one mod call (no `StagedWork` split), cannot move to a worker (engine API on the main
   thread), and the one cost we can name (the pixel copies) is 9 % of the step and the mod holds the arrays. The plan says so.
8. Removed the probes: `git checkout -- modhost` in the branch worktree, `Probe2292.cs` deleted (`git status` clean before the docs).
9. Docs: `2292-planetary-start.md`, this file, and the known-bugs entry (the planetary-start bullet now says what the frame is and what is open).
10. Checks: godot build with `--no-incremental` (0 errors, 0 warnings); quick tier (see the plan doc's Verification).

## Notes for the next agent

- The probe output is in `C:/tmp/w2292-runs/probe.txt` only while the run folders exist. Each run's `godot.log` has the mod-start units
  (`PERIAPSIS_MOD_START_UNITS=1`), which is what the step's ms comes from.
- `Console.Error` from the modhost does not reach `godot.log` in these runs; use a file for a probe.
- Monitors on a background run notify on every event; for a long wait, one `until [ -f <json> ]` loop with one arm is enough.
- A probe that wraps a stub method and sums `GC.GetAllocatedBytesForCurrentThread()` adds its own allocation (a few bytes per call); it is fine for
  the 15 `GetPixels32` calls, not for per-texel `GetPixel`.
- The clone probe (`Object.Instantiate`) counts nested clones inside the outer one: its sums are an upper bound.
