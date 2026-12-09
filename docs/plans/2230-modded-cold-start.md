# Plan 2230: the modded cold start's main-thread map decode

**Branch:** `2230-modded-cold-start` (from `origin/main` 39d2be74). Task doc: `2230-modded-cold-start-task.md`. Not pushed, not merged.
**Known-bugs entry:** "A modded cold start is 31 to 35 s ..." (narrowed, see below). **Follows:** plans 2095, 2097, 2098, 2099 (the staged mod start), 2193 (no gain from a preload thread), 2223 (the save resume's ~65 s session task).

## Problem

Measured with `-harness loading -loading-menu-wait 15 -quality 0 --max-fps 30 --audio-driver Dummy`, `PERIAPSIS_MODHOST_NATIVE=1`, `PERIAPSIS_FRAME_PROF=1`, `PERIAPSIS_HITCH_MS=50`, the shared read-only copy `C:\tmp\ksp-modtest-copy` with 46 mod folders that hold DLLs (the list is in the run command, not in the repo), fresh temporary saves and settings each run.

The largest main-thread cost of the mod start is the stock bodies' scaled-space colour maps: `ScaledSpaceTextures.For` decodes a BC7 map of up to 2048 wide in software, on the main thread, the first time each body's scaled renderer asks. Each body's unit is one frame of the loading screen (`Loading the surface map: <body>`). Nothing in the decode depends on a mod.

## Change

- `ScaledSpaceTextures.WarmStockMaps(installRoot)` queues the decode of every stock body's map, and one worker decodes them in the order the mod start asks for them. It is called by `NativeModuleProvider.InstallIfEnabled` right after the provider is made, so the decodes run while the loading screen's bootstrap runs. Nothing is waited for there.
- Each body's decode (`MapDecode`) is claimed once, by the worker or by `ScaledSpaceTextures.For`, whichever comes first (`Interlocked`). `For` decodes a body itself when the worker has not claimed it, so a mod start never waits behind the queue for a map it could make itself; it waits only for a decode the worker is already running. `For` then makes the `Texture2D` on the calling thread (`SetPixels32` and `Apply`, about 0.1 s a body in the stand-in).
- Tried and dropped: one task per body at once. On this 16-core machine the 17 decodes shared the cores with the bootstrap and most were late. The queue alone (c3 below) still waited 6.8 s for Laythe once, worse than the baseline's own 4.8 s, which is why the claim was added.
- Tests: `modhost/Tests/ScaledSpaceTexturesTests.cs` (2): an install with no textures gives every body no map, warmed or not; a body with no name or no install has none and warming it is harmless.

The install call, the mod start's other units and the save resume (plan 2223) are not changed.

## Outcome

Run folders `C:\tmp\w2230-run-*` (deleted after the runs). The machine was shared with other agents throughout (three other Godot editors were running), so the numbers are a ratio check, not a clean benchmark. The harness exits 1 after its first load on every run (the known second-load `ObjectDisposedException` in `Hud._Ready`, on the baseline too); the first load is the one measured.

| Modded, native host, 46 mod folders | b2: baseline `origin/main` | c1: all 17 decodes at once | c2: one worker in order | c3: one worker in order | c4: final (claim) |
|---|---|---|---|---|---|
| Install call before the bootstrap | 31,361 ms | 35,139 ms | 19,505 ms | 19,350 ms | 47,970 ms |
| Mod start (`mod start: done in`) | 32,212 ms, 139 frames | 56,927 ms, 154 frames | 21,584 ms, 140 frames | 46,085 ms, 152 frames | 29,324 ms, 139 frames |
| Longest mod-start frame | 4,845 ms (Laythe's map) | 6,489 ms | 1,909 ms (Laythe) | 6,839 ms (Laythe, a wait) | 2,663 ms (`Starting the planetary system` 1,630 ms; Laythe 1,640 ms) |
| Sum of `Loading the surface map` units over 100 ms | 15,304 ms (16 units) | 8,497 ms (16) | 4,466 ms (15) | 10,301 ms (13) | 3,597 ms (13) |

Runs are one each per column, on a 16-core machine shared with other agents' Godot editors (the install call alone ranged 19 to 48 s across the branch runs, which only differ in the decode). The ratios are the evidence, not the seconds: the main-thread colour-map time fell in every branch run, from 15.3 s to 3.6 to 10.3 s; the total mod start is not shown to fall reliably (21.6 to 56.9 s across branch runs, 32.2 s baseline), because the machine's load moved more than the change did. Baseline was measured once: no repeat of `origin/main` was run, so the baseline's own spread is unknown.

What is left: Laythe's map (1.6 s in c4) is still decoded on the main thread when the worker has not reached it, and `Starting the planetary system` is 1.4 to 1.6 s in both versions (not in this plan's scope). A faster BC7 decode (rows in parallel, in `Data`) would shorten Laythe's; not done here. Each surface-map unit still costs about 0.1 s on the main thread for the texture itself (`SetPixels32` and `Apply` of 2048 x 1024 in the stand-in).

The install call (19 to 35 s here) is not changed by this plan. It is the copy of the mod folders into the run's protected overlay (`ModWriteOverlay.Seed`), which only a harness run makes (`ProtectHarnessInstall`, and `PERIAPSIS_MOD_CORPUS`). A player's start does not copy unless that variable is set (read from the code, not measured on a player start). The known-bugs entry now says so.

## Known-bugs entry

Narrowed, not closed: the colour-map sentence is replaced by what is left (Laythe's map decoded on the main thread when the worker is behind). The install call bullet now says it is the harness's overlay copy (measured 19 to 48 s here) and that a player's start does not copy [code reading]; it stays open until a player start is measured.

## Tests

- `ScaledSpaceTexturesTests` (2), `NativeModDefaultTests` (6): 8 of 8 pass (`dotnet test modhost\Tests\Periapsis.ModHost.Native.Tests.csproj --filter ...`).
- Quick tier and the full build: see the hand-back.
