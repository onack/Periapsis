# 2244 task: pack messages for a vessel that goes on rails

Read `docs/plans/2244-kas-link-rails.md` for the full context.

## Blocks

1. **Sim flag.** `sim/World/ExternalModules.cs`: `ExternalVesselState.OnRails` (init, default false, documented). `sim/Presentation/DemoFreePlaySession.ExternalModules.cs`: the builder sets it from `IsOnRailsForExternal(index)`: the controlled craft is on rails when `TryPrimaryPhys` fails; a neighbour when it is not held (`LandedBodyFixed` null) and not in `_unpacked`.
2. **Provider.** `modhost/Runtime/NativeModuleProvider.PackState.cs`: `ApplyPackStates` (static, pure: changes against the packed set, the set updated, removed vessels dropped) and `SendPackMessages` (sends `OnPartPack` or `OnPartUnpack` to each `_flightParts` entry of a changed vessel, through `_world.Runtime.Guard`). `modhost/Runtime/NativeModuleProvider.cs`: `Step` calls `SendPackMessages(vessels)` after `EnsureDropHook()`.
3. **Tests.** `modhost/Tests/PackStateTests.cs`: five tests on `ApplyPackStates` (no install, fast).
4. **Harness.** `godot/Scripts/Harness/Flight/KasCableCheck.cs`: `RoundTripMode` (`PERIAPSIS_KAS_ROUNDTRIP=1`), `Rate`, `DriveRoundTrip` and `LinkState` log each phase. `godot/Scripts/Boot.cs`: the warp chain adds `_kasCableCheck?.Rate` before `?? 1.0`.
5. **Docs.** `docs/plans/known-bugs.md`: delete the resolved KAS sentences; narrow the rails item.

## Acceptance

- [ ] `dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj --filter FullyQualifiedName~PackStateTests` passes (5).
- [ ] Quick tier with three `Passed!` lines; no new warnings in `dotnet build Periapsis.sln` and `godot/Periapsis.Godot.csproj`.
- [ ] `OnRails` defaults to false, so no existing state changes meaning.
- [ ] The harness round trip runs and logs its phases (`kas-roundtrip:` lines), even if the pack path is not reached.
- [ ] No `OnPartPack` send for a held (landed) craft.

## Notes

- Use the existing conventions: SPDX header on new files, `Runtime.Guard` for mod calls, no float `==`.
- Do not change `Finish()`'s `OnPartUnpack` at creation.
- Do not commit. Leave the changes uncommitted on `2244-kas-link-rails`.
