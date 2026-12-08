# Plan 2191: the veiled world's and the ocean moon's seas in their own colours

**Status:** done on branch `2191-ocean-colours` (not merged).

## Problem

Plan 1623 draws water on the veiled world (`3`) and the ocean moon (`12`) with the one `WaterShader`, whose shallow and deep
colours are the home sea's. The original's seas there are not blue. Known-bugs entry "Seas of the veiled world and the ocean
moon drawn in the home sea's colours".

## Change

1. **Colour source (install data, read with the existing reader).** Each stock sea body has a `<Body>Ocean` GameObject in
   `sharedassets9.assets` (docs/14 §7.6, §7.14.4). Its terrain (PQS) component holds `PPtr<Material>` fields; the sea material
   is the first same-file material that is not a `Fallback` variant. The three sea materials are the same ones the three ocean
   PQS instances name (checked by a probe: the `EveOcean`, `LaytheOcean` and `KerbinOcean` roots reference
   `CloudyPlanetMercury`, `OceanMoonWater` and `KerbinWater` at the same field offsets, with their `Fallback` copies after them).
   `data/Scene/OceanWaterColours.cs` (`ReadAll`) reads `SceneMaterial` colours `_Color` (shallow) and `_ColorFromSpace` (deep).
   The home body is excluded; the home sea keeps the shader's colours.
2. **Kept per process.** `BodyElevationCatalog.Load` reads them beside the other sharedassets9 readers (`OceanWaterColours.Set`,
   log line `Sea colours: 2 of 2`).
3. **Head.** `WaterShader.CreateMaterial(bodyId)` and `CreateOpaqueMaterial(bodyId)` set the `shallow_colour` and `deep_colour`
   uniforms from `OceanWaterColours.For(bodyId)` (`ApplySeaColours`); `TerrainNodes` passes its body id. A body without an entry
   keeps the shader's colours.

Not changed: the under-sea ceiling colour (fixed in the shader), the far globe's ocean (`GlobeShader`, painted from the colour
map), the underwater fog.

## Colour values (install, `sharedassets9.assets`)

| Body | Material | Shallow (`_Color`) | Deep (`_ColorFromSpace`) |
|---|---|---|---|
| veiled world (3) | `CloudyPlanetMercury` | 0.6782, 0.5801, 0.7453 | 0.4431, 0.4118, 0.4510 |
| ocean moon (12) | `OceanMoonWater` | 0.4138, 0.3871, 0.5149 | 0.1169, 0.1265, 0.1569 |
| home (5), unchanged | `KerbinWater` | 0.4510, 0.5255, 0.5255 | 0.1412, 0.2314, 0.2784 (not used) |

The deep colour is a stand-in: the sea shader's depth term is not decoded, so `_ColorFromSpace` (the colour the material gives the
sea seen from far) is used for the deep water. Tagged `[P]`.

## Outcome

- Tests: `tests/Periapsis.Data.Tests/OceanWaterColoursTests.cs`, four install-backed `[InstallFact]` tests (two stock seas read,
  home excluded; the two colour pairs to 5e-4; `For` null for the home and an unread body). 4 of 4 pass.
- Build: `dotnet build godot/Periapsis.Godot.csproj --no-incremental` and `data/Periapsis.Data.csproj --no-incremental`: 0 warnings, 0 errors.
- Pictures (harness `bodylook`, `-look-sun 75` so the sun is high, `--resolution 1920x1080`, sea points from an elevation grid):
  - veiled world, sea at lat 48 lon 108 (depth about 1500 m), camera 100 m above the surface:
    `C:/tmp/w2191-scratch/eve2/look-3-sea-1600m.png`; 3 km and 20 km: `C:/tmp/w2191-scratch/eve2/look-3-sea-3000m.png`, `.../look-3-sea-20000m.png`.
    The sea reads pale grey-lavender, not blue.
  - ocean moon, sea at lat 24 lon 68 (depth about 2000 m): `C:/tmp/w2191-scratch/laythe2/look-12-sea-2100m.png`, `.../look-12-sea-3000m.png`, `.../look-12-sea-20000m.png`.
    The sea reads grey-slate.
  - home sea for comparison, lat 4 lon -88: `C:/tmp/w2191-scratch/home/look-5-sea-3000m.png`. It stays navy, as before.
- The colours are read in the run (log `Sea colours: 2 of 2 stock sea bodies read`).
- Not verified: the shallow colour at a shore (the picture points were deep water); the ocean moon's shore.

## Fixes

- `docs/plans/known-bugs.md`: the entry "Seas of the veiled world and the ocean moon drawn in the home sea's colours" is deleted.
