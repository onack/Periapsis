# 2251b: the KAS strut links in orbit across the track, and holds through a rails round trip

**Status:** done on branch `2251-kas-orbit-strut-frame` (committed, not pushed). Builds on 2251 (its diagnosis: the host's frame is consistent; the refusal is the layout).
**Fixes:** known-bugs KAS (c) (the strut refused in orbit) is solved; its text is deleted.

## Goal

Place the TJ1 port in orbit across the track (along the orbit normal, so the pair stays co-orbital), perpendicular to the strut, which hangs along the track. Then `PERIAPSIS_KAS_ROUNDTRIP=1`: the link must hold. Re-run the pad strut and the tow bar once.

## Cause of the earlier refusal (measured)

- Plan 2249/2251 layout: the port ahead along the track, on the strut's own line. KAS refused (empty basic-condition list, `CheckCanLinkTo` false for every flag).
- Across the track, placed by the centre of mass (run `w2251b-rt1`): the port's origin sat 0.4 m off the normal, because the craft's centre of mass lies 0.53 m along the strut from its origin and the port's only 0.10 m. The target's up stayed parallel to the strut's up, and the vector from the strut to the port was 107 degrees from the strut's axis: refused.
- Placed by origin (run `w2251b-rt2`): the primary's attitude used for the centre-of-mass term was the record's, not the sim's effective attitude, so the origins were 1.8 m apart. Refused.
- Placed by origin with the effective attitude (run `w2251b-rt3`): the origins are 1.3 m apart along the normal, the parts sit where the layout says. **Accepted.**

Reading: KAS accepts a TJ1 whose port is perpendicular to the strut, measured from the parts' origins, not from the centres of mass. The harness's "separation" is still the centres' (1.37 m in the run), the parts' distance is 1.30 m.

## Changes

- `sim/Presentation/DemoFreePlaySession.cs`: `TryAddOrbitalVesselAcrossTrack(path, catalogue, densities, bodyId, metres)`: the craft's origin is `metres` from the primary's origin along the orbit normal (primary position cross velocity), at the primary's velocity. The centre-of-mass terms use the primary's effective attitude and the craft's own attitude (from its state), and the assembly centre of mass (`CraftAssembly.ComputeCom`).
- `godot/Scripts/Harness/Flight/KasCableCheck.cs`: `AcrossTrack` (default on for the strut; `PERIAPSIS_KAS_ORBIT_TRACK=1` restores plan 2249's track layout). `AddOrbitPort` uses the across-track fixture in strut mode. `DriftPortInOrbit` moves the port along the normal in the same way (the offset of the centres is the same as the offset of the origins during a drift).

## Verification

Harness (`-harness kas-cable`, `PERIAPSIS_MODHOST_NATIVE=1`, `-mods KAS`, `-install C:/tmp/ksp-modtest-copy`, `--max-fps 30`, `--audio-driver Dummy`, temporary saves and settings per run):

| Case | Run folder | Result |
|---|---|---|
| Orbit strut, across the track, round trip (`PERIAPSIS_KAS_ORBIT=1 PERIAPSIS_KAS_STRUT=1 PERIAPSIS_KAS_ROUNDTRIP=1`) | `w2251b-rt3` | `kas-strut: accepted`, 1 link. Round trip: to rails at 100x (clamp grants 50x), on rails, back to 1x after 60 s on rails, in physics again with `links 1 (rest 1.369 m)`, `host joints 1`, `pack sent 4, unpack sent 4`. Drift to 3.0 m: the rope pulls it back to 1.43 m. `kas-strut: HOLDS: apart 1.433 m, link rest 1.369 m, yanked to 3.0 m, links 1` |
| Pad strut, port 1.3 m east (`-craft` probe core with `KAS_TJ1` at 0,-1,0, written to `C:/tmp/w2251b-pad/kas-strut-pad.craft`) | `w2251b-padstrut` | `accepted`, `HOLDS: apart 1.286 m, link rest 1.300 m, yanked to 3.0 m, links 1`. Plan 2249: apart 1.286, rest 1.300 (identical) |
| Tow bar pad (`PERIAPSIS_KAS_STRUT=1 PERIAPSIS_KAS_STRUT_PART=KAS_TB60`, no `-craft`) | `w2251b-towbar` | `accepted` at 0 deg, `HOLDS: apart 2.473 m, link rest 2.000 m, yanked to 3.0 m, links 1`. Plan 2249: apart 2.473, rest 2.000 (identical) |

Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1064 passed; Sim 5467 passed; ModHost.Native 690 passed, 8 skipped; 0 failed; three `Passed!` lines; no warning lines.

## Notes and limits

- The orbit round trip in `w2251b-rt3` ran through the rails trip with the link kept; the pair's own physics (the drift) is the harness's pull, as in plan 2245.
- The round trip's first rails stretch shows `apart 1.435` in physics before the trip, which is the centres' separation (the parts are 1.30 m apart); the harness's `HOLDS` tolerance is 0.75 m.
- `PERIAPSIS_KAS_ORBIT_TRACK=1` keeps plan 2249's track layout for comparison (refused).

## Open

- The pad runs here were one run each without `PERIAPSIS_KAS_ROUNDTRIP=1`. Plan 2249 also ran them with it; not repeated here.
- The 2249/2244 item (the held pad craft never goes on rails) is unchanged and not measured here.
