# Plan 2253 task: the modded hub entry

Companion to `2253-enterhub-frame.md`. Done on branch `2253-enterhub-frame` in worktree `C:/tmp/w2253-hub`; baseline in `C:/tmp/w2253-base` (detached `origin/main` with timing laps only).

## Steps taken

1. Measured with temporary `[t2253]` laps in `EnterHub`, `EnterModScene`, `SupplyModSceneBodies`, the native `EnterScene`, `SupplyExternalTerrain` and `EnsureTerrain`. Same laps in the baseline and the branch.
2. Found the frame: the terrain measure in `SupplyModSceneBodies` (3.5 to 5.9 s) and the provider's scene start (2.2 to 4.8 s).
3. Tried a parallel per-row measure in `PeriapsisMeasureRange`: identical state, 93 s instead of 3.5 s. Reverted.
4. Checked the "repeat" hypothesis. The first terrain supply in this path had no hook (flat stand-ins), so the hub's pass was the first real measure: no skip was possible there. The staged start never runs in the harness (the world starts in the install call).
5. Kept: spread the terrain over the loading frames when the world has started (`ModStartSteps`), and skip the hub's repeat when the session's terrain is given (`SupplyModSceneBodies`, `_stagedTerrainSession`).
6. Verified identical terrain state (final per-body dump, `cmp`-identical, 32 bodies) between the baseline and the spread variant.
7. Removed all `[t2253]` laps and the timing-only edits before the commit (`git diff origin/main` lists `godot/Scripts/Hub/Boot.ModScenes.cs` only).
8. `known-bugs.md`: the open "Entering the space centre" clause for `EnterHub` now states the remaining scene start (2.3 to 4.8 s) and drops the stale 1.3 s figure.

## Runs (modded boot load, `C:/tmp/ksp-modtest-copy`, one launch at a time, temp saves copied from the 2238 run's `saves`)

- Baseline: `base-a` 6,190 ms, `base-b` 6,672, `base-c` 7,763 (state dump), `base-d` 9,970, `base-g` 7,003.
- Branch: `hub-b` 5,580 (the first variant, skip not triggered, terrain unchanged), `hub-c` 95,585 (parallel measure, reverted), `hub-d` 4,430 (spread variant, state dump), `hub-e` 5,071, `hub-g` 2,852.
- Stock boot (`-install` the reference install, New Game): baseline `stock-base` 123 ms.
- `PERIAPSIS_LOADING=1` baseline (`base-f`): the staged start still did not run (no `mod start` lines).

## Checks

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Quick tier: see below.
