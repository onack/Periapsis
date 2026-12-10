# 2244: a vessel's trip onto rails sends its parts no pack message

**Status:** partly done. The provider and the session now send the original's pack messages for a vessel that goes on rails inside the load range; the
link's survival across such a trip is not measured in the harness (see Outcome). Branch `2244-kas-link-rails`, not pushed, uncommitted until the owner asks.
**Fixes:** the known-bugs KAS entry's "the head's tow bar ... a later port is refused at every bearing" sentence and its "whether the original's craft ...
tips over on the pad too" open question (both resolved by plan 2234: the pad craft stands on a flat tank, and the owner decided the first craft was an
unstable build). The entry's "a vessel going on and off rails (the host sends ... never OnPartPack ...)" item is narrowed, not deleted: the message part is
done, the measurement is open.

## Goal

A KAS link (a winch's cable, a tow bar, a strut) and the mods' parts it belongs to behave the same after their vessel has been on rails and back, as they
do in the original: the part is told it was packed and unpacked, so a mod's state machine that starts in the unpack message starts again.

## Problem

The sim puts a vessel on rails in two ways. The controlled craft has no physics while a rails warp runs (`AdvanceRailsCheckingContact` drops its flight).
A neighbour craft outside the physics bubble (`_unpacked`) is on rails while still within the 2.5 km load range (`ExternalModules.LoadRangeMetres`).
The mod host keeps the stand-in parts of every vessel in that range (`LoadedExternalVessels`), and it only destroys and makes parts again when a vessel
enters or leaves the range. So a vessel that goes on rails and comes back is never packed, never unpacked, and its parts never learn of the trip.

The host sends `OnPartUnpack` once, when a part is made (`NativeWorld.Finish`, plan 2109), and nothing else. The grep for `OnPartPack` finds no sender in
`modhost/` or `sim/`. KAS's winch connector starts its state machine in `OnPartUnpack` (plan 2109's reading [P]), so a winch that comes back from rails
without the message never re-enters its physics the way the original's does.

Why this matters: a linked winch or tow bar on a vessel that was warped or left and came back is the case the link tests never reach. The landed pad craft
in the harness is held under warp (`HoldOnSurface`), so it never goes on rails, which is why the existing round-trip check cannot show the fault.

## Solution

- The sim gives every loaded vessel's state a flag that says whether the sim runs it on rails this step: the controlled craft when it has no physics; a
  neighbour when it is outside the physics bubble and not held on the ground (a held craft is the ground's hold, and a loaded landed craft is unpacked in the
  original).
- The provider keeps the set of vessels it has told the parts are packed. At the head of each step it compares each listed vessel's flag with that set and
  sends `OnPartPack` to every stand-in part of a vessel that turned packed, and `OnPartUnpack` to those of a vessel that turned unpacked. A vessel no longer
  listed leaves the set. Each change is sent once.
- The send goes through the world's guard, so a mod's exception is logged and not thrown into the step, as the other part messages are.
- Creation keeps its `OnPartUnpack` (plan 2109). A part made while its vessel is packed gets that message at creation and the pack message at the next
  step, which is the order the sim's state gives; no separate path.

Rejected: sending the messages from the session (the session does not hold the parts); removing and making the parts again on every rails trip (the stand-in
state is then lost, and a link that names a part by its flight id breaks).

## File Changes Summary

| File | Change | Rationale |
|------|--------|-----------|
| `sim/World/ExternalModules.cs` | Modify | `ExternalVesselState.OnRails` (init, default false) |
| `sim/Presentation/DemoFreePlaySession.ExternalModules.cs` | Modify | fills `OnRails` through `IsOnRailsForExternal` |
| `modhost/Runtime/NativeModuleProvider.PackState.cs` | New | the transition set and the pack and unpack sends |
| `modhost/Runtime/NativeModuleProvider.cs` | Modify | one call at the head of `Step` |
| `modhost/Tests/PackStateTests.cs` | New | the transitions, once per change, and the removed vessels |
| `godot/Scripts/Harness/Flight/KasCableCheck.cs` | Modify | `PERIAPSIS_KAS_ROUNDTRIP=1`: a rails round trip with the link state logged at each phase |
| `godot/Scripts/Boot.cs` | Modify | the round trip's warp is passed into the harness step |
| `docs/plans/known-bugs.md` | Modify | resolved KAS text deleted; the open part narrowed |

## Implementation Order

1. Sim flag and its derivation (`OnRails`, `IsOnRailsForExternal`).
2. Provider transition set and sends (`NativeModuleProvider.PackState.cs`, one call in `Step`).
3. Unit tests for the transitions.
4. Harness round trip (`PERIAPSIS_KAS_ROUNDTRIP=1`) to log the link state through a rails trip.
5. Known-bugs edit.

## Verification

- Unit: `PackStateTests` (5 tests): a vessel going on rails is packed once; coming back is unpacked; two vessels change independently; a vessel the step
  no longer lists leaves the set; a state with no key is ignored.
- Harness: `-harness kas-cable` with `PERIAPSIS_KAS_STRUT=1 PERIAPSIS_KAS_STRUT_PART=KAS_TB60 PERIAPSIS_KAS_ROUNDTRIP=1`. Measured at baseline (before the
  provider change): the warp was granted (100x) but the pad craft stayed in physics (`mode Physics` through the run), so no rails phase was reached and the
  link stayed `HOLDS` (apart 2.473 m, rest 2.000 m, yanked to 3.0 m, 1 link, 3 host joints, 0 broken).
- Regression: the quick tier and the targeted modhost tests (run by the caller).

## Risk / Trade-offs

| Concern | Impact | Mitigation |
|---------|--------|-----------|
| A neighbour within 2.5 km but outside the bubble gets a pack message on its first step, which the original would also give it | Medium | the flag is false for a held craft, so a landed craft on the pad is not packed |
| A KAS state machine that reacts badly to `OnPartPack` (the original's reaction is not measured) | Medium | open: the rails trip is not yet run through KAS; the message is sent as the original names it [P] |
| The round-trip harness cannot reach the pack path (landed craft held under warp) | High for verification | recorded as open in known-bugs; an orbital linked fixture is the next step |

## Outcome

- Code: the sim flag, the provider's transition set and sends, and five unit tests are on the branch, uncommitted.
- Measured: at baseline the round trip did not reach rails (the landed craft stayed in physics under 100x), so the pack path was not exercised; the link
  read `HOLDS` throughout. Nothing was measured on KAS's reaction to the message.
- Not done: a linked pair in orbit (or a neighbour in the air beyond the unpack range) run through a real rails trip, to show whether the link and the winch
  state survive with the messages. That is the open item in known-bugs.
