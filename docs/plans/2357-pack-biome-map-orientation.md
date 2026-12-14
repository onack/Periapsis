# Plan 2357: which texel of a planet pack's biome map is a given place (diagnosis: no orientation bug)

**Status:** diagnosis done, the plan is one install-tier test plus a doc-comment correction; no product code change.
**Follows:** plan 2355 slice D (commit 4f115ecb), whose report left "which texel is the Sahara" open.
**Fixes:** nothing in `known-bugs.md` (no entry was opened for it).

## Problem

Plan 2355 slice D made the realism pack's loose DDS biome maps load (32 bodies). Its report said a Sahara point on the realism home
body reads Mountains or Water, not Desert, "under either row order", and concluded that the map orientation or longitude origin was
wrong. The install-tier test it added (`modhost/Tests/KopernicusSurfacesBiomeTests.cs:127-133`) says the same in its doc comment and
checks no point.

## Diagnosis

Measured on a private copy of the realism install (`PERIAPSIS_RSS_CORPUS`, `PERIAPSIS_MODHOST_NATIVE=1`), through the lookup the game
itself uses: `KopernicusSurfaces.Read` -> `BiomeMapData` -> `EquirectMap.NearestTexel(lat, elevLon)` with
`elevLon = 90 deg - geodeticLon` (what `BiomeLookup.AtGeodeticDegrees`, `sim/Bodies/BiomeLookup.cs:96`, does through
`BodyFixedFrame.ToElevationSpherical`, and what `BiomeCatalogue.Lookup`, `data/Scene/BiomeCatalogue.cs:101`, then samples).

- **Row order:** the stored first row is the south. The ASCII dump of the map has the ice caps of the south continent in the first
  rows and taiga/tundra in the last; `LoadLooseColour` (`modhost/Bodies/KopernicusSurfaces.cs`, slice D) already keeps that order.
- **Longitude:** the map runs westward with u, exactly the stock convention `u = (90 - geodeticLon)/360` (`EquirectMap.UOffset = 0`).
  The pack's map needs no extra offset. The body's `initialRotation = 100.1833` (`RSSKopernicus/Earth/Earth.cfg:41`) turns the body
  in inertial space and does not move the map against the body-fixed longitude; the pack's `Earth.cfg` has no biome-map or PQS
  map offset.
- **Point check, home body:** 18 well-known places, each with the biomes that are right there. The longitude offset was swept from
  -20 to +10 degrees:

  | offset (deg) | -20 | -15 | -10 | -5 | -2.5 | **0** | +2.5 | +5 | +10 |
  |---|---|---|---|---|---|---|---|---|---|
  | hits of 18 | 8 | 12 | 15 | 15 | 17 | **17** | 15 | 16 | 12 |

  At 0: Sahara (23 N, 13 E) Desert, Arabia Desert, south pole continent Ice Caps, Greenland Ice Caps, Pacific / Atlantic / Indian
  Ocean Water, Himalaya Mountains, Amazon and Congo Tropics, Siberia Taiga, Australia Desert, Gobi Grasslands, Andes (15 S, 70 W)
  Mountains, Kansas Grasslands, Atacama Desert, Cape Canaveral Shores. The one miss is a point of mine on the Arctic coast of
  Canada (68 N, 100 W) that is Shores, a coastal texel, not an orientation error. The peak sits at 0 and falls off on both sides.
- **Point check, Mars** (the pack names its biomes after real features): 9 of 10 at offset 0 (Olympus Mons, Hellas Basin, Argyre
  Basin, Valles Marineris, Elysium Mons, Alba Mons, both ice caps, Utopia Planitia; the miss is an Arabia Terra point at its
  western edge reading Midlands). Offsets of -5 and +5 also give 9 and plus or minus 10 give 7 and 6, so the peak is again at 0.
- **So 2355's reading came from its probe, not from the lookup.** The point it tried was not read through
  `EquirectMap`/`AtGeodeticDegrees`; with the game's own lookup the Sahara is Desert. The doc comment at
  `modhost/Tests/KopernicusSurfacesBiomeTests.cs:127-133` is wrong and has to be corrected in place, with the reason.
- **Stock unchanged:** nothing here changes code; the stock home body's biome path (`BiomeCatalogue` from the stored map) is not
  touched by `KopernicusSurfaces`, which only runs for a pack.

## Fix

1. Add an install-tier test (realism set) that reads the pack's home-body and Mars biome maps through `BiomeCatalogue.FromMaps` +
   `Lookup` at `elevLon = 90 - geodeticLon`, and asserts the known points below.
2. Correct the doc comment of `RealismHomeBiomeTests` in place: the earlier "unresolved" reading and why it was wrong (the probe
   used another longitude rule than the game's lookup); the map is south-first and uses the stock longitude convention, no offset.

Known points the test asserts (each must read one of the listed biomes):

| body | place | lat, lon (deg) | biome(s) |
|---|---|---|---|
| home | Sahara | 23, 13 | Desert |
| home | Arabia | 23, 47 | Desert |
| home | south pole continent | -80, 0 | Ice Caps |
| home | Greenland | 75, -40 | Ice Caps |
| home | Pacific | 0, -150 | Water |
| home | Atlantic | 30, -40 | Water |
| home | Indian Ocean | -20, 80 | Water |
| home | Himalaya | 28.5, 86 | Mountains |
| home | Amazon | -5, -62 | Tropics, Forest |
| home | Congo | 0, 22 | Tropics, Forest |
| home | Siberia | 62, 100 | Taiga, Tundra |
| home | Australia | -25, 133 | Desert, Savanna |
| home | Andes | -15, -70 | Mountains |
| home | Kansas | 38.5, -98 | Grasslands |
| Mars | Olympus Mons | 18.65, -133.8 | Olympus Mons |
| Mars | Hellas | -42.4, 70.5 | Hellas Basin |
| Mars | Argyre | -49.7, -42.9 | Argyre Basin |
| Mars | Valles Marineris | -13.9, -59.2 | Valles Marineris |
| Mars | Elysium Mons | 25.0, 147.2 | Elysium Mons |
| Mars | north cap | 87, 0 | North Ice Cap |

All 20 read right at offset 0 (measured, see Diagnosis). The test also asserts the negative control: with a 180-degree shift the
Sahara is not Desert (so the test can fail).

## Out of scope

- The body names: in the realism set the home body keeps the stock name `Kerbin` and Mars is `Mars` in its config; the test keys on
  those config names (code literals the loader must match).
- The Moon: its biome names are generic; not checked.

## Outcome

- Test added: `KopernicusSurfacesBiomeTests.RealismHomeBiomeTests.The_pack_biome_maps_read_the_right_biome_at_known_places`
  (Tier Install, realism set). It reads the home (`Kerbin`) and Mars biome maps through `BiomeCatalogue.FromMaps` + `Lookup` at
  `90 - lon`, asserts all 20 points of the table above, and collects every miss into one message.
- Result: install-tier run with `PERIAPSIS_MODHOST_NATIVE=1` and `PERIAPSIS_RSS_CORPUS` on a private copy of the realism install:
  4 of 4 passed in the `KopernicusSurfacesBiome` filter, 0 skipped. All 20 of 20 points read right; the 180-degree negative control
  (Sahara at lon 193) is not Desert.
- Doc comment at `modhost/Tests/KopernicusSurfacesBiomeTests.cs` (`RealismHomeBiomeTests`) corrected in place with a `CORRECTION:` note.
- Checks: `dotnet build Periapsis.sln --no-incremental` 0 warnings, 0 errors. Quick tier: Data 1090/1090, ModHost.Native 771 passed
  (10 skipped, not in the new test's class; the skip reason was not checked), Sim 5584/5584, three `Passed!` lines.
- No product code changed.
