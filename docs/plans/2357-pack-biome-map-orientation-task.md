# Plan 2357 task doc: pack biome map point test (Haiku)

Plan: `docs/plans/2357-pack-biome-map-orientation.md`. Branch `2357-pack-biome-map-orientation`, worktree `C:\tmp\w2357-biome-orient`.
No product code changes. Realism runs: copy `C:\tmp\ksp-rss-copy` to your own `C:\tmp\2357-rss` (never write the shared copy), set
`PERIAPSIS_MODHOST_NATIVE=1` and `PERIAPSIS_RSS_CORPUS=C:\tmp\2357-rss`; delete your copy (its own command) before reporting.

## Steps

1. In `modhost/Tests/KopernicusSurfacesBiomeTests.cs`, class `RealismHomeBiomeTests` (Tier Install, `[ModFact("RealSolarSystem",
   "RealismOverhaul", Set = "rss")]`), add a test
   `The_pack_biome_maps_read_the_right_biome_at_known_places`:
   - Build `surfaces` as the existing test does (`RssCorpus.Root()`, return if null).
   - For body names `"Kerbin"` (home) and `"Mars"`, take the first non-null `Biomes`; build
     `BiomeCatalogue.FromMaps(new[] { (0, "Kerbin", home), (1, "Mars", mars) })` (`Periapsis.Data.Scene`).
   - Helper `string? At(int id, double latDeg, double lonDeg)`: `catalogue.Lookup(id, latDeg * PI/180, (90 - lonDeg) * PI/180)`,
     return `sample.Map.Attributes[sample.AttributeIndex].Name` (check `BiomeSample`'s members in `data/Scene/BiomeCatalogue.cs:15`)
     or null. The `90 - lon` is the sim's elevation longitude (`BiomeLookup.AtGeodeticDegrees`); say so in a comment.
   - Table of the 20 points in the plan's Fix section; collect every miss as "place: got X" and `Assert.True(misses.Count == 0, ...)`
     with the list, so one run shows all misses.
   - Negative control: `At(0, 23, 13 + 180)` is not `"Desert"`.
2. Replace the doc comment at lines 127-133 with: the map is south-first and uses the stock longitude convention (no offset; measured
   17/18 and 9/10 at offset 0, peak at 0, plan 2357). Add a `CORRECTION:` sentence: plan 2355 read the Sahara as Mountains/Water with a
   probe that did not use the game's longitude rule; through `EquirectMap` it is Desert.
3. Run: `dotnet test modhost/Tests/Periapsis.ModHost.Native.Tests.csproj --filter "FullyQualifiedName~KopernicusSurfacesBiome"` with the
   env vars above (must pass, not skip), then the quick tier
   (`dotnet test Periapsis.sln --filter "Tier!=Install&Tier!=Slow"`, three `Passed!` lines). Check 0 new warnings.
4. Fill in the plan's Outcome (points read, test names). Stop before commit.
