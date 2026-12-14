// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Data.Scene;

namespace Periapsis.ModHost.Native.Bodies;

/// <summary>
/// Plan 1641: a planet pack's bodies, read natively from the system config the body-config mod reads (its top-level <c>Kopernicus</c> node after the
/// patch statements of every pack have been applied: the base system file lists the stock bodies, a pack adds <c>Body</c> nodes and edits others).
/// The mod's own DLL is not run (plan 1641 chose this over running it: it builds bodies by driving the original's terrain and body classes, 1,665 of
/// whose member references the stand-ins lack).
///
/// Each <c>Body</c> starts from its <c>Template</c>'s stock <c>BODY</c> node (a stock body keeps its own) and takes, where the config gives them:
/// <c>Properties</c> (radius, surface gravity / gravitational parameter / mass, rotation, tidal lock, sphere of influence, warp limits), <c>Orbit</c>
/// (parent and the six elements with their epoch) and <c>Atmosphere</c> (top, sea-level pressure, pressure and temperature curves, molar mass,
/// adiabatic index). The orbit colour is the map colour. A body new to the system gets the next free id. Science values are read (plan 1643,
/// <see cref="ApplyScience"/>); terrain maps, scaled-space textures, rings and biomes are not (plan 1643, "Not done").
/// </summary>
public sealed class KopernicusBodies : IBodySystemSource
{
    /// <summary>The system node's name (a data literal the loader must match).</summary>
    public const string SystemNodeName = "Kopernicus";

    /// <summary>The stock home body's internal name (a data literal: the stock data refers to it). The realism set renames it Earth for the player (<c>displayName</c>).</summary>
    public const string HomeBodyName = "Kerbin";

    private const double StandardGravity = 9.80665;
    private const double GravitationalConstant = 6.67408e-11;

    /// <inheritdoc />
    public string? Extend(string bodyConfigText, ConfigDatabase database, ICollection<string> infos, ICollection<string> warnings)
    {
        var system = database.TopLevel(SystemNodeName).Select(n => n.Node).FirstOrDefault();
        if (system is null)
            return null;
        var parsed = ConfigParser.Parse(bodyConfigText);
        if (!parsed.Success || parsed.File is null)
            throw new InvalidOperationException("the stock body text did not parse");
        var result = Apply(parsed.File, system, infos, warnings);
        ApplyDisplayNames(result, system, Periapsis.Data.Localization.LocalizationDictionary.FromDatabase(database),
            Periapsis.Data.Localization.LocalizationDictionary.ActiveLanguage);
        return ConfigWriter.WriteToString(result);
    }

    /// <inheritdoc />
    public IReadOnlyList<BodySurface>? ExtendSurfaces(ConfigDatabase database, ICollection<string> infos, ICollection<string> warnings)
    {
        var system = database.TopLevel(SystemNodeName).Select(n => n.Node).FirstOrDefault();
        return system is null ? null : KopernicusSurfaces.Read(system, database, infos, warnings);
    }

    /// <inheritdoc />
    public IReadOnlyList<SpaceObjectSpawnGroup>? SpaceObjectGroups(ConfigDatabase database, ICollection<string> warnings)
    {
        var system = database.TopLevel(SystemNodeName).Select(n => n.Node).FirstOrDefault();
        return system is null ? null : KopernicusAsteroids.Read(system, warnings);
    }

    /// <summary>
    /// Plan 1645: each body's <c>Properties { displayName }</c> as the body catalogue's <c>displayName</c> key: a localisation key is looked up in
    /// <paramref name="language"/> (else the source language), and the grammar suffix the pack's names carry (<c>^N</c>) is dropped.
    /// </summary>
    public static void ApplyDisplayNames(ConfigFile bodies, ConfigNode system, Periapsis.Data.Localization.LocalizationDictionary? localization, string language)
    {
        var byName = bodies.Nodes.Where(n => n.Name == "BODY").Where(n => Value(n, "name") is not null).GroupBy(n => Value(n, "name")!)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var config in system.Nodes.Where(n => n.Name == "Body"))
        {
            if (Value(config, "name") is not { } name || !byName.TryGetValue(name, out var node))
                continue;
            if (config.Nodes.FirstOrDefault(n => n.Name == "Properties") is not { } props || Value(props, "displayName") is not { } display)
                continue;
            if (display.StartsWith('#'))
                display = localization?.Lookup(language, display) ?? localization?.Lookup("en-us", display) ?? name;
            var caret = display.IndexOf('^');
            if (caret >= 0)
                display = display[..caret];
            display = display.Trim();
            if (display.Length > 0)
                Set(node, "displayName", display);
        }
    }

    /// <inheritdoc />
    public IReadOnlyDictionary<string, Periapsis.Data.Science.BodyScienceValues>? ExtendScience(
        IReadOnlyDictionary<string, Periapsis.Data.Science.BodyScienceValues> stock, ConfigDatabase database, ICollection<string> warnings)
    {
        var system = database.TopLevel(SystemNodeName).Select(n => n.Node).FirstOrDefault();
        return system is null ? null : ApplyScience(stock, system, warnings);
    }

    /// <summary>
    /// Plan 1643: each <c>Body</c>'s <c>Properties { ScienceValues { ... } }</c> over the block it starts from (its own stock block, else its
    /// <c>Template</c>'s). A key the block leaves out keeps the start's value [P: the body-config mod's documented behaviour, not checked against its code];
    /// a new body with no template block and no full block of its own is left out (it then has no multipliers, as before).
    /// </summary>
    public static IReadOnlyDictionary<string, Periapsis.Data.Science.BodyScienceValues> ApplyScience(
        IReadOnlyDictionary<string, Periapsis.Data.Science.BodyScienceValues> stock, ConfigNode system, ICollection<string> warnings)
    {
        var result = new Dictionary<string, Periapsis.Data.Science.BodyScienceValues>(stock, StringComparer.Ordinal);
        foreach (var config in system.Nodes.Where(n => n.Name == "Body"))
        {
            if (Value(config, "name") is not { } name)
                continue;
            var templateName = config.Nodes.FirstOrDefault(n => n.Name == "Template") is { } t ? Value(t, "name") : null;
            var start = stock.TryGetValue(name, out var own) ? own
                : templateName is not null && stock.TryGetValue(templateName, out var tv) ? tv : null;
            var block = config.Nodes.FirstOrDefault(n => n.Name == "Properties")?.Nodes.FirstOrDefault(n => n.Name == "ScienceValues");
            if (block is null)
            {
                if (start is not null)
                    result[name] = start with { BodyName = name };
                continue;
            }
            double? Get(string key, double? fallback) => Double(block, key) ?? fallback;
            var landed = Get("landedDataValue", start?.Landed);
            var splashed = Get("splashedDataValue", start?.Splashed);
            var flyLow = Get("flyingLowDataValue", start?.FlyingLow);
            var flyHigh = Get("flyingHighDataValue", start?.FlyingHigh);
            var spaceLow = Get("inSpaceLowDataValue", start?.InSpaceLow);
            var spaceHigh = Get("inSpaceHighDataValue", start?.InSpaceHigh);
            var recovery = Get("recoveryValue", start?.Recovery);
            var flyThreshold = Get("flyingAltitudeThreshold", start?.FlyingAltitudeThreshold);
            var spaceThreshold = Get("spaceAltitudeThreshold", start?.SpaceAltitudeThreshold);
            if (landed is null || splashed is null || flyLow is null || flyHigh is null || spaceLow is null || spaceHigh is null
                || recovery is null || flyThreshold is null || spaceThreshold is null)
            {
                warnings.Add($"[Periapsis] planet pack: body '{name}' has a partial ScienceValues block and no block to start from; left out");
                continue;
            }
            result[name] = new Periapsis.Data.Science.BodyScienceValues(name, landed.Value, splashed.Value, flyLow.Value, flyHigh.Value,
                spaceLow.Value, spaceHigh.Value, recovery.Value, flyThreshold.Value, spaceThreshold.Value);
        }
        return result;
    }

    /// <summary>The stock <c>BODY</c> file with the system node applied (a new file; the input is not changed).</summary>
    public static ConfigFile Apply(ConfigFile stock, ConfigNode system, ICollection<string> infos, ICollection<string> warnings)
    {
        var stockByName = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);
        foreach (var node in stock.Nodes.Where(n => n.Name == "BODY"))
            if (Value(node, "name") is { } name)
                stockByName[name] = node;

        var configs = system.Nodes.Where(n => n.Name == "Body").ToList();
        // identifier (e.g. "Squad/Sun") to name, for the references that use it.
        var nameByIdentifier = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var body in configs)
            if (Value(body, "name") is { } n && Value(body, "identifier") is { } ident)
                nameByIdentifier[ident] = n;

        var bodies = new List<BodyBuild>();
        var nextId = stockByName.Values.Select(n => Int(n, "id")).DefaultIfEmpty(0).Max() + 1;
        var added = new List<string>();
        foreach (var config in configs)
        {
            var name = Value(config, "name");
            if (string.IsNullOrWhiteSpace(name))
            {
                warnings.Add("[Periapsis] planet pack: a Body without a name is skipped");
                continue;
            }
            var templateName = config.Nodes.FirstOrDefault(n => n.Name == "Template") is { } t ? Value(t, "name") : null;
            ConfigNode? baseNode = null;
            if (stockByName.TryGetValue(name, out var own))
                baseNode = own;
            var template = templateName is not null && stockByName.TryGetValue(templateName, out var tn) ? tn : null;
            if (baseNode is null && template is null)
            {
                warnings.Add($"[Periapsis] planet pack: body '{name}' has no stock body or template '{templateName}' to start from, skipped");
                continue;
            }

            ConfigNode node;
            int id;
            var isNew = baseNode is null;
            if (isNew)
            {
                node = Clone(template!);
                id = nextId++;
                Set(node, "id", id.ToString(CultureInfo.InvariantCulture));
                Set(node, "name", name);
                added.Add(name);
            }
            else
            {
                // A stock body built on another body's template (not itself) takes that template's physical data, keeping its own id and name.
                node = template is not null && !ReferenceEquals(template, baseNode) ? Clone(template) : Clone(baseNode!);
                id = Int(baseNode!, "id");
                Set(node, "id", id.ToString(CultureInfo.InvariantCulture));
                Set(node, "name", name);
            }
            if (config.Nodes.FirstOrDefault(n => n.Name == "Template") is { } tpl && Bool(tpl, "removeAtmosphere") == true)
                RemoveAtmosphere(node);
            bodies.Add(new BodyBuild(name, id, node, config, isNew));
        }

        var byName = bodies.ToDictionary(b => b.Name, StringComparer.Ordinal);
        // Properties first (mu and radius), so a moon's sphere of influence can read its parent's mu.
        foreach (var b in bodies)
            ApplyProperties(b, warnings);
        foreach (var b in bodies)
            ApplyOrbit(b, byName, nameByIdentifier, warnings);
        foreach (var b in bodies)
            ApplyAtmosphere(b, warnings);
        foreach (var b in bodies)
            ApplySpaceCentre(b, warnings);
        foreach (var b in bodies)
            ApplyRemovedSurfaceObjects(b);
        foreach (var b in bodies)
            ApplyDerived(b, byName);

        var output = new ConfigFile();
        foreach (var element in stock.Elements)
            if (element is not ConfigNode { Name: "BODY" })
                output.Add(element);
        var written = new HashSet<string>(StringComparer.Ordinal);
        foreach (var b in bodies.OrderBy(b => b.Id))
        {
            output.Add(b.Node);
            written.Add(b.Name);
        }
        // A stock body the system leaves out is dropped, as the body-config mod drops it: the realism set deletes its stock bodies on purpose (plan 2332
        // slice C; keeping them left 15 stock bodies beside the 33 real ones). The stock home body is the one exception, kept only when the system does not
        // write it, so a patch the engine got wrong cannot take the home body away [H].
        var dropped = new List<string>();
        foreach (var (name, node) in stockByName)
            if (!written.Contains(name))
            {
                if (name == HomeBodyName)
                {
                    output.Add(Clone(node));
                    warnings.Add($"[Periapsis] planet pack: stock home body '{name}' is not in the system node; kept");
                }
                else
                    dropped.Add(name);
            }
        if (dropped.Count > 0)
            infos.Add($"[Periapsis] planet pack: {dropped.Count} stock bodies the system leaves out are dropped ({string.Join(", ", dropped)})");
        infos.Add($"[Periapsis] planet pack: {bodies.Count} bodies from the system node, {added.Count} new ({string.Join(", ", added)})");
        return output;
    }

    private sealed record BodyBuild(string Name, int Id, ConfigNode Node, ConfigNode Config, bool IsNew)
    {
        public bool MuChanged { get; set; }
        public bool OrbitChanged { get; set; }
        public bool? TidallyLocked { get; set; }
        public bool SoiGiven { get; set; }
    }

    private static void ApplyProperties(BodyBuild b, ICollection<string> warnings)
    {
        var p = b.Config.Nodes.FirstOrDefault(n => n.Name == "Properties");
        if (p is null)
            return;
        var node = b.Node;
        var templateRadius = Double(node, "radius");
        var radius = Double(p, "radius") ?? templateRadius;
        if (Double(p, "radius") is double r)
            Set(node, "radius", F(r));
        // Gravity: the config's gravitational parameter, else its mass, else its surface gravity (in g); a changed radius alone keeps the template's
        // surface gravity (the body-config mod's rule [P]).
        double? mu = null;
        if (Double(p, "gravParameter") is double gp)
            mu = gp;
        else if (Double(p, "mass") is double mass)
            mu = mass * GravitationalConstant;
        else if (Double(p, "geeASL") is double gee && radius is double rr)
            mu = gee * StandardGravity * rr * rr;
        else if (Double(p, "radius") is double newRadius && Double(node, "mu") is double oldMu && templateRadius is double tr && tr > 0)
        {
            // The template's surface gravity, kept: mu scales with radius squared.
            mu = oldMu * newRadius * newRadius / (tr * tr);
        }
        if (mu is double m)
        {
            Set(node, "mu", F(m));
            b.MuChanged = true;
        }
        if (Double(p, "rotationPeriod") is double rot && rot > 0)
            Set(node, "rotPeriod", F(rot));
        if (Bool(p, "tidallyLocked") is bool locked)
            b.TidallyLocked = locked;
        if (Double(p, "sphereOfInfluence") is double soi && soi > 0)
        {
            Set(node, "soi", F(soi));
            b.SoiGiven = true;
        }
        if (Value(p, "timewarpAltitudeLimits") is { } limits)
        {
            var values = limits.Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (values.Length == 8 && values.All(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _)))
                Set(node, StockBodyConfigGenerator.WarpAltitudeLimitsKey, string.Join(" ", values));
            else
                warnings.Add($"[Periapsis] planet pack: body '{b.Name}' timewarpAltitudeLimits is not eight numbers, ignored");
        }
    }

    private static void ApplyOrbit(BodyBuild b, IReadOnlyDictionary<string, BodyBuild> byName, IReadOnlyDictionary<string, string> nameByIdentifier, ICollection<string> warnings)
    {
        var o = b.Config.Nodes.FirstOrDefault(n => n.Name == "Orbit");
        var node = b.Node;
        if (o is not null)
        {
            if (Value(o, "color") is { } colour && ParseColour(colour) is { } rgb)
                Set(node, "mapColour", $"{F(rgb[0])} {F(rgb[1])} {F(rgb[2])}");
            if (Value(o, "referenceBody") is { } reference)
            {
                var parentName = nameByIdentifier.TryGetValue(reference, out var resolved) ? resolved : reference;
                if (byName.TryGetValue(parentName, out var parent))
                {
                    if (Value(node, "parent") != parent.Id.ToString(CultureInfo.InvariantCulture))
                        b.OrbitChanged = true;
                    Set(node, "parent", parent.Id.ToString(CultureInfo.InvariantCulture));
                }
                else
                    warnings.Add($"[Periapsis] planet pack: body '{b.Name}' orbits unknown body '{reference}'; its template's parent is kept");
            }
            void Element(string key, string ours, Func<double, double>? convert = null)
            {
                if (Double(o, key) is double v)
                {
                    Set(node, ours, F(convert is null ? v : convert(v)));
                    b.OrbitChanged = true;
                }
            }
            Element("semiMajorAxis", "sma");
            Element("eccentricity", "ecc");
            Element("inclination", "inc");
            Element("longitudeOfAscendingNode", "lan");
            Element("argumentOfPeriapsis", "lpe");
            Element("meanAnomalyAtEpoch", "mna");
            Element("meanAnomalyAtEpochD", "mna", d => d * Math.PI / 180.0);
            Element("epoch", "epoch");
        }
        if (b.IsNew && Double(node, "sma") is null && Int(node, "parent") != 0)
            warnings.Add($"[Periapsis] planet pack: new body '{b.Name}' has no orbit");
    }

    private static void ApplyAtmosphere(BodyBuild b, ICollection<string> warnings)
    {
        var a = b.Config.Nodes.FirstOrDefault(n => n.Name == "Atmosphere");
        if (a is null)
            return;
        var node = b.Node;
        if (Bool(a, "enabled") == false)
        {
            RemoveAtmosphere(node);
            return;
        }
        var top = Double(a, "altitude") ?? Double(a, "maxAltitude") ?? Double(node, "atmTop");
        var pressure = Double(a, "staticPressureASL") ?? Double(node, "atmSeaLevelPressureKPa");
        if (top is null || pressure is null)
        {
            if (Bool(a, "enabled") == true)
                warnings.Add($"[Periapsis] planet pack: body '{b.Name}' atmosphere has no altitude or sea-level pressure, left as its template's");
            return;
        }
        // The curves: the config's when it gives them (scaled back from normalised form), else the template's, else a straight fall to the top [H].
        var pressureNormalised = Bool(a, "pressureCurveIsNormalized") == true;
        var temperatureNormalised = Bool(a, "temperatureCurveIsNormalized") == true;
        var seaTemperature = Double(a, "temperatureSeaLevel");
        if (a.Nodes.FirstOrDefault(n => n.Name == "pressureCurve") is { } pc)
            SetCurve(node, StockBodyConfigGenerator.AtmPressureCurveNode, pc, pressureNormalised ? pressure.Value : 1.0, pressureNormalised ? top.Value : 1.0);
        if (a.Nodes.FirstOrDefault(n => n.Name == "temperatureCurve") is { } tc)
        {
            if (temperatureNormalised && seaTemperature is null)
                warnings.Add($"[Periapsis] planet pack: body '{b.Name}' temperature curve is normalised with no sea-level temperature; read as kelvin [H]");
            SetCurve(node, StockBodyConfigGenerator.AtmTemperatureCurveNode, tc, temperatureNormalised ? seaTemperature ?? 1.0 : 1.0, temperatureNormalised ? top.Value : 1.0);
        }
        if (node.Nodes.All(n => n.Name != StockBodyConfigGenerator.AtmTemperatureCurveNode))
        {
            var t0 = seaTemperature ?? 288.15;
            node.Add(CurveOf(StockBodyConfigGenerator.AtmTemperatureCurveNode, new[] { (0.0, t0), (top.Value, t0) }));
        }
        Set(node, "atmTop", F(top.Value));
        Set(node, "atmSeaLevelPressureKPa", F(pressure.Value));
        Set(node, "atmMolarMass", F(Double(a, "atmosphereMolarMass") ?? Double(node, "atmMolarMass") ?? 0.0289644));
        Set(node, "atmAdiabaticIndex", F(Double(a, "adiabaticIndex") ?? Double(node, "atmAdiabaticIndex") ?? 1.4));
        // Plan 1661: the sky colour. The config's `lightColor` is the scattering shell's wavelength colour (the body-config mod's documented meaning
        // of the key [P: not checked against its code]); its R, G, B go to the wavelength keys (the alpha is not read). Without it the template's
        // stays, and a body whose template had no air gets none (no shell drawn) [P].
        if (Value(a, "lightColor") is { } light && ParseColour(light) is { } wave && wave.All(v => v > 0))
        {
            Set(node, StockBodyConfigGenerator.AtmWavelengthRKey, F(wave[0]));
            Set(node, StockBodyConfigGenerator.AtmWavelengthGKey, F(wave[1]));
            Set(node, StockBodyConfigGenerator.AtmWavelengthBKey, F(wave[2]));
        }
    }

    /// <summary>
    /// Plan 2332 (slice H): the body's <c>SpaceCenter</c> node (Kopernicus's space centre place: <c>latitude</c>, <c>longitude</c>, degrees) becomes the
    /// catalogue's space centre, where the sim puts the pad. Plan 2341: its <c>repositionRadiusOffset</c> and decal <c>radius</c> become the levelled site's
    /// height and extent. The reorientation and the decal's own height map are not read.
    /// </summary>
    private static void ApplySpaceCentre(BodyBuild b, ICollection<string> warnings)
    {
        var s = b.Config.Nodes.FirstOrDefault(n => n.Name == "SpaceCenter");
        if (s is null)
            return;
        if (Double(s, "latitude") is double lat && Double(s, "longitude") is double lon && lat >= -90 && lat <= 90)
        {
            Set(b.Node, StockBodyConfigGenerator.SpaceCentreLatitudeKey, F(lat));
            Set(b.Node, StockBodyConfigGenerator.SpaceCentreLongitudeKey, F(lon));
            // Plan 2341: the site's ground height (the PQSCity's height above the sphere) and the decal's radius. The decal's own height map is a
            // built-in texture we do not read; the site is levelled at the city's height instead [H: the original's decal flattens to about it].
            if (Double(s, "repositionRadiusOffset") is double ground)
                Set(b.Node, StockBodyConfigGenerator.SpaceCentreGroundKey, F(ground));
            if (Double(s, "radius") is double decalRadius && decalRadius > 0)
                Set(b.Node, StockBodyConfigGenerator.SpaceCentreSiteRadiusKey, F(decalRadius));
        }
        else
            warnings.Add($"[Periapsis] planet pack: body '{b.Name}' SpaceCenter has no latitude and longitude in range, the stock pad is kept");
    }

    /// <summary>
    /// Plan 2332 (slice O): the surface objects the body's <c>Template</c> removes. Its <c>removePQSMods</c> tokens that are <c>PQSCity</c> or
    /// <c>PQSCity2</c> (with or without a <c>[Name]</c>) are kept, comma-joined, under <see cref="StockBodyConfigGenerator.RemovedSurfaceObjectsKey"/>;
    /// <c>removeAllPQSMods = true</c> writes <c>*</c>. Other tokens are terrain modifiers, read elsewhere. Nothing is written when none apply.
    /// </summary>
    private static void ApplyRemovedSurfaceObjects(BodyBuild b)
    {
        if (b.Config.Nodes.FirstOrDefault(n => n.Name == "Template") is not { } template)
            return;
        if (Bool(template, "removeAllPQSMods") == true)
        {
            Set(b.Node, StockBodyConfigGenerator.RemovedSurfaceObjectsKey, "*");
            return;
        }
        if (Value(template, "removePQSMods") is not { } list)
            return;
        var tokens = list.Split(',')
            .Select(t => t.Trim())
            .Where(t => t is "PQSCity" or "PQSCity2" || t.StartsWith("PQSCity[", StringComparison.Ordinal) || t.StartsWith("PQSCity2[", StringComparison.Ordinal))
            .ToList();
        if (tokens.Count > 0)
            Set(b.Node, StockBodyConfigGenerator.RemovedSurfaceObjectsKey, string.Join(",", tokens));
    }

    private static void ApplyDerived(BodyBuild b, IReadOnlyDictionary<string, BodyBuild> byName)
    {
        var node = b.Node;
        var parentId = Int(node, "parent");
        var parent = byName.Values.FirstOrDefault(x => x.Id == parentId);
        if (parent is null || Double(node, "sma") is not double sma || Double(node, "mu") is not double mu || Double(parent.Node, "mu") is not double parentMu)
            return;
        // The sphere of influence, when the config gives none and the orbit or mass changed: a (m / M)^0.4 (the rule the stock values follow, docs/15).
        if (!b.SoiGiven && (b.IsNew || b.MuChanged || b.OrbitChanged || parent.MuChanged))
            Set(node, "soi", F(sma * Math.Pow(mu / parentMu, 0.4)));
        if (b.TidallyLocked == true)
            Set(node, "rotPeriod", F(2.0 * Math.PI * Math.Sqrt(sma * sma * sma / parentMu)));
    }

    private static void RemoveAtmosphere(ConfigNode node)
    {
        node.Children.RemoveAll(e => e is ConfigPair p && (p.Key.StartsWith("atm", StringComparison.Ordinal) || p.Key == "atmTop"));
        node.Children.RemoveAll(e => e is ConfigNode n && (n.Name == StockBodyConfigGenerator.AtmTemperatureCurveNode || n.Name == StockBodyConfigGenerator.AtmPressureCurveNode));
    }

    private static void SetCurve(ConfigNode node, string name, ConfigNode source, double valueScale, double timeScale)
    {
        var keys = new List<string>();
        foreach (var raw in source.GetValues("key"))
        {
            var parts = raw.Split(new[] { ' ', ',', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
                continue;
            var nums = parts.Select(s => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
            var time = nums[0] * timeScale;
            var value = nums[1] * valueScale;
            var tin = nums.Length > 2 ? nums[2] * valueScale / timeScale : 0.0;
            var tout = nums.Length > 3 ? nums[3] * valueScale / timeScale : tin;
            keys.Add($"{F(time)} {F(value)} {F(tin)} {F(tout)}");
        }
        if (keys.Count == 0)
            return;
        node.Children.RemoveAll(e => e is ConfigNode n && n.Name == name);
        node.Add(new ConfigNode(name, keys.Select(k => (ConfigElement)new ConfigPair("key", k))));
    }

    private static ConfigNode CurveOf(string name, IEnumerable<(double Time, double Value)> keys) =>
        new(name, keys.Select(k => (ConfigElement)new ConfigPair("key", $"{F(k.Time)} {F(k.Value)} 0 0")));

    /// <summary>A colour as the config writes it: <c>r,g,b[,a]</c> in 0..1 (or 0..255 when any channel is above 1), or <c>#rrggbb</c>.</summary>
    public static double[]? ParseColour(string text)
    {
        text = text.Trim();
        if (text.StartsWith('#') && text.Length >= 7
            && int.TryParse(text.AsSpan(1, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex))
            return new[] { ((hex >> 16) & 255) / 255.0, ((hex >> 8) & 255) / 255.0, (hex & 255) / 255.0 };
        // RGBA(130, 123, 83, 255) and RGB(...): the channels in 0..255.
        var function = text.StartsWith("RGBA(", StringComparison.OrdinalIgnoreCase) || text.StartsWith("RGB(", StringComparison.OrdinalIgnoreCase);
        if (function)
            text = text[(text.IndexOf('(') + 1)..].TrimEnd(')');
        var parts = text.Split(new[] { ',', ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
            return null;
        var values = new double[3];
        for (var i = 0; i < 3; i++)
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
                return null;
        if (function || values.Any(v => v > 1.0))
            for (var i = 0; i < 3; i++)
                values[i] /= 255.0;
        return values;
    }

    private static ConfigNode Clone(ConfigNode node)
    {
        var copy = new ConfigNode(node.Name);
        foreach (var child in node.Children)
            copy.Add(child is ConfigNode n ? Clone(n) : new ConfigPair(((ConfigPair)child).Key, ((ConfigPair)child).Value));
        return copy;
    }

    private static void Set(ConfigNode node, string key, string value)
    {
        var index = node.Children.FindIndex(e => e is ConfigPair p && p.Key == key);
        node.Children.RemoveAll(e => e is ConfigPair p && p.Key == key);
        var pair = new ConfigPair(key, value);
        if (index >= 0 && index <= node.Children.Count)
            node.Children.Insert(index, pair);
        else
            node.Add(pair);
    }

    private static string? Value(ConfigNode node, string key) => node.GetValues(key) is { Count: > 0 } v ? v[0].Trim() : null;

    private static double? Double(ConfigNode node, string key) =>
        Value(node, key) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    private static int Int(ConfigNode node, string key) =>
        Value(node, key) is { } s && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;

    private static bool? Bool(ConfigNode node, string key) =>
        Value(node, key) is { } s && bool.TryParse(s, out var b) ? b : null;

    private static string F(double value) => value.ToString("G17", CultureInfo.InvariantCulture);
}
