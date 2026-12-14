// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Config;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Curves;
using Periapsis.Sim.Orbit;

namespace Periapsis.Sim.Config;

/// <summary>
/// Result of parsing Periapsis-owned <c>BODY</c> catalogue nodes (not stock body files).
/// </summary>
public sealed class BodyCatalogue
{
    public BodyCatalogue(
        IReadOnlyDictionary<int, BodyRecord> bodies,
        IReadOnlyDictionary<int, AtmosphereSource>? atmospheres = null)
    {
        Bodies = bodies ?? throw new ArgumentNullException(nameof(bodies));
        Atmospheres = atmospheres ?? new Dictionary<int, AtmosphereSource>();
    }

    public IReadOnlyDictionary<int, BodyRecord> Bodies { get; }
    public IReadOnlyDictionary<int, AtmosphereSource> Atmospheres { get; }

    public BodyRecord this[int id] => Bodies[id];

    public IReadOnlyList<BodyRecord> ToList() => Bodies.Values.ToList();
}

/// <summary>
/// Maps Periapsis-owned <c>BODY</c> config nodes → <see cref="BodyRecord"/> (+ optional exponential atmosphere).
/// Schema keys (neutral, not claimed as stock):
/// <c>id</c>, <c>mu</c>, <c>radius</c>, <c>soi</c>, <c>parent</c> (0 or absent = root),
/// optional <c>atmRho0</c>, <c>atmScaleHeight</c>, <c>atmTop</c>.
/// Optional orbital elements for body ephemerides (docs/09 §1.2):
/// <c>sma</c>, <c>ecc</c>, <c>inc</c> (degrees), <c>lpe</c> (degrees), <c>lan</c> (degrees),
/// <c>mna</c> (radians), <c>epoch</c> (seconds).
/// </summary>
public static class BodyCatalogueConfig
{
    public const string NodeName = "BODY";

    public static BodyCatalogue FromTree(ConfigFile file)
    {
        Guard.ThrowIfNull(file);
        var bodies = new Dictionary<int, BodyRecord>();
        var atms = new Dictionary<int, AtmosphereSource>();

        foreach (var node in EnumerateBodyNodes(file.Nodes))
        {
            var (record, atm) = FromNode(node);
            if (!bodies.TryAdd(record.Id, record))
                throw new InvalidOperationException($"Duplicate BODY id {record.Id}.");
            if (atm is AtmosphereSource a)
                atms[record.Id] = a;
        }

        return new BodyCatalogue(bodies, atms);
    }

    public static BodyCatalogue Parse(string configText)
    {
        var result = ConfigParser.Parse(configText);
        if (!result.Success || result.File is null)
            throw new InvalidOperationException(
                "Config parse failed: " + string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        return FromTree(result.File);
    }

    public static (BodyRecord Record, AtmosphereSource? Atmosphere) FromNode(ConfigNode node)
    {
        Guard.ThrowIfNull(node);
        if (!string.Equals(node.Name, NodeName, StringComparison.Ordinal))
            throw new ArgumentException($"Expected node name '{NodeName}', got '{node.Name}'.", nameof(node));

        var id = RequireInt(node, "id");
        string? name = null;
        if (TryGetRaw(node, "name", out var rawName))
            name = rawName;
        var mu = RequireDouble(node, "mu");
        if (mu <= 0)
            throw new InvalidOperationException($"BODY id={id}: mu must be > 0.");

        var soi = RequireDouble(node, "soi");
        if (soi <= 0)
            throw new InvalidOperationException($"BODY id={id}: soi must be > 0.");

        double? radius = null;
        if (TryGetDouble(node, "radius", out var r))
        {
            if (r <= 0)
                throw new InvalidOperationException($"BODY id={id}: radius must be > 0 when set.");
            radius = r;
        }

        int? parentId = null;
        if (TryGetInt(node, "parent", out var parent))
        {
            // parent = 0 or absent → root (no parent)
            if (parent != 0)
                parentId = parent;
        }

        BodyEphemeris? ephemeris = null;
        if (TryGetDouble(node, "sma", out var sma) && sma != 0)
        {
            var ecc = RequireDouble(node, "ecc");
            var inc = RequireDouble(node, "inc");
            var lpe = RequireDouble(node, "lpe");
            var lan = RequireDouble(node, "lan");
            var mna = RequireDouble(node, "mna");
            var epoch = TryGetDouble(node, "epoch", out var ep) ? ep : 0.0;

            if (parentId is null)
                throw new InvalidOperationException(
                    $"BODY id={id}: orbital elements require a parent body.");

            var elements = OrbitalElements.FromSaveDegrees(
                sma, ecc, inc, lpe, lan, mna, epoch, parentId.Value);
            ephemeris = new BodyEphemeris(elements);
        }

        double? rotPeriod = null;
        double? rotPhase = null;
        if (TryGetDouble(node, "rotPeriod", out var rp))
        {
            if (rp <= 0)
                throw new InvalidOperationException($"BODY id={id}: rotPeriod must be > 0.");
            rotPeriod = rp;
        }
        if (TryGetDouble(node, "rotPhase", out var rph))
            rotPhase = rph;

        AtmosphereSource? atmosphereSource = null;
        double? atmosphereTop = null;
        var hasRho = TryGetDouble(node, "atmRho0", out var rho0);
        var hasH = TryGetDouble(node, "atmScaleHeight", out var hScale);
        var hasTop = TryGetDouble(node, "atmTop", out var top);
        var hasPressure = TryGetDouble(node, "atmSeaLevelPressureKPa", out var pressureKPa);
        var hasMolarMass = TryGetDouble(node, "atmMolarMass", out var molarMass);
        var hasAdiabaticIndex = TryGetDouble(node, "atmAdiabaticIndex", out var adiabaticIndex);
        var hasStockKeys = hasPressure || hasMolarMass || hasAdiabaticIndex;

        if (hasStockKeys)
        {
            if (!(hasPressure && hasMolarMass && hasAdiabaticIndex && hasTop))
                throw new InvalidOperationException(
                    $"BODY id={id}: atmSeaLevelPressureKPa, atmMolarMass, atmAdiabaticIndex and atmTop " +
                    "must all be present together for a stock atmosphere.");
            if (hasRho || hasH)
                throw new InvalidOperationException(
                    $"BODY id={id}: cannot mix stock atmosphere keys (atmSeaLevelPressureKPa/atmMolarMass/" +
                    "atmAdiabaticIndex) with the synthetic atmRho0/atmScaleHeight keys.");
            if (radius is not double stockR)
                throw new InvalidOperationException(
                    $"BODY id={id}: stock atmosphere requires radius.");

            var curveNode = node.Nodes.FirstOrDefault(
                n => string.Equals(n.Name, Periapsis.Data.Scene.StockBodyConfigGenerator.AtmTemperatureCurveNode, StringComparison.Ordinal));
            if (curveNode is null)
                throw new InvalidOperationException(
                    $"BODY id={id}: stock atmosphere requires a " +
                    $"'{Periapsis.Data.Scene.StockBodyConfigGenerator.AtmTemperatureCurveNode}' child node with the temperature curve.");

            var temperatureCurve = CurveNode.Parse(curveNode);

            // Optional: absent in catalogues generated before docs/16 §5.5 — those keep the scale-height fallback.
            var pressureNode = node.Nodes.FirstOrDefault(
                n => string.Equals(n.Name, Periapsis.Data.Scene.StockBodyConfigGenerator.AtmPressureCurveNode, StringComparison.Ordinal));
            var pressureCurve = pressureNode is null ? null : CurveNode.Parse(pressureNode);

            var stock = StockAtmosphere.Create(
                name ?? $"BODY{id}", pressureKPa, molarMass, adiabaticIndex, temperatureCurve, top, stockR,
                pressureCurve);
            atmosphereSource = AtmosphereSource.FromStock(stock);
            atmosphereTop = stock.TopAltitude;
        }
        else if (hasRho || hasH || hasTop)
        {
            // Full aero model needs all three. atmTop alone is the space / camera
            // line (stock catalogue has depths from docs/16 but not ρ0 / H yet).
            if (hasRho && hasH && hasTop)
            {
                if (radius is not double R)
                    throw new InvalidOperationException(
                        $"BODY id={id}: atmosphere requires radius for ExponentialAtmosphere.");
                var atm = ExponentialAtmosphere.Create(rho0, hScale, top, R);
                atmosphereSource = AtmosphereSource.FromExponential(atm);
                atmosphereTop = atm.TopAltitude;
            }
            else if (hasTop && !hasRho && !hasH)
            {
                if (top < 0)
                    throw new InvalidOperationException($"BODY id={id}: atmTop must be ≥ 0.");
                atmosphereTop = top;
            }
            else
            {
                throw new InvalidOperationException(
                    $"BODY id={id}: atmosphere requires atmRho0, atmScaleHeight, and atmTop together " +
                    "(or atmTop alone for the space-altitude line).");
            }
        }

        // Visual atmosphere (plan 240, docs/16 §9): present only with an atmTop, and written together by the generator.
        var hasVisualR = TryGetDouble(node, Periapsis.Data.Scene.StockBodyConfigGenerator.AtmWavelengthRKey, out var visualR);
        var hasVisualG = TryGetDouble(node, Periapsis.Data.Scene.StockBodyConfigGenerator.AtmWavelengthGKey, out var visualG);
        var hasVisualB = TryGetDouble(node, Periapsis.Data.Scene.StockBodyConfigGenerator.AtmWavelengthBKey, out var visualB);
        BodyAtmosphereVisual? atmosphereVisual = null;
        if (hasVisualR || hasVisualG || hasVisualB)
        {
            if (!(hasVisualR && hasVisualG && hasVisualB))
                throw new InvalidOperationException(
                    $"BODY id={id}: atmWavelengthR, atmWavelengthG and atmWavelengthB must all be present together.");
            if (atmosphereTop is not double visualTop)
                throw new InvalidOperationException(
                    $"BODY id={id}: atmWavelength keys require an atmosphere outer altitude (atmTop).");
            atmosphereVisual = BodyAtmosphereVisual.Create(visualR, visualG, visualB, visualTop);
            if (hasPressure)
                atmosphereVisual = atmosphereVisual with { DensityScale = BodyAtmosphereVisual.DensityScaleFor(pressureKPa, visualTop) };
        }

        // Plan 602: the install's time-warp altitude limits (key written by StockBodyConfigGenerator.WarpAltitudeLimitsKey).
        double[]? warpLimits = null;
        var limitValues = node.GetValues("warpAltitudeLimits");
        if (limitValues.Count > 0)
        {
            var parts = limitValues[0].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            var parsed = new double[parts.Length];
            var allOk = parts.Length > 0;
            for (int i = 0; i < parts.Length && allOk; i++)
                allOk = double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out parsed[i]);
            if (!allOk)
                throw new InvalidOperationException($"BODY id={id}: warpAltitudeLimits must be space-separated numbers.");
            warpLimits = parsed;
        }

        // Plan 1641: a body with no colour map of its own (a planet pack's) is drawn in this colour (r g b, 0 to 1).
        double[]? mapColour = null;
        if (node.GetValues("mapColour") is { Count: > 0 } colourValues)
        {
            var parts = colourValues[0].Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            var rgb = new double[3];
            if (parts.Length == 3 && parts.Select((p, i) => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out rgb[i])).All(ok => ok))
                mapColour = rgb;
            else
                throw new InvalidOperationException($"BODY id={id}: mapColour must be three numbers.");
        }

        // Plan 2332 (slice H): the space centre's geodetic place (keys written by the planet pack's SpaceCenter node, see StockBodyConfigGenerator.SpaceCentreLatitudeKey).
        (double, double)? spaceCentre = null;
        if (TryGetDouble(node, Periapsis.Data.Scene.StockBodyConfigGenerator.SpaceCentreLatitudeKey, out var spaceLat)
            && TryGetDouble(node, Periapsis.Data.Scene.StockBodyConfigGenerator.SpaceCentreLongitudeKey, out var spaceLon))
            spaceCentre = (spaceLat, spaceLon);
        // Plan 2341: the space centre's ground height and decal radius (same source).
        double? spaceGround = TryGetDouble(node, Periapsis.Data.Scene.StockBodyConfigGenerator.SpaceCentreGroundKey, out var g) ? g : null;
        double? spaceRadius = TryGetDouble(node, Periapsis.Data.Scene.StockBodyConfigGenerator.SpaceCentreSiteRadiusKey, out var sr) && sr > 0 ? sr : null;
        // Plan 2332 (slice O): the surface objects the planet pack's template removes (comma-separated tokens, see StockBodyConfigGenerator.RemovedSurfaceObjectsKey).
        IReadOnlyList<string>? removedObjects = null;
        if (TryGetRaw(node, Periapsis.Data.Scene.StockBodyConfigGenerator.RemovedSurfaceObjectsKey, out var removedRaw))
        {
            var removedTokens = removedRaw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (removedTokens.Length > 0)
                removedObjects = removedTokens;
        }

        var record = new BodyRecord(id, mu, soi, parentId, radius, ephemeris, rotPeriod, rotPhase)
        {
            Name = name,
            DisplayName = TryGetRaw(node, "displayName", out var displayName) ? displayName : null,
            MapColour = mapColour,
            WarpAltitudeLimits = warpLimits,
            SpaceCentre = spaceCentre,
            SpaceCentreGroundMetres = spaceCentre is null ? null : spaceGround,
            SpaceCentreSiteRadiusMetres = spaceCentre is null ? null : spaceRadius,
            RemovedSurfaceObjects = removedObjects,
            AtmosphereTopAltitude = atmosphereTop,
            AtmosphereVisual = atmosphereVisual,
        };

        return (record, atmosphereSource);
    }

    private static IEnumerable<ConfigNode> EnumerateBodyNodes(IEnumerable<ConfigNode> nodes)
    {
        foreach (var n in nodes)
        {
            if (string.Equals(n.Name, NodeName, StringComparison.Ordinal))
                yield return n;
            foreach (var child in EnumerateBodyNodes(n.Nodes))
                yield return child;
        }
    }

    private static string RequireRaw(ConfigNode node, string key)
    {
        var values = node.GetValues(key);
        if (values.Count == 0)
            throw new InvalidOperationException($"{NodeName} missing required key '{key}'.");
        return values[0];
    }

    private static double RequireDouble(ConfigNode node, string key)
    {
        var raw = RequireRaw(node, key);
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
            throw new InvalidOperationException($"{NodeName} key '{key}' is not a number: '{raw}'.");
        return v;
    }

    private static int RequireInt(ConfigNode node, string key)
    {
        var raw = RequireRaw(node, key);
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v))
        {
            if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                && System.Math.Abs(d - System.Math.Round(d)) < 1e-9)
                return (int)System.Math.Round(d);
            throw new InvalidOperationException($"{NodeName} key '{key}' is not an integer: '{raw}'.");
        }

        return v;
    }

    private static bool TryGetDouble(ConfigNode node, string key, out double value)
    {
        value = 0;
        var values = node.GetValues(key);
        if (values.Count == 0)
            return false;
        if (!double.TryParse(values[0], NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            throw new InvalidOperationException($"{NodeName} key '{key}' is not a number: '{values[0]}'.");
        return true;
    }

    private static bool TryGetRaw(ConfigNode node, string key, out string value)
    {
        value = "";
        var values = node.GetValues(key);
        if (values.Count == 0)
            return false;
        value = values[0];
        return true;
    }

    private static bool TryGetInt(ConfigNode node, string key, out int value)
    {
        value = 0;
        var values = node.GetValues(key);
        if (values.Count == 0)
            return false;
        if (int.TryParse(values[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            return true;
        if (double.TryParse(values[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
            && System.Math.Abs(d - System.Math.Round(d)) < 1e-9)
        {
            value = (int)System.Math.Round(d);
            return true;
        }

        throw new InvalidOperationException($"{NodeName} key '{key}' is not an integer: '{values[0]}'.");
    }
}
