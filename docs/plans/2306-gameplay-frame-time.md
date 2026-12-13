# Plan 2306: gameplay frame time and hitches (launch, pad, first explosion)

**Branch:** `2306-gameplay-frame-time`. **Status:** partly done. The first-explosion hitch is not solved; the largest recurring hitch (stage presses) is diagnosed and left open. **Follows:** plans 391, 401, 468, 618, 1487, 1538.

## Goal

Owner (2026-12-11): reduce low frame rate and stutters during play (not load time). Measure with the harness and `PERIAPSIS_FRAME_PROF=1`, `PERIAPSIS_HITCH_MS=50`, find the largest cost or worst hitch that is our own work, fix it without losing picture or sim fidelity, and compare against a baseline worktree of `origin/main` run alternately.

## Method

- Baseline: `C:\tmp\w2306-base` (detached `origin/main`, `a2eb0d17`). Branch: `C:\tmp\w2306-perf`.
- Craft: the 601-part craft from `tools/gen-big-craft.py` (stock install, default copies), plus the stock Kerbal X for the pad.
- Scenarios: `pad-idle` (10 s, 300 frames) and `launch` (`PERIAPSIS_LAUNCH_STAGE_EVERY=2`, 900 frames), no `--max-fps`, `--audio-driver Dummy`, temporary `-saves` and settings.
- Not measured in this session: `editor-perf`, the map view, and the stock Kerbal X on the launch. Those remain open.
- Noise: identical builds varied by about 1 to 2.5 ms in the mean of the warm frames and in the number of hitches. Figures below are single runs unless a range is given.

## 1. Pad idle, 601 parts (10 s)

| Build | Mean after warm-up (ms) | Worst after warm-up (ms) | Frames over 50 ms | Hitches (>50 ms) |
|---|---|---|---|---|
| baseline, run 1 | 10.33 | 21.3 | 0 | 0 |
| baseline, run 2 | 12.30 | 46.0 | 0 | 1 |
| branch | 11.02 | 21.5 | 0 | 0 |

Steady-state cost on the pad is `pose-nodes` about 4.4 to 5.1 ms (`pn.bodies` 1.3 ms, `vessel-update` 2.7 to 3.0 ms), `session-step` 4.3 to 5.1 ms (`sim.stepcore` 3.8 ms). Per-part posing runs every frame (`VesselNodes.Update`); a skip for an unchanged pose is the candidate for a later plan, not done here.

## 2. Launch, 601 parts (900 frames, stage every 2 s)

| Build | Mean after warm-up (ms) | Frames over 50 ms | Hitches listed |
|---|---|---|---|
| baseline, run 1 | 6.96 | 1 | 1 (137 ms wall) |
| baseline, run 2 | 9.12 | 2 | 12 |
| branch, runs 4 / 7 / 8 / 9 | 9.23 / 8.70 / 9.93 / 9.33 | 3 / 1 / 2 / 2 | 12 / 12 / 13 / 7 |

The run-to-run spread is as large as any difference between the builds. The branch is not measurably faster on the launch mean; its change is aimed at one spike.

### What the hitches are

1. **The first explosion (one frame, 65 to 110 ms).** In `DestructionEffects.Spawn`, the first call of `Particles()` (the `new CpuParticles3D` block) costs 60 to 75 ms, the second and later calls about 1 ms. Measured by laps in the branch (`dx.*`). The cause is not the picture: the smoke picture's file read and edge softening also ran on the main thread on that frame, and they are now done at scene build (`AttachTo`). Making a throw-away pair of particle nodes at scene build (to set up the first `CpuParticles3D`) did **not** move the cost, so that attempt was reverted. The cause of the 60 to 75 ms is still unknown; it is one-off per session but happens on any first crash or debris impact. **Fixed by plan 2327** (the cause was the first mesh of each blend mode, not the node; warmed at scene build).
2. **Stage presses (about 8 frames of 25 to 38 ms each, one per press).** `session-step` is 30 to 38 ms in those frames, of which `pw.nearby` (`MaintainNearbyPhysics`: the debris and neighbour vessels stepped at full precision, `nb.collisions` and `nb.step-debris`) is 18 to 32 ms. This is the largest recurring hitch in the launch scenario and it is the sim's own physics, so it was not changed: a fix must keep the debris physics exact. Open; see `docs/plans/known-bugs.md`.
3. Single frames with 20 to 40 JIT methods and 2 to 14 ms of JIT compile (first uses of code paths) and gen0 GC pauses of 1 to 6 ms.

## 3. Changes on the branch

- `godot/Scripts/DestructionEffects.cs`
  - `AttachTo` reads the two particle pictures at scene build (`SoftTexture`, `SmokeTexture`), not on the first explosion. Main-thread file and decode work is out of the frame.
  - `SoftenEdges` works on the picture's bytes (`GetData`/`Image.CreateFromData`) instead of 262,144 `GetPixel`/`SetPixel` calls for a 512 by 512 picture. The alpha is the same to the rounding of one 8-bit step.
  - `Spawn` laps (`dx.make-fire`, `dx.make-smoke`, `dx.light`, `dx.tween`, `dx.sound`), cheap and read only under `PERIAPSIS_FRAME_PROF`.
- `godot/Scripts/Boot.cs` `UpdateEffects`: laps `fx.smoke`, `fx.jet-trails`, `fx.rcs-puffs`, `fx.destruction` (the split that located the first-explosion spike).

No change under `sim/`, so no pose cache or sim output changed (the bit-identity rule of the pose caches does not apply to this diff).

## Checks

- `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines: Data 1067 of 1067, ModHost.Native 750 passed and 9 skipped (759), Sim 5517 of 5517.
- `dotnet build godot/Periapsis.Godot.csproj`: 0 warnings, 0 errors.

## Outcome

Not a frame-time gain yet. The explosion picture work is moved off the frame; the 60 to 75 ms first-particle cost on the first explosion is still there. The stage-press debris physics (about 30 ms for about eight frames per press) is the biggest recurring stutter in the launch scenario and is left for a plan that can keep the debris physics exact. Editor, map and Kerbal X runs are not done.
