# 2231: the head probe's tow bar: KAS's refusal reason read, the link still refused

**Status:** partly achieved. The refusal reason is now KAS's own text, and the picture-side cause is narrowed. The link is still not accepted.
Branch `2231-kas-tow-bar` (from `origin/main`, tip 39d2be74). Follows plan 2219 (`docs/plans/2219-kas-towbar-harness.md`).
**Fixes:** the known-bugs sentence "the cause is open ... the logs do not yet agree with the sim" is replaced with what KAS reports (the "()" was never KAS's text).

## Problem

In the head harness (`-harness kas-cable` with `PERIAPSIS_KAS_STRUT=1 PERIAPSIS_KAS_STRUT_PART=KAS_TB60`) KAS refuses the tow bar at every bearing
of the sweep. The refusal line printed `()`, so the reason was unknown.

## Cause of the empty reason (fixed)

`CheckCanLinkTo` is not a member of `ILinkSource` with three parameters. The lookup found nothing, `Invoke` was skipped, and the log wrote an empty
string. KAS's members, as the probe now lists them (reflection on the mod's own types, no decompilation):

- `KASLinkSourceBase.CheckCanLinkTo(ILinkTarget, Boolean, Boolean, Boolean) -> Boolean`
- `KASLinkSourceBase.CheckBasicLinkConditions(ILinkTarget, Boolean) -> String[]` (the reasons a link fails, empty when none)

The probe now calls both and logs the results.

## Fix (what changed)

- `KasCableCheck.TryLinkStrut`: searches the source's type and every interface for `Check`/`CanLink` methods, logs their signatures, and calls
  `CheckBasicLinkConditions(port, true)` and `CheckCanLinkTo(port, true, true, true)`.
- `KasCableCheck.Describe`: logs any returned value by type and members (a string array prints its items).
- `KasCableCheck.AimTowBar`: each try also logs the sim's pad-to-port vector against the stand-in's bar-to-port vector.

## Measurements (head probe, `kas-cable`, `PERIAPSIS_KSP_INSTALL` and `PERIAPSIS_MOD_CORPUS` = `C:/tmp/ksp-modtest-copy`, 30 fps cap)

- Run 4, bearing 0 (east), first refusal: `CheckBasicLinkConditions -> []`, `CheckCanLinkTo -> False`. The second target at the same bearing:
  `CheckBasicLinkConditions -> ["Incompatible target link type"]`, `CheckCanLinkTo -> False`.
- The port's end axis (stand-in) is world-vertical (`up (0,0,1,0,-0,0)`); the tow bar's axis is horizontal (`(0.30, 0, -0.95)`).
- Sim pad-to-port vector at 0 degrees: (-1.078, -0.001, -0.253) m (world axes); stand-in bar-to-port (-1.523, -0.898, -0.395) m, 1.81 m long.
  The stand-in bar-to-port length ranges 0.63 to 2.25 m over the twelve bearings, against 0.78 to 1.68 m for the bar.
- The sim's bearing circle lies in a vertical plane of the stand-in's world (port Y varies by 1.3 m as the bearing turns; the circle's centre is
  (0.55, -0.90, 0.57)).

## Not verified / open

- The link is still refused at every bearing. Positions were not brought within 0.05 m of the sim, so the required probe check is not met.
- The likely cause is the stand-in's landed attitude: the pad craft's bar points along a horizontal axis while the port's joint is vertical, and the
  sim's tangent plane comes out vertical in the stand-in's world. Which side is wrong (the pad craft's spawn attitude, the native layer's
  `LookRotation` of `AssemblyToInertial`, or the sim's pad radial) was not established. The native test
  `Kas_tow_bar_inside_its_range_holds_the_second_craft_at_its_length` links with the same geometry, so its stand-in axes should be compared
  first (not done).
- The picture (`kas-cable.png`) still shows no craft in frame.

## Next

1. Log the stand-in attitude of the pad craft and the port (their `up` and `forward`) and the sim's radial at the pad, in one run, and compare
   with the native test's values.
2. Fix the side that disagrees; then re-run `-harness kas-cable` with `PERIAPSIS_KAS_STRUT_PART=KAS_TB60` and expect `kas-aim: try N ... accepts`
   and a `kas-strut: HOLDS` line.
