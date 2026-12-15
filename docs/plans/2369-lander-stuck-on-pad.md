# Plan 2369: the stock Two-Stage Lander stays on the pad

**Fixes:** known-bugs "Stock Two-Stage Lander stays on the pad at 240 kN of thrust (plan 2367)" (entry deleted).

## Problem

Plan 2367's launch trace showed `thrustN` 240,000 N after the stage press of the stock `Ships/VAB/Two-Stage Lander.craft`
(no mods) against a weight of about 112 kN, yet the craft stayed at 8.2 m for 30 s. Kerbal X climbs (3,887 m at 30 s).

## Diagnosis (measured 2026-12-15, reference install, run `C:\tmp\2369d-out-1`)

1. **The first stage is right.** The craft file puts four `liquidEngine3.v2` (LV-909 class) at `istg = 2`, the stage the
   first press fires; the decouplers and sepratrons are `istg = 1`, the centre LV-909 `istg = 0`. No launch clamps.
2. **240 kN is the vacuum rating, not the force.** The trace's `thrustN` reads `DemoFreePlaySession.ThrustForceNewtons`
   (`sim/Presentation/DemoFreePlaySession.cs:1417`) = `SimpleThruster.ThrustForceNewtons`
   (`sim/Resources/SimpleThruster.cs:217`), which is the vacuum Isp times the mass flow ("at vacuum (p=0)"). Four
   engines at `maxThrust = 60` give 240 kN. The force the step applies uses the Isp at the local pressure:
   `AppliedThrustNewtons` (`DemoFreePlaySession.cs:6433`, acceleration integrated times step-start mass).
3. **Measured applied thrust: 61,051 N** (new `appliedThrustN` column, t = 1.5 to 30 s). The install's numbers give
   4 x 60 x 85 / 345 = 59.1 kN at 1 atm (`liquidEngineLV-909_v2.cfg:50,68-69`); the pad sits slightly below 1 atm, so
   61 kN is within 3.3 % of that. Weight 11,410 kg x 9.81 = 111.9 kN (`Craft diag` totalMass). **Thrust-to-weight
   0.55**: the craft cannot leave the pad at sea level, so altitude 8.17 -> 8.19 m is correct behaviour. [P]
   (the original game derives LV-909 sea-level thrust the same way from the same curve; not run in the original here.)
4. Not a contact, leg, clamp or direction problem: with T/W below 1 there is nothing to explain.

Plan 2367's root cause 2 (T/W 0.84 from a 7,143 kg mass) was right in kind; its slice A refutation compared the
vacuum figure with the weight. The craft is a lander for low gravity.

## Fix (done on this branch)

The launch trace (`godot/Scripts/Harness/Harness.cs`, launch line) keeps `thrustN` (comment now says vacuum rating)
and adds `appliedThrustN` = `AppliedThrustNewtons`, so a T/W read from the trace uses the real force.

## Acceptance

- `-harness launch` on the stock Two-Stage Lander: `appliedThrustN` within 10 % of 59.1 kN after the press (61,051 N, met).
- Kerbal X stock: still climbs; harness-only change, no sim code touched.
- `godot/Periapsis.Godot.csproj` 0 warnings; quick tier three `Passed!` lines.

## Outcome

See the task doc. No sim change; the bug was a misread trace.
