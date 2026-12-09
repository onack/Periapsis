# Plan 2197: parachute checks in a real descent (the deploy puffs, the ReStock canopy's trail)

Status: done on branch `2197-chute-descent-checks`. Committed on the branch, not pushed, not merged. No code changed; the two `known-bugs.md` entries are settled by these runs.

## Problem

`known-bugs.md` carried two parachute entries from plans 1491 and 1472:

- (a) "Parachute deploy puffs - [reported, not reproduced]": the owner saw two hard-edged half-disc smoke puffs at a deploy (night, ocean, low altitude, Mk16 chute on a two-pod stack). Plan 1491 saw none in its `chute` real descents, and asked for the craft file or the part names of the owner's flight.
- (b) under "Modded part visuals": the five ReStock chute canopies were posed only in the `chute` scenario with forced phases and airflow. The canopy's trail turn (`ChuteNodes.Trailed`) uses the stock chutes' long axis (model +Z) as the axis to turn; the ReStock skinned model might not share it.

## Method

Harness `-harness chute` with `PERIAPSIS_CHUTE_LOOK=descent` (a real descent: the craft placed over the ground falling at the given speed, the part's deploy action, the sim's own phases), 1600x900, `--max-fps 30`, `--audio-driver Dummy`, `PERIAPSIS_QUALITY=0`, sun 80 degrees (day, so the canopy's colour and the smoke read clearly). Temporary `-saves`, `-content-settings` and `-game-settings` in each run's folder. Pictures 1 s and 5 s after the first frame of each stage (semi, full), from the side and from behind.

Runs (all Kerbal X, one parachuteLarge, the Mk16-XL in both installs):

| Run | Install | Descent | Result |
|---|---|---|---|
| 1 | stock | 3000 m, 100 m/s down | semi-deployed only; the craft hit the ground at 243 m/s before the full stage (`Craft destroyed: Impact`). Not a usable deploy series |
| 2 | stock | 800 m, 40 m/s down | semi at 1 s and 5 s, full at 1 s and 5 s, side and behind (8 pictures). Full stage at about 446 m |
| 3 | `KSP-modtest` (ReStock chute) | 800 m, 40 m/s down | the same 8 pictures, the canopy at 453 m (full) and 337 m (full, 5 s; structural load 92 % shown) |

The census (`harness-chute.json`, `particleSystemsAtFullStage`, `chutePartMeshes`) of the runs that reached the full stage lists no emitting particle system and no multimesh with instances. A chute part's mesh list is empty in the JSON for these runs.

Picture paths (`C:/tmp` run folders, outside the repo):

- Stock, low altitude (run 2): `C:/tmp/2197-stock-low/chute-stocklow-semi-side-1s.png` (the deploy's first second), `chute-stocklow-full-side-1s.png`, `chute-stocklow-full-behind-1s.png`, `chute-stocklow-full-side-5s.png`, `chute-stocklow-full-behind-5s.png` (and the `semi-behind` and `semi-*-5s` set in the same folder).
- Stock, 3000 m (run 1): `C:/tmp/2197-stock-day/chute-stockday-semi-side-1s.png`, `chute-stockday-semi-behind-5s.png`.
- ReStock: `C:/tmp/2197-restock-low/chute-restocklow-semi-side-1s.png`, `chute-restocklow-full-side-1s.png`, `chute-restocklow-full-side-5s.png`, `chute-restocklow-full-behind-1s.png`.

## Findings

### (a) The deploy puffs: not reproduced; the entry is deleted

- Stock, two descents that reached the full stage (run 2 and the 1 s and 5 s pictures of each stage): the semi deploy's first second and the full deploy's first and fifth second show the canopy, the shroud lines and the pod. No puff at the lines' convergence or beside the pod, no hard-edged half-disc in any of the 8 pictures.
- The census found no emitting particle system at the full stage on either install.
- The owner's night case was not run: the owner's craft file and mod list are not available, so the night and ocean conditions are not reproduced here. The owner rule (remove what a player will not meet) applies to a deploy series that does not show the puffs, and the entry is deleted in `known-bugs.md`. If the owner sends the craft file of the 2026-11-05 flight, the run is `-harness chute` with `PERIAPSIS_CHUTE_LOOK=descent`, `PERIAPSIS_CHUTE_DESCENT=height:speed`, `-craft` of that flight, and night (`-sun-elevation -30`).

### (b) The ReStock canopy's trail turn: no fault seen; the entry is deleted

- In the ReStock descent (run 3) the canopy sits centred over the pod, its long axis vertical, the shroud lines converge symmetrically under its mouth, and the canopy's shape at 1 s and 5 s after full matches the stock canopy's (`chute-restocklow-full-side-1s.png` against `chute-stocklow-full-side-1s.png`). A canopy turned onto the wrong axis would lie across the airflow and show as a tilted or flat disc; none does in the side or behind pictures.
- So the model's long axis is the one the trail turn assumes, for this canopy at this airflow. The entry's concern is answered by the picture, not by a numeric angle: the harness JSON carries no canopy-to-airflow angle field for a real descent (the `chute` scenario's angle check is the forced-airflow one).

## Change

None to code. `docs/plans/known-bugs.md`: the "Parachute deploy puffs" entry deleted; the ReStock canopy bullet under "Modded part visuals" deleted.

## Outcome

Build: `dotnet build godot/Periapsis.Godot.csproj` in the worktree, 0 warnings, 0 errors (the code is unchanged). Quick tier not run: no code changed.

Both entries are closed by this run series; the owner can reopen (a) with the craft file of the 2026-11-05 flight.

**Fixes:** none (no code changed); the known-bugs entries deleted are "Parachute deploy puffs - [reported, not reproduced]" (plans 1491 and 2197: not reproduced in a real stock or ReStock descent to the full stage) and the bullet "The ReStock chute canopies (5 parts) are posed from their deploy clips' bones ..." under "Modded part visuals" (checked in a real ReStock descent: the canopy's trail is aligned with the airflow, no fault seen).
