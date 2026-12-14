// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Sim.Frames;
using GVec = Periapsis.Data.Geometry.Vec3d;

namespace Periapsis.Sim.Presentation;

/// <summary>One place a craft can launch from besides the space centre's pad and runway (plan 346, docs/17 §13.6).</summary>
/// <param name="Site">The site's identity (what <see cref="DemoFreePlaySession.PrimaryLaunchSite"/> stores).</param>
/// <param name="LabelKey">The own-text key of what the craft picker shows (<see cref="Label"/> reads it in the player's language).</param>
/// <param name="ObjectName">The placed object that carries the spawn marker (a data literal).</param>
/// <param name="MarkerName">The marker node's name (a data literal).</param>
/// <param name="IsRunway">A runway (the craft lies level, nose along the strip) or a pad (it stands on its tail).</param>
/// <param name="NoseAlongMarkerX">For a runway: +1 when the craft's nose points along the marker's x axis, -1 against it (the strip is along that axis, docs/17 §13.5).</param>
public sealed record SurfaceLaunchSite(SpawnSite Site, string LabelKey, string ObjectName, string MarkerName, bool IsRunway, double NoseAlongMarkerX = 1.0)
{
    /// <summary>What the craft picker shows, in the player's language.</summary>
    public string Label => Periapsis.Data.Localization.OwnText.Get(LabelKey);
}

/// <summary>
/// The placed surface objects' sim-side rules (plan 346): which of them level the ground under them, and which are launch sites. Everything here
/// is derived from the install's records (docs/17 §13); the numbers named below are measurements of the shipped geometry, with their sources.
/// </summary>
public static class SurfaceSites
{
    /// <summary>The launch sites besides the space centre's, in the order the craft picker lists them.</summary>
    public static readonly IReadOnlyList<SurfaceLaunchSite> LaunchSites = new[]
    {
        // The marker's +x axis is the take-off heading, as on the space centre's runway (End09: x axis (1, 0, 0), End27: (-1, 0, 0), docs/17 §13.6): east, 89.6 degrees.
        new SurfaceLaunchSite(SpawnSite.IslandRunway, "#PERI_l4_site_island", "IslandAirfield", "SpawnPoint", true),
        new SurfaceLaunchSite(SpawnSite.SecondaryPad, "#PERI_l4_site_ksc2", "KSC2", "ZZZZZZZship_spawn", false),
        new SurfaceLaunchSite(SpawnSite.CovePad, "#PERI_l4_site_cove", "Cove_Launch_Site", "SpawnPoint", false),
        new SurfaceLaunchSite(SpawnSite.GlacierLakePad, "#PERI_l4_site_glacier", "GlacierLake_Launch_Site", "SpawnPoint", false),
        new SurfaceLaunchSite(SpawnSite.MahiMahiPad, "#PERI_l4_site_mahimahi", "MahiMahi_Launch_Site", "SpawnPoint", false),
        new SurfaceLaunchSite(SpawnSite.CraterPad, "#PERI_l4_site_crater", "Crater_Launch_Site", "SpawnPoint", false),
    };

    /// <summary>The launch sites a building offers: pads for the assembly building, runways for the spaceplane hangar.</summary>
    public static IEnumerable<SurfaceLaunchSite> LaunchSitesFor(bool runway) => LaunchSites.Where(s => s.IsRunway == runway);

    /// <summary>
    /// Plan 2332 (slice O): the sites a building offers on the home body, when the surface objects are known: only a site whose object has a record on
    /// that body (a planet pack's template removes some, and a removed object is not a place to launch from). Null <paramref name="records"/> offers all, as
    /// <see cref="LaunchSitesFor(bool)"/> does.
    /// </summary>
    public static IEnumerable<SurfaceLaunchSite> LaunchSitesFor(bool runway, IReadOnlyList<SurfaceObjectRecord>? records, int homeBodyId)
    {
        if (records is null)
            return LaunchSitesFor(runway);
        return LaunchSitesFor(runway).Where(s => records.Any(r => r.BodyId == homeBodyId && r.Name == s.ObjectName));
    }

    /// <summary>The definition of a site, or null for the space centre's own.</summary>
    public static SurfaceLaunchSite? Find(SpawnSite site) => LaunchSites.FirstOrDefault(s => s.Site == site);

    /// <summary>
    /// Height of the island airfield's flat deck above the object's origin, in the object's own metres: the 2,248 of 2,617 vertices of the ground
    /// mesh above 14 m all sit at 17.87 (docs/17 §13.5).
    /// </summary>
    public const double IslandDeckLocalHeightMetres = 17.87;

    /// <summary>
    /// Altitude of the island airfield's deck above the datum: the terrain height at its spawn point in the reference reading of the terrain
    /// (114.927 m, <c>observations/OBS-2026-10-03-launch-site-terrain-heights.md</c>) less the point's 0.24 m above the deck (docs/17 §13.5). <c>[P]</c>: that record's
    /// provenance caps it. The airfield stands at this height and the ground is levelled to it, whatever the terrain model gives there.
    /// </summary>
    public const double IslandDeckAltitudeMetres = 114.69;

    /// <summary>
    /// Radius (m) inside which the island deck's ground is levelled, and by which it has blended back. The deck's flat top spans x -684 to 573 and z -400 to 19
    /// from the object's origin (docs/17 §13.5), so its farthest corner is 792 m out. The level is the plane the deck lies in, tangent at the origin: the object's own
    /// plane, so terrain and deck are one surface (the terrain is drawn <see cref="DemoFreePlaySession.SiteTerrainRenderDropMetres"/> lower, as the space centre's is).
    /// The install's collider covers only part of the deck (its flat part ends 85 m east of the spawn point): the rest of the take-off run is the terrain, as in play.
    /// </summary>
    public const double IslandInnerRadiusMetres = 800.0, IslandOuterRadiusMetres = 1100.0;

    /// <summary>Levelled radii for the second space centre (its buildings spread over about 1.1 km) and for a mobile launch pad.</summary>
    public const double SecondaryInnerRadiusMetres = 1300.0, SecondaryOuterRadiusMetres = 1800.0,
        MobilePadInnerRadiusMetres = 120.0, MobilePadOuterRadiusMetres = 300.0;

    /// <summary>True for the four mobile launch pads, which share one prefab.</summary>
    public static bool IsMobilePad(string objectName) =>
        objectName is "Cove_Launch_Site" or "GlacierLake_Launch_Site" or "MahiMahi_Launch_Site" or "Crater_Launch_Site";

    /// <summary>
    /// The mobile pad's deck as a ground slab, in the object's own metres: the deck mesh (<c>floor2 1</c>, 1,362 vertices) spans x -11 to 11, z -15 to 7, with its top
    /// at y 1.23 under the spawn marker; no collider covers it (the prefab's boxes are the side block, the ladders and the ramp: docs/17 §13.6), so the sim gives it one:
    /// a 0.5 m slab, 22 m square about the deck's middle, tagged ground like the runway's.
    /// </summary>
    public static readonly (double X, double Y, double Z) MobilePadDeckCentreLocal = (0.0, 0.98, -4.0);

    /// <summary>Half extents of <see cref="MobilePadDeckCentreLocal"/>'s slab along the object's x, y and z.</summary>
    public static readonly (double X, double Y, double Z) MobilePadDeckHalfExtents = (11.0, 0.25, 11.0);

    /// <summary>
    /// The ground a surface object stands on: the terrain with the site flattens left out, so a levelled site is levelled at the height the ground
    /// had there and the object does not depend on its own flatten. Zero (the datum) on a body without an elevation map.
    /// </summary>
    public static SurfaceObjectFrames.GroundHeight NaturalGround(BodyElevationSampler? sampler, int bodyId) =>
        (lat, lon) => sampler is not null && sampler.TryGetNaturalElevationMetres(bodyId, lat, lon, out var h) ? h : 0.0;

    /// <summary>The frame of a record on a body, standing on the natural ground; null when it has no place.</summary>
    public static SpaceCentreSiteFrame? FrameOf(SurfaceObjectRecord record, double bodyRadiusMetres, BodyElevationSampler? sampler) =>
        SurfaceObjectFrames.Create(record, bodyRadiusMetres, NaturalGround(sampler, record.BodyId),
            record.Name == "IslandAirfield" ? IslandDeckAltitudeMetres - IslandDeckLocalHeightMetres : null);

    /// <summary>
    /// The levelled sites to register on the sampler (plan 346): the island airfield (its deck's plane), the second space centre and the mobile pads
    /// (the ground height at the object, which is where the object stands).
    /// </summary>
    /// <param name="records">The surface objects.</param>
    /// <param name="sampler">The sampler the flattens go on (read for the natural ground).</param>
    /// <param name="bodyId">The body whose objects are levelled (the pad's body).</param>
    /// <param name="bodyRadiusMetres">That body's datum radius.</param>
    public static IReadOnlyList<(string Name, BodyElevationSampler.SiteFlatten Flatten)> Flattens(
        IEnumerable<SurfaceObjectRecord> records, BodyElevationSampler sampler, int bodyId, double bodyRadiusMetres)
    {
        var result = new List<(string, BodyElevationSampler.SiteFlatten)>();
        foreach (var record in records)
        {
            if (record.BodyId != bodyId)
                continue;
            var (inner, outer) = record.Name switch
            {
                "IslandAirfield" => (IslandInnerRadiusMetres, IslandOuterRadiusMetres),
                "KSC2" => (SecondaryInnerRadiusMetres, SecondaryOuterRadiusMetres),
                "Cove_Launch_Site" or "GlacierLake_Launch_Site" or "MahiMahi_Launch_Site" or "Crater_Launch_Site" => (MobilePadInnerRadiusMetres, MobilePadOuterRadiusMetres),
                _ => (0.0, 0.0),
            };
            if (outer <= 0 || FrameOf(record, bodyRadiusMetres, sampler) is not { } frame)
                continue;

            // The flatten sits on the object's own place. The island's is pinned to its deck's plane (the deck's height above the datum, at the origin's direction); every
            // other is the ground height at the object, which is what the object stands on.
            double? pinned = record.Name == "IslandAirfield" ? IslandDeckAltitudeMetres : null;
            var (latitude, elevationLongitude) = SurfaceObjectFrames.ElevationLatLon(frame.AnchorBodyFixed);
            result.Add((record.Name, new BodyElevationSampler.SiteFlatten(
                BodyId: bodyId,
                LatitudeRadians: latitude,
                LongitudeRadians: elevationLongitude,
                BodyRadiusMetres: bodyRadiusMetres,
                InnerRadiusMetres: inner,
                OuterRadiusMetres: outer,
                RenderDropMetres: DemoFreePlaySession.SiteTerrainRenderDropMetres,
                CentreElevationMetres: pinned)));
        }
        return result;
    }
}
