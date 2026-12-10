# 2278: the Firespitter biplane gear wheel spec test

**Status:** fixed on branch `2278-firespitter-biplane-wheel`, committed on the branch, not pushed.
**Fixes:** the known-bugs P2 entry "Firespitter biplane gear wheel: the wheel spec test fails (plan 2273)".

## Goal

`FirespitterWheelFromDllTests.Biplane_gear_wheel_collider_gives_its_wheel_spec` passes in the install-backed ModHost run, with no change to product behaviour.

## Problem

The test failed at its line 44, `WheelPartData.TryParseWheel(gear, ...)` returned false. The earlier asserts (the model has a WheelCollider, `ColliderWheelOf` gives the spec) passed.

## Diagnosis

- The product is right. `WheelPartData.TryParseWheel` takes a mod's collider spec only through `ColliderWheelSource`. `NativeModuleProvider`'s constructor wires that hook to `ExternalModules.Provider as NativeModuleProvider`, not to the instance that was constructed (plan 2255). The head sets `ExternalModules.Provider` right after it builds the provider (`NativeModuleProvider.cs`, the install path).
- The test is wrong. It builds a `NativeModuleProvider` and never assigns `ExternalModules.Provider`, so the hook sees null and the parse returns false. The test was written at plan 1799, when the hook was the instance's own method. Plan 2255 changed the hook to follow the provider in use, and this test was not updated. The other Firespitter tests assign the provider.

## Solution

- `modhost/Tests/FirespitterWheelFromDllTests.cs`: assign `ExternalModules.Provider = provider` after construction, as the other Firespitter tests do. `Dispose` already resets it.

Rejected: changing `TryParseWheel` or the hook. The head's wiring is what the product needs, and no product path reads a provider the head did not set.

## File Changes Summary

| File | Change |
|------|--------|
| `modhost/Tests/FirespitterWheelFromDllTests.cs` | assigns `ExternalModules.Provider` to the test's provider |
| `docs/plans/known-bugs.md` | the Firespitter biplane entry deleted (solved) |
| `docs/plans/2278-firespitter-biplane-wheel.md` | this plan |
| `docs/plans/2278-firespitter-biplane-wheel-task.md` | the task brief and checks |

## Outcome

Run with `PERIAPSIS_KSP_INSTALL` set to the workshop's reference install and `PERIAPSIS_MOD_CORPUS` set to a private copy of `C:\tmp\ksp-modtest-copy` (13,195 files, the same count as the shared copy).

- `FirespitterWheelFromDllTests`: passes (the target test).
- `--filter FullyQualifiedName~Firespitter`: Passed 6, Failed 0, Skipped 0, Total 6.
- Quick tier (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`): three `Passed!` lines. ModHost.Native 692 passed and 9 skipped (701); Data 1064 passed; Sim 5475 passed. 0 failed.
- `godot/Periapsis.Godot.csproj` built with `--no-incremental`: 0 warnings, 0 errors.

## Still open

- The full install-tier ModHost run was not repeated on this branch; the 2273 run had this test as its only failure, and the fix is the test's own setup. The next full install run should show 301 of 301 passing.
