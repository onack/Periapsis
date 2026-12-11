# Plan 2301: docking locks the revert

**Status:** implemented on branch `2301-docking-locks-revert`, not merged.
**Builds on:** plan 2300 (the revert lock after a switch or EVA).

## Decision (owner, 2026-12-11)

Docking counts as switching vessels. Docking the controlled vessel locks the revert options exactly as a switch, EVA or
boarding does: greyed out for the rest of the flight, with `#PERI_pause_revert_locked` as the tooltip, saved and cleared
the same way. Undocking the controlled vessel is treated the same.

## Problem

Plan 2300 set `World.RevertLocked` only in `DemoFreePlaySession.SwitchControlTo`. A dock or undock never goes through it,
so after docking the revert stayed open.

## Change

`LockRevertIfControlled(int vesselIndex)` (`sim/Presentation/DemoFreePlaySession.Eva.cs`) calls `LockRevert()` when the index
is the controlled vessel (`PrimaryVesselIndex`). It is called only after a dock or undock succeeded:

- `DemoFreePlaySession.TryDockWithTarget` (the player's dock on the target).
- `DemoFreePlaySession.Grapple.cs`, a grabbing unit latching onto a vessel, and `GrappleRelease` when it splits the latched
  vessel off.
- `DemoFreePlaySession.AsteroidGrab.cs`, taking a rock into the claw (a `World.TryDock` of the controlled vessel).
- `DemoFreePlaySession.ExternalModules.cs`, `MergeVesselsAtJoin`, when the host is the controlled vessel.
- `PartActions.cs`, `UndockAtPart` (the Undock port action), when the split vessel is the controlled one.

A refused dock or undock changes nothing. A dock or undock of another vessel in the world changes nothing.

Not a trigger: decoupling a stage or a debris piece (`SplitAtParts` from the decoupler action), which the owner did not name
and which leaves the controlled vessel as it was in the same way a stage press does. Recorded as an open question below.

## Tests

- `RevertLostAfterLeavingTests.Docking_the_controlled_vessel_locks_the_revert_and_a_refused_dock_does_not`: a dock 30 m away is
  refused and leaves the lock clear; a dock 5 m away succeeds, leaves one vessel, and sets the lock and the refusal string.

## Open questions

- Undock and grapple release are covered by the code path, not by a test: no fixture in the sim tests builds a docked
  port pair for the Undock action. The harness pause scenario (stage I2) is the place to add one if the owner wants it.
- Stage decouple on the controlled vessel does not lock. The owner's rule names docking and switching only.

## Outcome

- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines: Data 1067, Sim 5495,
  ModHost.Native 750 (9 skipped); 0 failed.
- Targeted: `RevertLostAfterLeavingTests` and `DockingTargetTests`: 12 passed, 0 failed (includes the new test).
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- No Godot harness run in this plan.
