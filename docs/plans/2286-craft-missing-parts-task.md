# Plan 2286 task: craft with missing parts

Branch `2286-craft-missing-parts` (worktree `C:/tmp/w2286-missing`). The plan is `2286-craft-missing-parts.md`.

Checks run:

- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 errors, 0 warnings.
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`.
- Install tier for the sweep and the missing-parts tests, with `PERIAPSIS_KSP_INSTALL` set to the reference install (read only).
- Harness `editor-missing-parts` (screenshot `editor-missing-parts.png`) with a temp `-saves`, `-content-settings`, `-game-settings`.

Not done here: saves and direct flight starts from a craft path still drop missing parts (see the plan's Open list).
