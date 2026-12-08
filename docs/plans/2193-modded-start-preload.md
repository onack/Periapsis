# Plan 2193: start the mods' load on a pool thread before the first loader call

Branch `2193-modded-start-preload` (from `origin/main` 2aee4f58). Known-bugs entry: "A modded cold start is 31 to 35 s ...".

## Problem

On the 59-folder modded set, the first load spends about 5.9 s in one call: `WheelPartData.BuildByPartName` (lap `wheel data`) reaches `NativeModuleProvider.ColliderWheelOf`, which calls `LoadedLoader()`, the native layer's whole load of the mods' DLLs. The candidate was to start that load on a pool thread while the menu is up, so the session task finds it done.

## Change tried (not committed)

`NativeModuleProvider`: the load moved into a task (`StartLoaderPreload()`, started at the end of `InstallIfEnabled`). `LoadedLoader()` waits on that task, keeps `_loader` set only on the caller's thread under a lock, and logs failures there as before. A temporary stopwatch printed the install's split. Build: 0 errors, 0 warnings. The diff is kept outside the repo (not committed, reverted).

## Measurement

`-harness loading -loading-menu-wait 15 -quality 0 --max-fps 30 --audio-driver Dummy`, `PERIAPSIS_MODHOST_NATIVE=1`, `-mods` = the 59 folders of the modded copy's `GameData` (all but `Squad`; 58 loaded), fresh temporary `-saves`, `-content-settings`, `-game-settings`. Baseline is `origin/main` in a detached worktree, run alternately. The machine was heavily loaded by other agents during every run, so numbers are noisy.

| Run | Install call, main thread (ms) | Session task (ms) | Wheel data lap (ms) | Whole load, "Starting Loading harness" (ms) |
|---|---|---|---|---|
| base1, fresh overlay | 16,414 | 5,335 | 3,984 | 93,539 |
| branch br1, fresh overlay | 14,900 | 4,369 | 3,237 | 82,471 |
| base2, seeded overlay | 7,694 | 11,687 | n/a | 57,488 |
| branch br2, seeded overlay | 8,451 | 15,636 | n/a | 63,345 |
| base3, seeded overlay | 7,778 | 12,862 | n/a | 56,234 |
| branch br3, seeded overlay | 6,995 | 14,580 | n/a | 69,171 |

Seeded means: baseline 56.9 s, branch 66.3 s. Fresh-overlay pair: branch 11 s faster, one pair only. No consistent gain.

## Finding: most of the main-thread install call is an overlay copy

`NativeModuleProvider`'s constructor calls `ModWriteOverlay.ModsRootFor`. With the install protected (every harness run), that copies the mod folders into `<saves>-mod-overlay`. A fresh `-saves` means a fresh copy: 659 MB, which is most of the 15 to 16 s install call. Pre-seeding the overlay (copied in before launch, outside the timed run) cut that to 7 to 8 s, which is still the constructor. A player's install is not protected and has no overlay, so this cost is a harness artefact, not the owner's cold start. The 4.3 s in the known-bugs entry was measured under a different overlay state and was not reproduced as a separate cost.

## Why the change does not help

The session task's first call (`wheel data`) waits for the loader, and the loader starts only when the constructor ends. The remaining work between that point and the wheel call is about zero, so there is no overlap to gain. The branch's session task was slower in the seeded runs (14.6 to 15.6 s against 11.7 to 12.9 s), likely from contention with the main thread on a loaded machine.

## Outcome

No change committed. The gain the candidate needs comes from starting the load before the constructor, which means at menu time. That needs the constructor's side effects (overlay copy, `WheelPartData.ColliderWheelSource`, `GameHooks` and `ExternalModules.Provider` statics) to run off the main thread while the menu reads the same statics. A folder-list change on the mods page would also make a menu-time provider stale. Not built; see known-bugs.

## Fixes

Nothing fixed. The known-bugs entry keeps the cold-start item open and records the overlay-copy finding.
