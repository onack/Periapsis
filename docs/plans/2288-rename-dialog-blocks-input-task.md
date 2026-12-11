# Plan 2288 task: the Vessel properties box blocks all flight input

Read `docs/plans/2288-rename-dialog-blocks-input.md` for the cause and the list of other boxes.

## Blocks

1. `godot/Scripts/Boot.Vessels.cs`: `NamingDialogOpen` (the Rename box or the flag's Site Name box is open).
2. `godot/Scripts/Boot.cs`: that flag joins the settings-window gates: the quicksave poll, the flight key reading, and the mods' `blocked` argument.
3. `godot/Scripts/Harness/Hub/CameraInputCheck.cs` (`input` topic): scenario `input-dialog` (`DialogScenario`), registered in `godot/Scripts/Boot/BootFlow.cs`. Opens the box on the pad; O, Space and Tab each held, a click on the RCS button under the box; the flight must not change; Escape closes the box with no pause menu; O then takes a person outside.
4. `docs/plans/2288-rename-dialog-blocks-input.md` and this file.

## Acceptance

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- `-harness input-dialog` (`--max-fps 30`, `--audio-driver Dummy`, `--log-file <out>/godot.log`, fresh `-saves`, `-content-settings`, `-game-settings`, no mods): `harness-input-dialog.json` has `passed: true`.
- Quick tier: `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"` prints three `Passed!` lines.
- The `.cs.uid` of any new script is committed (none expected: no new .cs file).

## Notes

- No `sim/` or `data/` code changed, so no unit test was added (the lock lives in the head).
- `godot/.nuget-local/.nuget-local/` is never committed.
