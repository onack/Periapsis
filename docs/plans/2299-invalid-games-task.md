# Plan 2299 task: invalid games (a save with a part the install does not hold)

Branch `2299-invalid-games` (worktree `C:/tmp/w2299-games`, from `origin/main` at 35a10f7e). The plan is `2299-invalid-games.md`.

Steps, in order:

1. `sim/Save/SaveMissingParts.cs`: `NamesMissing` (a save text) and `SaveMissingPartsCache` (`MissingPartsOf`, `TryKnown`).
2. `sim/Save/GameFolder.cs`: `FindResumePoint` takes an optional filter.
3. `godot/Scripts/Boot/SaveValidity.cs` (new): non-blocking `MissingFor` with a background `Settled`, blocking `MissingForNow` for loads.
4. Lists: `SavePointList.Fill` (the mark, the indent, the disabled button), `StartMenu` (game marks, Continue, `RefreshSaves`), `PauseMenu` (`RefreshLoadPage`).
5. Boot flow: `BootFlow` (menu validity, catalogue read on a worker, refusal on Resume), `BootFlow.Mods.cs` (`GameModsAsLoaded`), `Boot.Hub.cs` and `Boot.cs` (flight validity, refusal of a pause load and of F9).
6. Strings: `#PERI_save_missing_parts_x` in the seven `data/Strings/*.cfg` files.
7. `docs/plans/owner-test-list.md`: the two "Missing parts" items removed (owner decision, 2026-12-11).
8. Tests: `tests/Periapsis.Sim.Tests/SaveMissingPartsTests.cs`.
9. Harness: `godot/Scripts/Harness/Boot/LoadListCheck.cs` (`loadlist`).

Checks run:

- `dotnet test tests/Periapsis.Sim.Tests --filter "FullyQualifiedName~SaveMissingPartsTests|FullyQualifiedName~GameFolderTests"`: 22 passed (the new cache test included).
- `dotnet build godot/Periapsis.Godot.csproj`: 0 errors, 0 warnings (after the last change).
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines: ModHost.Native 750 (9 skipped), Data 1067, Sim 5490; 0 failed.
- `godot --headless --path godot --import`: wrote `godot/Scripts/Boot/SaveValidity.cs.uid` (committed with the script).
- Harness `loadlist` at `--resolution 1920x1080 --max-fps 30 --audio-driver Dummy`, fresh temp `-saves`, `-content-settings`, `-game-settings`, no mods, `-install` the reference install (read-only): passed on the last build. Figures in the plan's "Measured".
- Screenshots looked at: `loadlist.png` (the games column: two marked and greyed games, the valid one not) and `loadlist-save.png` (the invalid game's one save: the warning icon, the indented text, greyed). A first run showed the save row's icon over the word "Autosave"; the text is now indented by `SavePointList.MarkInset`, and the second screenshot shows it clear.

Not done here:

- The Load page's first frame shows an unjudged save enabled until the worker answers (about 0.1 s for the 230 KB test save). A press in that window is refused by `MissingForNow`.
- The F9 and pause-menu refusals (`RequestEnter`, `LoadFromPause`) are covered by the same sim check, not by a head test or a harness screenshot; the HUD toast is not photographed.
- `FlightSave.FindVessels` parses every vessel in full; a PART-name-only walk would be cheaper. Not changed.
