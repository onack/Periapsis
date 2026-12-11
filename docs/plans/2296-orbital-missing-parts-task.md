# Plan 2296 task: the orbital spawns refuse a missing part

Branch `2296-orbital-missing-parts` (worktree `C:/tmp/w2296-orbit`, from `origin/main` at 3a9d44fe). The plan is `2296-orbital-missing-parts.md`.

Steps done:

1. `sim/Presentation/DemoFreePlaySession.Messages.cs`: `ParseCraftFile` (strips) became `ReadOrbitalCraftFile` (refuses through `RefuseCraftWithMissingParts`, returns null). `NoteMissingParts` and `LastMissingParts` deleted.
2. `sim/Presentation/DemoFreePlaySession.cs`: `TrySpawnSingleCraftOrbital`, `TryAddOrbitalVessel`, `TryAddOrbitalVesselAcrossTrack`, `TrySpawnOrbitalDockingPair` return `false` / `-1` on a refusal, before any change.
3. `sim/Craft/CraftMissingParts.cs`: `Strip` (three overloads) and `MissingPartsReport` deleted; `NamesMissing`, `ThrowIfMissing`, `CraftPartsMissingException` kept.
4. `godot/Scripts/Boot.Vessels.cs`: parameterless `SpawnDockingPair()` deleted (no caller).
5. Tests: `MissingPartsModules663Tests` loses its four `Strip` tests and its `LastMissingParts` asserts; `modhost/Tests/KasFromDllTests.cs` loses three `LastMissingParts` guards; `OrbitalSpawnMissingPartsTests.cs` (new) has one refusal test per spawn path, each with a whole-craft control.
6. `docs/plans/known-bugs.md`: the orbital-strip entry deleted.

Checks run:

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: Data 1067 passed, Sim 5484 passed, ModHost.Native 709 passed (9 skipped); 0 failed; no `warning CS` in the log.
- `dotnet test ... --filter "FullyQualifiedName~OrbitalSpawnMissingPartsTests"`: 4 of 4 pass.
- Targeted with `MissingPartsModules663Tests`, `RevertMissingPartsTests`, `ConfigContractSessionVesselTests`: 23 passed, 1 skipped (install-backed; no install in this worktree).
- Harness: not run (no UI change). The harness callers were read and handle `-1` / `false` already.

Not done here: the install-backed tier (`--filter "Tier=Install"`) is the orchestrator's to run on the merged result; the KAS modhost tests need the install and were compiled, not run.
