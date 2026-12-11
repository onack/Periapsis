# Plan 2296: the orbital spawns refuse a missing part

**Status:** implemented on branch `2296-orbital-missing-parts`, not merged.
**Builds on:** plan 2294 (the revert and the contract craft refuse a missing part; the orbital spawns were its Open item).
**Closes:** the known-bugs entry "Orbital craft spawns still strip a part that is not installed", which is deleted.

## Problem

Four orbital spawns still took a craft with a part the install does not hold through `ParseCraftFile`, which stripped the part and posted "Parts not installed": `TrySpawnSingleCraftOrbital`, `TryAddOrbitalVessel`, `TryAddOrbitalVesselAcrossTrack` and `TrySpawnOrbitalDockingPair`. Every other load path (editor, launch, revert, contract, direct start, save) already refused.

## Decision

- **Refuse, do not strip.** The four spawns call `ReadOrbitalCraftFile` (the renamed `ParseCraftFile`). It reads the craft, and when `RefuseCraftWithMissingParts` (plan 2294) finds a missing part it posts `#PERI_craft_missing_parts_x` as a warning toast and returns null. The spawn then returns `false` (the two bool methods) or `-1` (the two index methods) before anything in the session changes. This is the "return false with the message" option; the throwing option was not taken because these methods already report failure through their return value and every caller already checks it.
- **No stripping anywhere.** `ParseCraftFile`'s strip and its notice are gone. `CraftMissingParts.Strip` (both overloads), the `MissingPartsReport` record that only it returned, `NoteMissingParts` and the `LastMissingParts` property (only ever fed by the strip, so it was always `None` after this change) are deleted.
- **`SpawnDockingPair()` (parameterless)** in `godot/Scripts/Boot.Vessels.cs` is deleted: no caller. The path overload (`SpawnDockingPair(path, separationMetres)`) is kept, and its summary now says a missing part refuses the spawn.

## Changes

- `sim/Presentation/DemoFreePlaySession.Messages.cs`: `ParseCraftFile` replaced by `ReadOrbitalCraftFile` (returns `CraftDocument?`, null when refused); `NoteMissingParts` and `LastMissingParts` deleted; `MissingPartsTitle` kept (the refusal's title).
- `sim/Presentation/DemoFreePlaySession.cs`: the four spawns take `ReadOrbitalCraftFile` and return `false` / `-1` on null.
- `sim/Craft/CraftMissingParts.cs`: `Strip` (both overloads, plus the `Func` one), `MissingPartsReport` and the strip-only `using`s deleted. The class summary says the loads refuse and nothing is stripped. `NamesMissing`, `ThrowIfMissing` and `CraftPartsMissingException` remain.
- `godot/Scripts/Boot.Vessels.cs`: parameterless `SpawnDockingPair()` deleted.
- `tests/Periapsis.Sim.Tests/MissingPartsModules663Tests.cs`: the four `Strip` tests deleted (they existed only for `Strip`); the `LastMissingParts.Any` assertions removed; the class summary updated.
- `modhost/Tests/KasFromDllTests.cs`: three `LastMissingParts.Any` guard lines removed (the launch now refuses such a craft before any of them could fail silently).
- `tests/Periapsis.Sim.Tests/OrbitalSpawnMissingPartsTests.cs` (new, with the licence header): one test per path. Each refuses a craft with a part the catalogue does not hold (return value, vessel list unchanged, exactly one new warning naming `zzGone`), and each then spawns the whole craft and posts nothing.
- `docs/plans/known-bugs.md`: the orbital-strip entry deleted (open problems only; nothing strips any more).

## Harness callers

Checked, not changed: `KasCableCheck` (the port craft and the neighbour craft: both already treat `-1` as "not added"), `Boot.Tracking.AddOrbitalFixture` (returns `-1`), `TrackingCheck` (`index > 0` checks), `Boot.Vessels.SpawnDockingPair(path)` (shows "the spawn failed" and returns false). All harness fixtures use installed parts, so none is refused in a normal run.

## Outcome

- Godot head: `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines: Data 1067, Sim 5484, ModHost.Native 709 (9 skipped); 0 failed; no `warning CS` in the build log.
- Targeted: the four new `OrbitalSpawnMissingPartsTests` pass; with `MissingPartsModules663Tests`, `RevertMissingPartsTests` and `ConfigContractSessionVesselTests`: 23 passed, 1 skipped (install-backed).
- No harness run: the change is a refusal before a spawn and removes a dead branch; no UI or layout changes.

## Open

- **Whether the original refuses a docking pair with a missing part**, and what it shows. The docking pair is a developer fixture (plan 023c) in the current build, so there is no player-facing action to test yet. Not added to `owner-test-list.md`; the known-bugs entry is gone, so raise it again if the docking tool gets a player path.
- `OrbitalSpawnCraft.Resolve` (`sim/Presentation/OrbitalSpawnCraft.cs`) had one production caller, the parameterless `SpawnDockingPair()`. With that gone it is used only by its own tests (`OrbitalSpawnCraft260Tests`). Left in place; delete it with those tests if nothing else needs it.
