# 1890: the gimbal's moment was counted twice (the "ignition kick" of plan 1888)

Branch `1890-ignition-kick`, from `1888-mechjeb-attitude` (485342e8). Not pushed, not merged.

## Problem

Plan 1888 saw, in a MechJeb ascent of the Kerbal X (native mod host), the body rate go from 0.01 to 0.44 rad/s between two
samples at the circularisation burn, one second of game time apart. The 1888 note read this as more torque than a 3 degree gimbal
on the 1500 kN centre engine can make (about 660 kN m, against about 1.55e6 kg m2 of pitch inertia). The task was to find out
whether the sim makes a kick at ignition, and if so, why.

## Reproduction without mods

Two sim-level fixtures, both with the attitude dynamics engaged (`physicsConfig` passed), in vacuum, no command until the throttle.

1. **Simple stack** (`IgnitionKickTests`): pod, tank and a 1500 kN gimballed engine on the vessel axis, 100 km, coast 1 s, then
   throttle 1. The centred engine changes the rate by 0 to 1e-6 rad/s in its first tick (the engine is reported as burning from the
   second tick).
2. **Stock Kerbal X** (`IgnitionKickKerbalX1890Tests`, install-backed): 80 km, staging until only the centre engine `liquidEngine1-2`
   fires, coast 1 s, then throttle 1 with no command. Rate change per tick: 0.00003 rad/s (0.0006 rad/s over 20 ticks).

So lighting the engine does not kick the body. The 0.44 rad/s of plan 1888 has to come from the control: the gimbal, which the
attitude controller drives. With a pitch command (`PitchRate = 0.5`) the Kerbal X sim turned at a rate that did not match the
physics:

| Quantity (Kerbal X, centre engine, gimbal -2.0 deg, 1500 kN) | Before | After |
|---|---|---|
| Body rate change per tick (1/30 s), pitch | 0.01462 to 0.01469 rad/s | 0.00743 to 0.00747 rad/s |
| Torque implied by I x dw / dt (I about 1.9e6 kg m2) | 830 kN m | 422 kN m |
| Gimbal component of the control torque (`LastGimbalTorqueBodyFrame`) | 408.5 kN m | 408.5 kN m |
| Thrust-line moment r x F(deflection), r = 7.8 m | 408.6 kN m (applied as well) | 408.6 kN m (the only one) |

The implied torque before the fix is the gimbal's 408.5 kN m plus the thrust-line moment of the same deflected thrust, 408.6 kN m,
plus the reaction wheel's 15 kN m (830 kN m). After the fix it is 408.5 kN m plus the wheel's 15 kN m (422 kN m), which is the physical
torque: a 2 degree deflection of 1500 kN at 7.8 m.

## Cause

`PoweredPhysics.StepWithThrusterAttitude` adds the moment of the thrust line to the burn torque (plan 1656, for an engine whose thrust
line misses the centre of mass). The thrust direction is already deflected by the gimbal there, so that moment is the gimbal's
moment. The control torque passed in (`controlTorque`) also carries the gimbal's torque (`ControlTorque`'s `GimbalTorque`, the
capacity-limited torque of the deflection). Both were added, so a deflected engine turned the craft twice as fast as the physics
allows. Plan 1656 added the thrust-line term to a sim that already had the gimbal term: its own comment says "before this only a
gimbal deflection gave thrust any moment", which was true of the earlier code and not of the code after the term was added.

## Fix

- `PoweredPhysics.StepWithAttitude` takes the gimbal component of the control torque as an optional `gimbalTorque` (default zero);
  `FlightSession` passes `gimbalTorque_Captured`.
- `StepWithThrusterAttitude` takes `controlTorque - gimbalTorque + r x F` when the thrust line applies (thrust above zero and a centre
  of thrust exists). When no thrust line applies (no engine groups), the gimbal torque stays in the control torque, as before.
- The legacy scalar control law (`ControlFrames.ControlTorqueInFrame`, no gimbal mounts) has no gimbal component, so it is unchanged.

## Tests

- `IgnitionKickTests.Lighting_a_centred_gimballed_engine_in_a_coast_does_not_kick_the_body_rate`: simple stack, one tick and
  eleven ticks, rate change below 0.02 rad/s.
- `IgnitionKickTests.A_deflected_gimbal_turns_the_craft_by_its_own_thrust_moment_and_no_more`: simple stack (no wheels, no RCS)
  with a pitch command; the mean torque over ten ticks (I x dw / (N dt)) must match the mean of |r x F(deflection)| to 5 %. Before
  the fix: 26,457 N m against 13,148 N m (2.01 times). After: within 5 %.
- `IgnitionKickKerbalX1890Tests.Lighting_the_centre_engine_of_the_stock_Kerbal_X_in_a_coast_does_not_kick_the_body_rate`: install-backed,
  stock Kerbal X with the centre engine alone, rate change below 0.02 rad/s in one tick and in eleven.

Related tests that pass after the fix: the gimbal set (`Gimbal*`), `OffsetThrustTorqueTests` (install), `ControlFrame089Tests`
(74 tests in that filter).

## What this does not show

- The plan 1888 ascent itself was not re-run. The 0.44 rad/s jump is not reproduced in the sim; the mechanism that makes the sim's gimbal
  torque double is reproduced, and at a full 3 degree deflection it roughly doubles the torque that 1888 compared against.
- With MechJeb's bang-bang pitch command (plan 1888's error flipping sign each sample) the gimbal saturates every sample. The doubling
  made that saturation twice as strong; the controller's own behaviour (its gain against the gimbal, its rate limit) is not changed here.
- Other engines with gimbals are covered only through the same thrust-line term; the per-engine sum (plan 1656) is still the centroid of
  all live engines with one common deflection (pre-existing).
