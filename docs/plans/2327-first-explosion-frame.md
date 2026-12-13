# Plan 2327: the first explosion's frame

**Branch:** `2327-first-explosion-frame`. **Status:** done for the one-frame stall (the explosion frame drops from 160 to 235 ms to 40 to 55 ms on this machine, and its spawn cost from 140 to 190 ms to 5 to 9 ms). **Follows:** plans 391, 401, 456, 480, 2306.

## Goal

Owner-facing: the first explosion of a flight must not cost more than a later one, and must look the same. Plan 2306 measured the first `DestructionEffects.Spawn` at 65 to 110 ms and left the cause open (known-bugs entry "First explosion", now deleted).

## Cause

The first mesh a `CpuParticles3D` takes builds the shader variant of its material on the calling thread. The fire (additive, billboard particles) and the smoke (mixed, billboard particles) are two variants, so the first explosion of a session paid for two builds, one per node. The stall was in `node.Mesh = quad`, not in the node's construction or its other properties.

Measured by laps (`PERIAPSIS_FRAME_PROF=1`, scope `dxq.*` of a diagnostic build, not kept):

| Step of `Particles()` (first explosion, 2 nodes) | Total ms |
|---|---|
| `new CpuParticles3D`, basic properties, scale curve, colour ramp, AABB, emitting | about 2 (0.2 + 1.9 + 0.1 + 0.1 + 0.5 + 0.1) |
| `Mesh = quad` (the material's first use) | 149 to 197 (two nodes; 65 to 80 ms each) |

A bare `CpuParticles3D` with a mesh and no billboard or texture was 6 ms a node, so the cost is the material variant, not the mesh.

Warming it with a throw-away node that is freed at once did **not** help (the first real explosion still paid 65 ms per node). Keeping the warm nodes alive did. So the built variant does not survive its last material being freed. The renderer source was not read for this; it is what the measurements show.

## Fix

`godot/Scripts/DestructionEffects.cs`:

- `AttachTo` (scene build, once per flight scene) calls `WarmParticleVariants`, which builds one fire node and one smoke node, the same functions a real explosion uses, and keeps them in `_warm`. They are never added to the tree, so they are never drawn.
- The same warm-up makes one `CreateTween` and `TweenProperty` on a light that is killed at once. The first tween of a session paid 4 to 6 ms, with about 12 types JIT-compiled on the main thread on the explosion's frame.

No change to the spawned effect: same node settings, same material, same mesh, same tween duration. The picture is the same code path; only the first use is earlier.

`godot/Scripts/Boot.cs`: `PERIAPSIS_FX_EXPLODE_AT=<seconds>` sets the scenario second the harness explosion fires at (default 2, unchanged). The default is inside the 150-frame warm-up, so the hitch list (after warm-up) could not see it; 6 puts it after.

`godot/README.md`: one sentence on that variable.

`docs/plans/known-bugs.md`: the "First explosion" entry is deleted (solved; the evidence is here).

`docs/plans/2306-gameplay-frame-time.md`: a pointer to this plan at item 1.

## Measurements

Scenario: `-harness pad-idle` (300 frames), stock Kerbal X on the pad, `PERIAPSIS_FX_EXPLODE="50000:20000:30:20"` (one destruction, 50 t, 20 t fuel, 30 m reach, 20 m lateral) at scenario second 6, `PERIAPSIS_FRAME_PROF=1`, `PERIAPSIS_HITCH_MS=30`, `PERIAPSIS_JIT_LOG=1`, `--audio-driver Dummy`, temporary `-saves`/`-content-settings`/`-game-settings`, `PERIAPSIS_KSP_INSTALL` the reference install (read-only). **No `--max-fps`** (frame times are the measurement). Baseline is a detached worktree of `origin/main` with only the `PERIAPSIS_FX_EXPLODE_AT` knob copied in. Runs alternated: baseline, branch, baseline, branch, baseline, branch, then one more baseline and two more branch runs (the branch's final code: 3 runs, w4 to w6; the earlier branch runs before the tween warm were diagnostic).

**Explosion frame** (the frame that drew the explosion, from the hitch list and the `dx.*` laps):

| Build | Runs | Frame wall (ms) | `fx.destruction` in that frame (ms) | JIT methods in that frame | JIT compile in that frame (ms) |
|---|---|---|---|---|---|
| baseline | 4 (b1 to b4) | 161, 180, 212, 235 | 139, 155, 176, 193 | 79 to 81 | 15 to 22 |
| branch, final | 3 (w4 to w6) | under 30 (w4), 40 (w5), 54 (w6) | 5.9 total for the run (w4), 4.7 (w5), 8.6 (w6) | 8 to 10 | 1.3 to 4.2 |

The branch's w6 frame of 54 ms sits in a stretch where every frame from 151 to 183 ran at about 50 ms (the machine was shared with other agents' runs; the baseline's neighbouring frames were 30 to 45 ms). The explosion's own scopes in w6 are 8.6 ms, of which the explosion sound's first call is 1.7 ms.

**Spawn laps** (first explosion, per call, branch final): `dx.make-fire` 0.5 to 0.9 ms (baseline 78 to 107 ms), `dx.make-smoke` 0.2 to 0.4 ms (baseline 53 to 75 ms), `dx.tween` 0.5 ms (baseline 4 to 6 ms), `dx.sound` 1.5 to 1.7 ms (baseline 1.7 to 2.4 ms, unchanged).

**Scene build** (the warm-up's own cost, inside the flight scene's construction before the first flight frame, measured by laps in a diagnostic build): fire node 40 ms, smoke node 20 ms, tween under 1 ms. This is load time, not a played frame.

**Steady state** (`frameTimeMeanAfterWarmupMs`, the whole 300-frame run): baseline 14.8, 14.1, 15.2, 14.3 ms; branch 8.8 (w4), 16.4 (w5), 14.7 (w6). The spread across runs (about 8 ms) is the machine's load, not the change, and the change does not touch the steady state. No steady-state gain is claimed.

## Checks

- `dotnet build godot/Periapsis.Godot.csproj`: 0 warnings, 0 errors (after each change).
- Quick tier: see the report (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`, three `Passed!` lines).

## Not verified

- **The first explosion versus a later one**: each run had one explosion, so the later spawn's cost was not measured directly. The spawn laps above show the first call now near the cost of a later one (fire, smoke and tween 0.2 to 0.9 ms), but a second explosion in the same run was not measured.
- **Other GPUs and drivers**: the cost was measured on this machine's GPU and driver. The mechanism (a shader variant built on the calling thread at first use) is the usual one for Godot's renderer, but another driver may build it at a different point.
- **Other scenes**: the 601-part craft, the launch scenario and a stock craft in flight were not run. The stage-press debris stutter (plan 2306, item 2) is untouched.
- **The explosion sound**: its first call costs 1.5 to 1.7 ms (a clip and an `AudioStreamPlayer3D` set up on first use). Not part of the stall; left.
- **JIT residue**: 8 to 10 methods still compile on the explosion frame (2 to 4 ms). Not reached by the warm list; left.
- **Scene-build frame**: the warm-up adds about 60 ms to flight-scene construction. The frame it runs in was not timed separately; it is before the first flight frame.

## Outcome

The first explosion's frame is no longer a stall: 40 to 55 ms on a machine that was loaded during the runs (30 ms or less in the quietest run), against 160 to 235 ms before. The spawn's own cost on the first explosion is 5 to 9 ms in that frame, against 140 to 190 ms. The effect is the same node settings and materials; only the first use is moved to scene build.
