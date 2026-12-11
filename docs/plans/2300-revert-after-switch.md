# Plan 2300: the revert options after a switch or EVA

**Status:** implemented on branch `2300-revert-after-switch`, not merged.
**Builds on:** plan 1160 (the revert is lost when the player leaves the launched craft for another craft) and plan 324 (the revert record).

## Owner observation of the original (2026-12-11)

In the original game, once the player switches to another vessel or goes on EVA during a flight, the revert options are greyed
out for the rest of that flight. The options are "revert to launch" and "revert to the Vehicle Assembly Building / Spaceplane
Hangar". Recorded here as the reference for this plan.

## Problem

Our revert options were already lost on one of the three triggers, and the loss looked different from the original:

- A switch from the launched craft to another craft (plan 1160) forgot the revert record, so the pause menu hid both entries.
  The original greys them out instead.
- Going on EVA kept the revert (plan 1160 says a person leaving or boarding a craft keeps it). The original greys it out.
- The flight report's two buttons (`FlightReportView`) had no such rule at all: they were shown and enabled for any flight the
  difficulty allowed, after a switch or EVA as before.

## Decision

- **Trigger.** A per-flight lock is set when the player's switch to another vessel succeeds. Every switch the player makes goes
  through `DemoFreePlaySession.SwitchControlTo`: a craft to another craft, a craft to a person (going on EVA, `GoEva`), a person to
  a craft (boarding, `BoardInto`), and the Tracking station, map, VESSELS panel and target menu switches. A refused switch changes
  nothing (plan 1160's rule kept). The lock is set only when the index is another vessel, so re-selecting the current one does nothing.
- **Effect.** The revert entries stay listed and are **greyed out** (`Disabled`) with the reason as the tooltip
  (`#PERI_pause_revert_locked`). The pause menu (`PauseMenu.GreyOutIfRefused`) and the flight report (`FlightReportView`, the new
  `revertRefusal` argument) both read `DemoFreePlaySession.ActiveRevertRefusal()`. The record is kept (not forgotten as plan 1160
  did), so the labels read as they did. Every revert path refuses while the lock holds, as well: `AskRevert`,
  `RevertToLaunchNow`, `RevertToBuildingNow`, `RevertToLaunchOf` and `RevertToEditorOf` in `godot/Scripts/Boot.Vessels.cs`.
- **Scope.** `World.RevertLocked`, set by `LockRevert`, cleared by `RecordLaunch` (a new launch is a new flight).
- **Quicksave and quickload.** The lock survives within the flight. It is written to the flight save as a file-scope pair
  `revertLocked = True` beside the `PERIAPSIS_REVERT` node (`World.ToFlightSaveText`), read by `World.FromFlightSave` and copied by
  `FlightResume.Apply`. A save taken after the switch loads still greyed out; a save taken before it loads with the revert open,
  because that is the state it captured. The reason for saving it, rather than resetting it on load: a reset would let a quickload
  undo the switch, which is the loophole the original does not have.
- **Load of an unlocked save.** Unchanged from plan 1160: `ForgetRevert` drops the record, since the vessels the launch left
  behind are not saved and a revert could not put them back. A locked save keeps its record (its revert is greyed out and
  refused, so the missing put-back state is never used); `Boot.cs` skips `ForgetRevert` when the flight is locked.
- **Docking and undocking.** Our docs say nothing about docking and the revert, and the code does not switch the controlled vessel
  when a dock or undock happens (`SwitchControlTo` is not called from the docking code), so docking sets no lock. The owner's
  question about what the original does is in `docs/plans/owner-test-list.md` under "Revert" (`[Original, no mods]`).
- **Not a trigger.** When the controlled vessel is removed and control passes to a replacement (`DemoFreePlaySession.Remove.cs`,
  `SwitchControlCore`), no lock is set: the owner's list names a switch, an EVA and boarding, and the replacement is none of them.
  Recorded as an open question below.
- **Strings.** One new key, `#PERI_pause_revert_locked`, added to all seven files in `data/Strings/` (en-us, de-de, es-es, fr-fr,
  pt-br, ru, zh-cn). The six non-English lines are drafted here and need a native reading.

## Changes

- `sim/World/World.cs`: `RevertLocked` (get, `SetRevertLocked`), the save pair, `ReadRevertLocked`.
- `sim/Presentation/DemoFreePlaySession.Eva.cs`: `SwitchControlTo` locks on a successful switch to another vessel; `LockRevert`,
  `RevertLocked`, `ActiveRevertRefusal`; `ForgetRevert` doc corrected (it no longer runs on the craft-to-craft switch).
- `sim/Presentation/DemoFreePlaySession.Revert.cs`: `RecordLaunch` clears the lock.
- `sim/Presentation/FlightResume.cs`: copies the lock from the loaded world.
- `godot/Scripts/Boot.cs`: the resume calls `ForgetRevert` only when the flight is not locked.
- `godot/Scripts/Boot.Vessels.cs`: `AskRevert`, `RevertToLaunchNow`, `RevertToBuildingNow`, `RevertToLaunchOf`, `RevertToEditorOf` refuse
  while locked; the flight report gets the refusal.
- `godot/Scripts/Ui/PauseMenu.cs`: `PauseMenuActions.RevertRefusal` (optional, last), `GreyOutIfRefused`.
- `godot/Scripts/Ui/FlightReportView.cs`: `revertRefusal` argument; both buttons disabled with the reason as tooltip.
- `godot/Scripts/Hub/Boot.Hub.cs`: passes the refusal to the pause menu in flight.
- `data/Strings/*.cfg` (7 files): `#PERI_pause_revert_locked`.
- `tests/Periapsis.Sim.Tests/RevertLostAfterLeavingTests.cs`: rewritten for the lock (craft-to-craft greys it, EVA greys it, a
  new launch clears it, a locked save keeps it, an unlocked save does not).
- `godot/Scripts/Harness/Hub/PauseCheck.cs`: stage I2 in the `pause` scenario: after the second launch, the reverts are open;
  `GoEva` for the one crew member; the reverts are greyed with the reason as tooltip; the screenshot `pause-revert-locked.png`;
  `Board()`; the reverts stay greyed.
- `docs/plans/owner-test-list.md`: a "Revert" section with the docking item (`[Original, no mods]`). No other edit to that file.

## Outcome

- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines: Data 1067, ModHost.Native 750 (9
  skipped), Sim 5488; 0 failed.
- Targeted before the full run: `RevertLostAfterLeavingTests`, `Revert324`, `RevertMissingPartsTests`, `Revert733`,
  `RevertRescue743`, `CrewManifestSurvivesRevert`, `Airlock362`: 45 passed.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Harness `-harness pause` at `--resolution 1920x1080`, `--max-fps 30`, `PERIAPSIS_QUALITY=0`, the reference install (no mods), temp
  saves and settings: passed, 0 failures. Stage I2: before the EVA both reverts enabled (`revertsOpenAfterLaunch`: not disabled); after
  `GoEva` the person is the controlled vessel, both reverts disabled, tooltip `Not available: the flight has switched to another vessel
  or gone on EVA`; after `Board()` both still disabled. Screenshot `pause-revert-locked.png` read: "Revert to launch" and "Revert to VAB"
  greyed out in the pause menu, the other entries normal.
- The harness `Board()` returned null (boarded back). The EVA and board calls were made straight on the session, not through the keys.

## Open

- Whether the original greys the revert after a docking or undocking (owner-test-list, "Revert").
- Whether control passing to a replacement when the controlled vessel is removed should lock the revert (no lock now).
- The harness scenarios that switch and then revert in the same run (for example `vessels`, `editor` loose parts) were not run
  here; the lock changes them only if they switch before reverting.
