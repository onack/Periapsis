// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Bundles;
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Data.Geometry;
using Periapsis.Data.Scene;

namespace Periapsis.ModHost.Native.Bodies;

/// <summary>
/// Plan 1645: the surfaces of a planet pack's new bodies, read natively from the system node and the pack's textures:
/// <list type="bullet">
/// <item>Terrain: the body's <c>PQS { Mods { } }</c> as <see cref="ProceduralHeightTerm"/>s (<see cref="HeightMapTerm"/>, <see cref="SimplexTerm"/>,
/// <see cref="CraterTerm"/>); modifiers of other kinds are counted and left out. The template's own modifiers are not added [H: the template is a
/// stock body whose modifiers the core keys by its id; the pack's maps carry the shape].</item>
/// <item>Biomes: <c>Properties { biomeMap, Biomes { Biome { name, displayName, color } } }</c>.</item>
/// <item>Looks: <c>ScaledVersion</c>'s colour texture and <c>Rings { Ring { } }</c>.</item>
/// </list>
/// A texture path is served from a file under <c>GameData</c> or, as the texture-loader mod's config says (<c>KSPTextureLoader { AssetBundle { prefix,
/// bundle } }</c>), from an asset bundle whose container names the path in lower case [C: 66 of 66 entries of the outer planets pack's bundle are
/// <c>opm/opm_textures/plugindata/&lt;file&gt;</c>]. Bundle textures are read through the data layer's bundle reader (<see cref="BundleFile"/>).
/// </summary>
public static class KopernicusSurfaces
{
    /// <summary>The texture loader's top-level node (a data literal).</summary>
    public const string TextureLoaderNode = "KSPTextureLoader";

    /// <summary>A biome map is kept at most this wide (the pack's are 4,096; a 1,024 copy is 1.5 MB a body instead of 24 MB).</summary>
    public const int BiomeMapWidth = 1024;

    /// <summary>A colour map is kept at most this wide.</summary>
    public const int ColourMapWidth = 2048;

    /// <summary>Scaled-space units per body radius in a ring config [P: the scaled sphere is 1,000 units across its radius].</summary>
    public const double RingUnitsPerRadius = 1000.0;

    /// <summary>The ids the body catalogue gives the system's bodies (the rule of <see cref="KopernicusBodies.Apply"/>): a stock body keeps its id, a new one
    /// with a stock template takes the next free id in config order.</summary>
    public static IReadOnlyDictionary<string, int> BodyIds(ConfigNode system)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        var stock = StockBodyConfigGenerator.BodyIdByName;
        var next = stock.Values.DefaultIfEmpty(0).Max() + 1;
        foreach (var config in system.Nodes.Where(n => n.Name == "Body"))
        {
            var name = Value(config, "name");
            if (string.IsNullOrWhiteSpace(name))
                continue;
            if (stock.TryGetValue(name, out var own))
            {
                ids[name] = own;
                continue;
            }
            var template = config.Nodes.FirstOrDefault(n => n.Name == "Template") is { } t ? Value(t, "name") : null;
            if (template is not null && stock.ContainsKey(template))
                ids[name] = next++;
        }
        return ids;
    }

    /// <summary>Reads the new bodies' surfaces. A body with nothing readable is left out.</summary>
    public static IReadOnlyList<BodySurface> Read(ConfigNode system, ConfigDatabase database, ICollection<string> infos, ICollection<string> warnings)
    {
        var ids = BodyIds(system);
        var textures = new TextureSource(database);
        var result = new List<BodySurface>();
        var skippedMods = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int heightMaps = 0;
        foreach (var config in system.Nodes.Where(n => n.Name == "Body"))
        {
            var name = Value(config, "name");
            if (name is null || !ids.TryGetValue(name, out var id))
                continue;
            if (StockBodyConfigGenerator.BodyIdByName.ContainsKey(name))
            {
                // Plan 2332 slice D: a stock-named body keeps its stock surface, unless the pack takes the stock height map away and brings its own
                // (the realism set's home body and its moon): then its terrain (only) replaces the stored map, so the ground is the pack's planet.
                // Plan 2355 slice D: its own biome map (with the pack's biome names) replaces the stock biomes the same way, whatever the terrain does.
                var stockTerrain = RemovesStockHeightMap(config)
                    && ReadTerrain(id, name, config, textures, skippedMods, warnings, ref heightMaps) is { } own
                    && own.Terms.Any(t => t is HeightMapTerm)
                    ? own : null;
                var stockProperties = config.Nodes.FirstOrDefault(n => n.Name == "Properties");
                var stockBiomes = stockProperties is null ? null : ReadBiomes(name, stockProperties, textures, warnings);
                if (stockTerrain is not null || stockBiomes is not null)
                    result.Add(new BodySurface(id, name) { Terrain = stockTerrain, Biomes = stockBiomes });
                continue;
            }
            var properties = config.Nodes.FirstOrDefault(n => n.Name == "Properties");
            var radius = properties is null ? null : Double(properties, "radius");
            var terrain = ReadTerrain(id, name, config, textures, skippedMods, warnings, ref heightMaps);
            var biomes = properties is null ? null : ReadBiomes(name, properties, textures, warnings);
            var colour = ReadColourMap(config, textures);
            var rings = ReadRings(name, config, radius, textures, warnings);
            var ocean = HasOcean(config);
            var rim = ReadRim(config);
            if (terrain is null && biomes is null && colour is null && rings.Count == 0 && !ocean && rim is null)
                continue;
            result.Add(new BodySurface(id, name) { Terrain = terrain, Biomes = biomes, ColourMap = colour, Rings = rings, HasOcean = ocean, Rim = rim });
        }
        infos.Add($"[Periapsis] planet pack surfaces: {result.Count} bodies, {result.Count(s => s.Terrain is not null)} with terrain ({heightMaps} height maps), " +
                  $"{result.Count(s => s.Biomes is not null)} with biome maps, {result.Count(s => s.ColourMap is not null)} with colour maps, " +
                  $"{result.Sum(s => s.Rings.Count)} rings; terrain modifiers not modelled: " +
                  (skippedMods.Count == 0 ? "none" : string.Join(", ", skippedMods.Select(kv => $"{kv.Key} x{kv.Value}"))));
        foreach (var missing in textures.Missing)
            warnings.Add($"[Periapsis] planet pack: texture '{missing}' not found (no file, no bundle entry)");
        return result;
    }

    private static ProceduralBodyTerrain? ReadTerrain(int id, string name, ConfigNode config, TextureSource textures,
        IDictionary<string, int> skipped, ICollection<string> warnings, ref int heightMaps)
    {
        var mods = config.Nodes.FirstOrDefault(n => n.Name == "PQS")?.Nodes.FirstOrDefault(n => n.Name == "Mods");
        if (mods is null)
            return null;
        var terms = new List<ProceduralHeightTerm>();
        foreach (var mod in mods.Nodes)
        {
            if (Bool(mod, "enabled") == false)
                continue;
            var order = (int)(Double(mod, "order") ?? 0);
            switch (mod.Name)
            {
                case "VertexHeightMap":
                {
                    var path = Value(mod, "map");
                    // Plan 2332 slice D: a loose uncompressed DDS in GameData (the realism set's 16-bit maps) is read at its full depth.
                    if (path is not null && textures.LoadLooseHeight(path) is { } loose)
                    {
                        terms.Add(new HeightMapTerm(order, loose.Width, loose.Height, loose.Values, Double(mod, "offset") ?? 0, Double(mod, "deformity") ?? 0));
                        heightMaps++;
                        break;
                    }
                    var image = path is null ? null : textures.Load(path);
                    if (image is null)
                    {
                        warnings.Add($"[Periapsis] planet pack: body '{name}' height map '{path}' not read; its terrain has no map");
                        break;
                    }
                    var grey = new byte[image.Width * image.Height];
                    for (var i = 0; i < grey.Length; i++)
                        grey[i] = image.Rgba[4 * i];
                    terms.Add(new HeightMapTerm(order, image.Width, image.Height, grey, Double(mod, "offset") ?? 0, Double(mod, "deformity") ?? 0));
                    heightMaps++;
                    break;
                }
                case "VertexSimplexHeight":
                case "VertexSimplexHeightAbsolute":
                    terms.Add(new SimplexTerm(order, (int)(Double(mod, "seed") ?? 0), Double(mod, "deformity") ?? 0, (int)(Double(mod, "octaves") ?? 1),
                        Double(mod, "persistence") ?? 0.5, Double(mod, "frequency") ?? 1, absolute: mod.Name == "VertexSimplexHeightAbsolute"));
                    break;
                case "VertexHeightNoise":
                    terms.Add(new SimplexTerm(order, (int)(Double(mod, "seed") ?? 0), Double(mod, "deformity") ?? 0, (int)(Double(mod, "octaves") ?? 1),
                        Double(mod, "persistence") ?? 0.5, Double(mod, "frequency") ?? 1, absolute: false, lacunarity: Double(mod, "lacunarity") ?? 2.0));
                    break;
                case "VertexHeightNoiseVertHeightCurve2":
                    // Ridged noise added and taken away, scaled by a curve of the simplex height: modelled as one signed noise of the stated size [H].
                    terms.Add(new SimplexTerm(order, (int)(Double(mod, "ridgedAddSeed") ?? 0), Double(mod, "deformity") ?? 0, (int)(Double(mod, "ridgedAddOctaves") ?? 1),
                        0.5, Double(mod, "ridgedAddFrequency") ?? 1, absolute: false, lacunarity: Double(mod, "ridgedAddLacunarity") ?? 2.0));
                    break;
                case "VoronoiCraters":
                {
                    var curve = mod.Nodes.FirstOrDefault(n => n.Name == "CraterCurve");
                    var keys = curve is null ? new List<(double, double)>() : curve.GetValues("key").Select(ParseKey).Where(k => k is not null).Select(k => k!.Value).ToList();
                    if (keys.Count >= 2)
                        terms.Add(new CraterTerm(order, (int)(Double(mod, "voronoiSeed") ?? 0), Double(mod, "deformation") ?? 0, Double(mod, "voronoiFrequency") ?? 1,
                            Double(mod, "jitter") ?? 0.1, keys));
                    else
                        skipped[mod.Name] = skipped.TryGetValue(mod.Name, out var c) ? c + 1 : 1;
                    break;
                }
                case "VertexColorMap":
                case "LandControl":
                case "AltitudeAlpha":
                case "OceanFX":
                case "AerialPerspectiveMaterial":
                    break; // colour, scatter and drawing modifiers: no height
                default:
                    skipped[mod.Name] = skipped.TryGetValue(mod.Name, out var n) ? n + 1 : 1;
                    break;
            }
        }
        return terms.Count == 0 ? null : new ProceduralBodyTerrain(id, terms);
    }

    /// <summary>The body's template drops the stock height map (<c>removeAllPQSMods = true</c>, or <c>PQSMod_VertexHeightMap</c> in <c>removePQSMods</c>).</summary>
    private static bool RemovesStockHeightMap(ConfigNode config)
    {
        if (config.Nodes.FirstOrDefault(n => n.Name == "Template") is not { } template)
            return false;
        if (Bool(template, "removeAllPQSMods") == true)
            return true;
        return Value(template, "removePQSMods") is { } list
            && list.Split(',').Any(m => m.Trim() == "PQSMod_VertexHeightMap");
    }

    private static (double, double)? ParseKey(string text)
    {
        var parts = text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 2 && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var t)
            && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (t, v) : null;
    }

    private static BiomeMapData? ReadBiomes(string name, ConfigNode properties, TextureSource textures, ICollection<string> warnings)
    {
        var path = Value(properties, "biomeMap");
        var list = properties.Nodes.FirstOrDefault(n => n.Name == "Biomes");
        if (path is null || list is null)
            return null;
        var attributes = new List<BiomeAttribute>();
        foreach (var b in list.Nodes.Where(n => n.Name == "Biome"))
        {
            var biomeName = Value(b, "name");
            var colour = Value(b, "color") is { } c ? KopernicusBodies.ParseColour(c) : null;
            if (biomeName is null || colour is null)
                continue;
            attributes.Add(new BiomeAttribute(biomeName, Value(b, "displayName") ?? biomeName,
                ToByte(colour[0]), ToByte(colour[1]), ToByte(colour[2]), 0));
        }
        if (attributes.Count == 0)
            return null;
        var image = textures.Load(path);
        if (image is null)
        {
            warnings.Add($"[Periapsis] planet pack: body '{name}' biome map '{path}' not read");
            return null;
        }
        // Each texel takes the listed colour nearest to it [P: the body-config mod matches a map colour to the nearest listed biome colour], so the
        // exact-colour lookup of the core finds a biome everywhere.
        var (w, h) = Fit(image.Width, image.Height, BiomeMapWidth);
        var payload = new byte[w * h * 3];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var sx = (int)((x + 0.5) * image.Width / w);
                var sy = (int)((y + 0.5) * image.Height / h);
                var s = 4 * (sy * image.Width + sx);
                var best = Nearest(attributes, image.Rgba[s], image.Rgba[s + 1], image.Rgba[s + 2]);
                var o = 3 * (y * w + x);
                payload[o] = best.R; payload[o + 1] = best.G; payload[o + 2] = best.B;
            }
        return new BiomeMapData(name + "_biome", name + "_biome", 0, w, h, payload, attributes);
    }

    private static BiomeAttribute Nearest(List<BiomeAttribute> attributes, byte r, byte g, byte b)
    {
        BiomeAttribute best = attributes[0];
        var bestD = int.MaxValue;
        foreach (var a in attributes)
        {
            var d = (a.R - r) * (a.R - r) + (a.G - g) * (a.G - g) + (a.B - b) * (a.B - b);
            if (d < bestD) { bestD = d; best = a; }
        }
        return best;
    }

    private static BodyImage? ReadColourMap(ConfigNode config, TextureSource textures)
    {
        var scaled = config.Nodes.FirstOrDefault(n => n.Name == "ScaledVersion");
        if (scaled is null)
            return null;
        var path = scaled.Nodes.FirstOrDefault(n => n.Name == "OnDemand") is { } od ? Value(od, "texture") : null;
        path ??= scaled.Nodes.FirstOrDefault(n => n.Name == "Material") is { } m ? Value(m, "texture") : null;
        var image = path is null ? null : textures.Load(path);
        if (image is null)
            return null;
        var (w, h) = Fit(image.Width, image.Height, ColourMapWidth);
        return w == image.Width ? new BodyImage(image.Width, image.Height, image.Rgba) : new BodyImage(w, h, Resample(image, w, h));
    }

    /// <summary>Default rim exponent and share when the material gives a ramp only [H: the one pack material that states them, 2 of 5 ramps, gives these].</summary>
    public const double DefaultRimPower = 2.06, DefaultRimBlend = 0.3;

    /// <summary>
    /// Plan 1664: the scaled material's rim ramp (<c>ScaledVersion { Material { Gradient { position = r,g,b,a } rimPower rimBlend } }</c>), or null with no
    /// <c>Gradient</c> or no readable key.
    /// </summary>
    public static BodyRim? ReadRim(ConfigNode config)
    {
        var material = config.Nodes.FirstOrDefault(n => n.Name == "ScaledVersion")?.Nodes.FirstOrDefault(n => n.Name == "Material");
        var gradient = material?.Nodes.FirstOrDefault(n => n.Name == "Gradient");
        if (material is null || gradient is null)
            return null;
        var keys = new List<(double, double[])>();
        foreach (var pair in gradient.Pairs)
            if (double.TryParse(pair.Key.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var position)
                && KopernicusBodies.ParseColour(pair.Value) is { } rgb)
                keys.Add((Math.Clamp(position, 0, 1), new[] { rgb[0], rgb[1], rgb[2], ColourAlpha(pair.Value) }));
        if (keys.Count == 0)
            return null;
        keys.Sort((a, b) => a.Item1.CompareTo(b.Item1));
        return new BodyRim(keys, Double(material, "rimPower") ?? DefaultRimPower, Double(material, "rimBlend") ?? DefaultRimBlend);
    }

    /// <summary>The fourth channel of a config colour (<c>r,g,b,a</c> in 0 to 1, or <c>RGBA(r,g,b,a)</c> in 0 to 255), 1 when it gives three.</summary>
    public static double ColourAlpha(string text)
    {
        text = text.Trim();
        var bytes = text.StartsWith("RGBA(", StringComparison.OrdinalIgnoreCase);
        if (bytes)
            text = text[(text.IndexOf('(') + 1)..].TrimEnd(')');
        var parts = text.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (text.StartsWith('#') || parts.Length < 4 || !double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out var a))
            return 1.0;
        return Math.Clamp(bytes ? a / 255.0 : a, 0, 1);
    }

    /// <summary>
    /// Plan 1646: the body has a sea when its config carries an <c>Ocean</c> node, or its template is a stock sea body
    /// (<see cref="TerrainDisplayRule.OceanBodyIds"/>) and the template does not say <c>removeOcean = true</c> [P: the body-config mod's documented
    /// keys; the sea is at the datum, as the stock seas].
    /// </summary>
    public static bool HasOcean(ConfigNode config)
    {
        if (config.Nodes.Any(n => n.Name == "Ocean"))
            return true;
        var template = config.Nodes.FirstOrDefault(n => n.Name == "Template");
        if (template is null || Value(template, "name") is not { } t || !StockBodyConfigGenerator.BodyIdByName.TryGetValue(t, out var templateId))
            return false;
        return TerrainDisplayRule.OceanBodyIds.Contains(templateId) && Bool(template, "removeOcean") != true;
    }

    private static IReadOnlyList<BodyRing> ReadRings(string name, ConfigNode config, double? radius, TextureSource textures, ICollection<string> warnings)
    {
        var rings = new List<BodyRing>();
        var node = config.Nodes.FirstOrDefault(n => n.Name == "Rings");
        if (node is null)
            return rings;
        if (radius is not double r)
        {
            warnings.Add($"[Periapsis] planet pack: body '{name}' has rings but no radius of its own; rings left out");
            return rings;
        }
        foreach (var ring in node.Nodes.Where(n => n.Name == "Ring"))
        {
            var inner = Double(ring, "innerRadius");
            var outer = Double(ring, "outerRadius");
            if (inner is null || outer is null || outer <= inner)
                continue;
            var colour = Value(ring, "color") is { } c ? KopernicusBodies.ParseColour(c) : null;
            BodyImage? strip = null;
            if (Value(ring, "texture") is { } path && textures.Load(path) is { } image)
            {
                // The ring texture is a radial strip (1,024 x 4 in the pack): its middle row, every column [P].
                var row = image.Height / 2;
                var rgba = new byte[image.Width * 4];
                Buffer.BlockCopy(image.Rgba, row * image.Width * 4, rgba, 0, rgba.Length);
                strip = new BodyImage(image.Width, 1, rgba);
            }
            // Plan 1664: the shading keys the config gives (the colour's alpha, unlit, the shadow's penumbra); the body's radius casts the shadow.
            rings.Add(new BodyRing(inner.Value / RingUnitsPerRadius * r, outer.Value / RingUnitsPerRadius * r, Double(ring, "angle") ?? 0,
                colour ?? new[] { 1.0, 1.0, 1.0 }, strip)
            {
                Alpha = Value(ring, "color") is { } ca ? ColourAlpha(ca) : 1.0,
                Unlit = Bool(ring, "unlit") ?? false,
                PenumbraMultiplier = Double(ring, "penumbraMultipler") ?? Double(ring, "penumbraMultiplier") ?? 1.0,
                BodyRadiusMetres = r,
            });
        }
        return rings;
    }

    private static (int W, int H) Fit(int w, int h, int max) => w <= max ? (w, h) : (max, Math.Max(1, (int)((long)h * max / w)));

    private static byte[] Resample(BundleTextures.Decoded image, int w, int h)
    {
        var o = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var s = 4 * ((int)((y + 0.5) * image.Height / h) * image.Width + (int)((x + 0.5) * image.Width / w));
                Buffer.BlockCopy(image.Rgba, s, o, 4 * (y * w + x), 4);
            }
        return o;
    }

    private static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v * 255.0), 0, 255);

    private static string? Value(ConfigNode node, string key) => node.GetValues(key) is { Count: > 0 } v ? v[0].Trim() : null;

    private static double? Double(ConfigNode node, string key) =>
        Value(node, key) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    private static bool? Bool(ConfigNode node, string key) => Value(node, key) is { } s && bool.TryParse(s, out var b) ? b : null;

    /// <summary>Serves a texture path from a GameData file (DDS or PNG is not decoded here: bundles only) or a texture-loader bundle.</summary>
    private sealed class TextureSource
    {
        private readonly List<(string Prefix, string BundlePath)> _bundles = new();
        private readonly Dictionary<string, (BundleFile File, Dictionary<string, BundleObject> Entries)?> _open = new(StringComparer.OrdinalIgnoreCase);

        private readonly string _root;

        public TextureSource(ConfigDatabase database)
        {
            _root = database.Root;
            foreach (var loader in database.TopLevel(TextureLoaderNode))
                foreach (var b in loader.Node.Nodes.Where(n => n.Name == "AssetBundle"))
                    if (Value(b, "prefix") is { } prefix && Value(b, "bundle") is { } bundle)
                        _bundles.Add((prefix.Replace('\\', '/').TrimEnd('/') + "/", Path.Combine(database.Root, bundle.Replace('/', Path.DirectorySeparatorChar))));
        }

        public List<string> Missing { get; } = new();

        /// <summary>
        /// Plan 2332 slice D: a height map that is a loose DDS file under GameData, uncompressed luminance of 8 or 16 bits or 32-bit colour (its red
        /// channel), as 16-bit values in the file's row order, which is the bundle's (row 0 the south: the engine loads the raw rows bottom up, so a
        /// pack's DDS stores the south first) [C: read north first, the realism set's Cape pad sat on -3,967 m, the sea off the west coast at 28.6 S; south
        /// first it is a few metres up]. Null for anything else.
        /// </summary>
        public (int Width, int Height, ushort[] Values)? LoadLooseHeight(string path)
        {
            var file = Path.Combine(_root, path.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar));
            if (!file.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
                return null;
            using var stream = File.OpenRead(file);
            using var reader = new BinaryReader(stream);
            if (stream.Length < 128 || reader.ReadUInt32() != 0x20534444)
                return null;
            stream.Position = 12;
            var height = reader.ReadInt32();
            var width = reader.ReadInt32();
            stream.Position = 80;
            var flags = reader.ReadUInt32();
            stream.Position = 88;
            var bits = reader.ReadInt32();
            var redMask = reader.ReadUInt32();
            const uint fourCc = 0x4, luminance = 0x20000, rgb = 0x40;
            if ((flags & fourCc) != 0 || width <= 0 || height <= 0)
                return null;
            int bytesPer;
            if ((flags & luminance) != 0 && bits is 8 or 16)
                bytesPer = bits / 8;
            else if ((flags & rgb) != 0 && bits == 32)
                bytesPer = 4;
            else
                return null;
            var count = (long)width * height;
            if (stream.Length < 128 + count * bytesPer)
                return null;
            stream.Position = 128;
            var raw = reader.ReadBytes((int)(count * bytesPer));
            var values = new ushort[count];
            var redShift = bytesPer == 4 ? System.Numerics.BitOperations.TrailingZeroCount(redMask == 0 ? 0xFF0000u : redMask) : 0;
            for (var y = 0; y < height; y++)
            {
                var src = (long)y * width;
                var dst = src;
                for (var x = 0; x < width; x++)
                {
                    var i = (src + x) * bytesPer;
                    values[dst + x] = bytesPer switch
                    {
                        2 => (ushort)(raw[i] | raw[i + 1] << 8),
                        1 => (ushort)(raw[i] * 257),
                        _ => (ushort)(((BitConverter.ToUInt32(raw, (int)i) >> redShift) & 0xFF) * 257),
                    };
                }
            }
            return (width, height, values);
        }

        public BundleTextures.Decoded? Load(string path)
        {
            var normal = path.Replace('\\', '/');
            foreach (var (prefix, bundlePath) in _bundles)
            {
                if (!normal.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (Open(bundlePath) is { } open && open.Entries.TryGetValue(normal.ToLowerInvariant(), out var obj))
                    return BundleTextures.Decode(open.File, obj);
            }
            // Plan 2355 slice D: the pack's biome and colour maps are loose uncompressed DDS files under GameData (not in a bundle).
            if (LoadLooseColour(path) is { } loose)
                return loose;
            Missing.Add(path);
            return null;
        }

        /// <summary>
        /// Plan 2355 slice D: a loose uncompressed DDS colour map (no FourCC, 32-bit RGB or RGBA masks, or 8/24-bit luminance/RGB), as RGBA bytes in the
        /// file's row order: the same order <see cref="LoadLooseHeight"/> reads, which is the bundle's (row 0 the south) [C: the realism set's biome
        /// maps are stored that way]. Null for anything else, including a file that is not there.
        /// </summary>
        public BundleTextures.Decoded? LoadLooseColour(string path)
        {
            var file = Path.Combine(_root, path.Replace('\\', '/').Replace('/', Path.DirectorySeparatorChar));
            if (!file.EndsWith(".dds", StringComparison.OrdinalIgnoreCase) || !File.Exists(file))
                return null;
            using var stream = File.OpenRead(file);
            using var reader = new BinaryReader(stream);
            if (stream.Length < 128 || reader.ReadUInt32() != 0x20534444)
                return null;
            stream.Position = 12;
            var height = reader.ReadInt32();
            var width = reader.ReadInt32();
            stream.Position = 80;
            var flags = reader.ReadUInt32();
            stream.Position = 88; // the FourCC at 84 is not used: these files have none
            var bits = reader.ReadInt32();
            var redMask = reader.ReadUInt32();
            var greenMask = reader.ReadUInt32();
            var blueMask = reader.ReadUInt32();
            var alphaMask = reader.ReadUInt32();
            const uint fourCc = 0x4, alphaPixels = 0x1, luminance = 0x20000, rgb = 0x40;
            if ((flags & fourCc) != 0 || width <= 0 || height <= 0)
                return null;
            int bytesPer;
            if (bits == 32 && (flags & rgb) != 0)
                bytesPer = 4;
            else if (bits == 24 && (flags & rgb) != 0)
                bytesPer = 3;
            else if (bits is 8 or 16 && (flags & luminance) != 0)
                bytesPer = bits / 8;
            else
                return null;
            var count = (long)width * height;
            if (stream.Length < 128 + count * bytesPer)
                return null;
            stream.Position = 128;
            var raw = reader.ReadBytes((int)(count * bytesPer));
            var rgba = new byte[count * 4];
            var hasAlpha = (flags & alphaPixels) != 0 && alphaMask != 0;
            for (var i = 0L; i < count; i++)
            {
                var o = i * 4;
                var at = i * bytesPer;
                if (bytesPer == 4)
                {
                    var v = BitConverter.ToUInt32(raw, (int)at);
                    rgba[o] = Channel(v, redMask);
                    rgba[o + 1] = Channel(v, greenMask);
                    rgba[o + 2] = Channel(v, blueMask);
                    rgba[o + 3] = hasAlpha ? Channel(v, alphaMask) : (byte)255;
                }
                else if (bytesPer == 3)
                {
                    rgba[o] = raw[at + 2];
                    rgba[o + 1] = raw[at + 1];
                    rgba[o + 2] = raw[at];
                    rgba[o + 3] = 255;
                }
                else
                {
                    // Luminance: grey, 8 or 16 bits (the high byte).
                    var grey = bytesPer == 1 ? raw[at] : raw[at + 1];
                    rgba[o] = rgba[o + 1] = rgba[o + 2] = grey;
                    rgba[o + 3] = 255;
                }
            }
            return new BundleTextures.Decoded(width, height, RgbaFormat, rgba);
        }

        /// <summary>One colour channel of a packed 32-bit pixel under its mask, scaled to 8 bits; a zero mask gives 0.</summary>
        private static byte Channel(uint pixel, uint mask)
        {
            if (mask == 0)
                return 0;
            var shift = System.Numerics.BitOperations.TrailingZeroCount(mask);
            var max = mask >> shift;
            var value = (pixel & mask) >> shift;
            return max == 255 ? (byte)value : (byte)Math.Clamp(Math.Round(value * 255.0 / max), 0, 255);
        }

        /// <summary>Unity's RGBA32 texture format number, as <see cref="BundleTextures.Decoded.Format"/> records it.</summary>
        private const int RgbaFormat = 4;

        private (BundleFile File, Dictionary<string, BundleObject> Entries)? Open(string bundlePath)
        {
            if (_open.TryGetValue(bundlePath, out var cached))
                return cached;
            (BundleFile, Dictionary<string, BundleObject>)? result = null;
            if (File.Exists(bundlePath))
            {
                var file = BundleFile.Read(bundlePath);
                var entries = new Dictionary<string, BundleObject>(StringComparer.Ordinal);
                if (file.Objects.FirstOrDefault(o => o.TypeName == "AssetBundle")?.Fields.GetValueOrDefault("m_Container") is List<object?> container)
                    foreach (var e in container.OfType<Dictionary<string, object?>>())
                        if (e.GetValueOrDefault("first") is string key && e.GetValueOrDefault("second") is Dictionary<string, object?> info
                            && info.GetValueOrDefault("asset") is Dictionary<string, object?> asset && asset.GetValueOrDefault("m_PathID") is long pid
                            && file.ByPathId.TryGetValue(pid, out var o) && o.TypeName == "Texture2D")
                            entries[key.ToLowerInvariant()] = o;
                result = (file, entries);
            }
            _open[bundlePath] = result;
            return result;
        }
    }
}
