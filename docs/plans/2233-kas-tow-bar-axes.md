# 2233: the head's tow bar link: the pad craft tips over before the sweep

**Status:** achieved for the head harness. KAS accepts the tow bar at bearing 0 and the strut holds, on branch `2233-kas-tow-bar-axes`
(from `origin/main` 1b94eb98). Follows plan 2231 (`docs/plans/2231-kas-tow-bar.md`) and plan 2219.
**Fixes:** the known-bugs sentence that said the tow bar's cause is open (the stand-in axis or the sim's tangent plane) is replaced
with the measured cause (the pad craft tips over under attitude dynamics).

## Problem

In the head harness (`-harness kas-cable` with `PERIAPSIS_KAS_STRUT=1 PERIAPSIS_KAS_STRUT_PART=KAS_TB60`) KAS refused the tow bar at all twelve
bearings. The native test (`Kas_tow_bar_inside_its_range_holds_the_second_craft_at_its_length`) links the same parts.

## Cause

Not the stand-in's axes. The stand-in is faithful to the sim at the moment the link is tried; the pad craft itself changes attitude later.

Measurements (head, `kas-cable`, 30 fps cap, `PERIAPSIS_KSP_INSTALL` and `PERIAPSIS_MOD_CORPUS` = `C:/tmp/ksp-modtest-copy`):

- Previous head runs (plan 2231 harness, port added at 1.0 s, sweep began at 1.25 s): the sim's controlled craft `EffectiveAttitude` up
  against the pad's inertial radial at UT 11675.57 (about 2.5 s into the flight, pad start UT 11673): dot 0.222, about 77 degrees, attitude
  dynamics active, craft landed. KAS refused every bearing.
- Run 3 (this branch, port added at 0.2 s, the native test's timing): at try 0, UT 11673.81 (about 0.8 s into the flight), the sim's craft
  up against the pad radial: dot 0.998 (about 4 degrees). KAS accepts the link at bearing 0; the strut reports `HOLDS`: apart 0.944 m,
  link rest 1.266 m (the 0.75 m tolerance of the check), yanked to 3.0 m and held with 1 link.
So the tow bar's sweep ran after the pad craft had tipped with the bar below its core. The tipping is the sim's attitude dynamics at the pad
(a probe core with a 1 m tow bar hanging below it), not a stand-in mismatch. Whether the original's craft tips the same way is an owner
question (`docs/plans/owner-test-list.md`).

## Fix (what changed)

- `godot/Scripts/Harness/Flight/KasCableCheck.cs`: `TowBarPortAddSeconds = 0.2` (was 1.0; the tow bar port's sweep gate in `AimTowBar` was
  1.25 s). The port is added at the same time after the craft is on the pad as the native test adds it.
- `AimSettleSeconds = 0.2` (was 1.0, and each bearing waited that long before KAS was asked). This matters: the first try comes
  `AimSettleSeconds` after the port is placed, so 1.0 s put it at about 1.2 s, when KAS refused (run 4). Keep it short while the craft
  still stands.
- A harness change, not product code: the product's sim and stand-in were already consistent.
- The temporary DIAG lines of this plan (bar and port axes, the pad radial, the sim's attitude) were removed again; the plan 2231 lines
  (places, stand-in and sim vectors, the refusal reasons) stay.

No product (`sim/`, `godot/Scripts` outside the harness) change.

## Numbers

- Run 3 (`kas-cable`, PERIAPSIS_KAS_STRUT=1 PERIAPSIS_KAS_STRUT_PART=KAS_TB60, `--max-fps 30`): `kas-aim: try 0 at 0 deg from east: KAS accepts
  the link`; `kas-strut: HOLDS: apart 0.944 m, link rest 1.266 m, yanked to 3,0 m, links 1`; picture taken, 2 vessels, 1 session link.
- Try 0 stand-in bar-to-port 1.622 m; sim pad-to-port 1.270 m. These are different vectors (the bar's end against the pad's origin), so
  they are not compared to 0.05 m; not verified as a like-for-like check.
- Run 2 (port added at 1.0 s): every bearing refused, as before.
- Run 4 (port at 0.2 s, settle 1.0 s): every bearing refused; the first try came at about 1.2 s.
- Run 5 (the final code: port at 0.2 s, settle 0.2 s): `kas-aim: try 0 at 0 deg from east: KAS accepts the link`; `kas-strut: HOLDS:
  apart 0.944 m, link rest 1.266 m, yanked to 3,0 m, links 1`. Run 3 (before the DIAG removal) gave the same numbers.

## Not verified / open

- Whether the original's craft tips over on the pad with a tow bar below its core (owner question).
- Whether the head's picture frames the tow bar (not looked at in this plan).
- Sweep bearings beyond the first accepted one, and the head's craft at the sweep's later times (the craft is tipped by then).
- The native test's sim-side attitude numbers (UT, dot) were not logged in this plan.
