# Plan 2341: the realism set's space centre stands on raised ground

**Status:** done.
**Fixes:** known-bugs "Realism set: the craft on the Cape pad reads "Splashed" and the sea is drawn up to the pad (plan 2332 slice D)" (entry deleted).

## Problem

Plan 2332 slice D gave the realism set's Earth its own height maps. The Cape's ground there is at the datum of a body with a sea, and the space
centre's site flatten took the natural height at its centre (about 0 m), so the pad deck stood about 3 m above the sea: `-harness pad-idle` showed
"Splashed, Launch Pad" and water drawn round the pad.

## Cause

The planet pack's `SpaceCenter` node raises the site: `repositionRadiusOffset = 53` (the space centre's height above the sphere) and a `MapDecal`
(`heightMapDeformity = 80`, `absolute = true`, `absoluteOffset = 0`, `radius = 10000`). Slice H read only `latitude`/`longitude`.

## Fix

- `KopernicusBodies.ApplySpaceCentre` writes `spaceCentreGround` (from `repositionRadiusOffset`) and `spaceCentreSiteRadius` (from the decal's
  `radius`) beside the place; `BodyCatalogueConfig` reads them into `BodyRecord.SpaceCentreGroundMetres` / `SpaceCentreSiteRadiusMetres`.
- `DemoFreePlaySession.CreateSpaceCentreSiteFlatten` takes them: the flatten is pinned at that height (`CentreElevationMetres`) and blends back by
  the decal's radius (inner radius the stock 2,500 m, or half the decal when smaller). `FlightSessionBootstrap` passes them.
- The stock body has neither key, so its flatten is unchanged (natural ground at the centre, 2,500/5,000 m).

`[H]` The decal's own height map is a built-in texture we do not read; levelling the site at the city's height is taken as what the original's
absolute decal amounts to there. If an owner reading in the original differs by more than 10 %, the decal needs reading.

## Outcome

- `RssLaunchSiteTests` 4/4 (new: the pad 53 + 4.85 m above the datum within 1 m, drawn ground under it over 40 m above the sea), `RssBodySystemTests`
  4/4 (realism copy). Stock `SiteFlatten`/`LaunchSite`/`Elevation` tests with the install: Data 31/31, Sim 35/35. Quick tier: three `Passed!` lines
  (Data 1,073, ModHost.Native 757 + 10 skipped, Sim 5,538). `--no-incremental` sln and godot: 0 warnings.
- Harness `pad-idle` on the realism copy (one pod): "Landed, Launch Pad", sea level 59 m, radar 7 m (was "Splashed", 3 m and 3 m); the site flatten
  logs outer 10,000 m. No sea drawn at the pad.
- Sun: `-sun-elevation 60/70` did not take on the Cape because the start search looks within two days of UT 0, which on the realism set is midwinter
  (sun declination about -23 degrees, so at 28.6 N it peaks near 38 degrees); the log says "The sun never rises through 60 degrees at this site within
  two days" and the run starts at UT 0. `-sun-elevation 35` works.
