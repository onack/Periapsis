# Task: plan 2300, the revert options after a switch or EVA

Plan: `docs/plans/2300-revert-after-switch.md`. Branch `2300-revert-after-switch` from `origin/main`.

## Steps done

1. Found the revert options: the pause menu (`PauseMenu.cs`, `RevertRule.CanRevertToLaunch` / `CanRevertToEditor`), the flight
   report (`FlightReportView.cs`, its own two buttons), and the heads' handlers (`Boot.Vessels.cs`). Found that a craft-to-craft
   switch forgot the record (plan 1160, hidden, not greyed) and EVA kept it.
2. Added `World.RevertLocked`, set by `DemoFreePlaySession.LockRevert` from `SwitchControlTo` on a successful switch to another
   vessel (which covers a craft switch, going on EVA and boarding). Saved as a file-scope pair; cleared by `RecordLaunch`.
3. Heads: greyed-out buttons with `#PERI_pause_revert_locked` as tooltip in the pause menu and the flight report; every revert path
   refuses while the lock holds.
4. Load: a locked save keeps its record and lock; an unlocked save keeps the plan 1160 forget.
5. Tests: `RevertLostAfterLeavingTests` rewritten (six tests).
6. Harness: stage I2 in the `pause` scenario (EVA, greyed check, screenshot at 1920x1080, board, still greyed).
7. Owner test list: "Revert" section, docking item only.

## Checks

- `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines, 0 failed.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings.
- `godot` harness `pause` at `--resolution 1920x1080`, `--max-fps 30`, `PERIAPSIS_QUALITY=0`, no mods, reference install,
  temp saves and settings: see the plan's Outcome.

## Not done here

- Docking (owner question, not a code change).
- Replacement control after the controlled vessel is removed (no lock; open in the plan).
