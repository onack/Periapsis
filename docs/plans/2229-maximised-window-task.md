# Task 2229: maximised window (task doc)

Plan: `docs/plans/2229-maximised-window.md`.

## Steps

1. Add `WindowModeRules.KeepsMaximised` in `data/Settings/WindowModeRules.cs`; unit test in `tests/Periapsis.Data.Tests/WindowModeRulesTests.cs`.
2. `godot/Scripts/Settings/DisplayApplier.cs` `ApplyWindowMode`: return before `WindowSetMode(Windowed)` when the window is maximised and the wanted mode is windowed.
3. Narrow `docs/plans/known-bugs.md` to the picture-size part; add the owner check to `docs/plans/owner-test-list.md`.

## Checks

- `dotnet test tests/Periapsis.Data.Tests/Periapsis.Data.Tests.csproj --filter WindowModeRulesTests`.
- Quick tier: `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`.
- Build `Periapsis.sln` and `godot/Periapsis.Godot.csproj`; no new warnings.
- Owner: maximise, press M, close the map; the window stays maximised.
