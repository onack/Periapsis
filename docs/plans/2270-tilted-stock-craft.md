# 2270: why four stock craft settle tilted on the pad and runway

**Status:** measured, cause partly established. No product change. Branch `2270-tilted-stock-craft`, not pushed.
**Fixes:** none. Adds a trace dump to the sweep; the open P2 known-bugs entry is narrowed to the three runway craft.

## Question

Plan 2266's sweep (game path, stock install, 30 s, no input) finds 55 of 59 stock craft upright. Four are not: AeroEquus (pad, 7.8 degrees),
M2X ESTOC (runway, 16.5), M2X Zephyr (runway, 20.1), Satellite Launcher (runway, 6.2 after a 0.625 m rise). Is this the craft's natural rest, or a defect?

## Result

Full sweep rerun, unchanged code: **55 of 59 upright before, 55 of 59 after** (the same four). Upright is a poor measure for planes: the sweep's
tilt is the angle of body +Z to the radial up, and +Z is a plane's dorsal axis, so a plane's pitch and roll are mixed in one number. The sweep
keeps the measure; the trace now also prints each craft's centre of mass, hull points and wheel anchors (`DumpGeometry`, trace mode only).

| Craft | Site | Final tilt | Cause | Status |
|---|---|---|---|---|
| AeroEquus | pad | 7.78 | Natural rest on three lowest hull points. The craft has no landing gear. | Correct, not a defect |
| M2X ESTOC | runway | 16.52 | Not established (see below) | Open |
| M2X Zephyr | runway | 20.06 | Not established (see below) | Open |
| Satellite Launcher | runway | 6.17 | Not established; 0.625 m rise | Open |

### AeroEquus (natural rest, verified)

At the settled pose the three lowest hull points (body frame) are (0.00, 0.63, -3.58), (-1.01, -1.62, -3.29) and (1.45, -1.45, -3.27), all at the
surface. The plane through them has normal (-0.0171, 0.1342, 0.9908). The measured up vector in body coordinates is (-0.017, 0.134, 0.991). The
two agree to the third decimal, so the tilt is the geometry of the three points: acos(0.9908) = 7.8 degrees. The centre of mass (0, 0, 7.89) projects
inside that triangle (hand check of the three edge tests). A natural tripod rest; no gear, no roof path, no spawn drop.

### Runway craft (open)

Method: the trace dump gives each wheel anchor, hull point and the centre of mass in body coordinates. The runway is taken as the pad deck
minus `StockRunwayDropBelowPadMetres` (2.0 m); the session's resting surface radius is 0 for these craft (the runway is terrain, not a facility
surface), so that level is an assumption, not a read.

- **ESTOC:** mains (two gear bays at y = -1.63) carry the load; the nose bay (y = -4.62) is 0.6 m clear. The lowest belly point (y = -1.16) is
  0.3 m below the level the mains stand on. Aft hull points (y = 2.0 to 2.6) are 0.16 to 0.19 m above the belly point, so the tail is not
  on the ground. The centre of mass reads y = +1.59, aft of every contact. Taken as read, the craft would tip tail-down and is not in equilibrium.
- **Zephyr:** the same pattern (mains at y = -0.75, centre of mass at +1.83, belly 0.44 m below the mains' anchors).
- **Satellite Launcher:** all three gear loaded (the two GearMedium and GearSmall anchors sit within their reach). The hull's lowest points
  (about 0.18 m below the assumed level) are not counted as hull contact. The centre of mass reads y = +3.61, aft of the mains at +0.26.

The contradiction is the same in all three: the reported centre of mass lies outside the supports. Two explanations fit the numbers, and neither
is checked yet:

1. **The centre of mass's Y sign is reversed relative to the anchors and hull points for SPH planes** (an SPH plane's nose is body -Y). With
   y mirrored, the centre of mass lies between the supports for all three: ESTOC at -1.59 between the mains (-1.63) and the belly (-1.16); Satellite
   Launcher at -3.61 between the nose bay (-3.75) and the mains (+0.26). Then the rest is natural and the cause is a frame defect in the centre of
   mass (or the anchors), which would also change the plane's balance everywhere.
2. **The runway surface under the belly and tail is not the level the wheels stand on** (a hull point 0.1 to 0.3 m into the ground is held up by
   the hull contact). Then the cause is a surface mismatch between the hull probe and the wheel probe.

The next measurement that settles it: read the centre of mass and one gear anchor from the craft file's own positions for one SPH plane
(`Ships/SPH/M2X ESTOC.craft`), and read the ground height under the belly from the runway probe, not from the drop constant.

### Satellite Launcher rise (0.625 m)

Its wheels all load within reach, and the hull lowest points sit below the assumed runway level without counting as contact. A rise of
0.6 m is more than a wheel's travel (0.5 m), so the spawn probably puts the craft lower than its rest, and the gear pushes it up. Not confirmed
(spawn heights and the suspension's initial state were not read).

## Checks

- Full sweep (`PadSettleSweepTests`, install-backed, no trace): 55 of 59 upright, same as plan 2266 (no product change).
- Trace of the four craft (`PERIAPSIS_PAD_SWEEP_TRACE=1`): the same final tilts as the sweep (7.783, 16.520, 20.064, 6.168).
- Quick tier, filtered install tests and the godot build: see the task doc.

## Open

- Runway craft: decide between explanation 1 (centre of mass frame) and explanation 2 (surface mismatch) with the measurement above.
- Plane measure: the sweep should read pitch and roll separately for planes; not changed here.
- Satellite Launcher's rise: read the spawn height against the gear's initial compression.
