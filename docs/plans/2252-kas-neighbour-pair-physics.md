# 2252: a KAS link between two neighbours stays in physics in orbit

**Status:** done in code and measured (`-harness kas-cable`, orbit, `PERIAPSIS_KAS_NEIGHBOUR=1`, round trip). Branch `2252-kas-neighbour-pair-physics`, committed on the branch, not pushed.
**Fixes:** the case plan 2247 left open: two neighbours joined by a rope (neither the controlled craft) stayed on rails, so the rope never acted.

## Goal

A rope between two neighbours in the load range of the controlled craft acts as the original does: the pair is unpacked and solved in physics while no rails warp runs, and packed together on rails warp.

## Problem

Plan 2247 kept a rope between the controlled craft and a neighbour in physics. A pair of neighbours (neither controlled) had no rule: `MaintainNearbyPhysics` unpacks by distance from the controlled craft only, and the coast branch never runs the neighbours' step at all, so the rope between them found no end in physics.

## Solution

- `DemoFreePlaySession.VesselLinks.cs`: `IsNeighbourLink` (a link between two vessels, neither the controlled craft), `NeighbourPairWithinLoad` (both distances within `ExternalModules.LoadRangeMetres`, 2500 m), `LinkedNeighbourPairInLoad` and `NeighbourKeptInLoad` (the session's use of them), `NeighbourDistance`, and `LinkKeepsPhysics` (plan 2247's `PrimaryLinkedToVessel` or the new pair rule).
- `MaintainNearbyPhysics`: a neighbour whose pair is kept is unpacked at any distance (`pairKept`); a pair with a member out of load range follows the distance rules as before.
- `StepCore` coast dispatch, the rails-to-physics entry and the handoff gate use `LinkKeepsPhysics()`. The controlled craft is in physics while a pair is in load range, because the neighbours' step runs only on the powered path.
- `PhysicsRate` input `LinkedToVessel` uses the same predicate, so the rope solves at the high rate.
- Rails warp still returns before all of this and clears `_unpacked`, so the pair packs together.

Rejected: keeping every neighbour in physics in orbit (CPU cost); a pair that is out of load range on one side (the distance rules pack each member, as before).

## File Changes Summary

| File | Change |
|------|--------|
| `sim/Presentation/DemoFreePlaySession.VesselLinks.cs` | new pure rules and session predicates |
| `sim/Presentation/DemoFreePlaySession.cs` | `pairKept` in `MaintainNearbyPhysics`; three gates use `LinkKeepsPhysics()` |
| `sim/Presentation/DemoFreePlaySession.PhysicsRate.cs` | input uses `LinkKeepsPhysics()` |
| `sim/Presentation/PhysicsRate.cs` | doc of `LinkedToVessel` |
| `tests/Periapsis.Sim.Tests/VesselLinkKeepPhysicsTests.cs` | 4 tests: neighbour link rule, controlled-craft and anchor exclusion, no controlled id, load-range boundary |
| `godot/Scripts/Harness/Flight/KasCableCheck.cs` | `PERIAPSIS_KAS_NEIGHBOUR=1`: third craft, control switch, drift, pull back, round trip, HOLDS/FAILS line |
| `docs/plans/2252-kas-neighbour-pair-physics.md` | this plan |

## Verification

**Harness** (`PERIAPSIS_KAS_ORBIT=1 PERIAPSIS_KAS_ROUNDTRIP=1 PERIAPSIS_KAS_NEIGHBOUR=1 PERIAPSIS_MODHOST_NATIVE=1`, `-site orbit -mods KAS`, install `C:/tmp/ksp-modtest-copy`, shot at 60 s). Run with the change: `C:/tmp/w2252-run1/godot.log`. Control (the two predicates forced to false, same case): `C:/tmp/w2252-run2-control/godot.log`.

| Phase | With the change | Control (no change) |
|---|---|---|
| Linked, controlled craft is the winch (before switch) | 4.000 m, rope rest 4.190 m | same |
| Control switched to the third craft | physics; pack/unpack 2/2 | same |
| Port drifted to 12.000 m | 12.000 m | 12.000 m |
| 0.5 s after the drift | 4.000 m (pair pulled back, pack/unpack unchanged 2/2) | 12.000 m (pack sent 3, unpack sent 2: one pack message more than with the change; the rope never acted) |
| 10 s after the drift | 4.002 m, controlled craft in physics | 12.000 m, controlled craft in physics |
| Rails warp (granted 50x of 100x asked) | pack sent 4 (pair packed together) | pack sent 4 |
| 60 game s on rails | apart 4.585 m | apart 12.000 m |
| Back to 1x (physics again) | 4.041 m; unpack sent 4 | not back: still on rails 15 s after 1x |
| 5 s after the round trip | HOLDS, 4.047 m vs rest 4.190 m | not reached (rails until the run ended) |

Caveat: on rails the pair drifted to 4.585 m in 60 game seconds, so the rails records separate; the rope pulls it back at once when physics resumes.

**Tests:** `VesselLinkKeepPhysicsTests` and `DynamicPhysicsRateTests`: 48 passed, 0 failed.

**Quick tier** (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`):
- `Passed!  - Failed: 0, Passed: 688, Skipped: 8, Total: 696` (Periapsis.ModHost.Native.Tests)
- `Passed!  - Failed: 0, Passed: 1064, Skipped: 0, Total: 1064` (Periapsis.Data.Tests)
- `Passed!  - Failed: 0, Passed: 5471, Skipped: 0, Total: 5471` (Periapsis.Sim.Tests)

**Build:** `godot/Periapsis.Godot.csproj` with `--no-incremental`: 0 warnings, 0 errors.

## Outcome

- A rope between two neighbours in load range acts in orbit: a 12 m drift is pulled back to rest within 0.5 s, the pair packs together on rails warp and unpacks together at 1x, and the rope holds at rest after the round trip.
- Not done: a pair with one member beyond the load range (both follow the distance rules); the rails warp was granted 50x, not 100x (the clamp, as in plan 2247); no save-and-resume of the pair.

## Risk / Trade-offs

| Concern | Impact | Mitigation |
|---|---|---|
| The controlled craft is in physics while a neighbour pair is in load range | Medium CPU | only while a rope holds; the high rate applies |
| A pair with one member beyond load range is packed member by member (as before) | Low | a pair beyond load range is not the case in the brief |
