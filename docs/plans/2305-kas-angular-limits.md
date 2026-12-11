# 2305: KAS links turn the two craft by a joint's cone and locked axes

**Status:** implemented on branch `2305-kas-angular-limits` (from `origin/main`), committed on the branch, not pushed.
**Fixes:** the known-bugs KAS entry's sentence "a joint's angular limits are not simulated (a link between two craft has no torque, so a cone or twist limit of a joint does nothing: KAS's flexible telescopic joint `KAS_TJ2` has a 100 degree cone limit)". The cone and the locked axes are simulated now; the twist (angular X) limit and the scalar-inertia caveat stay open in the entry.

## Goal (owner request, plan 2305)

Between two linked craft, a joint's angular limits act: when the angle between the two ends' link axes passes the joint's cone, a corrective angular impulse
turns the craft back (equal and opposite, so the pair's angular momentum is unchanged); a locked angular axis holds the relative orientation. Cost stays
O(links) per tick. Builds on plan 2302, which gave the links their linear springs and dampers.

## Design

- **Cone (relative).** Each end has a link axis fixed in its own body: the link's direction when the link was made, seen from that craft. The cone limits the
  angle between the two ends' axes (each turned by its craft's orientation). That is Unity's swing limit of a joint: the relative angle between the two frames.
  A pair turning together about the joint point leaves the angle as it is, so it is not limited. The couple is solved against the relative spin with the
  two inertias (`VesselAngularLink.Cone`), one-sided: it pushes only past the cone.
- **Why not an absolute cone.** The first version measured each craft's axis against the link's direction. Two craft spinning together about the joint point
  keep their total momentum, so a one-sided couple against each craft's own angle could not hold it: the test swing went through pi. The relative form is the
  limit a joint has.
- **Locked axes.** A locked angular axis of the joint (in the joint's own frame, `X = axis`, `Z = axis x secondaryAxis`, `Y = Z x X`) holds the relative
  orientation: the rotation error from the rest relative orientation, projected on the axis, is driven to zero, with the relative spin about it. A fixed joint
  locks all three axes; a configurable joint locks the axes whose motion is `Locked` (so a rigid strut with all three locked holds its full orientation).
- **Couple, not a force.** Both limits are couples: an impulse `λ·axis` on one craft and `-λ·axis` on the other. Angular momentum of the pair is conserved (a test
  checks it to 1e-9). The linear link (plan 1755/2302) is unchanged.
- **Held ends.** A craft held on the ground (or the pad, or an anchor) has zero inverse inertia and no spin: the other craft takes the couple.
- **Inertia.** One scalar per craft: `Max(0.1, MomentOfInertia.Compute(parts, com, extents))`, the same scalar the flight's attitude dynamics uses. It is read when
  the link's limits are set (not per tick: a per-part sum every tick would be O(parts) per link). A craft with no parts takes no couple.
- **Which joints.** The cone is the smaller of the Y and Z angular limits when both are `Limited` (Unity's limits are in degrees; a zero limit is none).
  KAS_TJ2 is a connector body with a joint to each end (a bridge, plan 2126), so its link comes from `BridgeSpec`, not from a joint on a part. Its cone is the
  larger of its two joints' cones (`WithBridgeCone`): both joints limit Y and Z at 100 degrees, so the link carries a 100 degree cone and no locked axis
  (the bridge has no part frame to read locked axes in, so none are given). KAS_TJ1 (all locked, a rigid bar on parts) carries three locked axes and no cone.
  A tow bar (`KAS_TB60`, also a bridge) takes the cone of its joints the same way.

## Changes

| File | Change |
|---|---|
| `sim/Physics/VesselAngularLink.cs` (new) | `AngularBody`, `VesselAngularLink`: `Solve` (cone, then locked axes), `Cone`, `Hold`, `Couple` |
| `sim/Presentation/DemoFreePlaySession.VesselLinks.cs` | `VesselLink.Angular`, `InertiaA`/`InertiaB`; `SetLinkAngular` (rest geometry, inertia); `LinkAngularEnd`, `StoreLinkAngularEnd`; `ApplyVesselLinks` solves after the linear solve |
| `sim/World/ExternalModules.cs` | `IExternalVesselLinks.SetLinkAngular` (default no-op); `using System.Collections.Generic` |
| `modhost/Runtime/NativeModuleProvider.VesselLinks.cs` | `LinkSpec` carries `ConeRad` and `LockedAxes`; `SyncVesselLinks` sets them; `SameSpec` compares them; `SpecOf` wraps `SpecCore` and attaches `WithAngular` for joints on a part, `WithBridgeCone` for a bridge |
| `modhost/Runtime/NativeModuleProvider.Joints.cs` | `AngularOf`, `WithAngular`, `LockedAxesInVessel` |
| `modhost/Tests/KasFromDllTests.Joints.cs` | `Kas_flexible_telescopic_joint_link_carries_its_100_degree_cone`, `Kas_rigid_strut_link_locks_all_three_angular_axes` |
| `docs/plans/known-bugs.md` | the KAS entry: the angular sentence rewritten to the open part (twist limit, scalar inertia) |

## Tests

- Sim, `VesselAngularLinkTests` (8, no install): the cone holds (worst overshoot below 0.01 rad on a 2 rad/s swing at 30 Hz, and the cone is reached);
  a pair turning together is not limited; a swing inside the cone is not pushed; the couple conserves the pair's angular momentum to 1e-9 (unequal inertias,
  150 ticks); a locked axis holds the relative orientation (0.3 rad back to under 1e-3 rad in 30 ticks); a locked axis holds the relative spin about it; a held
  craft takes no couple; a link with no cone and no lock turns nothing.
- Sim, the existing link tests (`VesselTetherTests`, `VesselLinkTests` and the rest of the `VesselLink` family) run unchanged.
- ModHost, `KasFromDllTests.Joints`: `Kas_flexible_telescopic_joint_link_carries_its_100_degree_cone` (cone 99 to 101 degrees, no locked axis) and
  `Kas_rigid_strut_link_locks_all_three_angular_axes` (three locked axes, no cone).

Not tested: a dynamic KAS swing (a KAS pair in physics, swung past 100 degrees, held by the cone). The KAS fixtures put both craft on the pad, which are held
ends with no spin, so the couple has nothing to turn there. The sim tests cover the dynamics; the modhost tests cover what the joint hands the flight.

## Outcome

Done in this branch: a KAS link between two craft now carries an angular constraint. The cone is the smaller of the joint's Y and Z
angular limits (relative angle between the two ends' link axes, as a swing limit); a Locked angular axis holds the relative
orientation (rotation vector) about that axis. Each tick the solver applies equal and opposite couples to the two ends, so the
pair's angular momentum is conserved, and the work is O(links).

- Sim: `VesselAngularLinkTests` 8 of 8 pass (cone holds, pair turning together is not limited, swing inside the cone is untouched,
  momentum conserved to 1e-9, locked axis holds the orientation to under 1e-3 rad, locked spin holds, a held craft takes no couple,
  a link with neither cone nor lock turns nothing). `VesselTetherTests`/`VesselLink` pass with it (47 of 47 across the filter).
- Modhost: `KasFromDllTests` 48 of 48 pass, including the two new tests (KAS_TJ2 flexible joint: cone 100.00 deg; rigid strut
  TJ1: three locked axes, no cone) and the tow bar and winch tests, which the connector-bridge cone also applies to.
- Quick tier: Data 1067/1067, Sim 5511/5511, ModHost.Native 750 passed, 9 skipped (of 759); three `Passed!` lines.
- Godot head: `dotnet build godot/Periapsis.Godot.csproj --no-incremental` 0 errors, 0 warnings.

Not covered: a dynamic swing test of a real KAS pair (the constraint is tested on the sim fixture only); the twist (angular X)
limit, which is not simulated; the link's inertia is the scalar of `MomentOfInertia` read when the link is made, not a tensor.
