# Plan 2272: runway craft settle at spawn

**Status:** implemented on branch `2272-runway-craft-settle`, not merged.
**Task doc:** `2272-runway-craft-settle-task.md`
**Follows:** plans 2266 (pad settle sweep) and 2270 (tilted stock craft).

## Problem

Three stock runway craft started under the runway and launched into the air at spawn:
Satellite Launcher (0.625 m rise), M2X ESTOC (0.175 m) and M2X Zephyr (0.065 m).

## Cause

`SeatOnGear` (`sim/Presentation/DemoFreePlaySession.cs`) seats the gear with `GearSeating.Solve`, which
returns null when no pair of wheels spans the centre of mass within the 6 degree pitch cap. For ESTOC and
Zephyr every wheel is ahead of the centre of mass; for Satellite the required pitch is 7.5 degrees. With no
seat, the craft kept the aft-clearance spawn height. That height measures a wheel origin, not the wheel foot,
so the feet started 0.4 to 0.6 m under the runway and the craft was thrown up.

## Fix

`GearSeating.Lowest` (new) and `GearSeating.FeetBelowSurface` (new). When `Solve` finds no seat,
`SeatOnGear` checks whether the existing placement would sink a wheel foot under the surface
(`FeetBelowSurface`, with the craft's current centre-of-mass radius). Only when a wheel foot sits more than
`GearSeatSinkToleranceMetres` (0.2 m) under the surface is the craft set so its lowest wheel foot touches the
surface, at pitch zero (`Lowest`). A craft whose feet are clear keeps its spawn placement exactly. `Solve` is
unchanged, so the plan 611 rules still hold.

Measured feet at the existing placement (feet under the surface, from the probe run): Satellite Launcher 0.93 m,
M2X ESTOC 0.59 m, Albatross 3 0.04 m. The threshold sits between the bouncing craft and Albatross 3.

An earlier version applied `Lowest` to every craft with no seat. That regressed Albatross 3
(`SurfaceExtent541Tests`: 3 hull points in contact at rest, expected 0), whose feet were 0.04 m under and
spawned right. Its test showed the fallback alone was the cause (disabled, all 6 pass). A first attempt at
the narrowed rule with no tolerance still sank Albatross 3, which is why the threshold exists.

## Result (game path, stock install, `PadSettleSweepTests`)

| Craft | Max rise before | Max rise after | Final tilt |
|---|---|---|---|
| Satellite Launcher | 0.625 m | 0.000 m | 6.2 deg (unchanged) |
| M2X ESTOC | 0.175 m | 0.000 m | 16.5 deg (unchanged) |
| M2X Zephyr | 0.065 m | 0.000 m | 20.1 deg (unchanged) |

Sweep count of 59 craft: 52 of 59 upright under the wheels-touch rule, before and after. Under the tilt-only
rule (final tilt under 5 degrees), 55 of 59 before and after.

Satellite Launcher now has all three wheels touching at rest. ESTOC and Zephyr still rest tail-down, with the
nose gear clear of the runway.

## Rule for planes

Runway craft count as upright when every wheel touches. Pad craft and craft without wheels use tilt under 5
degrees. Six runway craft have one wheel clear at rest: Gull, M2X ESTOC, M2X Speed Demon, M2X Zephyr,
Ravenspear Mk1 and Thunderbird. Thunderbird and Ravenspear Mk1 are two-wheel seats by the plan 611 design, so
the strict rule flags correct craft. The rule is an owner decision.

## Open

- ESTOC and Zephyr rest tail-down. The centre of mass lies 1.6 m behind the main gear by the craft file's own
  positions and masses, so this may be correct. Owner check against the original game
  (`docs/plans/owner-test-list.md`).
- The rule for two-wheel seats (see above).

## Checks

- Quick tier (`Tier!=Install&Tier!=Slow`): Data 1064 passed, Sim 5475 passed, ModHost.Native 690 passed
  with 8 skipped, zero failed (three Passed! lines).
- Install-backed filter (`LandedHold|Pad|Runway|PadSettleSweep|Plane355|PlaneHandling|Wheel|SurfaceExtent541`),
  install set: 381 passed, zero failed, Albatross 3 included.
- Godot build (`--no-incremental`): 0 warnings, 0 errors.
- Sweep after the fix (59 craft): upright 52 of 59 under the wheels-touch rule, 55 of 59 under tilt under 5
  degrees, the same as before the fix. Rises: Satellite Launcher, M2X ESTOC and M2X Zephyr 0.000 m (were 0.625,
  0.175, 0.065).
- `RunwaySeatFallbackTests` uses `GearSeating.Lowest` and `FeetBelowSurface`, which did not exist before this fix,
  so the test file does not compile on `origin/main`. Its red state is a compile failure, not a failing assertion.
