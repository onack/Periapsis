# Plan 2183: the EVA harness scripts (controls, ground, ladder)

**Fixes:** the two `-harness eva` entries in `known-bugs.md` (the `controls` script's `jetpackStartsOff` and `jump`; the ground script's `walk` and `flagDialog`; the ladder script's `board`). Both entries deleted.

## Problem

Three `-harness eva` scripts failed their steps on main:

- `-site pad -eva-script controls` (`SPH/Crater Crawler.craft`): `jump` (peak 0.001 m against 1.226 expected), and `rightClickPerson` as a knock-on.
- `-site pad -eva-script ground`: `walk` (drawn facing 64.2 degrees off the walk direction) and `flagDialog` (dialog not open).
- `-site pad -eva-script ladder -craft "Kerbal 1.craft"`: `board`.

## Change

Each failure was reproduced with the harness on the current main (worktree of `origin/main` at 92838a27), then diagnosed.

- `EvaCheck.Controls.cs`, `k_back`: the walk away from the craft now runs to 8 s (was 2 s), so the jump is started clear of the craft.
- `EvaCheck.cs`, `BeginBoard` and a new `boardSettle` stage (ladder script only): waits 3 s after letting go of the ladder before the Board press.

No sim code changed.

## Outcome

### controls: `jump` (and `rightClickPerson`) - harness step wrong

Traced per frame (temporary trace lines, removed again). The jump is applied correctly: the free step adds 4.9 m/s upward and the person reaches +0.15 m, then the next
physics tick is pushed back onto the ground. The push comes from `ResolveHeldPieceCollisions` (`DemoFreePlaySession.Debris.cs`): a held craft (the Crater Crawler,
landed on the pad) is a collision volume, and the person jumping from beside the hull is inside it, so the held-piece collision puts them back at the hull's surface.
The sim is doing what a solid craft beside a person does; the harness started the jump too close to the hull. Walking 8 s away from the craft (about 10 m) instead of 2 s
gives a jump peak of 1.186 m against 1.226 expected (within 20 percent); the right-click menu then finds the person (`rightClickMenu`, `plantFromMenu` pass).
`jetpackStartsOff` already passed in every run. Verdict: harness.

Attempted and dropped: a clearance check with `DemoFreePlaySession.DistanceToBoxes` against the part boxes read 1934 m, so it was measuring in another frame. The
collision volume is not the part boxes; the plain walk-away is what was verified.

### ground: `walk` and `flagDialog` - not reproducing on current main

Ran `-eva-script ground -site pad -craft "Ships/SPH/Crater Crawler.craft"` three times: capped at 30 fps twice, uncapped once. Every run passes all steps: walk 5.02 m,
angle to drawn facing 5.55 degrees (limit 10); the flag dialog opens with "Flag 1" and a plaque box; the flag plants and the pack flag steps follow. The 64.2-degree and
closed-dialog results were on 71f06d12; they do not reproduce now. No change made. Picture `ground3/eva-flag-dialog.png` shows the open dialog.

### ladder: `board` - two harness faults, game fine

1. `-craft "Kerbal 1.craft"` is not a path: the stock file is `Ships/VAB/Kerbal 1.craft`. With the bare name the craft is not found ("Craft file not found"), the
   craft has no crew, and the script stops at `ladderStart` ("Cannot go outside: nobody aboard"). The run command is now
   `-craft "Ships/VAB/Kerbal 1.craft"` (the harness is unchanged; the command was wrong).
2. With the right path the `board` press came 0.2 s after letting go of the ladder, and the sim refused it: "Cannot board: moving too fast relative to the vessel"
   (`DemoFreePlaySession.Ladder.cs`, `BoardingMaxRelativeSpeedMetresPerSecond`). The person still moves relative to the pod after letting go. The new `boardSettle`
   stage waits 3 s. Verdict: harness timing.

Result: `ladderStart`, `ladderUp`, `ladderDown`, `ladderLetGo` and `board` pass; the run exits 0. Picture `ladder3/eva-ladder-side.png` shows the person beside the pod with the
Board prompt.

## Checks

- `godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- `tests/Periapsis.Sim.Tests` quick tier (`--filter "Tier!=Install&Tier!=Slow"`): Passed 6372, Failed 0, Skipped 1. The Data project was not run: no `sim/` or `data/` file changed (the temporary trace edits in `sim/` were removed again). No targeted test covers the harness scripts.
- Harness runs (all `-harness eva`, `--max-fps 30` except the uncapped ground run, `--audio-driver Dummy`, temp saves): controls9 (all pass), ladder3 (all pass), ground2 and ground3 (all pass).
- Pictures to look at: `controls9/eva-menu.png` (person's menu: Plant flag, Helmet off, Open parachute; no Board or Grab ladder entry), `ladder3/eva-ladder-side.png`, `ground3/eva-flag-dialog.png`.
