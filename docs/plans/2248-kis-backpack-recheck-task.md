# Plan 2248 task: restore the pod's presses in the `-mods-kis-gui` sweep and recheck the KIS checks in one run

## Brief

1. Run `-mods-kis-gui` on `origin/main` (plan 2246's layout) and record what the sweep no longer presses.
2. Put the EVA pod back in the sweep's press list under `-mods-kis-gui`, keeping Go EVA excluded and the person 45 degrees round the ring from the container.
3. Rerun, and confirm in one run: the sweep's pod presses (and the rename dialog's Cancel), the backpack key, the container window, the drop and pick-back, and the portrait (picture).
4. Delete any known-bugs KIS item that the measurements prove fixed (none did).

## Steps

- [x] Worktree `C:/tmp/w2248-kis` on `2248-kis-backpack-recheck` from `origin/main`; `godot/.nuget-local` copied in.
- [x] `dotnet build godot/Periapsis.Godot.csproj`: 0 warnings, 0 errors (before the change).
- [x] Run A (baseline, plan 2246's layout): passed. The sweep pressed only the container's Inventory; no pod press. Backpack key, container window (41 slots), drop and pick-back passed.
- [x] Change: `EditorCheck.ModParts.cs`, the EVA pod added to `present` after `AttachAt`.
- [x] `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors (after the change).
- [x] Run B (this branch): passed. Five pod presses accepted (ControlFromHere, TransferResources, ToggleLight, RenameVessel, ScienceRun:0), the rename dialog closed by Cancel, Tab opens the window, 41 slot candidates, pick-back `[0=KIS_wrench]`, Go EVA distances 0.13 m and 3.20 m (same as plan 2246 r6), portrait picture unchanged from plan 2239 run 7.
- [x] known-bugs: no KIS item proven fixed by these runs; nothing deleted.
- [x] Quick tier: `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines: ModHost.Native 688 (8 skipped), Data 1406, Sim 6384 (1 skipped), 0 failed.
- [ ] Commit on `2248-kis-backpack-recheck` (not pushed); worktree kept.

## Runs

| Run | Folder | Result |
|---|---|---|
| A | `C:/tmp/w2248-run/A/out` | passed; pod not pressed |
| B | `C:/tmp/w2248-run/B/out` | passed; pod pressed, rename dialog closed |

Each run took about 5 minutes on this machine. Launch: `godot.windows.editor.double.x86_64.llvm.mono.console.exe --max-fps 30 --audio-driver Dummy --log-file <out>/godot.log --path godot -- -harness editor-part-mods -harness-wallclock 3600 ... -out <out> -saves <run>/saves -content-settings <run>/content.json -game-settings <run>/game.json`, with `PERIAPSIS_MODHOST_NATIVE=1 PERIAPSIS_QUALITY=0`, one launch at a time, never `-foreground`.
