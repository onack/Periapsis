# Plan 2355: contracts, biomes and harness checks on a planet pack's larger home body

**Status:** diagnosis and plan only (not implemented).
**Source:** the realism-set `-harness mission-control` run of plan 2353 (`C:\tmp\2353-out-6`: `harness-mission-control.json`, `godot.log`; mods
Kopernicus, RealSolarSystem, RealismOverhaul, RealFuels and others), compared with the stock pass `C:\tmp\2353-out-7` (passed, 0 failures).
Base: `origin/main` `718c6c1d`. No harness run was made for this plan: the two existing runs answered every question below.

## Problem

1. Mission Control showed "Earth orbit 160-280 km" and "120-140 km" on a home body ten times the stock size with a 140 km atmosphere.
2. Plan 2353 asked whether `sim/Contracts/Config/Runtime/ConfigRows.cs:44` (`row.Body = wp.Body`) and other config-contract texts leak the internal body name.
3. Three harness failures in the realism run only: "the desert's water must be a small share of its ground", "the small fuel line must tick from
   what is aboard, whatever the type", "the flight marker text must carry the altitude".

## Findings

### 1. The orbit lines are the harness's own fixed contracts; the generator is already body-relative, but reads one key the wrong way

- The two lines are not generated. `godot/Scripts/Harness/Boot/MissionControlCheck.Markers.cs:42-43` (120,000 / 140,000 m) and
  `MissionControlCheck.OrbitView.cs:24-25` (160,000 / 280,000 m) build them with fixed altitudes. The stock run shows the identical lines
  ("Kerbin orbit 160-280 km, 120 deg"). On the realism home body they lie inside the atmosphere. They are harness fixtures, not player contracts.
- The real generator `ContractGenerator.MakeSatellite` (`sim/Contracts/ContractGenerator.cs:522-530`) sizes the band from the body:
  periapsis in [atmosphere top + 0.1 R, max(1.5 min, min(3 R, 0.2 SOI))], scaled by prestige reach, `[H]`. With the realism home body
  (R 6,371 km, top 140 km) the minimum is 777 km, so no generated contract sits in the air. Rescue (`ContractGenerator.cs:760`, atmosphere
  top + 0.15 R) and the survey band threshold (`ContractGenerator.More.cs:55-64`, the atmosphere top) are body-relative too.
- **What the install data says about how the original sizes them.** The stock `Contracts.cfg` gives no altitude, only ratios:
  `Satellite` `{Trivial,Significant,Exceptional}AltitudeDifficulty = 0.2/0.4/0.8` (comment: "how eccentric orbits can get") and
  `Recovery` `HighOrbitDifficulty = 0.3`. The realism pack's own patch (`GameData/RealSolarSystem/ContractModifier.cfg`) changes exactly those
  and comments on what each value means on its 10x body: `TrivialAltitudeDifficulty = 0.009 // LEO to MEO`, `Significant = 0.05 // MEO to HEO`,
  `Exceptional = 0.6 // 550,000km`, and `Recovery` `HighOrbitDifficulty = 0.5 // Moon or so`. The home body's sphere of influence there is
  about 924,000 km: 0.6 x 924,000 = 554,000 km ("550,000km"), 0.5 x 924,000 = 462,000 km ("Moon or so"), 0.05 x 924,000 = 46,000 km (above
  the 35,786 km stationary orbit: "MEO to HEO"), 0.009 x 924,000 = 8,300 km ("LEO to MEO"). Four comments, one reading: **the difficulty is the
  share of the body's sphere of influence that the highest orbit may reach** `[P]` (a pack author's description of the original, consistent
  in four values; the stock comment's "eccentric" is the shape, not the reach). Our generator reads the key only as the apoapsis/periapsis
  ratio (`ContractGenerator.cs:528-530`): with the pack's 0.009 the realism orbits become near-circular and their height ignores the
  pack entirely (the 0.35/0.7/1.0 reach and the 3 R cap are ours, `[H]`). `HighOrbitDifficulty` is read nowhere.
- Other numbers that assume the stock home body (all ours, `[H]`, in `sim/Contracts/ContractTuning.cs`):
  `FieldResearchTravelFarMetres = 1,200,000` (line 305, its own comment: "about a third of the home body's half circumference"),
  `SurveyPreciseMinDistanceMetres = 30,000` and `SurveyPreciseFullDistanceMetres = 300,000` (lines 151, 163, the reward rise with distance from
  the space centre), `FieldResearchTravelNearMetres = 15,000` (line 302). On a 10x body the far survey sites (the run's "3261.1 km S of the space
  centre") all pay the maximum. The survey-near radius (`SurveyHomeNearbyMetres = 12,000`) and trigger ranges are absolute distances a craft
  covers the same way on any body; keep them. The pack's `@Survey { @TrivialHomeNearbyRange ... }` and `@Satellite { @...HomeOverrideChance,
  @...SolarChance }` edit keys the stock file does not have, so Module Manager changes nothing there; nothing to read.
- Not in scope (no player-visible fault from it here): stationary/synchronous/Molniya orbit kinds (the pack renames them; we do not generate them).

### 2. Config-contract body names

- `ConfigRows.cs:44` is correct: `row.Body` is identity (map/tracking lookups, `ContractArea`), and every text built from it goes through
  `ShownBody` (`MissionControlModel.cs:327, 363, 403`, `ContractEngine.Parameters.cs:483, 496` after plan 2353). Keep it.
- The leak is elsewhere: a config contract's prose turns a body into text with `ExprValues.Text` (`sim/Contracts/Config/Expressions/ExprValues.cs:129`,
  `ContractBodyInfo b => b.Name`). That one function serves both identity (`ConfigWaypoints.cs:51`, `ConfigOrbits.cs:42`,
  `ConfigContractMaker.cs:199`, `ConfigRun.cs:63` read `targetBody` as a key) and prose: `ExprEvaluator.EvalTemplate` (`ExprEvaluator.cs:142`, every
  `@targetBody` inside a `title`/`description`/`synopsis`/`completedMessage`), and the default row titles in `ConfigRows.cs:123` (scan),
  `:141` and `:158` (`Str(..., "targetBody")` in "Reach orbit"/"Land on" style titles). With the realism pack those read "Kerbin".
  Fix: a display form beside `Text` that maps a body to its shown name, used only where prose is made.

### 3. The three realism-only harness failures

**(a) "the desert's water must be a small share of its ground": a real bug, the pack's biome maps are never used.** `areaCells` is
`wet 31,928 / dry 7 / whole 31,935` in the realism run and `wet 17 / dry 31,918 / whole 31,935` in stock: the "Deserts" biome has the
same cell count to the cell in both runs, so it is the stock map, laid over the pack's terrain (where stock Kerbin's desert lands on ocean).
`godot.log:46` confirms it: "planet pack surfaces: 32 bodies, 28 with terrain (16 height maps), **0 with biome maps**, 0 with colour maps",
and 31 warnings "biome map 'RSS-Textures/PluginData/<Body>Biomes.dds' not read". Two causes in `modhost/Bodies/KopernicusSurfaces.cs`:
- `:76-84`: a stock-named body (the pack's home body keeps the internal name `Kerbin`, and its moon `Mun`) only takes the pack's terrain;
  `ReadBiomes` is never called for it, though `RealSolarSystem/RSSKopernicus/Earth/Earth.cfg:54-56` gives `biomeMap = RSS-Textures/PluginData/EarthBiomes.dds`
  and its own `Biomes` list (`Desert`, `Tropics`, `Ice Caps`, ...: different names from stock's `Deserts`).
- `:463-474` `TextureSource.Load` reads textures only from asset bundles; the pack's biome maps are loose DDS files (header: no FourCC,
  flags `0x41`, 32-bit, masks `00FF0000/0000FF00/000000FF/FF000000`, i.e. uncompressed BGRA). `LoadLooseHeight` (`:405-461`, plan 2332 slice D)
  already parses that header for height maps and states the row order (row 0 = south) `[C]`.
Effect beyond the harness: science biomes, biome contracts and the area maps on the realism home body (and every pack body) use stock
Kerbin's map or none. The check itself must then be made body-aware: the pack has no "Deserts" biome at all.

**(b) "the small fuel line must tick from what is aboard": the mod set, not a bug.** Both runs flew the same `craft=(probe)`
(`godot.log` line "install=... craft=(probe)"; no Jumping Flea in either). The check (`MissionControlCheck.PartTest.cs:155-180`) hard-codes
`ResourceName = "LiquidFuel"`; with RealFuels the craft's tanks hold other propellants, so "Have 1 units of Liquid fuel" is honestly unmet
(`stationLines`: `[ ]  Have 1 units of Liquid fuel`). Fix the check: use a resource the vessel actually carries.

**(c) "the flight marker text must carry the altitude": a camera-framing artefact of a fixed 90 m.** `MissionControlCheck.Markers.cs:251-252`
sets `BandThreshold = 90` (above sea level). The pad ground is 63.8 m in stock (marker 26 m above it) and 52 m in the realism run (38 m above
the 7.6 m probe). `FlightWaypointMarkers.Update` (`godot/Scripts/Ui/FlightWaypointMarkers.cs:86-91`) drops a marker that projects off screen;
`mc-flight-waypoint-altitude-1600x900.png` shows the camera level with the small probe, so the point 38 m overhead is above the frame and only the
ground marker is listed (`texts: ["31-1 observational Site   0 m"]`). The text rule itself (`:96-97`) is fine. Fix the check: put the threshold a
fixed height above the measured ground (ground + 20 m, rounded up), and read the text from the near list so framing cannot hide it.

## Fixes

- **A. Satellite and high-orbit recovery reach from the data `[P]`.** In `MakeSatellite`: keep the minimum (atmosphere top + 0.1 R; for an
  airless body 0.1 R); the highest periapsis = min + `AltitudeDifficulty` x (SOI - min) where SOI is finite (home: its sphere of influence; the
  star: keep today's 3 R cap); periapsis = min + (max - min) x u^2 (keeps low orbits commonest); apoapsis = periapsis x (1 + `AltitudeDifficulty` x
  `rng`) stays (the stock comment's eccentricity). Drop the 0.35/0.7/1.0 reach (the difficulty is now the reach). Stock Kerbin trivial then
  reaches 16,800 km (was about 715 km): **that is a behaviour change on stock**, so it goes on the owner test list for comparison with the original
  (`[Original, no mods]`: note the altitudes of ten satellite offers by star). If the owner's numbers disagree, the reach factor returns as a stock
  calibration and the pack still scales through the data. Recovery: a high-orbit recovery (if the generator has none, the orbiting rescue/recovery
  altitude) may reach `HighOrbitDifficulty` x SOI; today's atmosphere + 0.15 R stays the low case. Slice A reads both keys through `def.Number`.
- **B. Home-scaled survey and field-research distances `[H]`.** `SurveyPreciseMinDistanceMetres`, `SurveyPreciseFullDistanceMetres`,
  `FieldResearchTravelNearMetres`, `FieldResearchTravelFarMetres` become shares of the home body's radius (stock values / 600,000 m: 0.05 R,
  0.5 R, 0.025 R, 2.0 R), so stock is bit-identical. The tuning rows keep their names with a `RadiusFraction` suffix and the stock-equivalent in
  the comment.
- **C. Config-contract prose shows the shown name.** `ExprValues.Display(object? v, Func<string,string?>? shown)` (body -> shown name, else
  `Text`); `ExprContext` carries the session's `BodyShownName` (from `ContractTexts.BodyShownName`, set by `FlightSessionBootstrap.cs:321`);
  `EvalTemplate` and the three `ConfigRows` title sites use it. Identity reads (`targetBody` keys, waypoints, orbits, `NameOf`) keep `Text`.
- **D. The pack's biome maps.** `TextureSource` gains a loose-DDS colour reader (the `LoadLooseHeight` header rules, returning RGBA in the same
  row order as bundle textures give `ReadBiomes`); `Load` falls back to it when no bundle has the path. A stock-named body whose config has
  `Properties { biomeMap + Biomes }` gets `Biomes = ReadBiomes(...)` added to its surface (terrain-only today), and the catalogue's `With`
  (plan 1645) then replaces the stock binding. Report the count in the existing info line; the realism run must log "33 with biome maps" or the
  real number, with no "not read" warning for a file that exists.
- **E. Harness checks made honest.** (a) `MissionControlCheck.Area.cs:205-217`: pick the home body's driest large biome by name only on the
  stock home body (`Deserts`); on another home body choose the first biome of the body whose landed cells exceed its splashed cells, and
  skip the water-share line with a report note when none is (reason in the report: "the home body is not stock, no desert biome").
  `NewAreaContract` takes the chosen biome. (b) `PartTest.cs:155-180`: the resource is the first one the primary vessel holds with
  amount > 1 (`Session` resource readout), its display name in the title args and the check. (c) `Markers.cs:251-280`: `BandThreshold =
  Math.Ceiling(groundAboveSea + 20)` from `ContractWaypointSurfaceRadius`; assert the altitude text on the marker list *or*, when the marker is
  off screen, on `FlightWaypointMarkers` near-list text (expose the text builder as a static `MarkerText(waypoint, distance)` and test it).
  (d) Harness fixtures `Markers.cs:42-43` and `OrbitView.cs:24-25`: altitudes from the home body (atmosphere top + 0.1 R and + 0.2 R/0.35 R),
  so the realism run shows a sane band too.

## Tests

- `ContractSatelliteReachTests` (sim, no trait): a stock-sized and a 10x body (radius, atmosphere, SOI 84,159 km vs 924,000 km), fixed seed,
  1,000 draws per prestige: every periapsis >= atmosphere top; the highest <= min + d x (SOI - min); with d = 0.009 on the 10x body none above
  8,300 + 777 km; with the stock data none below 130 km. Fails on `main` (the 10x body with d = 0.6 never passes 3 R today).
- `ContractDistanceScaleTests`: the four distances equal today's numbers on a 600 km home body to 1e-9 and are 10.6x on a 6,371 km one.
- `ConfigShownNameTests`: a config contract whose `title = Orbit @targetBody` and a `ReachState` row on a body with `DisplayName = "Earth"`
  reads "Earth"; its `targetBody` value still resolves (contract generates, row `Body == "Kerbin"`).
- `KopernicusSurfacesBiomeTests` (modhost tests): a written 4x2 uncompressed BGRA DDS + a `Kopernicus` node renaming a stock body with
  `biomeMap` and two `Biome` colours: the surface has `Biomes` with the two names, the texel colours mapped, south row first; a missing file
  still warns. Install-tier: with `PERIAPSIS_MOD_CORPUS` at a realism copy, Earth's biome at the Sahara (23 N, 13 E) is `Desert`.
- Harness: `-harness mission-control` stock (must stay 0 failures) and realism (must reach 0 failures, with the area check either run on a pack
  biome or reported skipped).

## Out of scope

Stationary/synchronous/Molniya orbit kinds; survey home-nearby range (absolute, fine); the realism probe not generating power in the station
check (not a failure).

## Slices

See `2355-rss-contract-scaling-task.md`: A satellite/recovery reach, B home-scaled distances, C config prose names, D pack biome maps,
E harness checks (after D). A, B, C, D are independent.

## Acceptance

Both mission-control runs 0 failures; the realism log has biome maps for the home body; the four new test classes pass and fail on `main`
where stated; owner test list item for the stock satellite altitudes added in slice A.
