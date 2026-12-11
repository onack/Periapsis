# Plan 2294 task: missing parts, the revert and the contract craft

Branch `2294-missing-parts-revert` (worktree `C:/tmp/w2294-revert`, from `origin/main` at 62878b51). The plan is `2294-missing-parts-revert.md`.

Checks run:

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Targeted: `dotnet test tests/Periapsis.Sim.Tests --filter "FullyQualifiedName~RevertMissingParts|FullyQualifiedName~ConfigContractSessionVessel|FullyQualifiedName~MissingPartsModules663"`: 23 passed, 1 skipped (install-backed).
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines: Data 1067, Sim 5484, ModHost.Native 709 (9 skipped); 0 failed.
- No harness run: no UI or layout change.
- No new `.cs` file under `godot/`, so no `.cs.uid` to commit.

Not done here: the orbital spawns (`ParseCraftFile` callers) still strip; known-bugs carries them as open. The owner's answer on the original's revert is in `owner-test-list.md` ("Missing parts").
