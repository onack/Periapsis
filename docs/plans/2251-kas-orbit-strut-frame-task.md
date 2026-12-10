# 2251 task: the KAS orbit strut's frame

Plan: `2251-kas-orbit-strut-frame.md` (read it first).

## Steps taken

1. Checked the host's vessel placement (`NativeModuleProvider.Step`, the position and the 2120 shift) and `NativeWorld.ToWorld`. The rotation (`LookRotation` of the images of the assembly's Z and Y) and the position map agree: their product is proper, so no frame fault.
2. Added a temporary per-vessel log (`PERIAPSIS_FRAME_DIAG`) to the host, ran `-harness kas-cable -site orbit`, read the centres of mass and origins, then removed it.
3. Wrote `modhost/Tests/VesselFrameConversionTests.cs` (two invariants: part points and origin separations), both pass.
4. Ran one more orbit run with the strut turned 90 degrees about X (`PERIAPSIS_KAS_ORBIT_STRUT_ROT`): refused.
5. Rewrote known-bugs KAS (c) with the cause and the open next step. Quick tier and the Godot build: see the plan.

## Harness recipe

```
PERIAPSIS_KAS_ORBIT=1 PERIAPSIS_KAS_STRUT=1 PERIAPSIS_MODHOST_NATIVE=1 "<godot editor console exe>" --path <worktree>/godot --audio-driver Dummy --max-fps 30 --log-file <out>/godot.log -- -harness kas-cable -site orbit -out <out> -install C:/tmp/ksp-modtest-copy -saves <out>/saves -content-settings <out>/content.json -game-settings <out>/game.json -mods KAS
```

## Still to do

- A layout KAS accepts in orbit (the port perpendicular to the strut's axis), then a round trip and the pad re-run.
