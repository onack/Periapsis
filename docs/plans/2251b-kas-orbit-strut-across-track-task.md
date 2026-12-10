# 2251b task: the orbit strut across the track

Plan: `2251b-kas-orbit-strut-across-track.md` (read it first).

## Steps taken

1. Rebased the branch onto `origin/main` (the 2251 commit is on main now; the branch had nothing left to rebase).
2. Added `TryAddOrbitalVesselAcrossTrack` (sim) and the `AcrossTrack` harness switch for the strut in orbit, plus the across-track drift.
3. Run `w2251b-rt1`: port across the track by its centre of mass, refused (the origins were 0.4 m off the normal).
4. Run `w2251b-rt2`: placed by origin with the record's attitude, refused (origins 1.8 m apart; the record's attitude is not the effective one).
5. Run `w2251b-rt3`: placed by origin with the effective attitude: accepted; round trip holds (HOLDS 1.433 vs 1.369).
6. Pad strut (`w2251b-padstrut`) and tow bar (`w2251b-towbar`), one run each: the 2249 numbers, exactly.
7. Quick tier: three `Passed!` lines, no warnings. known-bugs KAS (c) deleted (solved).

## Harness recipes

Orbit strut, across the track, round trip:

```
PERIAPSIS_KAS_ORBIT=1 PERIAPSIS_KAS_STRUT=1 PERIAPSIS_KAS_ROUNDTRIP=1 PERIAPSIS_MODHOST_NATIVE=1 "<godot editor console exe>" --path <worktree>/godot --audio-driver Dummy --max-fps 30 --log-file <out>/godot.log -- -harness kas-cable -site orbit -out <out> -install C:/tmp/ksp-modtest-copy -saves <out>/saves -content-settings <out>/content.json -game-settings <out>/game.json -mods KAS
```

Pad strut: `PERIAPSIS_KAS_STRUT=1 PERIAPSIS_MODHOST_NATIVE=1 ... -harness kas-cable ... -mods KAS -craft <out>/kas-strut-pad.craft` (the probe core with `KAS_TJ1_101` at 0,-1,0, as in 2249).

Tow bar: `PERIAPSIS_KAS_STRUT=1 PERIAPSIS_KAS_STRUT_PART=KAS_TB60 PERIAPSIS_MODHOST_NATIVE=1 ... -harness kas-cable ... -mods KAS`, no `-craft`.

## Still to do

- Pad runs with `PERIAPSIS_KAS_ROUNDTRIP=1` (not repeated here).
