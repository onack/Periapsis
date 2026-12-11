# Plan 2294: missing parts, the revert and the contract craft

**Status:** implemented on branch `2294-missing-parts-revert`, not merged.
**Builds on:** plan 2286 (a craft with a part the install does not hold is refused in the editor and the launch) and plan 2293 (a direct start and a save are refused too).
**Closes:** the two Open items of 2293: the revert to the launch and the contract craft, which still stripped the part.

## Problem

Two paths still took a craft with a missing part and flew it without the part:

1. The revert to the launch. The revert loads the craft through `TryAddCraftFromFile` (through `TrySpawnCraftOnSurface`), which stripped the part. The hub's launch check does list the missing parts for a revert too, but it ran after the revert had already changed the flight: a revert from a record restored the launch clock first, and a revert from a craft file discarded the flown craft first. A refused revert therefore left the player in flight with the clock rewound, or with no craft.
2. A contract's craft (`SpawnContractVessel`, the `SpawnVessel` behaviour). The craft was read through `CraftMissingParts.Strip`, which dropped the part silently; nothing was logged.

## Decision

- **Revert and any launch that reaches the session:** refused before anything changes. `DemoFreePlaySession.RefuseCraftWithMissingParts(names)` posts the existing message (`#PERI_craft_missing_parts_x`, "Cannot load: parts not installed: <names>.") with the "Parts not installed" title, as a toast, and returns true. `TrySpawnCraftOnSurface` calls it before it removes any vessel. The head's `RevertToLaunchNow` and `RevertToLaunchOf` call it before the clock is restored or the flown craft is discarded (`Boot.Vessels.cs`, `RevertRefusedForMissingParts`). The flight stays as it was.
- **Contract craft:** not spawned. `SpawnContractVessel` calls the same refusal on the parsed craft and returns null, so the contract's accept gets the existing generic "cannot be placed" reason; the missing part is posted once to the message log.
- **`TryAddCraftFromFile`** no longer strips. It throws `CraftPartsMissingException` for a missing part (the 2293 direct start's behaviour). Its `onMissingParts` callback is removed: nothing can receive a strip any more. The two reflection callers in the harness and the modhost tests lose their trailing argument.
- **`CraftMissingParts.StripAssembly`** is deleted with the assertions that only tested it (the assembly half of the 663 root-missing test; the craft half of that test stays).

## Changes

- `sim/Craft/CraftMissingParts.cs`: `StripAssembly` deleted; the class summary says which paths still strip.
- `sim/Presentation/DemoFreePlaySession.Facilities.cs`: `RefuseCraftWithMissingParts(IReadOnlyList<string>)`.
- `sim/Presentation/DemoFreePlaySession.cs`: `TrySpawnCraftOnSurface` refuses first and loses its `NoteMissingParts` argument; `TryAddCraftFromFile` throws instead of stripping and loses `onMissingParts`; `Create` loses the `missingAtCreate` local that only fed that callback.
- `sim/Presentation/DemoFreePlaySession.ContractVessels.cs`: `SpawnContractVessel` refuses a craft with a missing part (no strip); its summary says so.
- `godot/Scripts/Boot.Vessels.cs`: `RevertRefusedForMissingParts`, called in `RevertToLaunchNow` (before `DiscardFlownCraftForRevert`) and `RevertToLaunchOf` (before `RestoreLaunchClock`).
- `godot/Scripts/Harness/Flight/KasCableCheck.cs`, `modhost/Tests/KasFromDllTests.cs`: the reflection argument arrays of `TryAddCraftFromFile` lose the trailing `null`.
- `tests/Periapsis.Sim.Tests/RevertMissingPartsTests.cs` (new): a revert to the pad, a hub launch at a site, and a whole craft (no refusal posted).
- `tests/Periapsis.Sim.Tests/ConfigContractSessionVesselTests.cs`: the fixture `Marker.craft` is whole now (the missing part moved to a new `Pack/Gone.craft`); the new test shows a contract craft with a missing part is not spawned, one message is posted, and a whole craft still spawns.
- `tests/Periapsis.Sim.Tests/MissingPartsModules663Tests.cs`: the `StripAssembly` assertions removed.
- `godot/README.md`: the `editor-missing-parts` row rewritten to what the harness checks now (refused, the file left as it was, the picker row and the greyed subassembly, from plan 2293). It said saving writes the craft without the part, which plan 2286 removed.
- `docs/plans/owner-test-list.md`: "Missing parts" item `[Original + mods: any]`, asking whether the original refuses a revert when a part has since been removed.
- `docs/plans/known-bugs.md`: the entry for the revert and the contract craft is closed and removed; the entry is rewritten for the orbital spawns, which still strip (see below). Not deleted, because the rule for this file is open problems only, and those remain.

## Found on the way (not fixed here)

- **The orbital spawns still strip.** `TrySpawnSingleCraftOrbital`, `TryAddOrbitalVessel`, `TryAddOrbitalVesselAcrossTrack` and `TrySpawnOrbitalDockingPair` go through `ParseCraftFile`, which strips and posts "Parts not installed". Only harness checks and fixtures reach them today (the parameterless `SpawnDockingPair()` has no caller). Recorded in known-bugs as open.
- The sim's `CraftMissingParts.Strip` (craft document) keeps its `Strip` tests: the orbital paths above still use it.

## Outcome

- Targeted: `RevertMissingPartsTests` (3 tests), `ConfigContractSessionVesselTests` (the new contract test, and the two existing ones on the whole fixture), `MissingPartsModules663Tests`: 23 passed, 1 skipped (install-backed, no install in this worktree).
- Quick tier `dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`: three `Passed!` lines: Data 1067, Sim 5484 (5480 before plus the 4 new tests), ModHost.Native 709 (9 skipped); 0 failed.
- `dotnet build godot/Periapsis.Godot.csproj --no-incremental`: 0 warnings, 0 errors.
- No harness run: the head's change is an early return and a message, with no UI or layout change.

## Open

- The orbital spawns (above): the same refusal in the four methods.
- Whether the original refuses a revert with a removed part, and what it shows (owner-test-list, "Missing parts").
- The head's pre-check in `Boot.Vessels.cs` is covered by a sim test of the same refusal, not by a head test; a harness scenario that reverts a flight with a removed part would check the head path end to end if the owner wants it.
