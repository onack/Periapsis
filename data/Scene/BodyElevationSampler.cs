// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Scene;

/// <summary>
/// Body-fixed-frame elevation query (plan 006 §5), engine-agnostic so both <c>sim/</c> (radar
/// altitude, landed-state) and <c>unity/</c> can share one reader instead of acquiring two. Backed
/// by the same <see cref="BodyHeightMapCatalog"/>/<see cref="SceneMapAssetData"/> pair the
/// rendering path uses.
///
/// Nothing calls this yet — no vessel/flight simulation exists in <c>sim/</c> — but the API surface
/// ships now so it doesn't need re-deriving once a lander needs it (plan 006, Open Question 1).
/// </summary>
public sealed class BodyElevationSampler
{
    /// <summary>
    /// bodyId → the inner map name(s) bound to that body (docs/14 §7.14.5, body ids from
    /// <see cref="StockBodyConfigGenerator.BodyIdByName"/>). A hardcoded table, exactly the
    /// Milestone-1 simplification plan 006 uses for rendering — superseded once the Transform
    /// hierarchy reader (docs/14 §7.9) exists and body attribution becomes structural (Milestone 2).
    /// Bodies absent here (Gilly, Minmus, Ike, Bop, Pol, Jool, the Sun) have no `_Height` instance.
    /// Public so unity/'s rendering path (BodyRenderer) can reuse the same table this sampler
    /// uses, rather than declaring a second copy that could drift out of sync.
    /// </summary>
    /// <summary>
    /// Metres added to a map's elevations so its sea level falls where the body's own painted
    /// coastline is. Empty unless the host sets one with <see cref="SetSeaLevelCorrection"/>.
    /// <para>
    /// <b>Interim, measured, not decoded (plan 059):</b> on the home body the colour map's sea/land
    /// mask is reproduced best (99.1 % of the surface between rows 100 and 923 of 1024) by
    /// "elevation byte &lt; 65", not by the 0 m of <c>byte/255·A + B</c> (byte 76.5: 92.7 %, with 7.3 %
    /// of the surface painted as land drawing under water). See <see cref="HomeSeaLevelByteShift"/>.
    /// Applied to the land, not the water, so altitude 0 stays the waterline. The <c>A</c>/<c>B</c>
    /// formula is our own design (docs/14 §8 item 12) and known to be short (known-bugs, "Terrain
    /// elevation scale is short by roughly 2×"); drop this once that formula is decoded.
    /// </para>
    /// </summary>
    public void SetSeaLevelCorrection(string mapName, double metres)
    {
        Guard.ThrowIfNull(mapName);
        _seaLevelCorrection[mapName] = metres;
    }

    /// <summary>Bytes between the formula's 0 m (76.5 on the home map) and its painted coastline (65).</summary>
    /// <summary>
    /// The home body's elevation-map scale and offset in metres, <c>metres = filteredByte/255 * A + B</c>
    /// (plan 238). Fitted against 2,121 reference points (<c>OBS-2026-10-14</c>, `[P]`): the stored `_Height`
    /// doubles are the scale, the fit gives A = 5,000.7 and B = -1,499.4 (R² 0.9986), so the stored values were
    /// right all along and are pinned here. The "short by 2x" peaks came from the procedural detail layers the
    /// map does not hold, not from this scale. A test asserts the stored binding equals these.
    /// </summary>
    public const double HomeMapScaleMetres = 5000.0;

    /// <summary>The offset half of <see cref="HomeMapScaleMetres"/>.</summary>
    public const double HomeMapOffsetMetres = -1500.0;

    public const double HomeSeaLevelByteShift = 11.5;

    private readonly Dictionary<string, double> _seaLevelCorrection = new(StringComparer.Ordinal);

    private double SeaLevelCorrection(HeightBinding binding) =>
        _seaLevelCorrection.TryGetValue(binding.Map.Name, out var m) ? m : 0.0;

    public static readonly IReadOnlyDictionary<int, string[]> BodyMapNames = new Dictionary<int, string[]>
    {
        [5] = new[] { "kerbin_height_new" },
        [3] = new[] { "eve_height_new" },
        [8] = new[] { "desertplanet_height2" }, // inner name; m_Name is "desertplanet_height" (docs/14 §7.13.2)
        [12] = new[] { "oceanmoon_height" },
        [6] = new[] { "munHeightMap2" },
        [2] = new[] { "moho_height" },
        [14] = new[] { "rockymoon_height" },
        [10] = new[] { "dwarfplanet1_height" },
        [17] = new[] { "snowydwarfplanet_height" },
        [13] = new[] { "icemoon_mountains", "genericoffset" }, // Vall stacks two (docs/14 §7.14.5)
    };

    private readonly Dictionary<string, HeightBinding> _bindingsByMapName;
    private readonly IReadOnlyList<LaunchSiteDecalBinding> _decals;
    private readonly List<SiteFlatten> _flattens = new();
    private readonly Dictionary<int, TerrainDetail> _details = new();
    private readonly Dictionary<int, SurfaceFloor> _floors = new();

    private sealed record SurfaceFloor(Func<double, double, double> Weight, double LevelMetres, bool Level = false);

    /// <summary>
    /// Plan 1411: level the ground of an area (a biome the original draws flat, such as the small moon's flats) to <paramref name="levelMetres"/>, from above and below: the weight (0..1, a bilinear biome
    /// weight, so the edge is a slope) blends the height toward the level. The project's own noise does not put a flat where the original's biome map does; the map is the data that says where it is.
    /// </summary>
    public void SetSurfaceLevel(int bodyId, Func<double, double, double> weight, double levelMetres) =>
        _floors[bodyId] = new SurfaceFloor(weight, levelMetres, true);

    /// <summary>
    /// Plan 763: raise the ground of an area (a biome such as the home body's polar ice shelves) to at least <paramref name="levelMetres"/>.
    /// <paramref name="weight"/> gives 0..1 per point (a bilinear biome weight, so the edge is a slope, not a step). The stored map there is
    /// about 1000 m below sea level, which drew open deep water where the original has a flat ice surface; this is the project's own
    /// stand-in for the original's modifier, which the data does not hold.
    /// </summary>
    public void SetSurfaceFloor(int bodyId, Func<double, double, double> weight, double levelMetres) =>
        _floors[bodyId] = new SurfaceFloor(weight, levelMetres);

    private double ApplySurfaceFloor(int bodyId, double latitudeRadians, double longitudeRadians, double height)
    {
        if (!_floors.TryGetValue(bodyId, out var f) || (!f.Level && height >= f.LevelMetres))
            return height;
        var w = SmoothStep(f.Weight(latitudeRadians, longitudeRadians));
        return w <= 0 ? height : height + (f.LevelMetres - height) * w;
    }
    private readonly Dictionary<int, ProceduralBodyTerrain> _procedural = new();
    private readonly Dictionary<int, (Func<double, double, double, double> Shape, string Tag, double MaxMetres)> _shapers = new();

    /// <summary>Plan 1419: reshape a map-less body's procedural height (lat, lon, noise height to height) before the level floor and decals; the tag goes into the terrain cache fingerprint.</summary>
    public void SetProceduralShaper(int bodyId, Func<double, double, double, double> shape, string tag, double maxMetres) => _shapers[bodyId] = (shape, tag, maxMetres);

    private double ProceduralHeight(int bodyId, ProceduralBodyTerrain t, double lat, double lon)
    {
        var h = t.ElevationMetres(lat, lon);
        return _shapers.TryGetValue(bodyId, out var s) ? s.Shape(lat, lon, h) : h;
    }

    /// <summary>
    /// Plan 347: give a body that has no stored height map (ids 4, 7, 9, 15, 16) its terrain, from the procedural
    /// modifiers the install attaches to it (<see cref="ProceduralTerrainReader"/>). Registered before any query; the
    /// same value then serves contact, drawing and altitude, so the mesh and the ground agree. A body that also has
    /// a map keeps the map: this is the fallback for the bodies the maps do not cover.
    /// </summary>
    public void SetProceduralTerrain(int bodyId, ProceduralBodyTerrain terrain)
    {
        Guard.ThrowIfNull(terrain);
        _procedural[bodyId] = terrain;
    }

    private readonly HashSet<int> _mapsReplaced = new();

    /// <summary>
    /// Plan 2332 slice D: a planet pack that redefines a body with a stored map (the realism set's home body keeps the stock body's name) brings its own
    /// height map; <paramref name="terrain"/> then replaces the stored maps (and the stock launch-site decals, which sit where the stock sites are) for
    /// every query, so the ground, contact and the altitude readouts follow the pack's planet, not the stock one.
    /// </summary>
    public void ReplaceStoredMaps(int bodyId, ProceduralBodyTerrain terrain)
    {
        SetProceduralTerrain(bodyId, terrain);
        _mapsReplaced.Add(bodyId);
    }

    /// <summary>True when the body's ground comes from its stored maps (<see cref="BodyMapNames"/>), not replaced by a planet pack's terrain.</summary>
    public bool UsesStoredMaps(int bodyId) => BodyMapNames.ContainsKey(bodyId) && !_mapsReplaced.Contains(bodyId);

    private bool TryGetStoredMapNames(int bodyId, out string[] mapNames)
    {
        if (_mapsReplaced.Contains(bodyId))
        {
            mapNames = Array.Empty<string>();
            return false;
        }
        return BodyMapNames.TryGetValue(bodyId, out mapNames!);
    }

    /// <summary>
    /// How far above the nominal radius the ground can reach that is not in the radius: the largest value a procedural terrain can take
    /// (0 for a body with a stored map, whose terrain a head already handles within its radius, and for a body with neither).
    /// </summary>
    public double MaximumProceduralElevationMetres(int bodyId) =>
        _procedural.TryGetValue(bodyId, out var t) && !UsesStoredMaps(bodyId) ? Math.Max(0.0, _shapers.TryGetValue(bodyId, out var sh) ? Math.Max(t.MaximumPossibleMetres(), sh.MaxMetres) : t.MaximumPossibleMetres()) : 0.0;

    /// <summary>
    /// True when the body's datum sphere is a surface craft meet before the ground below it: a body with a sea (<see cref="Geometry.TerrainDisplayRule.OceanBodyIds"/>,
    /// drawn at the datum) and a body with no terrain at all (the sphere is its surface). Every other body has no water, and its ground may dip below the datum
    /// (id 16 by up to 700 m, plan 347; a basin of id 17 to -178 m), so contact follows the ground. Plan 1623: this was "every body with a stored height map", which
    /// made a sea the heads did not draw on the veiled world and the ocean moon.
    /// </summary>
    public bool FloorsContactAtDatum(int bodyId) => Geometry.TerrainDisplayRule.OceanBodyIds.Contains(bodyId) || !HasTerrain(bodyId) || _oceans.Contains(bodyId);

    private readonly HashSet<int> _oceans = new();

    /// <summary>
    /// Plan 1646: a procedural body with a sea (a planet pack's ocean): contact is floored at the datum as on a mapped body, so the water path
    /// (buoyancy where the ground lies below it) takes over there instead of the craft sinking to the sea floor.
    /// </summary>
    public void SetOcean(int bodyId) => _oceans.Add(bodyId);

    /// <summary>The procedural terrain registered for <paramref name="bodyId"/>, or null.</summary>
    public ProceduralBodyTerrain? GetProceduralTerrain(int bodyId) =>
        _procedural.TryGetValue(bodyId, out var t) ? t : null;

    /// <summary>
    /// True when <see cref="TryGetElevationMetres"/> can answer for the body: it has an elevation map in
    /// <see cref="BodyMapNames"/> or a registered <see cref="ProceduralBodyTerrain"/>. Callers that decide
    /// whether to build terrain ask this rather than testing <see cref="BodyMapNames"/> (plan 347).
    /// </summary>
    public bool HasTerrain(int bodyId) => BodyMapNames.ContainsKey(bodyId) || _procedural.ContainsKey(bodyId);

    /// <summary>Width (m) of the band outside a levelled site over which plan 256's relief fades in.</summary>
    public const double DetailSiteFadeMetres = 20_000.0;

    /// <summary>
    /// Plan 256: add <paramref name="detail"/>'s procedural relief on top of <paramref name="bodyId"/>'s
    /// elevation map, in every query (contact and drawing alike). It is zero inside levelled sites
    /// and fades in over <see cref="DetailSiteFadeMetres"/> beyond their outer radius, so a site's
    /// height does not move.
    /// </summary>
    public void SetTerrainDetail(int bodyId, TerrainDetail detail) => _details[bodyId] = detail;

    private double AddDetail(int bodyId, double latitudeRadians, double longitudeRadians, double mapMetres)
    {
        if (!_details.TryGetValue(bodyId, out var detail))
            return mapMetres;
        double weight = 1.0;
        foreach (var f in _flattens)
        {
            if (f.BodyId != bodyId || f.BodyRadiusMetres <= 0)
                continue;
            var distance = AngularSeparation(latitudeRadians, longitudeRadians, f.LatitudeRadians, f.LongitudeRadians)
                           * f.BodyRadiusMetres;
            var w = SmoothStep((distance - f.OuterRadiusMetres) / DetailSiteFadeMetres);
            if (w < weight) weight = w;
        }
        if (weight <= 0)
            return mapMetres;
        // Plan 709: the relief belongs to dry land. Sea (map at or under 0 m) keeps its map height, so a lake or a bay is not
        // raised into a puddle-ridden plain (the relief's mean is +240 m, which turned a map sea 200 m deep into land with water
        // left only where the noise dipped); the relief fades in over CoastReliefFadeMetres above the shore, and dry land is never
        // taken under its own map height, so a flat desert at sea level cannot be drawn with water showing through it.
        if (mapMetres <= 0)
            return mapMetres;
        var coast = SmoothStep(mapMetres / CoastReliefFadeMetres);
        var relief = mapMetres + weight * coast * detail.DetailMetres(latitudeRadians, longitudeRadians, mapMetres);
        return relief < mapMetres ? mapMetres : relief;
    }

    /// <summary>
    /// Plan 709: height above the shore (m) over which the procedural relief fades in. Plan 776: 600, was 150. The relief carries a +240 m
    /// mean, and where the map climbs from the sea at about 0.3 (the home body's east coast) 150 m of height is only 500 m of ground, so the
    /// relief tripled the slope there (a wall, 45 degrees against the map's 17). Over 600 m of height it adds under half the map's own slope.
    /// </summary>
    public const double CoastReliefFadeMetres = 600.0;

    private BodyElevationSampler(
        Dictionary<string, HeightBinding> bindingsByMapName,
        IReadOnlyList<LaunchSiteDecalBinding> decals)
    {
        _bindingsByMapName = bindingsByMapName;
        _decals = decals;
    }

    /// <summary>
    /// A levelled building site: inside <see cref="InnerRadiusMetres"/> the ground is the plane
    /// laid tangent to the body at the site centre, blending back to natural terrain by
    /// <see cref="OuterRadiusMetres"/>.
    /// <para>
    /// This is <b>project-authored</b>, not decoded from the corpus - the equivalent of the
    /// original's own terrain flattening under a launch site. It exists because the space centre's
    /// geometry is one rigid flat slab (docs/17 SS5.3: every facility node sits at the same
    /// site-frame y), so any terrain that is not equally flat pokes through the buildings or drops
    /// away beneath them. Measured before this existed: the runway's surface sat 6 m above the
    /// ground under it, and a craft placed on the runway was pulled down to the heightmap.
    /// </para>
    /// <para>
    /// The target is a tangent <i>plane</i>, not a constant radius: the site slab is flat, so its
    /// height above the sphere grows as d^2/2R with distance from the centre - about 2.8 m at the
    /// runway threshold 1.8 km out. A constant-radius flatten would leave exactly that error.
    /// </para>
    /// </summary>
    /// <param name="RenderDropMetres">
    /// How far BELOW the levelled contact plane the terrain is *drawn* inside the site, via
    /// <see cref="TryGetRenderElevationMetres"/>. Physics, contact and every height query keep
    /// using the contact plane, so this changes nothing a craft can feel.
    /// <para>
    /// It exists because coplanar surfaces cannot be drawn reliably here. The site slab and the
    /// levelled ground agree to within a few centimetres by construction, but the terrain mesh is
    /// built at float32 precision around a 600 km radius - roughly 6 cm of quantisation before
    /// display scaling - so a mathematically coplanar ground pokes through the aprons in patches.
    /// Sinking the drawn terrain clear of the slab fixes that without moving the slab.
    /// </para>
    /// <para>
    /// CORRECTION: the previous cut did the opposite - it raised the whole site by a
    /// <c>SiteApronClearanceMetres</c> folded into the pad marker's height. That works visually,
    /// but the site is what craft are placed against while the ground is what they rest on, so it
    /// put every craft on the runway exactly that far *inside* the strip and left the strip
    /// visibly floating over the terrain. Dropping the drawing rather than raising the site keeps
    /// the one plane that matters - contact - identical to the apron the player can see.
    /// </para>
    /// </param>
    /// <param name="CentreElevationMetres">
    /// When set, the slab's height at the centre, instead of the natural elevation there.
    /// <b>Interim (plan 059), not decoded:</b> after the map-longitude correction the natural ground
    /// at the space centre is sea (about −708 m; the coast is 1.5° west). The space-centre decal very
    /// likely supplies that land (its unread field holds 70, the island's 200 — docs/17 §3.3), but
    /// until that is decoded the site is held at the height it had before the correction, so it floats
    /// over the sea rather than sinking into it.
    /// </param>
    public sealed record SiteFlatten(
        int BodyId,
        double LatitudeRadians,
        double LongitudeRadians,
        double BodyRadiusMetres,
        double InnerRadiusMetres,
        double OuterRadiusMetres,
        double RenderDropMetres = 0.0,
        double? CentreElevationMetres = null);

    /// <summary>
    /// Level the ground under a site. Applied on top of the natural terrain and any decals, so the
    /// centre's own natural elevation sets the slab's height - the site is levelled where the
    /// ground already is, never raised onto a plinth.
    /// </summary>
    public void AddSiteFlatten(SiteFlatten flatten)
    {
        Guard.ThrowIfNull(flatten);
        if (flatten.OuterRadiusMetres <= flatten.InnerRadiusMetres)
            throw new ArgumentException(
                "A flatten's outer radius must exceed its inner radius (it is the blend band).",
                nameof(flatten));
        _flattens.Add(flatten);
    }

    /// <summary>
    /// Bytes identifying every input <see cref="TryGetRenderElevationMetres"/> reads for
    /// <paramref name="bodyId"/>: its elevation maps (payload, size, scale, offset), its decals
    /// (payload and every tuning field, including the settable ones) and its levelled sites.
    /// Terrain caches hash this (plan 058 Block 3b), so any change to what is drawn invalidates
    /// them. Call after sites are registered; a site added later changes the result.
    /// </summary>
    public byte[] RenderInputsFingerprint(int bodyId)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(bodyId);
        if (TryGetStoredMapNames(bodyId, out var mapNames))
        {
            foreach (var mapName in mapNames)
            {
                w.Write(mapName);
                if (!_bindingsByMapName.TryGetValue(mapName, out var binding))
                {
                    w.Write(false);
                    continue;
                }
                w.Write(true);
                WriteMap(w, binding.Map);
                w.Write(binding.A);
                w.Write(binding.B);
                w.Write(SeaLevelCorrection(binding));
            }
        }
        if (_shapers.TryGetValue(bodyId, out var shaper))
            w.Write(shaper.Tag);
        if (_floors.TryGetValue(bodyId, out var floor))
        {
            w.Write(floor.Level ? FlatsEdgeProfile.Tag : "surface-floor-763");
            w.Write(floor.LevelMetres);
        }
        for (int di = 0; di < _decals.Count; di++) // indexed: foreach over the interface allocates
        {
            var decal = _decals[di];
            if (decal.BodyId != bodyId)
                continue;
            WriteMap(w, decal.Map);
            w.Write(decal.DiscRadiusMetres);
            w.Write(decal.CentreX);
            w.Write(decal.CentreY);
            w.Write(decal.CentreZ);
            w.Write(decal.ScaleCandidate48);
            w.Write(decal.ScaleCandidate64);
            w.Write(decal.ScaleCandidate84);
            w.Write(decal.Combine is not null);
            w.Write(decal.Combine?.OrientationDegrees ?? 0.0);
            w.Write(decal.Combine?.Mirrored ?? false);
            w.Write(decal.Combine?.PlateauMetres ?? 0.0);
            w.Write(LaunchSiteDecalBinding.AlphaBlurRadiusTexels); // plan 337: how the weight is read
            w.Write(LaunchSiteDecalBinding.DiscEdgeFadeMetres);
        }
        if (_procedural.TryGetValue(bodyId, out var procedural))
            procedural.WriteFingerprint(w);
        if (_details.TryGetValue(bodyId, out var detail))
        {
            w.Write(TerrainDetail.Version);
            w.Write(detail.Seed);
        }
        foreach (var f in _flattens)
        {
            if (f.BodyId != bodyId)
                continue;
            w.Write(f.LatitudeRadians);
            w.Write(f.LongitudeRadians);
            w.Write(f.BodyRadiusMetres);
            w.Write(f.InnerRadiusMetres);
            w.Write(f.OuterRadiusMetres);
            w.Write(f.RenderDropMetres);
            w.Write(f.CentreElevationMetres.HasValue);
            w.Write(f.CentreElevationMetres ?? 0.0);
        }
        w.Flush();
        return ms.ToArray();
    }

    private static void WriteMap(BinaryWriter w, SceneMapAssetData map)
    {
        w.Write(map.Name ?? "");
        w.Write(map.Width);
        w.Write(map.Height);
        w.Write(map.BytesPerTexel);
        w.Write(map.Payload.Length);
        w.Write(map.Payload);
    }

    /// <summary>Levelled sites registered via <see cref="AddSiteFlatten"/>.</summary>
    public IReadOnlyList<SiteFlatten> SiteFlattens => _flattens;

    /// <summary>
    /// Elevation for DRAWING terrain: <see cref="TryGetElevationMetres"/> less each site's
    /// <see cref="SiteFlatten.RenderDropMetres"/>, faded out over the same blend band so the
    /// drawn surface rejoins the contact surface smoothly outside the site.
    /// <para>
    /// Terrain mesh builders call this; everything that decides where something rests - contact,
    /// collision, altitude, spawn placement - must call <see cref="TryGetElevationMetres"/>. The
    /// two differ only under a registered site, and only by a value chosen to be too small to
    /// matter and too large for float32 to erase.
    /// </para>
    /// </summary>
    public bool TryGetRenderElevationMetres(
        int bodyId, double latitudeRadians, double longitudeRadians, out double elevationMetres)
    {
        if (!TryGetElevationMetres(bodyId, latitudeRadians, longitudeRadians, out elevationMetres))
            return false;

        foreach (var flatten in _flattens)
        {
            if (flatten.BodyId != bodyId || flatten.RenderDropMetres == 0)
                continue;
            if (flatten.BodyRadiusMetres <= 0)
                continue;

            var angle = AngularSeparation(
                latitudeRadians, longitudeRadians, flatten.LatitudeRadians, flatten.LongitudeRadians);
            var distance = angle * flatten.BodyRadiusMetres;
            if (distance >= flatten.OuterRadiusMetres)
                continue;

            elevationMetres -= flatten.RenderDropMetres * SiteWeight(flatten, distance);
        }

        return true;
    }

    /// <summary>
    /// How strongly a levelled site governs this location: 1 inside a site's inner radius, 0 where
    /// no site reaches, smoothly between. Exposed so terrain rendering can taper the fudges it
    /// applies over natural ground - most importantly the outward bias that keeps stacked LOD
    /// rings from z-fighting, which at full strength stands metres proud of the levelled plane the
    /// space centre's aprons sit on. Takes the strongest site when several overlap.
    /// </summary>
    public double SiteInfluence(int bodyId, double latitudeRadians, double longitudeRadians)
    {
        double strongest = 0;
        foreach (var flatten in _flattens)
        {
            if (flatten.BodyId != bodyId || flatten.BodyRadiusMetres <= 0)
                continue;

            var angle = AngularSeparation(
                latitudeRadians, longitudeRadians, flatten.LatitudeRadians, flatten.LongitudeRadians);
            var distance = angle * flatten.BodyRadiusMetres;
            if (distance >= flatten.OuterRadiusMetres)
                continue;

            var weight = SiteWeight(flatten, distance);
            if (weight > strongest)
                strongest = weight;
        }

        return strongest;
    }

    /// <summary>
    /// A site's influence at <paramref name="distance"/> from its centre: 1 inside the inner
    /// radius, smoothly to 0 at the outer. Shared by the flatten and the render drop so the two
    /// cannot fall out of step and leave a lip at the edge of the site.
    /// </summary>
    private static double SiteWeight(SiteFlatten flatten, double distance) =>
        distance <= flatten.InnerRadiusMetres
            ? 1.0
            : SmoothStep(1.0 - (distance - flatten.InnerRadiusMetres)
                / (flatten.OuterRadiusMetres - flatten.InnerRadiusMetres));

    /// <summary>Launch-site bpp=2 bindings, if any. Empty when none resolved.</summary>
    public IReadOnlyList<LaunchSiteDecalBinding> Decals => _decals;

    /// <summary>Build from every `_Height` binding (and any launch-site decals) in a SerializedFile.</summary>
    public static BodyElevationSampler Build(SerializedFile sf)
    {
        Guard.ThrowIfNull(sf);
        return BuildFromBindings(BodyHeightMapCatalog.ReadAll(sf), LaunchSiteDecalCatalog.ReadAll(sf));
    }

    /// <summary>
    /// Build directly from already-resolved bindings, bypassing the SerializedFile container.
    /// The seam this class's own tests target; also useful to a caller that already has bindings
    /// from elsewhere (e.g. one that also needs them for something else).
    /// </summary>
    public static BodyElevationSampler BuildFromBindings(
        IReadOnlyList<HeightBinding> bindings,
        IReadOnlyList<LaunchSiteDecalBinding>? decals = null)
    {
        Guard.ThrowIfNull(bindings);

        var byName = new Dictionary<string, HeightBinding>(StringComparer.Ordinal);
        foreach (var binding in bindings)
            byName[binding.Map.Name] = binding;

        return new BodyElevationSampler(byName, decals ?? Array.Empty<LaunchSiteDecalBinding>());
    }

    /// <summary>
    /// Mitchell-Netravali bicubic elevation sample in the body-fixed frame (B=1, C=0; plan 008 —
    /// superseded what was originally a nearest-neighbour lookup). Returns false if the body has
    /// no `_Height` binding — callers fall back to the sphere radius, exactly as an
    /// unmodified-radius body does today. Sums over all of the body's instances (Vall stacks two,
    /// docs/14 §7.14.5) using the independently-designed formula from plan 006 §4:
    /// <c>elevation = texel/255 * A + B</c> per instance, where "texel" is now a bicubic-filtered
    /// value rather than one raw byte (see <see cref="SampleOne"/>). This is known to undershoot the
    /// body's true peak (plan 006 §4) — it is not a decoded formula and must not be cited as one.
    /// </summary>
    /// <param name="bodyId">Body id per <see cref="StockBodyConfigGenerator"/>.</param>
    /// <param name="latitudeRadians">Body-fixed latitude, -π/2 (south pole) to +π/2 (north pole).</param>
    /// <param name="longitudeRadians">Body-fixed longitude, wraps at ±π.</param>
    public bool TryGetElevationMetres(int bodyId, double latitudeRadians, double longitudeRadians,
        out double elevationMetres)
    {
        elevationMetres = 0;

        if (!TryGetStoredMapNames(bodyId, out var mapNames))
        {
            // Plan 347: a body with no stored map but a procedural terrain.
            if (!_procedural.ContainsKey(bodyId))
                return false;
            elevationMetres = ApplySiteFlattens(bodyId, latitudeRadians, longitudeRadians, SampleNatural(bodyId, latitudeRadians, longitudeRadians));
            return true;
        }

        bool any = false;
        double total = 0;

        foreach (var mapName in mapNames)
        {
            if (!_bindingsByMapName.TryGetValue(mapName, out var binding))
                continue;
            if (binding.Map.BytesPerTexel != 1)
                continue; // not an elevation map — colour/index/decal maps aren't this query's concern

            total += SampleOne(binding, latitudeRadians, longitudeRadians);
            any = true;
        }

        if (!any)
            return false;

        total = AddDetail(bodyId, latitudeRadians, longitudeRadians, total);
        total = ApplyDecals(bodyId, latitudeRadians, longitudeRadians, total);
        total = ApplySurfaceFloor(bodyId, latitudeRadians, longitudeRadians, total);

        elevationMetres = ApplySiteFlattens(bodyId, latitudeRadians, longitudeRadians, total);
        return true;
    }

    /// <summary>
    /// Blend <paramref name="naturalElevation"/> toward each site's levelled slab. Kept separate
    /// from the sampling above so the natural value is what the slab's own height is taken from -
    /// see <see cref="SiteFlatten"/>.
    /// </summary>
    private double ApplySiteFlattens(
        int bodyId, double latitudeRadians, double longitudeRadians, double naturalElevation)
    {
        if (_flattens.Count == 0)
            return naturalElevation;

        var elevation = naturalElevation;
        foreach (var flatten in _flattens)
        {
            if (flatten.BodyId != bodyId)
                continue;

            var nominalRadius = flatten.BodyRadiusMetres;
            if (nominalRadius <= 0)
                continue;

            var angle = AngularSeparation(
                latitudeRadians, longitudeRadians, flatten.LatitudeRadians, flatten.LongitudeRadians);
            var distance = angle * nominalRadius;
            if (distance >= flatten.OuterRadiusMetres)
                continue;

            // Slab height at the centre: that location's own natural elevation.
            // CentreElevationMetres pins the slab (plan 059 interim, see SiteFlatten); otherwise the
            // centre's own natural elevation sets it.
            var centreElevation = flatten.CentreElevationMetres ?? SampleNatural(
                bodyId, flatten.LatitudeRadians, flatten.LongitudeRadians);

            // The slab is a flat plane tangent at the centre, so its radius grows as sec(angle).
            var cos = System.Math.Cos(angle);
            if (cos <= 1e-12)
                continue;
            var slabElevation = (nominalRadius + centreElevation) / cos - nominalRadius;

            var weight = SiteWeight(flatten, distance);

            elevation = elevation + (slabElevation - elevation) * weight;
        }

        return elevation;
    }

    /// <summary>
    /// The terrain height with the site flattens left out (the maps, detail and decals only; plan 346). A flattened site's own level is taken from this, so it
    /// does not depend on itself. False when the body has no elevation map.
    /// </summary>
    public bool TryGetNaturalElevationMetres(int bodyId, double latitudeRadians, double longitudeRadians, out double elevationMetres)
    {
        elevationMetres = 0;
        if (!UsesStoredMaps(bodyId) && !_procedural.ContainsKey(bodyId)) // plan 347: a map-less body with procedural terrain has a natural ground too
            return false;
        elevationMetres = SampleNatural(bodyId, latitudeRadians, longitudeRadians);
        return true;
    }

    /// <summary>Natural (unflattened) elevation, so a slab's own height does not depend on itself.</summary>
    private double SampleNatural(int bodyId, double latitudeRadians, double longitudeRadians)
    {
        if (!TryGetStoredMapNames(bodyId, out var mapNames))
        {
            // Plan 347: the procedural terrain of a map-less body (decals still apply).
            return _procedural.TryGetValue(bodyId, out var procedural)
                ? ApplyDecals(bodyId, latitudeRadians, longitudeRadians, ApplySurfaceFloor(bodyId, latitudeRadians, longitudeRadians, ProceduralHeight(bodyId, procedural, latitudeRadians, longitudeRadians)))
                : 0;
        }

        double total = 0;
        foreach (var mapName in mapNames)
        {
            if (!_bindingsByMapName.TryGetValue(mapName, out var binding))
                continue;
            if (binding.Map.BytesPerTexel != 1)
                continue;
            total += SampleOne(binding, latitudeRadians, longitudeRadians);
        }

        total = AddDetail(bodyId, latitudeRadians, longitudeRadians, total);
        total = ApplyDecals(bodyId, latitudeRadians, longitudeRadians, total);
        total = ApplySurfaceFloor(bodyId, latitudeRadians, longitudeRadians, total);

        return total;
    }

    private static double SmoothStep(double t)
    {
        if (t <= 0) return 0;
        if (t >= 1) return 1;
        return t * t * (3.0 - 2.0 * t);
    }

    private static double AngularSeparation(double lat1, double lon1, double lat2, double lon2)
    {
        var dLat = lat2 - lat1;
        var dLon = lon2 - lon1;
        var sinLat = System.Math.Sin(dLat / 2);
        var sinLon = System.Math.Sin(dLon / 2);
        var h = sinLat * sinLat
                + System.Math.Cos(lat1) * System.Math.Cos(lat2) * sinLon * sinLon;
        return 2.0 * System.Math.Asin(System.Math.Sqrt(System.Math.Min(1.0, System.Math.Max(0.0, h))));
    }


    /// <summary>
    /// Mitchell-Netravali bicubic elevation sample (B=1, C=0; plan 008), replacing what was a
    /// nearest-neighbour lookup: reads a 4x4 neighbourhood of texels around the fractional sample
    /// point and returns their weighted sum rather than one texel's raw value, so displaced geometry
    /// varies continuously between texels instead of snapping between them. See plan 008 for the
    /// kernel formula, the partition-of-unity property that lets the `A`/`B` conversion be applied
    /// once at the end rather than per-tap, and why this is deliberately not interpolating (does not
    /// reproduce a texel's exact value even when the sample point sits on that texel's centre).
    ///
    /// Row order and longitude origin of the map payload were never independently verified (docs/14
    /// §7.13.1 specifies row-major with no padding but says nothing about which row is north, and
    /// these are not `Texture2D`s so Unity's own convention doesn't apply on its own). This method
    /// originally guessed "row 0 is the north pole, longitude 0 at the U origin" — its own formula,
    /// unrelated to how the mesh/shader side addresses the same bytes.
    ///
    /// <b>Correction (plan 009).</b> That guess was never actually the same convention the
    /// quadsphere mesh and `BodyLOD.shader` use to sample the *same* elevation texture for their own
    /// gradient-normal shading (`Quadsphere.EquirectUv`, `data/Geometry/Quadsphere.cs`) — the two
    /// were derived independently and, on inspection, are exact mirror images of each other on both
    /// axes (`u` negated, `v` inverted). Nothing caught this while only geometry displacement
    /// consumed this method's output, because a mirrored body still displaces "correctly" against
    /// itself. Plan 009's elevation-coloured terrain ramp made it visible for the first time:
    /// colour/displacement (this method) and the shader's own height-gradient bump shading (`i.uv`)
    /// disagreed on where the same terrain feature was. `u`/`v` below now match `EquirectUv`
    /// exactly, so every consumer of the elevation payload — displacement, colour ramp, and
    /// shader-side gradient shading — reads the same texel for the same lat/lon. Whether that
    /// shared convention is locked to <c>EquirectUv</c> (including the +0.5 meridian)
    /// so displacement, colour ramp, and shader shading stay on the same texel.
    /// </summary>
    private double SampleOne(HeightBinding binding, double latitudeRadians, double longitudeRadians)
    {
        var map = binding.Map;

        // Same map convention as every mesh UV: EquirectMap (plan 059 — measured, see there).
        // Shared with the biome lookup (plan 210): u wraps to [0, 1), v clamps (latitude does not wrap).
        var (u, v) = Periapsis.Data.Geometry.EquirectMap.WrappedUv(latitudeRadians, longitudeRadians);

        double fx = u * map.Width - 0.5;
        double fy = v * map.Height - 0.5;

        // stackalloc, not the array-returning overload: this runs per elevation sample on the
        // terrain worker threads (plan 058).
        Span<int> xOffsets = stackalloc int[4];
        Span<int> yOffsets = stackalloc int[4];
        Span<double> xWeights = stackalloc double[4];
        Span<double> yWeights = stackalloc double[4];
        MitchellNetravaliFilter.GetAxisTaps(fx, xOffsets, xWeights);
        MitchellNetravaliFilter.GetAxisTaps(fy, yOffsets, yWeights);

        double weightedSum = 0;

        for (int j = 0; j < 4; j++)
        {
            // Latitude clamps, not wraps — the poles are not a loop (extends the previous
            // single-clamp behaviour to all four y-taps rather than changing its character).
            int tapY = Math.Clamp(yOffsets[j], 0, map.Height - 1);

            for (int i = 0; i < 4; i++)
            {
                // Longitude wraps per tap — a tap can cross the antimeridian seam even when the
                // sample point itself is nowhere near it, at low map widths or near the edge.
                // C#'s `%` can return a negative result for a negative operand, so re-add the
                // width and mod again to land in [0, width).
                int tapX = ((xOffsets[i] % map.Width) + map.Width) % map.Width;

                int index = (tapY * map.Width + tapX) * map.BytesPerTexel;
                byte texel = map.Payload[index];

                weightedSum += texel * xWeights[i] * yWeights[j];
            }
        }

        return weightedSum / 255.0 * binding.A + binding.B + SeaLevelCorrection(binding);
    }

    /// <summary>
    /// Blend the natural elevation toward each covering decal's plateau (plan 066, see
    /// <see cref="DecalCombine"/>): <c>e + α·(plateau − e)</c>. A decal without a combine rule leaves
    /// the elevation alone.
    /// </summary>
    private double ApplyDecals(int bodyId, double latitudeRadians, double longitudeRadians, double elevation)
    {
        for (int di = 0; di < _decals.Count; di++) // indexed: foreach over the interface allocates
        {
            var decal = _decals[di];
            if (decal.BodyId != bodyId || decal.Combine is not { } combine || _mapsReplaced.Contains(bodyId))
                continue;
            if (decal.CoverageWeight(latitudeRadians, longitudeRadians) <= 0)
                continue;
            var alpha = decal.BlendWeight(latitudeRadians, longitudeRadians);
            if (alpha > 0)
                elevation += alpha * (combine.PlateauMetres - elevation);
        }
        return elevation;
    }
}
