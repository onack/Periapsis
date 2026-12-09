# Plan 2217: engine flame after the map closes (stock engines)

**Status:** investigation. Not reproduced; known-bugs entry narrowed, no product fix.
**Branch:** `2217-flame-after-map` (worktree `C:\tmp\w2217-flame`, from `origin/main` fb2b8879).
**Source:** `docs/plans/known-bugs.md`, "An engine flame shows for about half a second after the map closes with only stock engines" (owner, 2026-11-07).

## Problem

Stop a burn with the map open, close the map a good while later, in orbit, at native resolution with FSR off: the owner saw a flame drawn for about half a second. The earlier harness check (`-harness map-plume`, plan 1548 and 1554) read the nodes and found nothing with stock engines; the entry suspected a picture-level effect.

## What was done

- `godot/Scripts/Harness/Flight/MapPlumeCheck.cs`: the orbit run can now save a picture of every frame from 0.2 s before the close to 1.5 s after it (`PERIAPSIS_MAP_PLUME_SHOTS=1`, orbit only). The harness samples before it renders, so the picture saved at sample k+1 is the render of sample k, and the file name carries sample k's state (`shot-NNN-<map|closed>-<s>s-tubesN-runN.png`). Two switches for the experiment: `PERIAPSIS_MAP_PLUME_PROBE=0` leaves out the stand-in model emitter (stock engines only; the report says `stockOnly`), and `PERIAPSIS_MAP_PLUME_WARP=0` plays no rails warp behind the map. The report gains `shotsSaved` and `shotNames`.
- `godot/Scripts/Boot.cs`: the map-plume check gets `SaveShot` and the `-out` folder.
- `godot/README.md`: the `map-plume` row names the three switches.
- `docs/plans/known-bugs.md`: the entry is narrowed to what was tried and what is still untried. It stays open.

No change to the flame path. None was needed: nothing was reproduced.

## Runs

Common settings: `-harness map-plume -site orbit` (Kerbal X, a 100 km orbit, stage at 1 s, throttle cut at 4 s, map open from 2.5 s, closed at 15 s), `--resolution 1920x1080`, `--max-fps 30` (the picture sequence depends on frames, not on time), `--audio-driver Dummy`, `PERIAPSIS_KSP_INSTALL` and `-install` pointing at the stock install, temp `-saves`, `-content-settings` and `-game-settings` under `C:\tmp\w2217-*`. Graphics: `{"heads":{"godot":{"upscaler":"0","renderScale":"1","msaa":"0"}}}` (upscaler Off, render scale 1, no MSAA; the default upscaler is FSR 1). Quality left at the default (`PERIAPSIS_QUALITY` unset). `PERIAPSIS_MAP_PLUME_SHOTS=1`, `PERIAPSIS_MAP_PLUME_PROBE=0`.

| Run | Extra switch | Pose after close | Plume tubes after close | Engines running after close | Emitting model nodes | Flame frames behind the map after the cut | Glow at close, glow +0.8 s |
|---|---|---|---|---|---|---|---|
| A, rails | none (rails warp 6 to 12 s, 50x) | rails, 120 of 120 frames | 0 | 0 | 0 | 1 of 330 | 0.048, 0.043 |
| B, physics | `PERIAPSIS_MAP_PLUME_WARP=0` | physics, 120 of 120 frames | 0 | 0 | 0 | 1 of 330 | 0.050, 0.045 |

Both runs: 52 pictures (frame -0.20 s to +1.50 s), exit 0, `failed: false`. Tubes shown while burning: 7. The one "still showing" frame behind the open map is a frame after the cut; the map covers the flight view, so no picture shows it.

## Pictures, frame by frame

Read from `C:\tmp\w2217-evidence` (`rails-behind-map/` and `physics-behind-map/`, contact sheets of the engine region):

- Frames -0.20 to -0.03 s: the map is open, a planet view. Nothing to see.
- Frame 0.00 s: the last map frame. Frames +0.03 s onward: the flight view. The craft is seen from below with its engines at the bottom of the frame.
- Rails run, +0.03 to +1.50 s (frames 007 to 051): no flame in any frame. The nozzle bells are dark. The contact sheets were checked by eye for every frame.
- Physics run, +0.03 to +1.50 s: the craft is higher in the frame. Each nozzle shows a dim red disc (the heat glow, emission about 0.05), the same in every frame, with no flame shape and no change within the first second.

The glow falls by under 0.01 over the first 0.8 s (for example 0.048, 0.047, 0.045 in the rails run), so it is a slow cooling of the nozzle material, not a flame that lasts half a second.

## Cause

Not found. Nothing bright or flame-shaped appears in any picture after the close, and the state the harness reads (plume tubes, running engines, emitting nodes) is zero in every frame after the close, in both poses. The only thing left after the close is the dim nozzle glow, which does not decay in half a second.

## What was not tried

- The owner's own craft and settings. The owner's report may depend on a craft or a setting the harness does not use.
- FSR 2.2 (`DisplayApplier.SetTemporalSuspended` and the upscaler change): the owner had FSR off, so this path is not the owner's.
- The pad: the pad map-plume cycles (close 0.07 s after the cut) were checked on state only, not in pictures.
- A close a few seconds after the cut in physics with the map shorter than 12 s; a close half a second after the cut.
- Stock smoke particles in orbit (none drawn in the pictures; vacuum).

## Build and test

- `dotnet build Periapsis.sln --no-incremental`: 0 warnings, 0 errors.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Quick tier, `dotnet test Periapsis.sln --no-build --filter "Tier!=Install&Tier!=Slow"`: ModHost.Native 679 passed, 8 skipped; Data 1399 passed; Sim 6383 passed, 1 skipped (5 min 37 s). 0 failed in all three.

Godot runs were in background mode (`-harness`), `--audio-driver Dummy`, `--log-file` in the run folder; the logs are in the evidence folder. The Mono assembly of the worktree had to be built by the editor's `--build-solutions` (the worktree had no `godot/.godot`), and a later `dotnet build godot/Periapsis.Godot.csproj -p:OutputPath=...godot/.godot/mono/temp/bin/Debug/` put the DLL where the game loads it; both are listed here so a repeat run does the same.

## Outcome

Not reproduced. The known-bugs entry stays open with the narrowed text. Next step needs the owner's craft and settings: a save of the craft and its graphics settings, and the time between the cut and the close.
