// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Scene;

/// <summary>
/// Complete body catalogue combining physical data (CelestialBody) with orbital elements (orbit component)
/// and derived quantities (μ, SOI). Built from a single SerializedFile (sharedassets9.assets).
/// </summary>
public sealed class BodyCatalogue
{
    private readonly Dictionary<string, FullBodyData> _byName = new(StringComparer.Ordinal);

    /// <summary>
    /// Build a complete body catalogue from a SerializedFile containing both CelestialBody and orbit components.
    /// </summary>
    public static BodyCatalogue Build(SerializedFile sf)
    {
        Guard.ThrowIfNull(sf);

        var catalog = new BodyCatalogue();

        // Read physical data (radius, gravity) from CelestialBody components
        var bodies = CelestialBodyReader.ReadBodies(sf);
        var bodyByName = new Dictionary<string, CelestialBodyData>(StringComparer.Ordinal);
        foreach (var body in bodies)
            bodyByName[body.Name] = body;

        // Read orbital elements from orbit components
        var orbits = OrbitReader.ReadOrbits(sf);

        var orbitByName = new Dictionary<string, OrbitData>(StringComparer.Ordinal);
        foreach (var orbit in orbits)
        {
            // Normalize "Eloo" to "Eeloo" (docs/14 §7.6 misspelling)
            var normalizedName = orbit.BodyName == "Eloo" ? "Eeloo" : orbit.BodyName;
            orbitByName[normalizedName] = orbit;
        }

        // Combine: every CelestialBody should have a matching orbit (except the Sun)
        var bodiesWithoutOrbits = new List<string>();
        foreach (var body in bodies)
        {
            orbitByName.TryGetValue(body.Name, out var orbitData);
            var full = new FullBodyData(body, orbitData?.Elements, orbitData?.CustomDataStart ?? 0);
            catalog._byName[body.Name] = full;
            if (orbitData == null && body.Name != "Sun")
                bodiesWithoutOrbits.Add(body.Name);
        }

        // Resolve parent relationships for SOI derivation
        // The parent is determined by the scene hierarchy, but we can infer it from the orbit data:
        // the Sun has no orbit; all other bodies orbit something. For now, we use a simple heuristic:
        // bodies are parented based on the stock system topology.
        // A proper implementation would walk the Transform hierarchy (docs/14 §7.9).
        ResolveParents(catalog);

        return catalog;
    }

    /// <summary>
    /// Build from a KSP_x64_Data directory (loads sharedassets9.assets).
    /// </summary>
    public static BodyCatalogue BuildFromInstall(string kspDataDirectory)
    {
        Guard.ThrowIfNullOrEmpty(kspDataDirectory);
        var assetsPath = Path.Combine(kspDataDirectory, "sharedassets9.assets");
        if (!File.Exists(assetsPath))
            throw new FileNotFoundException($"sharedassets9.assets not found in {kspDataDirectory}");

        var sf = SerializedFile.OpenClasses(assetsPath, SerializedFile.BodyObjectClasses);
        return Build(sf);
    }

    private static void ResolveParents(BodyCatalogue catalog)
    {
        // Stock system topology (docs/15 §7 — Sun has no orbit, all others orbit something).
        // Parent assignments based on the known stock hierarchy.
        // Note: Eeloo's CelestialBody is misspelled as "Eloo" in the data (docs/14 §7.6).
        var parentMap = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "Moho", "Sun" },
            { "Eve", "Sun" },
            { "Kerbin", "Sun" },
            { "Duna", "Sun" },
            { "Dres", "Sun" },
            { "Jool", "Sun" },
            { "Eeloo", "Sun" },
            { "Eloo", "Sun" }, // Data-literal misspelling (docs/14 §7.6)
            { "Mun", "Kerbin" },
            { "Minmus", "Kerbin" },
            { "Ike", "Duna" },
            { "Laythe", "Jool" },
            { "Vall", "Jool" },
            { "Tylo", "Jool" },
            { "Bop", "Jool" },
            { "Pol", "Jool" },
            { "Gilly", "Eve" },
        };

        foreach (var kv in parentMap)
        {
            if (catalog._byName.TryGetValue(kv.Key, out var body) &&
                catalog._byName.TryGetValue(kv.Value, out var parent))
            {
                body.Parent = parent;
            }
        }
    }

    public int Count => _byName.Count;

    public FullBodyData? GetByName(string name)
    {
        Guard.ThrowIfNullOrEmpty(name);
        return _byName.TryGetValue(name, out var body) ? body : null;
    }

    public IEnumerable<FullBodyData> AllBodies => _byName.Values;
}

/// <summary>
/// Complete data for a single body: physical properties + orbital elements + derived quantities.
/// </summary>
public sealed class FullBodyData
{
    /// <summary>Body name (data literal, e.g. "Kerbin").</summary>
    public string Name { get; }

    /// <summary>Physical data (radius, gravity, derived μ).</summary>
    public CelestialBodyData Physical { get; }

    /// <summary>Orbital elements (null for the Sun — it has no orbit).</summary>
    public OrbitalElements? Orbit { get; }

    /// <summary>Orbit component customDataStart offset (for debugging).</summary>
    public long OrbitCustomDataStart { get; }

    /// <summary>Parent body (null for the Sun).</summary>
    public FullBodyData? Parent { get; set; }

    /// <summary>
    /// Sphere of influence in metres: r_soi = a × (μ_body / μ_parent)^0.4.
    /// Null for the Sun (no parent) or if orbital data is missing.
    /// </summary>
    public double? SphereOfInfluence
    {
        get
        {
            if (Orbit == null || Parent == null)
                return null;
            double muRatio = Physical.GravitationalParameter / Parent.Physical.GravitationalParameter;
            return Orbit.SemiMajorAxisMetres * Math.Pow(muRatio, 0.4);
        }
    }

    public FullBodyData(CelestialBodyData physical, OrbitalElements? orbit, long orbitCustomDataStart = 0)
    {
        Name = physical.Name;
        Physical = physical;
        Orbit = orbit;
        OrbitCustomDataStart = orbitCustomDataStart;
    }

    public override string ToString()
    {
        var soi = SphereOfInfluence;
        var soiStr = soi.HasValue ? $"SOI={soi.Value:E3}" : "SOI=n/a";
        var orbStr = Orbit != null ? $", {Orbit}" : " (root)";
        return $"{Physical}, {soiStr}{orbStr}";
    }
}
