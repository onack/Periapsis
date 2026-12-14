# Plan 2349 task

- [x] Add `PadRotationPeriodSeconds` to `sim/Presentation/DemoFreePlaySession.HubClock.cs` (plan, Fix 1).
- [x] Replace the 21700.0 bound at `godot/Scripts/Harness/Hub/HubCheck.cs:225` with the body's bound; report it (Fix 2).
- [x] Unit test for a 24 h home body (plan, Tests).
- [x] Build `Periapsis.sln` and `godot/Periapsis.Godot.csproj`, 0 new warnings; quick tier plus the new test.
- [x] `-harness hub` on stock and on a private RSS copy; record both `morningPassedSeconds` in the Outcome.
