// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.Text;

namespace Periapsis.Data.Scene;

/// <summary>
/// Generates Periapsis BODY config text from a <see cref="BodyCatalogue"/> extracted from the
/// reference install (docs/15). Output is compatible with <c>BodyCatalogueConfig.Parse()</c>
/// in the sim layer.
///
/// Body name → integer ID mapping is fixed (docs/06 terminology → stable sim IDs).
/// </summary>
public static class StockBodyConfigGenerator
{
    /// <summary>
    /// Child node name carrying the decoded atmosphere temperature curve (docs/16 §3), one <c>key</c> line
    /// per keyframe in the 4-field <c>time value inTangent outTangent</c> form <c>CurveNode</c> parses.
    /// Shared with <c>sim/Config/BodyCatalogueConfig.cs</c>, which must recognise the same name.
    /// </summary>
    public const string AtmTemperatureCurveNode = "ATM_TEMPERATURE_CURVE";

    /// <summary>
    /// Child node holding the stored pressure-against-altitude curve (kilopascals against metres, docs/16 §5.5).
    /// Optional: a catalogue generated before it existed has none and keeps the scale-height fallback.
    /// </summary>
    public const string AtmPressureCurveNode = "ATM_PRESSURE_CURVE";

    /// <summary>
    /// Config keys carrying the shell's decoded wavelength triple, micrometres (docs/16 §9.3, plan 240). Written only
    /// for a body with an atmosphere shell in the install. Keys are data literals the loader must byte-match.
    /// Shared with <c>sim/Config/BodyCatalogueConfig.cs</c>.
    /// </summary>
    public const string AtmWavelengthRKey = "atmWavelengthR";
    public const string AtmWavelengthGKey = "atmWavelengthG";
    public const string AtmWavelengthBKey = "atmWavelengthB";

    /// <summary>
    /// Fixed body name → ID mapping. The star is always 1 (root), then inner→outer
    /// planets, then moons by parent. Keys are data literals (docs/06 §3) — strings the
    /// loader must byte-match from the install, not project-chosen names.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, int> BodyIdByName = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        { "Sun", 1 },
        { "Moho", 2 },
        { "Eve", 3 },
        { "Gilly", 4 },
        { "Kerbin", 5 },
        { "Mun", 6 },
        { "Minmus", 7 },
        { "Duna", 8 },
        { "Ike", 9 },
        { "Dres", 10 },
        { "Jool", 11 },
        { "Laythe", 12 },
        { "Vall", 13 },
        { "Tylo", 14 },
        { "Bop", 15 },
        { "Pol", 16 },
        { "Eeloo", 17 },
    };

    /// <summary>
    /// The home body's (data literal <c>Kerbin</c>) SOLAR day, in seconds: six hours, the value the install stores for it
    /// (docs/15 section 11.2b, plan 667). Its sidereal day is shorter (21,549.425 s) and is derived from this and its orbit by
    /// <see cref="ResolveRotationPeriod"/>; the name is historical.
    /// </summary>
    public const double HomeBodySiderealDaySeconds = 6.0 * 3600.0;

    /// <summary>One row of <see cref="RotationPeriods"/>: a body's sidereal day and where the number came from.</summary>
    /// <param name="BodyName">Data literal of the body.</param>
    /// <param name="PeriodSeconds">Sidereal day in seconds.</param>
    /// <param name="Source">Provenance of the number. A row with no source does not belong in the table.</param>
    public sealed record RotationPeriod(string BodyName, double PeriodSeconds, string Source);

    /// <summary>
    /// Plan 341: sidereal days that are set by the project, the single place a period is overridden. A body listed here spins with this value
    /// (the body config's <c>rotPeriod</c>) whatever the install stores. Plan 347 found that the install does store one per body
    /// (<see cref="BodyRotationReader"/>, <c>docs/15</c> section 11), so a body that is absent here takes that value
    /// (<see cref="ResolveRotationPeriod"/>); only the home body keeps a row, from the interactive scene's own value, which the install's
    /// stored value equals.
    /// </summary>
    public static readonly IReadOnlyList<RotationPeriod> RotationPeriods = Array.Empty<RotationPeriod>();

    /// <summary>The sidereal day of <paramref name="bodyName"/> from <see cref="RotationPeriods"/>, or null when none is known.</summary>
    public static double? RotationPeriodSeconds(string bodyName)
    {
        foreach (var row in RotationPeriods)
            if (string.Equals(row.BodyName, bodyName, StringComparison.Ordinal))
                return row.PeriodSeconds;
        return null;
    }

    /// <summary>
    /// Plan 347: the sidereal day written for a body. The <see cref="RotationPeriods"/> row wins (the home body); otherwise the period stored in the
    /// install's <c>CelestialBody</c> object (<see cref="BodyRotationReader"/>, docs/15 section 11, <c>[P]</c>); where that holds the 100 s placeholder
    /// (four bodies) the period of the body's own orbit about its parent, a synchronous rotation (<c>[H]</c>: the placeholder is not a period and
    /// nothing in the data says what replaces it). The star (no orbit) turns with its stored period (plan 1688).
    /// </summary>
    public static double? ResolveRotationPeriod(FullBodyData body, IReadOnlyDictionary<string, BodyRotationReader.BodyRotation> storedRotations)
    {
        if (RotationPeriodSeconds(body.Name) is double row)
            return row;
        // Plan 1688: the star (no orbit) turns with its own stored period (docs/15 section 11.1: 432,000 s, [C] position, [P] meaning). Before, it
        // wrote none, and a mod dividing by the star's period (DMagic's magnetometer) overflowed every frame.
        if (body.Parent is null && body.Orbit is null && storedRotations.TryGetValue(body.Name, out var star)
            && !BodyRotationReader.IsPlaceholder(star.StoredSeconds) && star.StoredSeconds > 0)
            return star.StoredSeconds;
        if (body.Orbit is not { } orbit || body.Parent is null || !storedRotations.TryGetValue(body.Name, out var stored))
            return null;
        var mu = body.Parent.Physical.GravitationalParameter;
        var a = orbit.SemiMajorAxisMetres;
        double? orbitPeriod = mu > 0 && a > 0 ? 2.0 * Math.PI * Math.Sqrt(a * a * a / mu) : null;
        // Plan 667 (docs/15 11.2a-b): the flag at rotation+100 means "turns once per orbit, stored period ignored" (7 of 17 bodies).
        if (stored.Synchronous)
            return orbitPeriod;
        if (BodyRotationReader.IsPlaceholder(stored.StoredSeconds))
            return orbitPeriod; // a placeholder always carries the flag in the install; kept for a catalogue that lacks it
        // The bool at rotation+24 (home body only) marks the stored value as a solar day: 1/sidereal = 1/solar + 1/orbit.
        if (stored.StoredIsSolarDay && orbitPeriod is double p)
            return 1.0 / (1.0 / stored.StoredSeconds + 1.0 / p);
        return stored.StoredSeconds;
    }

    /// <summary>Plan 602: config key holding a body's eight time-warp altitude limits (metres, space separated). A data literal shared with <c>BodyCatalogueConfig</c>.</summary>
    public const string WarpAltitudeLimitsKey = "warpAltitudeLimits";

    /// <summary>Plan 2332 (slice H): a planet pack body's space centre, geodetic latitude in degrees (written by <c>KopernicusBodies</c>, read by <c>BodyCatalogueConfig</c>).</summary>
    public const string SpaceCentreLatitudeKey = "spaceCentreLatitude";

    /// <summary>Plan 2332 (slice H): a planet pack body's space centre, geodetic longitude in degrees (see <see cref="SpaceCentreLatitudeKey"/>).</summary>
    public const string SpaceCentreLongitudeKey = "spaceCentreLongitude";

    /// <summary>Plan 2341: a planet pack body's space-centre ground height above the datum, metres (its <c>SpaceCenter</c>'s <c>repositionRadiusOffset</c>).</summary>
    public const string SpaceCentreGroundKey = "spaceCentreGround";

    /// <summary>Plan 2341: a planet pack body's space-centre decal radius, metres (its <c>SpaceCenter</c>'s <c>radius</c>).</summary>
    public const string SpaceCentreSiteRadiusKey = "spaceCentreSiteRadius";

    /// <summary>
    /// Plan 2332 (slice O): a planet pack body's removed surface objects, comma-separated tokens in the form the body template's <c>removePQSMods</c> gives
    /// (<c>PQSCity[Name]</c>, <c>PQSCity2[Name]</c>, a bare <c>PQSCity</c> or <c>PQSCity2</c>, or <c>*</c> for <c>removeAllPQSMods</c>). Written only when the
    /// template removes any. Read by <c>BodyCatalogueConfig</c>; applied by <c>SurfaceObjectRemovals</c>.
    /// </summary>
    public const string RemovedSurfaceObjectsKey = "removedSurfaceObjects";

    private static IReadOnlyDictionary<string, double[]> LoadWarpLimits(string? kspDataDirectory)
    {
        var empty = new Dictionary<string, double[]>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(kspDataDirectory))
            return empty;
        var assetsPath = Path.Combine(kspDataDirectory, "sharedassets9.assets");
        if (!File.Exists(assetsPath))
            return empty;
        return BodyWarpLimitsReader.ReadLimits(SerializedFile.OpenClasses(assetsPath, SerializedFile.BodyObjectClasses));
    }

    private static IReadOnlyDictionary<string, BodyRotationReader.BodyRotation> LoadStoredRotations(string? kspDataDirectory)
    {
        var empty = new Dictionary<string, BodyRotationReader.BodyRotation>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(kspDataDirectory))
            return empty;
        var assetsPath = Path.Combine(kspDataDirectory, "sharedassets9.assets");
        if (!File.Exists(assetsPath))
            return empty;
        return BodyRotationReader.ReadRotations(SerializedFile.OpenClasses(assetsPath, SerializedFile.BodyObjectClasses));
    }

    /// <summary>
    /// Atmosphere outer altitude (m, sea-level) from docs/16 §3.3. Written as
    /// <c>atmTop</c> so the space / camera line uses the real depth. Keys are
    /// data literals the loader must byte-match. Not a full aero model (no ρ0 / H).
    /// </summary>
    public static readonly IReadOnlyDictionary<string, double> AtmosphereTopMetresByName =
        new Dictionary<string, double>(StringComparer.Ordinal)
        {
            { "Kerbin", 70_000 },
            { "Eve", 90_000 },
            { "Duna", 50_000 },
            { "Jool", 200_000 },
            { "Laythe", 50_000 },
        };

    /// <summary>
    /// Generate BODY config text from a body catalogue. When <paramref name="kspDataDirectory"/> names a
    /// directory holding <c>sharedassets9.assets</c>, the five atmosphere-bearing bodies also get real
    /// sea-level pressure, molar mass, adiabatic index and temperature-curve keys (via
    /// <see cref="AtmosphereReader"/>), on top of the existing <c>atmTop</c> line. Omitting it (the
    /// default) reproduces the previous atmTop-only output unchanged.
    /// </summary>
    public static string Generate(BodyCatalogue catalog, string? kspDataDirectory = null)
    {
        Guard.ThrowIfNull(catalog);

        var (atmospheresByName, visualsByName) = LoadAtmospheres(kspDataDirectory);
        var storedRotations = LoadStoredRotations(kspDataDirectory);
        var warpLimits = LoadWarpLimits(kspDataDirectory);

        var sb = new StringBuilder();
        sb.AppendLine("// Auto-generated from reference install via BodyCatalogue (docs/15).");
        sb.AppendLine("// Real SI values — no spatial or time scaling applied.");
        sb.AppendLine();

        // Sort by ID for deterministic output
        var bodies = catalog.AllBodies
            .Select(b => (Body: b, Id: GetBodyId(b.Name)))
            .Where(x => x.Id > 0) // Skip bodies not in the ID mapping
            .Where(x => x.Body.Orbit != null || x.Body.Name == "Sun") // Skip bodies without orbit data (except Sun)
            .OrderBy(x => x.Id)
            .ToList();

        var skippedBodies = catalog.AllBodies
            .Where(b => b.Orbit == null && b.Name != "Sun")
            .Select(b => b.Name)
            .ToList();

        if (skippedBodies.Count > 0)
        {
            sb.AppendLine($"// WARNING: Skipped {skippedBodies.Count} bodies without orbit data: {string.Join(", ", skippedBodies)}");
            sb.AppendLine();
        }

        foreach (var (body, id) in bodies)
        {
            WriteBody(sb, body, id, atmospheresByName, visualsByName, storedRotations, warpLimits);
            sb.AppendLine();
        }

        return sb.ToString();
    }

    /// <summary>
    /// Loads the decoded atmosphere blocks (docs/16) keyed by body name, the same way
    /// <see cref="BodyCatalogue.BuildFromInstall"/> loads <c>sharedassets9.assets</c>. Returns an empty
    /// map when <paramref name="kspDataDirectory"/> is null/blank or the assets file isn't there — callers
    /// then fall back to the atmTop-only output, unchanged from before this method existed.
    /// </summary>
    private static (IReadOnlyDictionary<string, AtmosphereData> Atmospheres,
        IReadOnlyDictionary<string, AtmosphereShellVisual> Visuals) LoadAtmospheres(string? kspDataDirectory)
    {
        var emptyAtmospheres = new Dictionary<string, AtmosphereData>(StringComparer.Ordinal);
        var emptyVisuals = new Dictionary<string, AtmosphereShellVisual>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(kspDataDirectory))
            return (emptyAtmospheres, emptyVisuals);

        var assetsPath = Path.Combine(kspDataDirectory, "sharedassets9.assets");
        if (!File.Exists(assetsPath))
            return (emptyAtmospheres, emptyVisuals);

        var sf = SerializedFile.OpenClasses(assetsPath, SerializedFile.BodyObjectClasses);
        var atmospheres = AtmosphereReader.ReadAtmospheres(sf);

        var byName = new Dictionary<string, AtmosphereData>(StringComparer.Ordinal);
        foreach (var atm in atmospheres)
            byName[atm.Name] = atm;

        var visuals = new Dictionary<string, AtmosphereShellVisual>(StringComparer.Ordinal);
        foreach (var shell in AtmosphereVisualReader.ReadShells(sf))
        {
            if (shell.BodyName is string name)
                visuals[name] = shell;
        }
        return (byName, visuals);
    }

    /// <summary>
    /// Get the integer ID for a body name. Returns -1 if not in the fixed mapping.
    /// </summary>
    public static int GetBodyId(string name)
    {
        return BodyIdByName.TryGetValue(name, out var id) ? id : -1;
    }

    /// <summary>
    /// Get the body name for an integer ID. Returns null if not found.
    /// </summary>
    public static string? GetBodyName(int id)
    {
        foreach (var kv in BodyIdByName)
        {
            if (kv.Value == id)
                return kv.Key;
        }
        return null;
    }

    private static void WriteBody(
        StringBuilder sb, FullBodyData body, int id,
        IReadOnlyDictionary<string, AtmosphereData> atmospheresByName,
        IReadOnlyDictionary<string, AtmosphereShellVisual> visualsByName,
        IReadOnlyDictionary<string, BodyRotationReader.BodyRotation> storedRotations,
        IReadOnlyDictionary<string, double[]> warpLimits)
    {
        var physical = body.Physical;
        var orbit = body.Orbit;
        var parentId = body.Parent != null ? GetBodyId(body.Parent.Name) : 0;

        sb.AppendLine("BODY");
        sb.AppendLine("{");
        sb.AppendLine($"	id = {id}");
        sb.AppendLine($"	name = {body.Name}");
        sb.AppendLine($"	mu = {FormatDouble(physical.GravitationalParameter)}");
        sb.AppendLine($"	radius = {FormatDouble(physical.RadiusMetres)}");

        var soi = body.SphereOfInfluence;
        sb.AppendLine($"	soi = {FormatDouble(soi ?? 1e18)}"); // fallback for Sun
        sb.AppendLine($"	parent = {parentId}");

        // Plan 341: every body with a row in RotationPeriods spins. Plan 347: the others spin with the period stored in their CelestialBody
        // object (docs/15 section 11), or synchronously when it holds the placeholder.
        if (ResolveRotationPeriod(body, storedRotations) is double rotationPeriod)
            sb.AppendLine($"	rotPeriod = {FormatDouble(rotationPeriod)}");

        // Plan 602: the install's time-warp altitude limits for this body (eight altitudes, docs/16 section 9.4).
        if (warpLimits.TryGetValue(body.Name, out var limits))
            sb.AppendLine($"	{WarpAltitudeLimitsKey} = {string.Join(" ", limits.Select(FormatDouble))}");

        if (AtmosphereTopMetresByName.TryGetValue(body.Name, out var atmTop))
        {
            sb.AppendLine($"	atmTop = {FormatDouble(atmTop)}");

            if (visualsByName.TryGetValue(body.Name, out var shell))
            {
                sb.AppendLine($"	{AtmWavelengthRKey} = {FormatDouble(shell.WavelengthRMicrometres)}");
                sb.AppendLine($"	{AtmWavelengthGKey} = {FormatDouble(shell.WavelengthGMicrometres)}");
                sb.AppendLine($"	{AtmWavelengthBKey} = {FormatDouble(shell.WavelengthBMicrometres)}");
            }

            if (atmospheresByName.TryGetValue(body.Name, out var atmData))
            {
                sb.AppendLine($"	atmSeaLevelPressureKPa = {FormatDouble(atmData.SeaLevelPressureKPa)}");
                sb.AppendLine($"	atmMolarMass = {FormatDouble(atmData.MeanMolarMass)}");
                sb.AppendLine($"	atmAdiabaticIndex = {FormatDouble(atmData.AdiabaticIndex)}");
                sb.AppendLine($"	{AtmTemperatureCurveNode}");
                sb.AppendLine("	{");
                foreach (var kf in atmData.TemperatureCurve)
                {
                    sb.AppendLine(
                        $"		key = {FormatDouble(kf.Time)} {FormatDouble(kf.Value)} " +
                        $"{FormatDouble(kf.InTangent)} {FormatDouble(kf.OutTangent)}");
                }
                sb.AppendLine("	}");

                if (atmData.PressureCurve is { Count: > 0 } pressureCurve)
                {
                    sb.AppendLine($"	{AtmPressureCurveNode}");
                    sb.AppendLine("	{");
                    foreach (var kf in pressureCurve)
                    {
                        sb.AppendLine(
                            $"		key = {FormatDouble(kf.Time)} {FormatDouble(kf.Value)} " +
                            $"{FormatDouble(kf.InTangent)} {FormatDouble(kf.OutTangent)}");
                    }
                    sb.AppendLine("	}");
                }
            }
        }

        if (orbit != null)
        {
            sb.AppendLine();
            sb.AppendLine($"	sma = {FormatDouble(orbit.SemiMajorAxisMetres)}");
            sb.AppendLine($"	ecc = {FormatDouble(orbit.Eccentricity)}");
            sb.AppendLine($"	inc = {FormatDouble(orbit.InclinationDeg)}");
            sb.AppendLine($"	lpe = {FormatDouble(orbit.ArgOfPeriapsisDeg)}");
            sb.AppendLine($"	lan = {FormatDouble(orbit.LANDeg)}");
            sb.AppendLine($"	mna = {FormatDouble(orbit.MeanAnomalyRad)}");
            sb.AppendLine($"	epoch = 0");
        }

        sb.AppendLine("}");
    }

    private static string FormatDouble(double value)
    {
        // Use "G" format for full precision, invariant culture
        return value.ToString("G17", CultureInfo.InvariantCulture);
    }
}
