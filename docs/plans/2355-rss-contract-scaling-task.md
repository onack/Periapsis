# Plan 2355 task doc: contracts, biomes and harness checks on a planet pack's larger home body

Plan: `docs/plans/2355-rss-contract-scaling.md`. Work in your own worktree under `C:\tmp`; quick tier plus the targeted tests named; 0 new
warnings (`dotnet build Periapsis.sln --no-incremental`, `godot/Periapsis.Godot.csproj`). Realism runs: copy `C:\tmp\ksp-rss-copy` to your own
`C:\tmp\<plan>-rss` (never write the shared copy), `PERIAPSIS_MODHOST_NATIVE=1`, `-mods` from `C:\tmp\2332o-mods.txt`, `--audio-driver Dummy`,
`--max-fps 30`, `--log-file <out>/godot.log`, temp saves/settings; delete your copy before reporting.

## Slice A — satellite and recovery reach from the data (Haiku)

1. `sim/Contracts/ContractGenerator.cs:522-530` (`MakeSatellite`): `minAlt` unchanged; `soi` = `body.SphereOfInfluence` when finite and > minAlt,
   else `3 * body.Radius` (the star); `maxAlt = minAlt + altDifficulty * (soi - minAlt)`; `periapsis = minAlt + (maxAlt - minAlt) * u * u` with
   `u = rng.NextDouble()`; remove the `reach` switch. Read `altDifficulty` before computing `maxAlt`. Keep the apoapsis line.
   Doc comment: the rule and `[P]` with the reason (the realism pack's `ContractModifier.cfg` comments, plan 2355).
2. Recovery: find where an orbiting recovery/rescue altitude is drawn (`RescueAltitude`, `ContractGenerator.cs:760`, and its callers). If a
   "high orbit" case exists, cap it at `def.Number("HighOrbitDifficulty", 0.3) * soi`; if none exists, do not add one: report it.
3. `docs/plans/owner-test-list.md`, Contracts section: `[Original, no mods]` note periapsis/apoapsis of ten satellite offers per star on the
   home body; expect trivial up to about 16,800 km if plan 2355's reading holds.
4. Test `tests/Periapsis.Sim.Tests/ContractSatelliteReachTests.cs` (plan Tests section). Run it on `main` first: the 10x-body case must fail.

## Slice B — home-scaled survey and field-research distances (Haiku)

1. `sim/Contracts/ContractTuning.cs:151, 163, 302, 305`: replace the four metre values by radius fractions (0.05, 0.5, 0.025, 2.0), renamed
   `...RadiusFraction`; update their tuning rows (`ContractTuningRow`, near line 411) and comments (stock equivalent in metres).
2. Callers (`ContractGenerator.More.cs:103-116`, `ContractPricing.cs:130-131, 205-206`) multiply by the home body's radius (the generator has
   the `ContractBodyInfo`; pricing: pass the home radius in, or the body's when it is the home body). Grep for other uses.
3. Test `ContractDistanceScaleTests`: the derived metres on a 600,000 m home equal 30,000 / 300,000 / 15,000 / 1,200,000 to 1e-9.

## Slice C — config-contract prose uses the shown name (Haiku)

1. `sim/Contracts/Config/Expressions/ExprValues.cs`: `public static string Display(object? v, Func<string,string?>? shown)`: a
   `ContractBodyInfo` gives `shown?.Invoke(b.Name) ?? b.Name`, a list joins its items with `Display`, anything else `Text(v)`.
2. `ExprContext` (or `ConfigWorld`) gets `Func<string,string?>? BodyShownName`; set it where the config world is built from the session
   (grep `new ConfigWorld`), from the same lazy map `FlightSessionBootstrap.cs:318-321` uses.
3. `ExprEvaluator.EvalTemplate` (`ExprEvaluator.cs:142`) uses `Display`. `ConfigRows.cs`: a `Shown(...)` twin of `Str` (line 72) using
   `Display`, used at lines 123, 141, 158 only. Leave `ConfigRows.cs:44` (`row.Body`, identity) and every `targetBody` key read on `Text`.
4. Test `ConfigShownNameTests` (plan Tests section).

## Slice D — the pack's biome maps (Haiku; read `modhost/Bodies/KopernicusSurfaces.cs` whole first)

1. `TextureSource` (`:384`): `LoadLooseColour(path)` returning `BundleTextures.Decoded` (RGBA, same row order the bundle decoder gives) for a
   loose uncompressed 32-bit DDS (header rules as `LoadLooseHeight`, `:405`; honour the four masks). `Load` tries it after the bundles, before
   adding to `Missing`. Check the row order against `ReadBiomes`' use with one known point (step 4).
2. `:76-84`: for a stock-named body, also `ReadBiomes(name, properties, ...)`; add the surface when it has terrain *or* biomes
   (`new BodySurface(id, name) { Terrain = own?, Biomes = biomes }`). Check that `BiomeCatalogue.With` (`data/Scene/BiomeCatalogue.cs:130`)
   is what consumes `BodySurface.Biomes` for stock ids, so the pack map replaces the stock binding.
3. Test `KopernicusSurfacesBiomeTests` in the modhost test project (plan Tests section).
4. Realism `-harness mission-control` run: the info line counts the home body's biome map, no "not read" for files that exist; the report's
   `areaCells` change; at the launch site the biome is a pack name (not stock "Shores" by coincidence: report it).

## Slice E — harness checks (Haiku, after D)

1. `godot/Scripts/Harness/Boot/MissionControlCheck.Area.cs:200-217`: biome choice and skip as in plan Fix E(a); `_report["areaBiome"]` names
   the biome or the skip reason.
2. `MissionControlCheck.PartTest.cs:155-180`: the resource as in Fix E(b).
3. `MissionControlCheck.Markers.cs:244-280`: threshold from the ground as in Fix E(c); `FlightWaypointMarkers.MarkerText` static, used by
   `Update` and the check.
4. `Markers.cs:42-43`, `OrbitView.cs:24-25`: body-derived altitudes (Fix E(d)); keep any check that compares those numbers in step.
5. Runs: stock and realism `-harness mission-control`, both 0 failures; report both JSON paths.
