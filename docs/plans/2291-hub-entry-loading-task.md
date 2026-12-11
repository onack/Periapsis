# Plan 2291 task: the modded space-centre entry under the loading screen (record)

Companion to `2291-hub-entry-loading.md`. Branch `2291-hub-entry-loading` (worktree `C:/tmp/w2291-load`, from `origin/main` 15d20968); the
baseline is a detached worktree of the same commit (`C:/tmp/w2291-base`, with the timing probes only). Both worktrees and the private mod copy
are removed at the end of the run; the run folders stay in `C:/tmp/2291-runs/`.

## Steps taken

1. Read AGENTS.md (performance sections), plans 2281 and 2283 with their task docs, and the known-bugs entry.
2. Traced the load: `Boot.LoadSteps` (startInHub branch), `Boot.ModStartSteps`, `EnterHub`, `NativeModuleProvider.EnterScene`/`StartScene`
   (the `world.Tick` is the Start pass), `Boot.WatchReady`, `BootFlow.FinishLoading`. The loading screen is up through the Start pass.
3. Redid the row-parallel RGB24 conversion in `BundleTextures.Pixels` (format 3; 2281's patch is gone) and a unit test (bit-identical to the
   per-pixel rule, three sizes).
4. Added the named step `Entering the space centre` before `EnterHub`.
5. Timing probes (temporary, both trees, identical): wall-clock gaps between `BootFlow._Process` calls under the screen; the screen's `Finish`
   time; attribution of the advance and the first `Boot._Process` frame. The engine's `delta` is clamped, so the first probe read a 28 s frame
   as 131 ms; the probe was replaced by wall-clock gaps. A first probe build failed to compile (`ulong` against `long`) and its first run was
   discarded; the baseline run of that build was discarded too.
6. Runs: the `-harness loading` scenario, three alternating baseline and branch pairs, plus one attribution run. The `-harness boot` route does
   not show the screen (scripted runs have it off unless `PERIAPSIS_LOADING=on`), and with the screen on it loads the flight, not the hub
   (`enteredHub: false`), so it was not used for the timings.
7. Removed the probes from the branch (the two files restored from `origin/main`, the attribution lines by hand); the branch's diff is the
   three product files and the two docs. Rebuilt the godot head: 0 errors, 0 warnings.
8. Quick tier: three `Passed!` lines (before the probes; the Godot head is not part of the test projects).

## Notes for the next agent

- A `[t2291]` probe in `BootFlow._Process` only fires when `BootFlow` processes a frame; the gap measure is what names the freeze.
- `Remove-Item` and `git worktree remove` must each be their own shell step (the guard refuses a chain).
- A Godot run's log is in its run folder (`--log-file`); the harness JSON is `harness-loading.json` there.
- The machine ran other agents' work during these runs (plan 2290 alternated with them): the longest mod unit moved by up to 30 % between
  pairs, so the table in the plan doc is the spread, not a single figure.
