# 2234: the head's tow bar pad craft falls over (test craft, not the sim)

**Status:** achieved for the head harness. The pad craft now stands on a wide base and stays upright, linked and unlinked (Outcome). Branch
`2234-pad-towbar-tipover` (from `origin/main` 927eb18b). The diagnosis is committed as `d0962b16`; the test craft, the harness's lean
log and the camera framing are uncommitted on the branch. Not pushed.
**Fixes:** the known-bugs KAS entry's "the pad craft tips over on the pad (77 degrees at 2.5 s)" sentence, its "give the test craft a stable
base and show it upright" open item, and the heading's "tips over on the pad" part (deleted; the owner's decision that the first craft was
an unstable build is recorded in the Cause section below, not in known-bugs).

## Problem

Plan 2233 found the head's pad craft (`WriteTowBarPad`: a lone `probeCoreCube` with `KAS_TB60` hung 1 m below it on its bottom node, 150 kg)
tips over on the pad: 0.8 deg at 0.2 s, 17.8 deg at 1.0 s, 77 deg at 2.5 s from the pad radial.

## Cause

The craft is a marginal build: its centre of mass sits at the edge of its support (the bar's tip, three contact points at x -0.01 to -0.04 m,
centre of mass at x = 0). The owner's decision (coordinator, 2026-12-10) is that it is an unstable test craft, so falling over is expected and
not a sim bug. The sim is not changed.

The first measurements (plan 2233's pad radial in the body frame) read 15 degrees on an unmoved craft, so that metric is wrong and was dropped.

## Layout chosen

`WriteTowBarPad` (`godot/Scripts/Harness/Flight/KasCableCheck.cs`) now writes three parts:

- `fuelTankSmallFlat_100` at the origin: the wide base (1.25 m across, bottom disc on the pad, 62.5 kg dry plus its stock fuel);
- `probeCoreCube_101` at (0, 0.597, 0) on the tank's top node (70 kg);
- `KAS_TB60_102` at (0.665, 0, 0), turned as before so its axis lies along the craft's X, on the tank's side (radial) node at (0.625, 0, 0),
  80 kg. Its link anchor sits about 0.70 m from the origin.

The probe core has only top and bottom stack nodes, so a side mount needs a part with a radial node; the earlier "bar on the core's side
node" candidates in the first version of this plan were not buildable with `probeCoreCube` (corrected here).

The centre of mass sits about 0.45 m east of the centre; the tank's radius is 0.625 m, so it is inside the base by about 0.17 m. The port
moves out to 2.0 m (the new default for `KAS_TB60`, `PERIAPSIS_KAS_STRUT_PORT` still overrides it) because the anchor is now 0.7 m out.

## Harness changes

- `KasCableCheck.cs`: the pad craft above; `StrutPortMetres` default 2.0 for `KAS_TB60`; a `kas-lean` line every 0.5 s in tow bar mode
  (up tilt against the pad's inertial radial, in degrees, and the X and Y dot products); a one-time `kas-aim: waiting for modules` line
  with the module counts when the tow bar's or the port's modules are not built yet (this is how the missing `-mods KAS` showed up).
- `Boot.cs` `FrameKasCable`: in tow bar mode the camera is fixed from the first frame, from the side (7 m back, 1.2 m up, aimed 0.6 m above
  the pad's origin). The draft patch in the scratchpad was not applied: its spawn-only mode was not needed for the picture.

## Numbers

Measured with the inertial radial: the craft's up axis (the sim's Z; it reads 1.0000 against the radial at spawn, so Y is not the up axis).
The reading is `acos(|dot|)` of Z against the pad's radial from `World.BodyPositions` of the pad's dominant body.

- Run 2 (unlinked: `-mods` not given, so the tow bar has no modules and no link, `--max-fps 30`): tilt 0.00 deg at every sample from 0.00 s to
  5.23 s (11 samples).
- Run 1 (unlinked, same craft and layout, Z read as dot only): dot 1.0000 at every sample from 0 to 20.87 s.
- Run 3 (linked: `-mods KAS`, `PERIAPSIS_KAS_STRUT=1 PERIAPSIS_KAS_STRUT_PART=KAS_TB60`, `PERIAPSIS_MODHOST_NATIVE=1`, `--max-fps 30`):
  `kas-aim: try 0 at 0 deg from east: KAS accepts the link` (at 0.23 s); tilt 0.00 deg at every sample from 0.00 s to 19.87 s (40 samples),
  X dot at most 0.0001 (0.006 deg). `kas-strut: HOLDS: apart 2.473 m, link rest 2.000 m, yanked to 3.0 m, links 1`.
- Run 4 (linked, the final code with the side camera, same numbers): `kas-aim` accepts at 0 deg; tilt 0.00 deg at every sample from 0.00 s to
  19.87 s; `kas-strut: HOLDS: apart 2.473 m, link rest 2.000 m`. Screenshot `C:/tmp/2234-run4/out/harness-kas-cable.png` (the craft is upright:
  the flat tank on the pad, the core standing on it, the bar out to the side at tank height).

Precision: the lean is printed to 0.01 degree; the `dot 1.00000` at five decimals puts the tilt under 0.01 degree. The metric is not run
against the old craft in this plan, so the tipping-detection check relies on plan 2233's own readings (dot 0.222, 77 degrees at 2.5 s, taken
with the same inertial radial in the head).

Logs and pictures: `C:/tmp/2234-run1` (unlinked, 21 s), `C:/tmp/2234-run2` (unlinked, the `-mods` mistake), `C:/tmp/2234-run3` (linked),
`C:/tmp/2234-run4` (linked, the picture above). Each run folder holds `godot.log`.

## Not verified / open

- Whether the original's craft with a tow bar below its core tips over on the pad too (`docs/plans/owner-test-list.md`, unchanged).
- The port's craft (`KAS_JS1` on a probe core, hung 1 m below) was not checked for lean; it is not the craft under test.
- Sweep bearings beyond the first accepted one (the first try linked).
- The picture was read by eye at 1152 x 648; the lean numbers, not the picture, are the evidence.
