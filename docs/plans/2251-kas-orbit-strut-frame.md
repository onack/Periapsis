# 2251: the KAS strut in orbit: the host's frame is not the fault

**Status:** diagnosis done, the 2249 hypothesis is refuted. No link fix; the strut is still refused in orbit. Branch `2251-kas-orbit-strut-frame`, committed on the branch, not pushed; worktree `C:/tmp/w2251-kas` kept.
**Fixes:** nothing closed. known-bugs KAS (c) is rewritten with the measured cause and the next step.

## Goal

Find the line in the mod host that puts the orbit port on the craft's up axis (plan 2249), fix the frame conversion, and prove the orbit strut links and holds through a rails round trip, with the pad numbers of 2249 unchanged.

## Finding

1. **The host's frame is consistent.** `NativeWorld.ToWorld` (x, y, z) to (x, z, y) is a reflection, and so is the sim's assembly-to-body map (`B·M`). Their product is a proper rotation, so `Quaternion.LookRotation(ToWorld(a(ez)), ToWorld(a(ey)))` gives exactly `ToWorld ∘ a` for the points of a part. Measured in the run: the active vessel's `ex`, `ey`, `ez` images are `(0,0,-1)`, `(0,1,0)`, `(-1,0,0)` for the attitude `(0.5, 0.5, 0.5, -0.5)`, and the same map holds for the port.
2. **The vessel's position is the sim's centre of mass.** Per-vessel diagnostic (temporary, removed): for the active craft `at` equals the floating origin and `comInert = (0, -0.533, 0)`; for the port `at - origin = (-0.004, 1.300, 0)`, `comInert = (0.0003, -0.1026, 0)`. The port's origin is therefore 0.870 m from the active origin (1.300 + 0.1026 - 0.533), which is the 0.9 m the host shows. The 1.3 m is the centre-of-mass separation.
3. **The 2120 shift is correct.** Adding `ToWorld(a_active(COM_active)) - ToWorld(a_port(COM_port))` makes the host's origin separation equal the sim's origin separation for any attitude (unit test below). Without it, the origins would be off by the centres' difference.
4. **The refusal is the layout.** The craft's strut hangs along file -Y, which is inertial -y, the velocity direction (the craft's centre of mass lies at -0.533 y). The port is placed ahead along the track, inertial +y. So the port lies on the strut's own line, 180 degrees from it. The harness's "forward 1.0" label (plan 2249) is the sim's assembly Z, which is the strut's axis direction in this layout, not a perpendicular one.
5. **Turning the strut does not yet give an accepted link.** Run `w2251-o2` (`PERIAPSIS_KAS_ORBIT_STRUT_ROT=0.7071068,0,0,0.7071068`, the strut turned 90 degrees about file X so its axis is perpendicular to the track, the port still along the track): `CheckBasicLinkConditions` is empty and `CheckCanLinkTo` false for the TJ1 port (the 2nd and 3rd targets are other mods' cable and hose ports, refused as incompatible types). So KAS's angle rule for TJ1 is not met by a perpendicular port at that position either; the strut's attach point and the port's own axis matter. Not resolved.

## Tests

`modhost/Tests/VesselFrameConversionTests.cs` (new, licence header):
- `A_part_point_drawn_through_the_host_rotation_is_the_world_image_of_the_sim_point_for_every_attitude` (six attitudes, five points).
- `Two_vessels_origin_separation_is_the_world_image_of_the_sim_origin_separation`.

Both pass (`dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj --filter VesselFrameConversionTests`: 2 passed). They would fail if the host's rotation and position used different maps, which is the bug the brief suspected; they hold, so no change to `NativeModuleProvider.cs`.

## Verification

- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): Data 1064 passed; Sim 5467 passed; ModHost.Native 690 passed, 8 skipped (688 before, plus the two new tests); 0 failed; three `Passed!` lines; no warning lines.
- `godot/Periapsis.Godot.csproj` Debug build: 0 warnings, 0 errors.
- Harness runs (`-harness kas-cable -site orbit`, `PERIAPSIS_KAS_ORBIT=1 PERIAPSIS_KAS_STRUT=1 PERIAPSIS_MODHOST_NATIVE=1`, `-mods KAS`, `-install C:/tmp/ksp-modtest-copy`, `--max-fps 30`, `--audio-driver Dummy`): `w2251-o1` (frame diagnostic, refused, `FAILS: links 0`), `w2251-o2` (strut turned, refused).
- **Not done:** the orbit strut link with a round trip, and the pad strut and tow bar re-runs. The orbit strut was never accepted, so no round-trip proof exists; the pad code was not changed, so the 2249 pad numbers are not re-measured here.

## Open

- A layout the TJ1 strut accepts in orbit: the port placed perpendicular to the strut's axis at its attach point (a cross-track offset along the orbit normal, which keeps the pair co-orbital), or the strut's attach direction matched to KAS's rule. Find KAS's angle rule for TJ1 first (the refusal logs give `CheckCanLinkTo` only; the rule is in the mod's DLL, read through the harness, not by reading decompiled code).
- Then: `PERIAPSIS_KAS_ROUNDTRIP=1` on the accepted layout (held and linked through a rails trip).
