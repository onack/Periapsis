# Plan 2293 task: missing parts, the rest

Branch `2293-missing-parts-rest` (worktree `C:/tmp/w2293-parts`, from `origin/main` at f270a225). The plan is `2293-missing-parts-rest.md`.

Checks run:

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 errors, 0 warnings (and again after the last harness edit).
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines: Data 1067 passed, Sim 5480 passed, ModHost.Native 709 passed (9 skipped), 0 failed.
- Targeted: `MissingPartsModules663` and `SubassemblyMissingPartsTests` (the Sim tests above include them).
- Harness `editor-missing-parts` at `--resolution 1600x900` and `1920x1080` (`--audio-driver Dummy`, `--max-fps 30`, `--log-file` in the run folder, fresh temp `-saves`, `-content-settings`, `-game-settings`, no mods, the reference install read only): both passed, 0 failures. It covers the picker row (children inside the row), the greyed subassembly tile with its mark, and the press that places nothing.
- No new `.cs` script under `godot/`, so no `.cs.uid` to commit.

Not done here: the revert to the launch and the contract craft still strip a missing part (see known-bugs, P3). The owner's answer on the original's save refusal is in `owner-test-list.md` ("Missing parts").
