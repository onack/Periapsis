# 2249 task: KAS pad regression check and the strut in orbit

Plan: `2249-kas-pad-and-orbit-strut.md` (read it first: the measurements and the open cause).

## Steps taken

1. Pad cases, after plan 2247: strut and tow bar, each with and without `PERIAPSIS_KAS_ROUNDTRIP=1`. Compare with plans 2234 and 2244. Result: no regression (table in the plan).
2. Orbit strut: the harness now flies a strut craft in orbit with `PERIAPSIS_KAS_STRUT=1` (`WriteOrbitStrutCraft`). Diagnose the refusal with the placements and the four `CheckCanLinkTo` flags. Result: the sim's layout is right; the host puts the port on the craft's up axis (plan, "What KAS sees").

## Run recipe

```
PERIAPSIS_KAS_STRUT=1 PERIAPSIS_MODHOST_NATIVE=1 "<godot editor console exe>" --path <worktree>/godot --audio-driver Dummy --max-fps 30 --log-file <out>/godot.log -- -harness kas-cable -out <out> -install C:/tmp/ksp-modtest-copy -saves <out>/saves -content-settings <out>/content.json -game-settings <out>/game.json -mods KAS -craft <out>/kas-strut-pad.craft
```

Orbit: add `PERIAPSIS_KAS_ORBIT=1` and `-site orbit`, drop `-craft` (the orbit craft is written by the harness). Tow bar: `PERIAPSIS_KAS_STRUT_PART=KAS_TB60`, no `-craft`. Round trip: `PERIAPSIS_KAS_ROUNDTRIP=1`.

The pad strut needs its own craft (the default `kas-cable` craft is a winch): a probe core (`probeCoreCube_100`, pos 0,0,0) with `KAS_TJ1_101` at 0,-1,0, rot 0,0,0,1, written to a scratch folder.

## Still to do (owner's call on the order)

- Host: find which line in `NativeModuleProvider.Step` puts the orbit port on the craft's up axis; then re-run `-site orbit` with `PERIAPSIS_KAS_STRUT=1` and expect `kas-strut: accepted`, and `kas-strut: HOLDS` after the round trip.
