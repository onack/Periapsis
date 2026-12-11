# Task: plan 2289, FAR's tool-rail entry after a reload

Implement `2289-far-menu-after-reload.md`. Work on branch `2289-far-menu-after-reload`.

Checks, all run:

- `-harness loading` (the sequence in the plan): `passed: true`, `failures: []`; `railFirstEntry` and `railSecondEntry` both list
  `FerramAerospaceResearch.FARDebugAndSettings`; `NullReferenceException` lines 0.
- `dotnet test modhost/Tests --filter ApplicationLauncher...` (scene and toggle tests) passed.
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines (see the hand-back).
- `dotnet build godot/Periapsis.Godot.csproj`: 0 warnings.

Not in scope: the FAR save path (plan 2279 keeps it), the quit messages (plan 2279 keeps them), the rail's look.
