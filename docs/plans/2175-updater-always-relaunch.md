# Plan 2175: the updater always starts the game again, and a backup that cannot be filed is not a failed update

**Branch:** `2175-updater-always-relaunch` (from `origin/main` 00978464). Task doc: `2175-updater-always-relaunch-task.md`. **Fixes:** nothing in `known-bugs.md` (no entry existed).

## Problem

Owner, 2026-12-06: the self-updater (plan 718) updated a Windows build 2026.12.05.2 to 2026.12.05.3 but did not restart the game. The log of the headless apply helper:

```
ERROR: System.IO.IOException: Access to the path '<userdata>\Updates\backup\_swap' is denied.
   at System.IO.FileSystem.MoveDirectory(String sourceFullPath, String destFullPath)
   at Periapsis.Sim.Updates.UpdateInstaller.Swap(...)
   at Periapsis.Sim.Updates.UpdateApplier.Apply(...)
   at Periapsis.GodotHead.Updates.UpdateApplyMode.TryRun(...)
```

`Swap` moved the install to `backup/_swap/<unit>` and the new build into place (both worked), then the last step, `Directory.Move(holding, kept)` (renaming `_swap` to `backup/<fromLabel>`), threw (most likely antivirus scanning the just-moved files). `UpdateApplier.Apply` caught only `UpdateException`, so the raw `IOException` escaped, the helper died, `StartInstalled` never ran and `last-update.json` was never written. The old build sat in `backup/_swap/<unit>`, which `FindBackup` skipped, so "Restore previous version" could not find it. The next `Swap` would also have deleted `_swap` first.

## Fix

- `UpdateInstaller.Swap` (returns bool now): once the new build is in place the update is done. Deleting older backups cannot throw; the final `_swap` to label move is retried (same attempts and wait); if it still fails the old build stays in `_swap` and `Swap` returns false.
- `FindBackup` order: a unit in `_swap` (newest), then the labelled backup, then a set-aside leftover. Label for the first and last: `previous`.
- A `_swap` left by an earlier run is renamed to `_stale-<guid>` (never deleted first; a restore's new unit may live inside it and its path is followed), and removed with the other older backups only after the new swap worked. One previous build is kept.
- `UpdateApplier.Apply`: any non-fatal exception in the swap becomes `Failed` with the message and the installed build is started; post-swap work (quarantine flag, result file, watch, rollback) cannot stop the start; a backup left in `_swap` is `Ok` with a note; saving the result and launching are guarded. `UpdateApplyMode.TryRun` catches anything else and launches the installed executable.
- Test seams: `Swap` and `Apply` overloads (internal; `InternalsVisibleTo("Periapsis.Sim.Tests")`).

## Outcome

Tests in `UpdaterTests`: backup filing fails (swap done, new build in place, old build findable); a swap that throws an unexpected exception and a launch that throws (game started or result written, never escapes); a later swap with a leftover `_swap` keeps one previous build and a restore from a `_swap` build works. `Update` filter in Sim tests: 143 passed (140 before). The real held-folder case on a machine with Defender is not reproduced.
