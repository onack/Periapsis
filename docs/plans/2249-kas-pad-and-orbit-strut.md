# 2249: KAS pad regression check, and the strut in orbit

**Status:** part done. Task 1 (the pad cases after plan 2247) is measured, with no regression. Task 2 (a strut that links in orbit and holds through a rails round trip) is **not** done: the cause is localised to the host's vessel placement in orbit, not fixed. Branch `2249-kas-pad-and-orbit-strut`, uncommitted until the owner asks (see the report); not pushed.
**Fixes:** nothing closed. known-bugs KAS entry (c) keeps the strut-in-orbit item, now with its diagnosis (the old "KAS's angle check against an along-track port" was a guess and is replaced).

## Goal

1. Plan 2247 changed when the controlled craft gets `OnPartPack`/`OnPartUnpack` and keeps roped pairs in physics. Re-run the landed pad cases (strut and tow bar, with and without `PERIAPSIS_KAS_ROUNDTRIP=1`) and compare with plans 2234 and 2244.
2. known-bugs KAS (c): find whether the orbit harness puts the port outside the strut's allowed angle, or whether the host reports a wrong frame to KAS in orbit.

## Task 1: pad results (no regression)

Runs on `origin/main` plus this branch's harness changes (the pad path is unchanged). Craft for the strut: a probe core with `KAS_TJ1` hung 1 m below it (`-craft kas-strut-pad.craft`, written in the run's scratch folder; the default craft is a winch and has no strut). `-mods KAS`, `PERIAPSIS_MODHOST_NATIVE=1`, `--max-fps 30`.

| Case | Link | Result | Plan 2234 / 2244 / 2126 baseline |
|---|---|---|---|
| Strut `KAS_TJ1`, port 1.3 m east, no round trip (`/c/tmp/w2249-p2`) | `LinkToTarget` true at 2 s | HOLDS: apart 1.286 m, rest 1.300 m, yanked to 3.0 m, 1 link | plan 2245 control (run 3, pad): apart 1.286, rest 1.300 |
| Strut, with `PERIAPSIS_KAS_ROUNDTRIP=1` (`/c/tmp/w2249-p3`) | true | round trip asked at 100x, clamp grants 100x, mode stays **Physics** (held pad craft never goes on rails); pack sent 0; HOLDS 1.286 / 1.300 | plan 2244: the same (`mode Physics` through the run, HOLDS) |
| Tow bar `KAS_TB60`, aimed at 0 deg, no round trip (`/c/tmp/w2249-p4`) | accepted at 0 deg | HOLDS: apart 2.473 m, rest 2.000 m, yanked to 3.0 m, 1 link; tilt 0.00 deg at every sample 0 to 19.87 s (dot 1.00000) | plan 2234 run 4: apart 2.473, rest 2.000, tilt 0.00 |
| Tow bar, with round trip (`/c/tmp/w2249-p5`) | accepted at 0 deg | HOLDS 2.473 / 2.000, tilt 0.00; mode Physics; pack sent 0 | plan 2244: the same mode line |

Reading: every pad number equals its recorded baseline. Plan 2247's pack messages and linked-pair rule act on orbit and rails; a held pad craft is never packed here, so the pad cases cannot show a change from it. The pad round trip still never reaches rails (the known risk in plan 2244: a landed craft held under warp). That is unchanged and not measured by this plan.

## Task 2: the strut in orbit

### What the layout is

`-harness kas-cable -site orbit` with `PERIAPSIS_KAS_ORBIT=1 PERIAPSIS_KAS_STRUT=1` now flies a strut craft (`WriteOrbitStrutCraft`: a probe core with the strut hung 1 m below it, unturned by default). The port is added in the same orbit, `StrutPortMetres` (1.3 m for the telescopic joint) ahead along the track.

Sim side, measured (run `/c/tmp/w2249-o13`): the port's offset from the controlled craft in the controlled craft's own axes is X 0.000, up 0.000, **forward 1.000** (1.300 m). So the sim places the port on the craft's forward axis, perpendicular to a hanging strut. That is the same geometry as the pad case, which links. The harness layout is therefore not the cause.

### What KAS sees

Refusal log (`kas-strut: refused by KAS`, all runs with the strut in orbit):

- `CheckBasicLinkConditions` returns no reasons for the `MdStrut` target; `CheckCanLinkTo` is false for **all eight** flag combinations (`checkX` flags off too), so the refusal is not the angle flag alone.
- Placements (KAS modules' transforms, Unity coordinates): controlled strut at (0, 0, -1), up (0, 0, 1), forward (-1, 0, 0). Port vessel node at (0, 0, 0.9), its JS1 at (0, 0, -0.1). The controlled craft's node is at (0, 0, 0).
- The head's scene places the two vessel roots 1.300 m apart (`GodotFrames.Position` of the snapshot), and the sim records agree (`PositionOf`, record and snapshot separations all 1.300). So the snapshot and the sim agree; the host's vessel transform does not.

Experiments (each run is one line in the log; all refused unless noted):

| Run | Change | Port vessel node (Unity) | Result |
|---|---|---|---|
| `w2249-o1` | strut unturned, port 1.3 m | (0, 0, 0.9) | refused |
| `w2249-o2` | strut turned +90 about X | same | refused |
| `w2249-o5` | strut turned +90 about Z | same | refused |
| `w2249-o9` | strut turned 180 about X | same | refused |
| `w2249-o4` | link at 15 s instead of 6 s | same | refused |
| `w2249-o10` | port at 2.0 m | (0, 0, 1.6) | refused (scene separation 2.000) |
| `w2249-o11` | host's plan 2120 centre-of-mass shift disabled (temporary toggle, removed) | (0, 0, 1.3) | refused |

Reading: in the host the port's vessel node moves along the controlled craft's **up** axis (Unity Z), not its forward axis, and the shift is the sim's separation minus about 0.4 m (the plan 2120 centre-of-mass term: 0.9 = 1.3 - 0.4, 1.6 = 2.0 - 0.4). KAS then sees the port above the strut, which is 180 degrees from the strut's hanging axis; changing the strut's own axis does not help, because the port's position is what is wrong. This is a host frame fault, not an angle the player would avoid.

### Not found yet

The host code that sets the vessel transform is `modhost/Runtime/NativeModuleProvider.cs`, `Step` (the `vessel.transform.position = ToWorld(at - origin)` line, the plan 2120 shift below it, and the `vessel.transform.rotation = LookRotation(ToWorld(...))` line after). The `ToWorld` Y/Z swap (`NativeWorld.ToWorld`) is a reflection, applied to positions and to the attitude's axes alike. The observed displacement direction (forward in the sim, up in the host) has not been traced to one of these lines yet. Not done: reading the sim's `ExternalVesselState.Attitude` and `BodyRelativePosition` for the port in the host's `Step`, and a unit test of `ToWorld` against the attitude. Those are the next steps.

## Harness changes (this branch)

- `KasCableCheck.cs`: `WriteOrbitStrutCraft` (the strut craft for orbit; `PERIAPSIS_KAS_ORBIT_STRUT_ROT` turns the strut, a quaternion x,y,z,w, for the experiment); `OrbitPortDistance` and `OrbitDriftMetres` (the strut's distance and yank length with a strut, the winch's otherwise); `PERIAPSIS_KAS_ORBIT_LINK_S` (the orbit link time, default 6 s).
- The refusal log now also prints the four-flag `CheckCanLinkTo` results, each module's part and vessel transform (`PlaceOf`), the sim, record, snapshot and scene separations, and the port's offset in the controlled craft's axes. An accepted link logs its placements (`kas-strut: accepted`).
- `Boot.cs`: the orbit craft is the strut craft with `PERIAPSIS_KAS_STRUT=1`, else the winch craft.
- No change in the sim, the data layer or the host (the temporary host toggle was removed).

## Verification

- Build: `godot/Periapsis.Godot.csproj` 0 warnings, 0 errors.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1064 passed; Sim 5467 passed; ModHost.Native 688 passed, 8 skipped; 0 failed; three `Passed!` lines; no warnings.
- Harness: the pad cases above (four runs) and the orbit runs above.

## Open

- Task 2: a strut that links in orbit and holds through a rails round trip. Not achieved. The next step is the host's vessel placement (above).
- The pad round trip never reaches rails (the held pad craft stays in physics), so the pad cases do not exercise the pack path (plan 2244's open item).
