# 2179: Custom Barn Kit's runway size vector is width, length, height

Branch `2179-cbk-size-axis-order`, from `origin/main` (806a92a0). Owner evidence 2026-12-08. Not pushed.

## Problem

Plan 2160 read the mod's per-level craft size (`GameVariables.GetCraftSizeLimit`, a Vector3) for every building with one mapping: height `.y`,
length `.z`, width `.x`. The level-1 runway's vector is `(15, 20, 15)`, so the runway's length read as 15 m and its height as 20 m.

The owner's screenshot of the original game's SPH launch dialog at level 1 contradicts that for the runway. It shows:

- Length max 20
- Span max 15
- Height max 15

The screenshot was taken in the original game running the modded test install (with Custom Barn Kit), so these are the mod's own answer in
the original, at the level-1 SPH (Mk1 hangar) and the level-1 runway. The stock table (`sim/Career/FacilityLimitsTable.cs`) agrees: runway level 1 is
height 15, width 15, length 20.

## Two frames, one vector

The runway's box and the pad's box are read in different frames, so one mapping cannot serve both:

- **Runway (the SPH frame):** the vector is width `x`, length `y`, height `z`. The craft's long axis is its up axis in the SPH, so the
  runway's length is the vector's `y`.
- **Launch pad (plan 2160's frame, unchanged):** height is `y` and the footprint is `x` and `z`. The pad's level-1 height of 20 is the stock
  pad's 20 m, and the 20 / 36 / none row was measured with this mapping.

Code: `modhost/Runtime/NativeModuleProvider.Facilities.cs` picks the component by building, with a comment at each case.

## Change

- `modhost/Runtime/NativeModuleProvider.Facilities.cs`
  - Height: runway `.z` (was `.y`), pad `.y` (unchanged).
  - Length: runway `.y` (was `.z`), pad `.z` (unchanged).
  - Width: runway `.x` (unchanged), pad the footprint diagonal of `x` and `z` (unchanged; stock 15 x 15 reads 21.2).
- `modhost/Tests/CustomBarnKitFromDllTests.cs`: the runway case asserts an 18 m craft is allowed and a 21 m craft is refused by the mod's rows
  (was: 18 m refused on a length of 15 m). `[ModCorpusFact]`. The pad's row `{20, 36, null}` is unchanged.
- `tests/Periapsis.Sim.Tests/FacilityHostLimitsTests.cs`: pins the stock level-1 runway to span 15, length 20, height 15 and the pad's height 20,
  matching the original's dialog.
- `docs/plans/2160-barn-kit-limits.md`: the acceptance line now states the corrected runway length.
- `docs/plans/owner-test-list.md`: the "Runway size at level 1 with Custom Barn Kit" item is removed.

## Outcome

- Builds: `dotnet build Periapsis.sln --no-incremental` and `dotnet build godot/Periapsis.Godot.csproj --no-incremental`, 0 warnings, 0 errors.
- Quick tier: see the commit's report for the counts.
- Not run: `CustomBarnKitFromDllTests` needs `PERIAPSIS_MOD_CORPUS` (a modded copy with Custom Barn Kit); none was set here, so the runway
  asserts are unverified against the mod. The owner's check (the runway item removed from `owner-test-list.md`): an 18 m craft is allowed on the
  level-1 runway with Custom Barn Kit and a 21 m one is refused.
