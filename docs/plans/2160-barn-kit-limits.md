# 2160: Custom Barn Kit's limits reach the career

Branch `2160-barn-kit-limits`, from `origin/main` (2a6f54c6). Owner approved implementing ("continue fixing" the mod-support gaps). Not pushed.

## Problem

Plan 1898 took Custom Barn Kit's (CBK) upgrade prices and level counts from the mod's own DLL. Plan 1892's probe showed the mod's
career-variables subclass (`GameVariables.Instance`, replaced by its addon) also answers the per-level limits, but the career kept
`FacilityLimitsTable` (the wiki figures). A hand-written reader of the mod's config is excluded (plan 1728).

## Design

- `IExternalFacilityLevels.FacilityLimitRows()` (default: none): limit rows (`FacilityLimitRow`, null value = no limit) for each level of
  each building, as the provider's mod answers them.
- `NativeModuleProvider.FacilityLimitRows()` (modhost): calls the getters of `GameVariables.Instance` at each level's normalised position
  (level 1 = 0, top = 1), for the building's level count (from the stand-in building objects, plan 1898; else 3). Only a getter the
  instance's class overrides is asked, so a stat the mod leaves alone keeps the career's figure, and the base class's "no limit" defaults are
  never read as the mod's. Largest-value or negative answers are "no limit". The pad's width is the footprint's diagonal (stock 15 x 15 reads 21.2).
- `FacilityLimitsTable.WithRows` replaces the named (building, stat) rows; `FacilityLevels.ReplaceLimitRows` keeps the host rows and
  merges them over the table in use at each read (so a harness fixture or the default table stays the base).
- `Boot.RefreshFacilityPricesFromHost` also takes the limit rows when the space centre starts.

## Acceptance

- ModHost test reads the mod's rows: part count 30 / 255 / none, mass 18 / 140 / none, crew 5 / 12 / none, contracts 2 / 7 / none, pad height 20 / 36 / none.
- Through the career's rules: the mod's runway length (20 m at level 1, plan 2179 corrected the axis order; was read as 15 m) allows an 18 m craft and refuses a 21 m one.
- Sim tests: with and without host rows (stock unchanged without).
- `-harness facilities` with the mods reports the host figures and the launch check at the part limit.
- CBK row in `sim/Docs/ModCompatibilityNotes.cs` is Works; `docs/43-mod-compatibility.md` regenerated.
