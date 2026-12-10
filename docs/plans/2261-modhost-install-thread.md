# Plan 2261: the mod host's install call on the main thread (measured; no code change)

**Status:** branch `2261-modhost-install-thread` (from `origin/main` c2afd8b8). Diagnosis only: the measurement shows the 4.3 s is not on a player's path, so there is nothing to move off the main thread. Known-bugs entry updated.

## Problem

Known-bugs P2 "A modded cold start is about 31 to 35 s" said `NativeModuleProvider.InstallIfEnabled` takes 4.3 s on the main thread during the loading step "Loading the game's data", which freezes the loading screen. Plan 2193 found that most of the install call is an overlay copy, and plan 2238 left the call alone. This plan asked where the 4.3 s goes on a player's path (no `PERIAPSIS_MOD_CORPUS` overlay copy), then to move what can safely move.

## What the install call is (code)

`godot/Scripts/Boot.cs` (the load step, around line 837) times `NativeModuleProvider.InstallIfEnabled(roots.InstallRoot, ModSelection.Loaded?.Folders)`. The call does, in order:

1. `NativeBodySources.InstallIfEnabled`: registers `KopernicusBodies` and `EveOverlays` (constructors are empty).
2. `ResolveFolders` (and `OrderFolders` when `PERIAPSIS_MODHOST_NATIVE_MODS` is set).
3. `new NativeModuleProvider(installRoot, folders)`: its constructor calls `ModWriteOverlay.ModsRootFor`. When the install is protected, that calls `ModWriteOverlay.Seed`, which copies every mod folder into `<saves>-mod-overlay` (`CopyIfNewer` per file, once per process). When the install is not protected, it does nothing.
4. `ScaledSpaceTextures.WarmStockMaps`: queues the stock colour-map decodes on a worker.

The install is protected (`ProtectHarnessInstall`, Boot.cs) whenever a `-harness` scenario runs. So a harness run always pays step 3's copy; a player's run does not (`IsProtected` is false unless `PERIAPSIS_MOD_CORPUS` names the install).

## Measurements

Temporary `[t2261]` timing lines, the branch worktree, `-harness loading -loading-menu-wait 15 -quality 0 --max-fps 30 --audio-driver Dummy`, `PERIAPSIS_MODHOST_NATIVE=1`, `-install C:/tmp/ksp-modtest-copy` (the shared copy), `-mods` = the 59 folders of its `GameData` except `Squad`, fresh temporary `-saves`, `-content-settings`, `-game-settings`. Lines removed again before commit.

| Run | State | Install call (ms) | of which `ModsRootFor` (overlay seed) (ms) | Bodies / folders / warm maps (ms) | Session task (ms) | Exit |
|---|---|---|---|---|---|---|
| i1 | branch + timing, harness | 25,194 | 25,151 | 4 / 0 / 6 | 9,969 | 1 (see below) |
| b1 | origin/main, harness | 25,383 | not timed | not timed | 7,403 | 0 |
| p1 | branch + timing, player path (no harness, `-install` boot, no overlay) | 83 | 1 | 15 / 15 / 14 | 47,049 (flight boot, no loading screen; not comparable) | 0 (killed at 200 s) |

Reading:

- **Harness:** 25.2 to 25.4 s, and 25.15 s of i1's 25.19 s is the overlay copy. The known-bugs "4.3 s" was measured under a different overlay state (plan 2230 saw 19.5 to 35 s here, plan 2193 7 to 16 s); the copy's size depends on the saves folder being fresh.
- **Player path:** 83 ms. Constructor 52 ms, of which the overlay step is 1 ms, and the stock colour-map queue 14 ms. Nothing is worth moving off the main thread for the install call.
- The 4.3 s claim therefore does not describe a player's start. The remaining player-path load time is in the other laps (session task, the mod start, the read-ahead), which the known-bugs entry lists.

## Runs and their checks

- Two harness runs per side (i1 and b1). The planned alternation of at least four runs per side was not done: no candidate change exists, so there is no branch to compare. The two harness runs agree to 0.2 s on the install call (25.19 and 25.38 s).
- One player-path run (p1). The branch's install code is identical to origin/main, so this stands for both.

## A load failure that is not ours

Both harness runs logged `load failed (loading-harness/persistent): NullReferenceException` at `Boot.cs:1091` (`_hud.ExternalGui!.PartPictureMaker`: `ExternalGui` is null), after a `FerramAerospaceResearch` `MainThread.StartCoroutine` null reference on save. b1 (origin/main, no timing lines) logs the same `load failed` NRE, so it is not from the timing lines. The harness exits 1 for i1 and 0 for b1; the load step line is logged before the failure in both. Not investigated further here; open.

## Exceptions at start (top kinds, from the complete run b1's log)

The `Godot` log only carries the first line of each logged group (the rest are counted by the mod host), so the 174 count is not reproduced: the harness report does not carry it, and the groups below are what the log shows.

| Count (logged) | Kind | Stand-in gap? |
|---|---|---|
| 11 (one per file) | ReStock: `No files found matching url Squad/...` (stock `.dds` names the content side does not expose through the stand-in's texture lookup) | Probably, not cheap: texture lookup of stock parts |
| 4 | Kopernicus: `No main menu object!` | Probably: the start menu's object the stand-in does not provide; not cheap |
| 3 | `TypeInitializationException` in `System.IO.Compression.ZipStorer` (`No data is available for encoding 437`) | Yes, clear: .NET has no codepage 437 without `CodePagesEncodingProvider`; a one-line registration if the package is available. Not done: needs the package check and a test run; left open |
| 3 | NullReferenceException in FAR's `MainThread.StartCoroutine` from its save (`SaveConfigs`) | Probably: the stand-in's coroutine host is missing when a scenario saves; not cheap |
| 1 each | KSPTextureLoader `DebugUIManager`, B9TankSettings "tank type already exists" (x3) | No (harmless) |

No stand-in gap was fixed in this plan.

## Outcome

- No code change: the install call is 83 ms on a player's path. The known-bugs entry now says so; the harness overlay copy stays as an open harness-timing item.
- Open: the `ZipStorer` codepage gap (clear, cheap, next candidate); the `ExternalGui` null reference in the harness load (pre-existing on origin/main); the 174 exception count (not reproduced).
