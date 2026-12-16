# Plan 2371 task: the realism-set ascent

Read `2371-ro-ascent-defects.md` first. Slice A is done on branch `2371-ro-ascent-defects`; B, C and D are each one Haiku delegation.
Harness runs under the realism set: private copy of `C:\tmp\ksp-rss-copy` (never the shared one), the craft in its `Ships\VAB`,
`PERIAPSIS_MODHOST_NATIVE=1`, `-mods` from `C:\tmp\2365-mods.txt`, launch flags per AGENTS.md, `-harness-wallclock 2400`.

## Slice A — the rails hand-off never throws for a radial state (done)

- `sim/Physics/PhysicsState.cs`: `ToRailsAllowingRadial` (plain conversion, else the smallest eastward tangential nudge, 1 mm/s doubling).
- `sim/Presentation/DemoFreePlaySession.cs`: both writes in `MaintainNearbyPhysics` (touched down, and the write-back over the skip set) go
  through `PieceRails`.
- Test: `tests/Periapsis.Sim.Tests/RadialRailsHandoffTests.cs`, 5/5 (`ToRails` throws on each radial case; the new path keeps the position
  within 1 mm and the velocity within 1 m/s; an ordinary orbit gives identical elements).
- Measured: quick tier Data 1095, Sim 5612, ModHost 795 (10 skipped) passed; `Periapsis.sln` and `godot/` rebuilt `--no-incremental`, 0 warnings.
- Harness: `C:\tmp\2371d-out-1` flew the same presses without the throw (it did not reproduce the radial piece either, so this is a no-regression run, not a
  reproduction).
- Also in this branch: `AscentCheck` logs each stage press with the stage stack rows (engines total/activated/burning, decouplers, fuel), the
  evidence for slice B.

## Slice B — the ascent stager does not press past a refused ignition; the scenario ends on a lost craft

File: `godot/Scripts/Harness/Flight/AscentCheck.cs`.

1. Remember the engine part ids of each press's stage (from the stage stack rows before the press: the row of `_session.CurrentStage`).
   When the T/W rule (`StageDue`, nothing burning) would press and the previous press activated engines of which none is burning 3 s later,
   do not press: `Fail("engine refused ignition at stage N")` (add the engine module's status text if the HUD snapshot or the native host
   exposes one; otherwise the part name).
2. `Fail("command lost")` when the session reports the command part gone or `IsCrashed`, and when `UniversalTime` has not advanced for 5 s
   of harness time (run `2371d-out-1` hung 4 minutes after "Command lost", UT frozen at 179.5, pressing Space every 1.5 s).
- Acceptance: the Diana run fails at the stage-8 press within 5 s with "engine refused ignition at stage 8" (`ROE-RD100`), exit code 1, no
  press after it; the stock `-harness ascent` (default craft) still reaches orbit with the same stage presses as on `main` (compare the
  events list).

## Slice C — measure the spin motors' torque

File: a new mode of the existing ascent check or a sim test beside the spin/thrust tests (name by topic, not plan number).

- With the Diana craft's upper stack (from stage 6 up, core dropped) in vacuum, fire stage 6 (three `ROSmallSpinMotor`, radially attached)
  and record the craft-frame angular velocity each step for the burn.
- Acceptance: the roll rate (about the long axis) grows; pitch and yaw rates stay under 10 % of roll at burnout. If they do not, the motors'
  thrust axis is wrong for the radial twins (plan 638's flip): file the measurement in this plan and open a follow-up slice with the part ids
  and their thrust directions.
- Also from that run: does stability assist fight the spin (SAS should not try to stop a deliberate roll the player does not hold)? Record
  what the original does on `docs/plans/owner-test-list.md` (`[Original + mods: realism set]`) if the harness cannot settle it.

## Slice D — the target apoapsis follows the body

File: `godot/Scripts/Harness/Flight/AscentCheck.cs` (+ the argument parsing where the scenario reads its other arguments).

- `TargetApoapsisMetres` becomes an instance value: the pad body's `AtmosphereTopAltitude` + 10 km (80 km on the stock body: unchanged), or
  `-ascent-apoapsis <metres>` when given; a body with no atmosphere keeps 80 km.
- The Coast phase's gravity uses the pad body's μ and radius (from `session.World.Bodies`), not `3.5316e12` and 600 km.
- Report `targetApoapsisMetres` in the harness JSON.
- Acceptance: stock `-harness ascent` passes with `targetApoapsisMetres` 80000 and the same cut apoapsis as `main` within 1 %; under the
  realism set the JSON shows the atmosphere top + 10 km; `-ascent-apoapsis 200000` shows 200000.
