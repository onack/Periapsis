# 2302: KAS links carry their joint's spring and damper between two craft

**Status:** implemented on branch `2302-kas-link-joints` (from `origin/main`), committed on the branch, not pushed.
**Fixes:** the known-bugs KAS entry's sentence "Links are point masses: a joint's angular limits, springs and dampers are not simulated" (the spring and the damper part, for braces and pipes; the angular and same-craft parts stay in the entry).

## Goal (owner go-ahead 2026-12-11)

1. A KAS link's joint limits, springs and dampers act between the two linked vessels, not as a point-mass link.
2. A link between two parts of one craft does something sensible, if feasible.
Per-frame cost stays low (no per-part every-frame scan).

## What the probe found (real KAS 1.12 DLL, `KasFromDllTests.Joints`, `Describe`)

| Joint | Motion | Linear limit | Linear spring / damper | Angular |
|---|---|---|---|---|
| `KAS_TJ2` (flexible telescopic) | Locked x/y/z (rigid link) | 0 (not set) | 0 / 0 | Y and Z limited at 100 deg (cone), X free |
| `KAS_TJ1` (strut) | Locked, `rigidBar` | 0 | 0 / 0 | all locked |
| `KAS_PCB1` (cable brace) | Limited x/y/z | 1.4817 m | 1000 / 1 | free |
| `KAS_RTS1` (pipe) | Limited x/y/z | 30 m | 1 / 0 | free |
| `KAS_CH1`, `KAS_JS1` (the peers) | Free or locked | | | |

No joint probed set a drive (`xDrive` and the others) or a `SpringJoint`.

## Design

- **Soft link (sim).** `VesselTether` takes an optional `TetherSpring` (stiffness N/m, damping N s/m). A soft link is solved implicitly over the tick:
  `v' = (v - w·dt·k·x) / (1 + w·dt·(c + dt·k))`, impulse `(v' - v) / w`, with `w` the sum of the inverse masses, `x` the stretch and `v` its rate. It is stable at
  the physics tick for stiff springs (a stiff limit goes to the hard constraint's answer, a test checks it). It changes velocities only; no position
  projection, so a free end moves by its velocity. A zero, non-finite or negative spring is hard, as Unity's soft limit with no spring holds.
- **Held ends.** A held craft (on the ground, no physics) has its velocity reset to the surface's each tick and written back as a position only, so a soft
  link would lose its impulse on that end. For a soft link the held end takes its impulse as a displacement over the tick (`Δv · dt`) in
  `ApplyVesselLinks`. A free end is stepped by the physics next tick.
- **Which joints are soft (decision of the coordinator, 2026-12-11, option b).** Braces and pipes (fixed-length joints) are soft. A winch cable stays hard:
  its length is the winch's, and a soft held hook does not reel in (the winch tests fail when it is soft: the connector stopped at 1.4 m, the hook at
  1.49 m for a 1.38 m cable). A joint is treated as a winch cable when either end's part carries a module whose type name has "Winch"
  (`IsWinchCable`). That name is a mechanism word, not a mod name.
- **Angular limits: not simulated.** A link between two craft carries no torque, so `KAS_TJ2`'s 100 degree cone and the other angular limits do nothing.
  Still open in `docs/plans/known-bugs.md`.
- **Same-craft joint: left as it is (decision).** `SpecOf` returns no link for two parts of one craft. The craft is one rigid body, so a strut inside it
  is rigid already (plan 2126's stress solver reads the struts). A flexible joint inside one craft does not spring. Adding a spring there would need the
  craft's part dynamics, which the sim does not step; not done.

## Changes

| File | Change |
|---|---|
| `sim/Physics/VesselTether.cs` | `TetherSpring`, `Spring`, `SetSpring`, `Solve(ref, ref, deltaTime)`, soft solve |
| `sim/World/ExternalModules.cs` | `IExternalVesselLinks.SetLinkSpring` (default no-op) |
| `sim/Presentation/DemoFreePlaySession.VesselLinks.cs` | `SetLinkSpring`; `ApplyVesselLinks` passes the tick and moves a held soft end |
| `modhost/Runtime/NativeModuleProvider.VesselLinks.cs` | `LinkSpec` carries the spring; soft set after link; winch gate; `SameSpec` compares it |
| `modhost/Runtime/NativeModuleProvider.Joints.cs` | `SpringRate`, `IsWinchCable` |
| `docs/plans/known-bugs.md` | the KAS entry rewritten |

## Tests

- Sim, `VesselTetherTests` (6 new): one-tick soft formula; stiff limit closes the stretch as a hard one does; damper; slack soft rope; momentum conserved with
  unequal masses; zero and infinite spring stay hard.
- ModHost, `KasFromDllTests.Joints`: `Kas_cable_brace_link_is_a_soft_rope_with_the_joint_spring_and_damper` (spring and damper read from the joint; the
  held craft's gap closes from 4 m over 600 ticks and settles within 0.25 m of the limit: a first run measured 3.098 m against a 3.193 m limit, so the
  spring overshoots the limit a little and the check is a band, not "never past it"); `Kas_pipe_link_is_soft_with_the_pipe_spring`.
- The winch tests (`Kas_person_walks_away_...`, `Kas_hook_hangs_...`) pass unchanged, since the winch cable stays hard.

## Outcome

See the commit message and the report. Numbers: quick tier and the full `KasFromDllTests` class, both on the KAS copy, are in the report.
