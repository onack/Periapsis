// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Presentation;

/// <summary>The surface site a craft launches from. The names are what <see cref="DemoFreePlaySession.PrimaryLaunchSite"/> stores.</summary>
public enum SpawnSite
{
    /// <summary>The launch pad (standing on its tail).</summary>
    Pad,

    /// <summary>The runway (lying level, nose along the strip).</summary>
    Runway,

    /// <summary>The island airfield's runway (plan 346).</summary>
    IslandRunway,

    /// <summary>The second space centre's launch pad (plan 346).</summary>
    SecondaryPad,

    /// <summary>A mobile launch pad (plan 346).</summary>
    CovePad,

    /// <summary>A mobile launch pad (plan 346).</summary>
    GlacierLakePad,

    /// <summary>A mobile launch pad (plan 346).</summary>
    MahiMahiPad,

    /// <summary>A mobile launch pad (plan 346).</summary>
    CraterPad,
}

/// <summary>What kind of ground a <see cref="SpawnSite"/> is (plan 346).</summary>
public static class SpawnSites
{
    /// <summary>True for a runway: the craft lies level with its nose along the strip.</summary>
    public static bool IsRunway(this SpawnSite site) => site is SpawnSite.Runway or SpawnSite.IslandRunway;

    /// <summary>True for a place the space centre's own pad and runway do not cover: its spawn is resolved from the placed surface objects.</summary>
    public static bool IsSurfaceObjectSite(this SpawnSite site) => site is not (SpawnSite.Pad or SpawnSite.Runway);
}

/// <summary>What <see cref="DemoFreePlaySession.TrySpawnCraftAtSite"/> did.</summary>
/// <param name="Spawned">False when the craft could not be loaded.</param>
/// <param name="Site">The site actually used; meaningful only when <paramref name="Spawned"/>.</param>
/// <param name="RunwayFellBack">True when the runway was requested but the body gave no runway, so the pad was used.</param>
/// <param name="Obstructed">Plan 796: the vessels standing on the site, when that is why nothing spawned (nothing was changed); null or empty otherwise.</param>
public readonly record struct SiteSpawnResult(bool Spawned, SpawnSite Site, bool RunwayFellBack, IReadOnlyList<LaunchObstruction>? Obstructed = null);

public sealed partial class DemoFreePlaySession
{
    /// <summary>
    /// Plan 417: where the pad's and the runway's markers stand at the levels the buildings are built at (set by the head once the space centre is built, and again when a building is upgraded).
    /// A runway launch starts on that strip; null falls back to the measured level-3 strip (<see cref="StockRunwayLatitudeDegrees"/>).
    /// </summary>
    public RunwaySiteMarkers? RunwayMarkers { get; set; }

    /// <summary>
    /// Plan 484: the launch sites the tracking station marks on the home body (set by the head, which has the install's placed objects; <see cref="LaunchSiteMarkers.Build"/>). Empty until set. The head makes the
    /// same list the craft picker offers.
    /// </summary>
    public IReadOnlyList<LaunchSiteMarker> StationLaunchSites { get; set; } = Array.Empty<LaunchSiteMarker>();

    /// <summary>
    /// Runway spawn position and nose for the pad body, resolved with the same functions the bootstrap uses for a first
    /// launch (<see cref="ResolveRunwayBodyFixedPosition"/>, <see cref="ResolveRunwayNoseBodyFixed"/>). False when the body is
    /// not in <paramref name="bodies"/> or has no equatorial radius.
    /// </summary>
    public static bool TryResolveRunwaySpawn(
        IEnumerable<BodyRecord> bodies,
        int padBodyId,
        BodyElevationSampler? elevationSampler,
        out Vec3 spawn,
        out Vec3 nose)
    {
        spawn = default;
        nose = default;
        foreach (var b in bodies)
        {
            if (b.Id != padBodyId)
                continue;
            if (b.EquatorialRadius is not > 0)
                return false;
            spawn = ResolveRunwayBodyFixedPosition(b, elevationSampler);
            nose = ResolveRunwayNoseBodyFixed(spawn, b);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Replace the world with a craft at a named launch site: the pad, or the runway of this session's pad body (read from
    /// <see cref="World"/> and <see cref="ElevationSampler"/>). A runway the body cannot give falls back to the pad and says so
    /// in the result. Sets <see cref="PrimaryLaunchSite"/> to the site used. <paramref name="place"/> is the resolved body-fixed spawn of a surface-object site
    /// (plan 346).
    /// </summary>
    public SiteSpawnResult TrySpawnCraftAtSite(
        string absoluteCraftPath,
        PartCatalogue? catalogue,
        IReadOnlyDictionary<string, double>? resourceDensities,
        SpawnSite requested,
        (Vec3 Surface, Vec3? Nose)? place = null)
    {
        // Plan 796: a vessel standing on the site refuses the launch (the head offers to recover it); nothing is changed.
        if (LaunchObstructionsAt(ResolveLaunchPoint(requested, place)) is { Count: > 0 } blocked)
            return new SiteSpawnResult(false, requested, false, blocked);

        // Plan 346: a surface-object site brings its own resolved place (the head has the install's records); without one it falls back to the pad.
        if (requested.IsSurfaceObjectSite())
        {
            if (place is { } resolved && TrySpawnCraftOnSurface(absoluteCraftPath, catalogue, resourceDensities, resolved.Surface, resolved.Nose))
            {
                PrimaryLaunchSite = requested.ToString();
                return new SiteSpawnResult(true, requested, false);
            }
            return place is null && TrySpawnCraftOnSurface(absoluteCraftPath, catalogue, resourceDensities, null, null)
                ? new SiteSpawnResult(true, SpawnSite.Pad, requested.IsRunway())
                : new SiteSpawnResult(false, SpawnSite.Pad, false);
        }

        Vec3? surface = null;
        Vec3? nose = null;
        var fellBack = false;
        if (requested == SpawnSite.Runway)
            fellBack = !TryResolveRunway(out surface, out nose);

        if (!TrySpawnCraftOnSurface(absoluteCraftPath, catalogue, resourceDensities, surface, nose))
            return new SiteSpawnResult(false, SpawnSite.Pad, fellBack);

        var used = surface is not null ? SpawnSite.Runway : SpawnSite.Pad;
        PrimaryLaunchSite = used.ToString();
        return new SiteSpawnResult(true, used, fellBack);
    }

    /// <summary>The runway's spawn point and nose (the strip of the buildings' levels, else the measured one); false when the body gives none.</summary>
    private bool TryResolveRunway(out Vec3? surface, out Vec3? nose)
    {
        surface = null;
        nose = null;
        // Plan 417: the strip of the levels the buildings stand at, when the head gave their markers; else the measured level-3 strip.
        if (RunwayMarkers is { } markers)
        {
            var (markerSpawn, markerNose) = RunwayStripRules.SpawnOf(RunwayStripRules.Resolve(PadBodyFixedPosition, markers), RunwaySpawnClearanceMetres);
            surface = markerSpawn;
            nose = markerNose;
            return true;
        }
        if (TryResolveRunwaySpawn(World.Bodies, PadBodyId, ElevationSampler, out var runwayPos, out var runwayNose))
        {
            surface = runwayPos;
            nose = runwayNose;
            return true;
        }
        return false;
    }

    /// <summary>Plan 796: the body-fixed point a launch from <paramref name="site"/> stands at (the pad when the site cannot be resolved, as the launch itself falls back).</summary>
    private Vec3 ResolveLaunchPoint(SpawnSite site, (Vec3 Surface, Vec3? Nose)? place)
    {
        if (site.IsSurfaceObjectSite())
            return place?.Surface ?? PadBodyFixedPosition;
        return site == SpawnSite.Runway && TryResolveRunway(out var surface, out _) && surface is { } point ? point : PadBodyFixedPosition;
    }

    /// <summary>Plan 796: the vessels standing on <paramref name="site"/> now (empty when it is clear); a launch there is refused while any stands.</summary>
    public IReadOnlyList<LaunchObstruction> LaunchObstructionsAtSite(SpawnSite site, (Vec3 Surface, Vec3? Nose)? place = null) =>
        LaunchObstructionsAt(ResolveLaunchPoint(site, place));

    /// <summary>Plan 796: recovers what stands on <paramref name="site"/> (the player agreed). Null when it is clear now, else why it could not be cleared.</summary>
    public string? ClearLaunchSite(SpawnSite site, (Vec3 Surface, Vec3? Nose)? place = null) =>
        ClearLaunchPoint(ResolveLaunchPoint(site, place));
}
