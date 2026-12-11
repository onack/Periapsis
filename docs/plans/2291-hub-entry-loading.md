# Plan 2291: the modded space-centre entry under the loading screen

**Status:** branch `2291-hub-entry-loading` (from `origin/main` 15d20968). Two product changes are kept, neither removes the long frame: the
row-parallel RGB24 decode (plan 2281's, redone) and one loading step named before the hub's frame. The frozen frame is **not** shortened.
Not pushed.

**Fixes:** the known-bugs entry "Entering the space centre with mods" loses its clause "a row-parallel RGB24 decode" from the 2281 "not kept"
list (it is kept now). Its open lines stay.

## Question 1: is the hub frame drawn, or does the loading screen cover it?

The loading screen covers it, and the screen does not end before the Start pass. The chain, from the code:

- A new game from the menu starts `BootFlow.StartFlight` with a staged `LoadingScreen` (`BootFlow.cs`, `Boot.Loading`).
- `Boot.LoadSteps()` runs under `LoadingScreen.Drive`. Its startInHub branch runs `ModStartSteps` (the world start, the terrain, a slice
  at a time) and then `EnterHub()` in the advance after the last step (`Boot.cs`, `Hub/Boot.Hub.cs`).
- `EnterHub` -> `EnterModScene(SpaceCentre)` -> `NativeModuleProvider.EnterScene` -> `StartScene`, whose `world.Tick(0.02)` is the mods' Start
  pass (`mod.phase.start-check`).
- The screen is finished in `Boot.WatchReady` -> `Ready` -> `BootFlow.FinishLoading`, after the load and the scene's readiness. So the
  Start pass runs with the screen up.

What the player sees: the main thread is blocked for the whole frame, so the window keeps the last picture the screen drew (its step
text and bar), frozen. The frame is under the screen, not after it. Nothing draws during the freeze, so a loading screen can name the
work but cannot animate through it.

Measured (the loading-harness run below): the frozen gap under the screen, from the end of the last mod slice to the next frame, is 6.3 to
8.4 s. Attribution run (`m3-attr-load`, probes on the branch, not committed): the advance that runs `EnterHub` is 1.7 s, and the first
`Boot.ProcessFrame` after the load (`_watchReady` true, `_loadingHold` true) is 5.2 s; the bodies' and the space centre's set-up
print there (`body 'Eve': ...`, `pad built`), and the autosave of the new game runs in the same frame. Not attributed further.

The longest frame of the whole new-game load is not the hub frame. `Starting the planetary system` (one mod unit, the planetary system's
addons) is one frame of 22.9 to 29.9 s in all six runs, also under the screen. It cannot be sliced by `StagedWork.RunSlice` (one unit).

## Changes kept

1. **Row-parallel RGB24 decode** (`data/Bundles/BundleTextures.cs`, format 3). An image of 262,144 pixels or more is converted in 65,536-pixel
   blocks on the thread pool (`Parallel.For`); each pixel is written by one block, so the bytes are the serial loop's. Smaller images keep the
   serial loop (`Rgb24ToRgba`). Test: `BundleTextureDecodeTests.An_rgb24_image_converts_to_the_same_bytes_as_the_per_pixel_rule`
   (4x4 serial, 512x512 whole blocks, 600x500 with a partial last block; a short block is still refused). Plan 2281 measured the main-thread
   decode of the SCAN UI loader fall from 0.4 s to under 0.01 s; the frame did not move in its runs.
2. **A named step before the hub's frame** (`godot/Scripts/Boot.cs`, startInHub): `yield return new LoadStep(0.97, "Entering the space centre")`
   before `EnterHub()`. The screen then draws the words before the frame is spent, instead of the last mod unit's label. Text only: the
   order of every call is unchanged. The `#PERI_boot_entering_the_space_centre` string already exists.

The timing probes (`[t2291]` lines in `BootFlow._Process`, `LoadingScreen.Finish`, `LoadingScreen._Process` and `Boot._Process`) are
not in the branch; they were applied to both worktrees for the runs and removed before the commit.

## Measurement

Method: `-harness loading -loading-menu-wait 10` (menu, new game, hub, the assembly building, a launch, back, Continue), the 58-mod set
(`C:/tmp/2291-seed/game.json`, the mod list of the 2269 seed), `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_MENU_SCENE=on`, `PERIAPSIS_QUALITY=0`,
`PERIAPSIS_LOADING` unset (the scenario turns the screen on). `--audio-driver Dummy`, `--log-file` in each run folder, fresh `-saves`,
`-content-settings` and `-game-settings` per run. **No `--max-fps` cap: frame-time runs.** Installs: a private robocopy of the shared copy
(`C:/tmp/2291-modcopy`, 13,195 files, deleted at the end). One launch at a time. The machine was shared with other agents (plan 2290 ran
alternately), so the spread is wide.

Probe (temporary, identical in both trees, never committed): a wall-clock gap between two `BootFlow._Process` calls printed when it is 100 ms
or more, with the loading screen's state; the loading screen's `Finish` time. The engine's `delta` is clamped, so it cannot be used
(a 28 s frame read as 131 ms).

| Pair | Build | `EnterHub` ms | Hub-window max gap under the screen (ms) | Max gap in the 3 s after the screen ends (ms) | Longest mod unit (ms, under the screen) |
|---|---|---|---|---|---|
| 1 | baseline (origin/main 15d20968) | 2,015 | 7,943 | 127 | 29,852 |
| 1 | branch | 2,113 | 7,773 | 101 | 22,934 |
| 2 | baseline | 2,134 | 7,704 | 116 | 23,674 |
| 2 | branch | 2,094 | 6,277 | 144 | 23,189 |
| 3 | baseline | 2,033 | 8,436 | 179 | 24,884 |
| 3 | branch | 1,908 | 7,429 | 119 | 25,317 |

Means: `EnterHub` baseline 2,061 ms, branch 2,038 ms (ratio 0.99). Hub-window gap baseline 8,028 ms, branch 7,160 ms (ratio 0.89, a
11 % difference: under the 15 % noise line, so not counted as a change). Max gap after the screen ends: baseline 141 ms, branch 121 ms
(both ~0.1 s: no visible frozen frame after the screen).

Pictures: the screen is up through the load (`C:/tmp/2291-runs/m2-load-3/loading-hub-2.png`, "Starting Loading harness, Loading the game's data,
35 %"; `C:/tmp/2291-runs/hub-L2/loading-hub-3.png`, "Building the space centre, 80 %"). No picture was taken during the frozen frame itself:
the window cannot be captured while the main thread is blocked.

The owner's 3 to 6 s is not reproduced on this machine: the hub frame is 1.9 to 2.1 s, the frozen gap under the screen 6.3 to 8.4 s.

## Verification

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental` on the branch: 0 errors, 0 warnings (after the probes were removed).
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): three `Passed!` lines: ModHost.Native 709 passed, 9 skipped;
  Data 1,067; Sim 5,477.
- The decode test class: 6 passed (`--filter BundleTextureDecodeTests`).
- No wall-clock assertion is added.

## Open

- The frozen frame under the screen, 6 to 8 s: the hub's `EnterHub` (1.9 to 2.1 s) plus the first `Boot.ProcessFrame` after the load (about
  5 s, not attributed: the bodies' and the space centre's set-up, the autosave). A split needs a yield between them, and an attribution of the
  5 s; the first is a load-order change to test, not a text change.
- `Starting the planetary system` is one frame of 23 to 30 s (the largest in every run). It is a single mod unit, so `StagedWork` cannot
  slice it; the cause is not attributed (the addons' Awake under the planetary-system spawn).
- The scene's Start pass (2 s here, FAR's voxel pool inside) stays one frame: plan 2281's open item, an ordering change.
