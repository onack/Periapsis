# 2278 task: Firespitter biplane gear wheel test

Plan: `docs/plans/2278-firespitter-biplane-wheel.md`.

## Brief

Fix `FirespitterWheelFromDllTests.Biplane_gear_wheel_collider_gives_its_wheel_spec` (the one install-backed ModHost failure in plan 2273's run). Say whether the product, the stand-in or the test is wrong, and why.

## Result

The test is wrong: it did not assign `ExternalModules.Provider`, which the wheel hook (`WheelPartData.ColliderWheelSource`) reads since plan 2255. The fix is one line in the test.

## Checks

1. `dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj --filter "FullyQualifiedName~FirespitterWheelFromDllTests"` with `PERIAPSIS_KSP_INSTALL` and `PERIAPSIS_MOD_CORPUS` set: passes.
2. `--filter "FullyQualifiedName~Firespitter"`: 6 of 6 pass.
3. `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines, 0 failed.
4. `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings.
