# 2247: a KAS winch pair in orbit stays in physics while it is linked

**Status:** done in code and measured (`-harness kas-cable`, orbit, round trip). Branch `2247-kas-linked-pair-physics`, uncommitted until the owner asks; not pushed.
**Fixes:** plan 2245's open items (a) the linked neighbour in orbit does not pull, and (b) the controlled craft gets no pack message. Both are deleted from the known-bugs KAS entry; (c) the strut in orbit stays there.

## Goal

A KAS link between the controlled craft and a neighbour in one orbit pulls the pair together when it is stretched, and holds it at the rest length, as the original does: a linked pair stays in physics (unpacked) rather than on rails, and both craft are told when they are packed and unpacked. A rails warp still packs them.

## Problem

Plan 2245 measured a winch pair at 4 m apart, rope at 4.19 m rest, round-tripped through 60 game seconds of 50x rails warp, then drifted to 12 m. The pair stayed at 12 m; nothing pulled it.

Root causes, both found in the sim:

- **The rope never acts on a rails end.** `ApplyVesselLinks` skips a link unless both ends are in physics or held on the ground (`TryLinkEnd`). A neighbour is on rails unless it is in `_unpacked`, and `MaintainNearbyPhysics` unpacks only within 200 m of the controlled craft, with no regard to a link. The controlled craft coasting at 1x never reaches `StepPowered` at all (the coast branch in `StepCore` calls `AdvanceRailsCheckingContact`), so `MaintainNearbyPhysics` never runs and `VesselLinkStretchedFor` is never asked. The stretch check only wakes a craft that is already on the powered path.
- **The controlled craft's pack state was never reported.** `IsOnRailsForExternal` read the controlled craft as on rails with `!TryPrimaryPhys(...)`, but `TryPrimaryPhys` is true on rails too: it reads the rails record into a physics state. So `ExternalVesselState.OnRails` was false for the controlled craft in every step, and the provider never saw it change (`ApplyPackStates`). Run 7 of plan 2245 shows the only pack change in the log was the port's.

Why it matters: a linked winch or tow bar in orbit is a link that does nothing once the craft coast, which is the case the mods' parts are built for. The controlled craft's winch never received its rails messages either.

## Solution

- **Keep a linked pair in physics.** While the controlled craft is joined by a rope to another vessel (not an anchor), it stays in physics at any warp that is not a rails warp: the coast branch enters the powered path, the rails-to-physics entry takes it into physics, and the coasting handoff to rails is suppressed. A neighbour joined to the controlled craft is unpacked at any distance (`LinkedToPrimary`) and is not packed while the rope holds. A rails warp still drops both to rails (the warp branch returns before any of this), so they pack together.
- **Physics rate.** The linked pair is a new reason for the high rate (`PhysicsRateReason.LinkedVessel`, input `LinkedToVessel`), so the rope solves at the high rate, as the physics-rate rules require for a feedback loop.
- **Pack state of the controlled craft.** `IsOnRailsForExternal` reads the flight's mode (`PrimaryPhysics is null`) for the controlled craft.
- **Pure rules.** `VesselLinkJoinsAnyVessel` and `VesselLinkJoins` (in `DemoFreePlaySession.VesselLinks.cs`) decide which links count: a rope with two vessel ends, never an anchored one.
- **Harness.** The drift moves the port's record and calls `ForgetNeighbourPhysics`, since the port is in physics now and its state would otherwise ignore the moved record.

Rejected: keeping every neighbour in physics in orbit (CPU cost, and the original does not); a rope that acts on a rails end by writing its record (the rope's motion would then not be physics). Links between two neighbours that are not the controlled craft are not covered: the powered path runs only while the controlled craft is in it, so such a pair still needs a separate rule (not in this plan).

## File Changes Summary

| File | Change | Rationale |
|------|--------|-----------|
| `sim/Presentation/PhysicsRate.cs` | Modify | `PhysicsRateReason.LinkedVessel`, `PhysicsRateInputs.LinkedToVessel` |
| `sim/Presentation/DemoFreePlaySession.PhysicsRate.cs` | Modify | reads `PrimaryLinkedToVessel()` into the inputs |
| `sim/Presentation/DemoFreePlaySession.VesselLinks.cs` | Modify | `PrimaryLinkedToVessel`, `LinkedToPrimary`, the pure `VesselLinkJoinsAnyVessel` and `VesselLinkJoins` |
| `sim/Presentation/DemoFreePlaySession.cs` | Modify | coast branch, rails-to-physics entry and handoff gate for a linked craft; neighbour unpacked at any range when linked; `ForgetNeighbourPhysics` |
| `sim/Presentation/DemoFreePlaySession.ExternalModules.cs` | Modify | `IsOnRailsForExternal` for the controlled craft reads the flight's mode |
| `godot/Scripts/Harness/Flight/KasCableCheck.cs` | Modify | the drift calls `ForgetNeighbourPhysics` |
| `tests/Periapsis.Sim.Tests/VesselLinkKeepPhysicsTests.cs` | New | the pure link rules |
| `tests/Periapsis.Sim.Tests/DynamicPhysicsRateTests.cs` | Modify | `LinkedToVessel` gives its reason |
| `docs/plans/known-bugs.md` | Modify | (a) and (b) deleted from the KAS entry; (c) kept |

## Implementation Order

1. Physics-rate reason and input; the pure link rules.
2. Session: coast branch, entry, handoff gate, neighbour unpack.
3. Controlled craft's `OnRails` read.
4. Unit tests.
5. Harness drift and the run.
6. Known-bugs edit.

## Verification

- Unit: `VesselLinkKeepPhysicsTests` (6 tests: a rope joins each of its two vessels; an anchored link joins none; no links; missing ids; either order and no third vessel; a neighbour on an anchor is not joined to the controlled craft). `DynamicPhysicsRateTests` gains the `LinkedToVessel` case. Targeted run: 47 passed.
- Harness: `PERIAPSIS_KAS_ORBIT=1 PERIAPSIS_KAS_ROUNDTRIP=1 PERIAPSIS_MODHOST_NATIVE=1 godot --path godot --audio-driver Dummy --max-fps 30 --log-file <out>/godot.log -- -harness kas-cable -out <out> -install C:/tmp/ksp-modtest-copy -saves <out>/saves -content-settings <out>/content.json -game-settings <out>/game.json -site orbit -mods KAS`, run `C:/tmp/w2247-run1`.

| Phase (run 1, after the change) | Mode | Session links | Apart | Pack sent / unpack sent |
|---|---|---|---|---|
| Round trip starts (100x requested) | physics | 1 (rest 4.190 m) | 4.000 m | 2 / 2 |
| On rails | rails | 1 | 4.000 m | 4 / 2 |
| Back to 1x after 60 game s on rails | rails | 1 | 4.000 m | 4 / 2 |
| In physics again | physics | 1 | 4.000 m | 4 / 4 |
| Drifted to 12 m | physics | 1 | 12.000 m | 4 / 4 |
| 0.5 s after the drift | physics | 1 | 4.005 m | 4 / 4 |
| 5 s after the drift | physics | 1 | 4.007 m | 4 / 4 |
| 10 s after the drift | physics | 1 | 4.010 m | 4 / 4 |

- Plan 2245's run (before): the same case stayed at 12.000 m for 26 s, with the controlled craft on rails the whole time, and one pack message in the run (the port's).
- After: the pair is pulled back from 12 m to 4.0 to 4.01 m within about half a second, the rope is slack at rest 4.19 m, no joint broken, host joints 1 throughout. The controlled craft and the port each got pack and unpack messages on the round trip (`pack changes`: each craft OnPartPack and OnPartUnpack, twice).
- Build: `godot/Periapsis.Godot.csproj` 0 warnings, 0 errors.
- Quick tier: see the report.

## Risk / Trade-offs

| Concern | Impact | Mitigation |
|---|---|---|
| The controlled craft is in physics whenever a rope joins it, so it costs CPU in orbit | Medium | only while a link holds; the high rate applies (one reason) |
| The controlled craft's pack messages now flow on every rails trip, including a landed craft held in warp | Medium | the same state the original reports; the landed craft in warp is on the held path, measured by the existing pad kas-cable run (not re-run here) |
| A pair of neighbours not joined to the controlled craft still stays on rails | Low for this case | not covered; a rule for it needs the powered path to run for them |

## Outcome

- The linked pair in orbit now pulls together and holds the rope at rest, through a rails round trip, with the pack messages both ways.
- Quick tier: ModHost.Native 688 passed, 8 skipped; Data 1406 passed; Sim 6391 passed, 1 skipped; 0 failed. The first run failed two `TrackingStation334Tests` (the controlled craft's id was read with no vessel left); a guard in `PrimaryLinkedToVessel` and `LinkedToPrimary` fixed it. Godot head: 0 warnings, 0 errors.
- Not done: a strut in orbit (known-bugs (c)); a save-and-resume of the linked pair; the landed pad kas-cable run was not re-run after the pack-state fix.
