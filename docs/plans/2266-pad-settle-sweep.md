# 2266: pad and runway settle sweep (every stock craft, 30 s, no input)

**Status:** done as a measurement. The sweep is in place; no product change. Branch `2266-pad-settle-sweep`, not pushed.
**Fixes:** none. Adds the open P2 known-bugs entry that plan 2255's commit pointed to.

## Question

Several stock craft were reported tipping over after spawning on the launch pad (Kerbal 1 at 88 degrees, Kerbal X upright). Side A
(`docs/observations/REQ-2026-12-10-pad-runway-collider.md`) answers that the original collides with the same objects that carry a
collider, and that the flat deck under the spawn point is what the original rests on too.

## Result (game path, current main, stock install)

Every `Ships/VAB` craft on the pad and every `Ships/SPH` craft on the runway, spawned as the game spawns them
(`FlightSessionBootstrap.Create`, install root set), launch-site collision world attached as the head does (pad tier 3), 30 s at 30 Hz, no input.

**55 of 59 upright** (tilt under 5 degrees at 30 s). Upright is the final tilt.

| Craft | Site | Max tilt | Final tilt | Max rise | Upright |
|---|---|---|---|---|---|
| AeroEquus | pad | 9.67 | 7.78 | 0.000 | no |
| M2X ESTOC | runway | 16.52 | 16.52 | 0.175 | no |
| M2X Zephyr | runway | 20.65 | 20.06 | 0.065 | no |
| Satellite Launcher | runway | 6.17 | 6.17 | 0.625 | no |

All other 55 craft: final tilt under 5 degrees. Full per-craft rows: `C:/tmp/2266-final/sweep.csv` (CSV, invariant culture).

Shape of the four: each reaches its final tilt within 1 to 5 s of spawn and then holds still (per-second trace, `PERIAPSIS_PAD_SWEEP_TRACE=1`).
No oscillation, no clamp hold; the spawn sinks 0.12 to 0.21 m. They rest on their own stance, not on a surface that moves.

## Flat-pad control

`PERIAPSIS_FLAT_PAD=1` (one flat deck box, the pad's own colliders left out) was tried and then dropped from the branch:
AeroEquus gives identical numbers to the last digit (final 7.783 degrees both ways). The pad's surface is not what tips it. The
flat-pad switch is not in the product; a single run's result, not a proof for the other three runway craft (not run).

## Cause

Not established for the four craft. The flat surface is not the cause (control above). The roof path (a non-ground facility collider
read as a roof, plan 544's legacy hold) was not checked. Whether the original rests these craft upright is not known from this data.

## Plan 2255 and the Kerbal 1 case

Kerbal 1 tipped only in a test that built its session without the install root (plan 2255, merged): not a game path, nothing to
un-skip. The game path (this sweep) has Kerbal 1 upright.

## Checks

- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): three Passed! lines, Data 1064, ModHost.Native 690 (8 skipped), Sim 5471; 0 failed.
- `FullyQualifiedName~LandedHold|~Pad|~Runway` with `PERIAPSIS_KSP_INSTALL` set: 202 of 202 passed, 0 failed.
- `godot/Periapsis.Godot.csproj` build: 0 warnings, 0 errors.
- Sweep (`PadSettleSweepTests`, install-backed): one passing test, the 55 of 59 table above.

## Open

- Whether the original keeps AeroEquus, M2X ESTOC, M2X Zephyr and Satellite Launcher upright on the pad or runway (owner check in the
  shipped game; a row in `docs/plans/owner-test-list.md` if the owner wants it).
- The roof path for the four craft.
