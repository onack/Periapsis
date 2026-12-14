// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;

namespace Periapsis.Data.Scene;

/// <summary>
/// The engine-free half of the body elevation loader (docs/14 §7.13/§7.14.5, plan 006 M1, plan 210): parses the
/// install's <c>sharedassets9.assets</c> once into the height bindings, launch-site decal bindings and per-body biome
/// maps, and owns the single <see cref="BodyElevationSampler"/> built from them. Texture upload stays with the Unity
/// wrapper (<c>BodyHeightMapLoader</c>); everything here runs without an engine.
/// </summary>
public sealed class BodyElevationCatalog
{
    /// <summary>The home body's elevation map; it carries the painted coastline's sea-level correction (plan 059).</summary>
    public const string HomeElevationMapName = "kerbin_height_new";

    private readonly object _samplerGate = new();
    private BodyElevationSampler? _sampler;

    private BodyElevationCatalog(
        IReadOnlyList<HeightBinding> bindings,
        IReadOnlyList<LaunchSiteDecalBinding> decals,
        BiomeCatalogue? biomes,
        IReadOnlyDictionary<int, ProceduralBodyTerrain> procedural)
    {
        Bindings = bindings;
        Decals = decals;
        Biomes = biomes;
        ProceduralTerrains = procedural;
    }

    /// <summary>Elevation map bindings resolved from the install (docs/14 §7.14.5).</summary>
    public IReadOnlyList<HeightBinding> Bindings { get; }

    /// <summary>Launch-site decal bindings resolved from the install.</summary>
    public IReadOnlyList<LaunchSiteDecalBinding> Decals { get; }

    /// <summary>Per-body biome maps (plan 210). Null when they could not be built.</summary>
    public BiomeCatalogue? Biomes { get; }

    /// <summary>Plan 347: procedural terrain of the bodies that have no stored height map, by body id (ids 4, 7, 9, 15, 16 in the install).</summary>
    public IReadOnlyDictionary<int, ProceduralBodyTerrain> ProceduralTerrains { get; }

    /// <summary>Plan 1646: planet pack bodies with a sea (<see cref="BodySurface.HasOcean"/>); empty without a pack.</summary>
    public IReadOnlyCollection<int> OceanBodyIds { get; private init; } = Array.Empty<int>();

    /// <summary>Plan 2332 slice D: bodies whose terrain comes from a planet pack (a stored map of the same body is replaced by it); empty without a pack.</summary>
    public IReadOnlyCollection<int> PackTerrainBodyIds { get; private init; } = Array.Empty<int>();

    /// <summary>
    /// The CPU-side elevation query, built on first use from <see cref="Bindings"/> and <see cref="Decals"/>. There is one
    /// instance per catalogue, so anything registered on it (site flattens, terrain detail) is seen by every reader.
    /// </summary>
    public BodyElevationSampler Sampler
    {
        get
        {
            lock (_samplerGate)
            {
                if (_sampler == null)
                {
                    var sampler = BodyElevationSampler.BuildFromBindings(Bindings, Decals);
                    // Plan 059 interim: put the home body's sea level on its painted coastline (measured; see
                    // BodyElevationSampler.SetSeaLevelCorrection). Set once, before any caller samples.
                    foreach (var binding in Bindings)
                    {
                        if (binding.Map.Name == HomeElevationMapName)
                            sampler.SetSeaLevelCorrection(binding.Map.Name,
                                BodyElevationSampler.HomeSeaLevelByteShift / 255.0 * binding.A);
                    }
                    RegisterIceShelfFloor(sampler);
                    RegisterSmallMoonFlats(sampler);
                    RegisterSmallBodyTopographies(sampler);
                    foreach (var (bodyId, terrain) in ProceduralTerrains)
                    {
                        // Plan 2332 slice D: a pack terrain for a body with stored maps (the realism set's home body) replaces them.
                        if (PackTerrainBodyIds.Contains(bodyId) && BodyElevationSampler.BodyMapNames.ContainsKey(bodyId))
                            sampler.ReplaceStoredMaps(bodyId, terrain);
                        else
                            sampler.SetProceduralTerrain(bodyId, terrain);
                    }
                    foreach (var bodyId in OceanBodyIds)
                        sampler.SetOcean(bodyId);
                    _sampler = sampler;
                }
                return _sampler;
            }
        }
    }

    /// <summary>
    /// Plan 763: height (m) of the home body's polar ice shelves, above the datum so no water is drawn over them. The install's height
    /// map puts the shelves about 1,000 m under sea level and no terrain modifier found raises them; the owner observed (2026-10-30) the
    /// original's northern shelf as flat white ground, landed, not water. The exact height is <c>[H]</c> (a few metres above the datum).
    /// </summary>
    public const double IceShelfLevelMetres = 3.0;

    private const int HomeBodyId = 5;
    private const int SmallMoonBodyId = 7;

    /// <summary>
    /// Plan 1411: the small moon's flats (the biomes whose name says "flats") are level ground at the datum. The project's noise (<see cref="PlanetNoiseTerm"/>) has no way to know where the original has them,
    /// so its own level floor sat elsewhere and a landing in the Greater Flats stood on hills; the biome map says where they are.
    /// </summary>
    public const double FlatsLevelMetres = 0.0;

    private void RegisterSmallMoonFlats(BodyElevationSampler sampler)
    {
        // PERIAPSIS_FLATS=old draws the ground without the biome flats (the before pictures of plan 1411).
        if (Environment.GetEnvironmentVariable("PERIAPSIS_FLATS") == "old")
            return;
        if (Biomes == null || !Biomes.TryGetMap(SmallMoonBodyId, out var map) || !ProceduralTerrains.ContainsKey(SmallMoonBodyId))
            return;
        var flats = new List<int>();
        for (int i = 0; i < map.Attributes.Count; i++)
            if (map.Attributes[i].Name.Contains("flats", StringComparison.OrdinalIgnoreCase))
                flats.Add(i);
        if (flats.Count == 0)
            return;
        var blurred = BlurredWeight(map, flats, 1, 1);
        PlanetNoiseTerm? planet = null;
        foreach (var t in ProceduralTerrains[SmallMoonBodyId].Terms)
            if (t is PlanetNoiseTerm p) planet = p;
        if (planet == null)
            sampler.SetSurfaceLevel(SmallMoonBodyId, BlurredWeight(map, flats), FlatsLevelMetres);
        else
        {
            // Plan 1564: the ramp is a distance from the biome border; its width varies with the stored term's own ruggedness (FlatsEdgeProfile).
            var distance = FlatsEdgeProfile.SignedDistance(blurred);
            sampler.SetSurfaceLevel(SmallMoonBodyId, (lat, lon) =>
            {
                var cl = Math.Cos(lat);
                var r = planet.RuggednessUnit(cl * Math.Cos(lon), cl * Math.Sin(lon), Math.Sin(lat));
                return FlatsEdgeProfile.Weight(distance(lat, lon), FlatsEdgeProfile.WidthMetres(r));
            }, FlatsLevelMetres);
        }
        RegisterSmallMoonTopography(sampler, map);
    }

    /// <summary>Plan 1419: shape the moon's noise ground by biome group (<see cref="SmallMoonTopography"/>); the flats level applies after it.</summary>
    private void RegisterSmallMoonTopography(BodyElevationSampler sampler, BiomeMapData map)
    {
        if (Environment.GetEnvironmentVariable("PERIAPSIS_TOPO") == "old")
            return;
        var fields = new Func<double, double, double>?[(int)SmallMoonTopography.Group.Count];
        for (var g = 0; g < fields.Length; g++)
        {
            var idx = new List<int>();
            for (var i = 0; i < map.Attributes.Count; i++)
                if (SmallMoonTopography.GroupOf(map.Attributes[i].Name) == (SmallMoonTopography.Group)g)
                    idx.Add(i);
            if (idx.Count > 0)
                fields[g] = BlurredWeight(map, idx, 6, 4);
        }
        var low = LowPassNoise(ProceduralTerrains[SmallMoonBodyId]);
        sampler.SetProceduralShaper(SmallMoonBodyId, (lat, lon, h) =>
        {
            var l = low(lat, lon);
            Span<double> w = stackalloc double[fields.Length];
            for (var g = 0; g < fields.Length; g++)
                w[g] = fields[g]?.Invoke(lat, lon) ?? 0.0;
            return Math.Min(SmallMoonTopography.MaxMetres, SmallMoonTopography.Shape(lat, lon, l, w) + SmallMoonTopography.ResidualScale * (h - l));
        }, SmallMoonTopography.Tag, SmallMoonTopography.MaxMetres);
    }

    /// <summary>Plan 1428: shape the ground of bodies 4, 9, 15 and 16 by biome group (<see cref="SmallBodyTopography"/>). The rasters are built on the first height query of the body, not at start-up.</summary>
    private void RegisterSmallBodyTopographies(BodyElevationSampler sampler)
    {
        if (Environment.GetEnvironmentVariable("PERIAPSIS_TOPO") == "old" || Biomes == null)
            return;
        foreach (var profile in SmallBodyTopography.Profiles)
        {
            if (!ProceduralTerrains.TryGetValue(profile.BodyId, out var noise) || !Biomes.TryGetMap(profile.BodyId, out var map))
                continue;
            var p = profile;
            var built = new Lazy<(Func<double, double, double>?[] fields, Func<double, double, double> low)>(() =>
            {
                var fields = new Func<double, double, double>?[p.Groups.Length];
                for (var g = 0; g < fields.Length; g++)
                {
                    var idx = new List<int>();
                    for (var i = 0; i < map.Attributes.Count; i++)
                        if (SmallBodyTopography.GroupOf(p, map.Attributes[i].Name) == g)
                            idx.Add(i);
                    if (idx.Count > 0)
                        fields[g] = BlurredWeight(map, idx, 6, 4);
                }
                return (fields, LowPassNoise(noise));
            });
            sampler.SetProceduralShaper(p.BodyId, (lat, lon, h) =>
            {
                var (fields, low) = built.Value;
                var l = low(lat, lon);
                Span<double> w = stackalloc double[fields.Length];
                for (var g = 0; g < fields.Length; g++)
                    w[g] = fields[g]?.Invoke(lat, lon) ?? 0.0;
                return SmallBodyTopography.Shape(p, lat, lon, l, h - l, w);
            }, p.Tag, p.MaxMetres);
        }
    }

    /// <summary>Plan 1419b: the noise height read on a 0.25 degree raster (about 260 m) and blurred (box of 3, three passes), bilinear between cells: the broad shape the biome bands are built on; what the noise has finer than that comes back scaled by <see cref="SmallMoonTopography.ResidualScale"/>.</summary>
    private static Func<double, double, double> LowPassNoise(ProceduralBodyTerrain noise)
    {
        const int cols = 1440, rows = 720;
        var grid = new float[cols * rows];
        System.Threading.Tasks.Parallel.For(0, rows, r =>
        {
            var lat = (-90.0 + (r + 0.5) * 0.25) * Math.PI / 180.0;
            for (var c = 0; c < cols; c++)
                grid[r * cols + c] = (float)noise.ElevationMetres(lat, (-180.0 + (c + 0.5) * 0.25) * Math.PI / 180.0);
        });
        var scratch = new float[grid.Length];
        for (var pass = 0; pass < 3; pass++)
        {
            for (var r = 0; r < rows; r++)
                for (var c = 0; c < cols; c++)
                    scratch[r * cols + c] = (grid[r * cols + (c + cols - 1) % cols] + grid[r * cols + c] + grid[r * cols + (c + 1) % cols]) / 3f;
            for (var r = 0; r < rows; r++)
                for (var c = 0; c < cols; c++)
                    grid[r * cols + c] = (scratch[Math.Max(r - 1, 0) * cols + c] + scratch[r * cols + c] + scratch[Math.Min(r + 1, rows - 1) * cols + c]) / 3f;
        }
        return (lat, lon) =>
        {
            var fy = (lat * 180.0 / Math.PI + 90.0) / 0.25 - 0.5;
            var fx = ((lon * 180.0 / Math.PI + 180.0) % 360.0 + 360.0) % 360.0 / 0.25 - 0.5;
            var y0 = (int)Math.Floor(fy); var x0 = (int)Math.Floor(fx);
            var ty = fy - y0; var tx = fx - x0;
            double At(int x, int y) => grid[Math.Clamp(y, 0, rows - 1) * cols + ((x % cols) + cols) % cols];
            return (At(x0, y0) * (1 - tx) + At(x0 + 1, y0) * tx) * (1 - ty) + (At(x0, y0 + 1) * (1 - tx) + At(x0 + 1, y0 + 1) * tx) * ty;
        };
    }

    /// <summary>The summed weight of the given biomes, read once on a 0.5 degree raster and blurred (box of 3 cells, three passes) so an edge is a slope of a few kilometres, not one biome-map texel; bilinear between cells.</summary>
    private static Func<double, double, double> BlurredWeight(BiomeMapData map, List<int> biomes, int passes = 3, int radius = 1)
    {
        const int cols = 720, rows = 360;
        var grid = new float[cols * rows];
        System.Threading.Tasks.Parallel.For(0, rows, r =>
        {
            var lat = (-90.0 + (r + 0.5) * 0.5) * Math.PI / 180.0;
            for (var c = 0; c < cols; c++)
            {
                var lon = (-180.0 + (c + 0.5) * 0.5) * Math.PI / 180.0;
                var blend = BiomeBlend.Sample(map, lat, lon);
                if (blend == null)
                    continue;
                double w = 0;
                foreach (var i in biomes)
                    w += blend.Value.WeightOf(i);
                grid[r * cols + c] = (float)Math.Min(1.0, w);
            }
        });
        var scratch = new float[grid.Length];
        for (var pass = 0; pass < passes; pass++)
        {
            for (var r = 0; r < rows; r++) // along longitude (wraps)
                for (var c = 0; c < cols; c++)
                {
                    float s = 0;
                    for (var d = -radius; d <= radius; d++)
                        s += grid[r * cols + (c + d + cols) % cols];
                    scratch[r * cols + c] = s / (2 * radius + 1);
                }
            for (var r = 0; r < rows; r++) // along latitude (clamps)
                for (var c = 0; c < cols; c++)
                {
                    float s = 0;
                    for (var d = -radius; d <= radius; d++)
                        s += scratch[Math.Clamp(r + d, 0, rows - 1) * cols + c];
                    grid[r * cols + c] = s / (2 * radius + 1);
                }
        }
        return (lat, lon) =>
        {
            var fy = (lat * 180.0 / Math.PI + 90.0) / 0.5 - 0.5;
            var fx = ((lon * 180.0 / Math.PI + 180.0) % 360.0 + 360.0) % 360.0 / 0.5 - 0.5;
            var y0 = (int)Math.Floor(fy); var x0 = (int)Math.Floor(fx);
            var ty = fy - y0; var tx = fx - x0;
            double At(int x, int y) => grid[Math.Clamp(y, 0, rows - 1) * cols + ((x % cols) + cols) % cols];
            return (At(x0, y0) * (1 - tx) + At(x0 + 1, y0) * tx) * (1 - ty) + (At(x0, y0 + 1) * (1 - tx) + At(x0 + 1, y0 + 1) * tx) * ty;
        };
    }

    private void RegisterIceShelfFloor(BodyElevationSampler sampler)
    {
        if (Biomes == null || !Biomes.TryGetMap(HomeBodyId, out var map))
            return;
        var shelves = new List<int>();
        for (int i = 0; i < map.Attributes.Count; i++)
            if (map.Attributes[i].Name is "Northern Ice Shelf" or "Southern Ice Shelf")
                shelves.Add(i);
        if (shelves.Count == 0)
            return;
        sampler.SetSurfaceFloor(HomeBodyId, (lat, lon) =>
        {
            var blend = BiomeBlend.Sample(map, lat, lon);
            if (blend == null)
                return 0.0;
            double w = 0;
            foreach (var i in shelves)
                w += blend.Value.WeightOf(i);
            return w;
        }, IceShelfLevelMetres);
    }

    /// <summary>
    /// Read the catalogue from an install root. Returns null (after <paramref name="warn"/>) when the install has no
    /// <c>KSP_x64_Data/sharedassets9.assets</c> or it cannot be parsed; a biome failure alone leaves <see cref="Biomes"/> null.
    /// </summary>
    /// <param name="installRoot">The install root (the directory holding <c>KSP_x64_Data</c>).</param>
    /// <param name="log">Informational messages; null discards them.</param>
    /// <param name="warn">Warnings; null discards them.</param>
    /// <param name="onBiomeMapBound">Called per biome map as it is bound (the loading scene uses it for progress).</param>
    public static BodyElevationCatalog? Load(
        string installRoot,
        Action<string>? log = null,
        Action<string>? warn = null,
        Action<string, BiomeMapData>? onBiomeMapBound = null)
    {
        if (string.IsNullOrEmpty(installRoot))
            return null;

        var assetsPath = Path.Combine(Periapsis.Data.Content.InstallLayout.DataDirectory(installRoot), "sharedassets9.assets");
        if (!File.Exists(assetsPath))
        {
            warn?.Invoke($"[Periapsis] sharedassets9.assets not found at: {assetsPath}");
            return null;
        }

        try
        {
            var sf = SerializedFile.OpenClasses(assetsPath, SerializedFile.BodyObjectClasses);
            var bindings = BodyHeightMapCatalog.ReadAll(sf);
            var decals = LaunchSiteDecalCatalog.ReadAll(sf);

            // Plan 2191: the stock sea bodies' own sea colours (the home sea keeps the water shader's), read once and kept for the water materials.
            try
            {
                var seas = OceanWaterColours.ReadAll(sf);
                OceanWaterColours.Set(seas);
                log?.Invoke($"[Periapsis] Sea colours: {seas.Count} of 2 stock sea bodies read from their ocean materials");
            }
            catch (Exception ex)
            {
                warn?.Invoke($"[Periapsis] Failed to read sea colours, the seas keep the water shader's colours: {ex.Message}");
            }

            // Plan 347: terrain for the bodies with no height map, from the procedural modifiers under their terrain roots.
            IReadOnlyDictionary<int, ProceduralBodyTerrain> procedural = new Dictionary<int, ProceduralBodyTerrain>();
            try
            {
                var proceduralClock = System.Diagnostics.Stopwatch.StartNew();
                procedural = ProceduralTerrainReader.ReadMaplessBodies(sf);
                log?.Invoke($"[Periapsis] Procedural terrain: {procedural.Count} of 5 map-less bodies read in {proceduralClock.ElapsedMilliseconds} ms");
            }
            catch (Exception ex)
            {
                warn?.Invoke($"[Periapsis] Failed to read procedural terrain: {ex.Message}");
            }

            // Plan 210: the per-body biome maps live in the same file, so they are built here, once, beside the
            // elevation bindings, from the already-parsed container. The catalogue keeps each map as the packed
            // RGB bytes read from the file (about 200 MB across 15 maps), never expanded per texel.
            BiomeCatalogue? biomes = null;
            try
            {
                var biomeClock = System.Diagnostics.Stopwatch.StartNew();
                var managedBefore = GC.GetTotalMemory(false);
                biomes = BiomeCatalogue.Build(sf, onBiomeMapBound);
                biomeClock.Stop();
                log?.Invoke($"[Periapsis] Biome maps: {biomes.Bindings.Count} of 15 bound to bodies in {biomeClock.ElapsedMilliseconds} ms, " +
                            $"managed memory +{(GC.GetTotalMemory(false) - managedBefore) / (1024 * 1024)} MB");
            }
            catch (Exception ex)
            {
                warn?.Invoke($"[Periapsis] Failed to build biome catalogue: {ex.Message}");
            }

            // docs/14 §7.14.5: 11 of 11 corpus instances should resolve. Report the count against that denominator
            // rather than assume it silently (CLAUDE.md working agreements — numbers need a denominator).
            log?.Invoke($"[Periapsis] Elevation map bindings: {bindings.Count} of 11 expected resolved");
            log?.Invoke($"[Periapsis] Launch-site decal bindings: {decals.Count} resolved");

            // Plan 1645: a planet pack's bodies (an installed body system source) bring their own terrain and biome maps.
            var surfaces = BodySurfaces.ForInstall(installRoot, log, warn);
            // Plan 1650: a visual mod's clouds and night lights, read on a worker (the heads pick them up when ready).
            BodyOverlays.StartForInstall(installRoot, log, warn);
            var oceans = surfaces.Values.Where(s => s.HasOcean).Select(s => s.BodyId).ToArray();
            if (surfaces.Count > 0)
            {
                var merged = new Dictionary<int, ProceduralBodyTerrain>(procedural);
                foreach (var s in surfaces.Values)
                    if (s.Terrain is { } t)
                        merged[s.BodyId] = t;
                procedural = merged;
                var modBiomes = surfaces.Values.Where(s => s.Biomes is not null).Select(s => (s.BodyId, s.BodyName, s.Biomes!)).ToList();
                if (modBiomes.Count > 0)
                    biomes = (biomes ?? BiomeCatalogue.FromMaps(Array.Empty<(int, string, BiomeMapData)>())).With(modBiomes);
                log?.Invoke($"[Periapsis] Planet pack surfaces: {surfaces.Count} bodies, {surfaces.Values.Count(s => s.Terrain is not null)} with terrain, {modBiomes.Count} with biome maps");
            }
            var packTerrain = surfaces.Values.Where(s => s.Terrain is not null).Select(s => s.BodyId).ToArray();
            return new BodyElevationCatalog(bindings, decals, biomes, procedural) { OceanBodyIds = oceans, PackTerrainBodyIds = packTerrain };
        }
        catch (Exception ex)
        {
            warn?.Invoke($"[Periapsis] Failed to build elevation map catalog: {ex.Message}");
            return null;
        }
    }
}
