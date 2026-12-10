# Plan 2243 task: the KIS container window with the kerbal outside

Plan: `docs/plans/2243-kis-container-window-eva.md`.

## Files

- `modhost/Runtime/NativeModuleProvider.KisFlight.cs`: `KisFlightReachLines(containerId)`, a read-only diagnostic of KIS's reach check (the container's vessel and colliders, the active vessel's pick-ups, KIS's squared distance).
- `godot/Scripts/Harness/Editor/EditorCheck.ModParts.cs`: the GUI flow adds those lines to its report at the window open and after the 0.5 s wait.
- `docs/plans/known-bugs.md`: the open mechanism entry becomes the finding and the remaining open questions.
- `docs/plans/owner-test-list.md`: the plan 2232 item asks the owner to check the original's distance.
- `docs/plans/2243-kis-container-window-eva.md` and this file.

## Check

- Harness (the reproduction, with the sweep's Go EVA on): `-harness editor-part-mods -install C:/tmp/ksp-modtest-copy -mods KIS -mods-part-sweep 1 -mods-part-list mk1pod_v2,KIS_Container2 -mods-kis-items KIS_wrench -mods-kis-gui -sun-elevation 70`, `PERIAPSIS_MODHOST_NATIVE=1 PERIAPSIS_QUALITY=0`, `--max-fps 30 --audio-driver Dummy --log-file <out>/godot.log`, temporary `-saves`, `-content-settings <file>`, `-game-settings <file>`. Measured in run r3 (the plan's "What was measured"): squared distance 57.168 against a limit of 9.
- Quick tier: `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` (recorded in the hand-back).
- `dotnet build godot/Periapsis.Godot.csproj`: 0 warnings, 0 errors.
- Not a committed test: the reach rule is KIS's own code, and the diagnostic is a harness read.
