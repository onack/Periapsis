# Plan 2175 task: the updater always starts the game again

Branch `2175-updater-always-relaunch`. Read `2175-updater-always-relaunch.md`.

1. `UpdateInstaller.Swap`: retry the `_swap` to label move, never throw once the new build is in place, set a leftover `_swap` aside (`_stale-*`), return whether the backup was filed. `FindBackup` accepts `_swap`.
2. `UpdateApplier.Apply` catches every non-fatal exception, records it in `last-update.json` and starts the installed build; `UpdateApplyMode.TryRun` guards the rest.
3. Tests in `UpdaterTests`; quick tier plus `FullyQualifiedName~Update`; builds 0 warnings. No real update or apply process is started.
