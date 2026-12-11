# Plan 2308: stage press, pose-nodes and vessel layout (601 parts)

**Branch:** `2308-stage-press-pose-nodes`. **Status:** diagnosis done; the two changes are allocation cleanups with no measurable effect. The press-frame cut the plan asked for is **not** achieved. **Follows:** plans 391, 401, 468, 474, 618, 1487, 2306, 2307.

## Goal

After plan 2307 the stage-press frames of the 601-part launch still spent 15 to 30 ms in `pose-nodes` and vessel layout, and a resting 601-part craft about 2.7 ms a frame in `vessel-update`. Find what costs, and cut it without changing the picture (write a node only when its value changed, cache what depends only on the part list, build per-press maps once).

## Method

- Baseline: `C:\tmp\w2308-base` (detached `origin/main`, `308f81c6`). Branch: `C:\tmp\w2308-perf`.
- Craft: 601 parts from `tools/gen-big-craft.py` against the stock install (read-only, used in place, no copy). Stock Kerbal X not run (see Not measured).
- Scenario: `-harness launch -site pad` with `PERIAPSIS_LAUNCH_STAGE_EVERY=2`, `PERIAPSIS_FRAME_PROF=1`, `PERIAPSIS_HITCH_MS=20`, `PERIAPSIS_QUALITY=0`, `--audio-driver Dummy`, temporary `-saves`, `-content-settings` and `-game-settings` (`{"heads":{"godot":{"vsync":"false"}}}`), no `--max-fps`.
- Runs alternated: base, branch, base, branch. One agent running. Pad-idle with part laps was run once on the baseline only.
- The craft is destroyed by an impact at about frame 150 in every run (`Impact at 27.1 m/s`), so the presses after that are debris presses. The scenario is the same for both builds, but it is not a clean ascent. A flying variant (clamp-held pad burn, a longer stage interval) was not run.

## 1. Where the press frame goes (baseline, `profilePresses`)

Press frames are the six frames after each stage press (frames 152, 212, 272, 332, 392, 452). Milliseconds, from the baseline run 1 and 2:

| Press | Wall (run 1 / 2) | `pose-nodes` | `vessel-layout` | `vessel-update` | `others-update` |
|---|---|---|---|---|---|
| 152 | 68 / 88 | 12.0 / 20.3 | 2.0 / 2.2 | 4.6 / 12.6 | 5.5 / 5.5 |
| 212 | 77 / 48 | 18.0 / 11.9 | 3.2 / 2.8 | 6.5 / 2.7 | 9.0 / 7.6 |
| 272 | 60 / 67 | 16.1 / 19.5 | 7.5 / 9.4 | 2.8 / 3.2 | 6.7 / 8.6 |
| 332 | 53 / 52 | 6.3 / 6.5 | 0.7 / 0.7 | 2.7 / 2.9 | 1.3 / 1.3 |
| 392 | 51 / 72 | 27.8 / 28.1 | 11.4 / 12.1 | 0.3 / 0.3 | 25.7 / 25.5 |
| 452 | 25 / 18 | 2.1 / 1.9 | - | 0.3 / 0.3 | 1.0 / 0.9 |

What the numbers say:

- **`others-update` is the largest share** of `pose-nodes` in most press frames (5 to 9 ms, and 25 ms at frame 392 in both runs). `OtherVesselNodes.Update` poses the spun-off stages (`VesselNodes.Update` per debris piece) and builds a new `VesselNodes` for each new piece. At frame 392 the layout of the debris is 11 to 12 ms of the 25: the nodes of a new piece are built in the press frame.
- **`vessel-layout`** (both primary and debris): `vl.shrink` 0.7 to 7 ms (the in-place shrink of the primary, one `Dictionary` of 601 string ids and about 20 lists per press) and `vl.rebuild` 1.3 to 3.5 ms.
- **`vn.handovers`** (2.5 to 3.7 ms in presses 1 to 3, not shown in the table): `Settle` moves the stashed nodes of the parts nobody took into their holder (`RemoveChild` and `AddChild` of about 300 subtrees, once per stash). It runs in the press frame because `HideUnclaimedHandovers` must hide them in the same frame, or their picture would be drawn for a frame. Moving it later changes the picture.
- **GC pauses** of 3 to 5 ms (`gc.pause-ms-of-last-collection`) fall in the press frames.
- `pw.nearby`, the physics, and `session-step` are not in this plan (plan 2307).

## 2. Resting craft (baseline, pad-idle, 300 frames, part laps on)

- `vessel-update` mean 3.6 ms (max 10.8), `vn.pose-part` 2.2 ms (the per-part loop, 601 calls a frame), `pose-nodes` 5.0 ms mean.
- Inside the loop with laps: `pp.clamp` 0.54, `pp.gimbal` 0.47, `pp.wheel` 0.38, `vn.part-transform` 0.35, `pp.glow` 0.24, `pp.heat` 0.22, the rest under 0.1 each. The laps cost about 0.1 to 0.3 microseconds each, 12 laps a part, so part of this is the profiler's own cost (plan 618 said as much). Without laps the plan 2306 figure is 2.7 to 3.0 ms.
- Every applier already has an unchanged-value guard (`ApplyGimbal`, `SetFlip`, `HeatRatios` map by version, `ThermalReadouts`), so the per-part cost is the call and guard overhead of 601 parts plus the time-dependent appliers (deploy, glow and light fades, fairings, chutes, canopy smoothing). Skipping a part's `PosePart` in a frame needs each of those appliers checked for time dependence; that audit was not done here.

## 3. Changes on the branch

- `godot/Scripts/VesselNodes.cs` `EnsureLayout`: the layout key (the same text as before: part names, `*scale` and `^thrust` factors, `|` between parts, `#count`, and the crew suffix) is built in one pass with a `StringBuilder` and no LINQ. The string is byte-identical, so the layout comparison and the stored key do not change.
- `godot/Scripts/VesselNodes.cs` `ExpireHandovers`: the expired stash keys are found into a kept list instead of a LINQ `Where().Select().ToList()` built every frame while any stash is waiting (about 60 frames after each press).

Both are allocation cleanups. Neither changes what is drawn or what is stored.

## 4. Numbers (601 parts, launch, six presses)

`pose-nodes` per press (ms), then the whole-run mean after warm-up (ms) and frames over 50 ms after warm-up:

| Build | Run | Mean after warm-up | Over 50 ms | `pose-nodes` press 152 / 212 / 272 / 332 / 392 / 452 | Wall press 152 / 212 / 272 / 332 / 392 / 452 |
|---|---|---|---|---|---|
| baseline | 1 | 10.02 | 4 | 12.0 / 18.0 / 16.1 / 6.3 / 27.8 / 2.1 | 68 / 77 / 60 / 53 / 51 / 25 |
| baseline | 2 | 10.92 | 3 | 20.3 / 11.9 / 19.5 / 6.5 / 28.1 / 1.9 | 88 / 48 / 67 / 52 / 72 / 18 |
| branch | 1 | 11.57 | 4 | 32.3 / 17.6 / 20.1 / 5.9 / 24.1 / 2.6 | 105 / 90 / 56 / 59 / 65 / 25 |
| branch | 2 | 10.54 | 3 | 26.0 / 11.7 / 27.5 / 4.9 / 15.0 / 2.8 | 78 / 66 / 62 / 41 / 49 / 23 |

The spread between identical builds (`pose-nodes` at press 152: 12 to 20 ms in the baseline, 26 to 32 in the branch) is larger than any difference between the builds. There is no measurable gain. The branch's press frames are not worse beyond that spread, and the warm means are within about 1.5 ms of each other.

## 5. Checks

- Godot head: `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors (branch and baseline).
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1067 of 1067 passed; ModHost.Native 750 passed, 9 skipped (759); Sim 5518 of 5518 passed. Three `Passed!` lines.
- Picture: not compared (no screenshot diff). The change does not touch what is drawn: the layout string is the same text, and the expired-stash keys are the same set in the same order.

## Not done

- The stock Kerbal X launch was not measured in this plan.
- A flying variant (clamp-held pad burn, longer stage interval) was not run; the craft hits the ground during the presses in every run.
- No change to the posing of resting parts, the debris build, or `Settle`.

## Next (for a later plan)

1. The debris pieces' nodes are built in the press frame (`vl.rebuild` of other vessels, about 11 to 12 ms at press 392). A node set built over several frames, or reused from the handover stash, changes the timing of what is drawn when, so it needs a screenshot check at the same frame.
2. `Settle` (`vn.handovers`, 2.5 to 3.7 ms a press): move the nodes of an untaken stash to hidden holders with fewer tree changes (hide the holder in place), checked against the same frame.
3. Resting per-part posing: an audit of each applier's time dependence (deploy, glow, light and fairing fades, chutes, canopy smoothing) before any part can be skipped; a frame that changes nothing should cost nothing.

## Outcome

No measurable cut. The two changes are allocation cleanups (same results). The press frames stay at 40 to 100 ms wall and 15 to 30 ms `pose-nodes` (the spread between identical builds is about the same size as the changes), so the 15 to 30 ms is still there. The cost is structural: the debris nodes are built and reparented in the press frame, and the primary and debris are posed per part every frame. The three next steps above need their own plan and a same-frame picture check.
