// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Data.Tests;
using Periapsis.Sim.Collision;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;
using GVec = Periapsis.Data.Geometry.Vec3d;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 346: the other launch sites and the ground levelled under the placed objects (docs/17 §13.5 to §13.8).
/// </summary>
public class SurfaceSites346Tests
{
    private readonly ITestOutputHelper _out;

    public SurfaceSites346Tests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void RunwaysAndPads_AreToldApart_AndSurfaceObjectSitesAreEverythingButThePadAndTheRunway()
    {
        Assert.True(SpawnSite.Runway.IsRunway());
        Assert.True(SpawnSite.IslandRunway.IsRunway());
        Assert.False(SpawnSite.Pad.IsRunway());
        Assert.False(SpawnSite.CovePad.IsRunway());
        Assert.False(SpawnSite.Pad.IsSurfaceObjectSite());
        Assert.False(SpawnSite.Runway.IsSurfaceObjectSite());
        Assert.All(SurfaceSites.LaunchSites, s => Assert.True(s.Site.IsSurfaceObjectSite()));
        Assert.Equal(new[] { SpawnSite.IslandRunway }, SurfaceSites.LaunchSitesFor(true).Select(s => s.Site).ToArray());
        Assert.Equal(5, SurfaceSites.LaunchSitesFor(false).Count());
        // The text the session stores for a site round-trips through the revert rule.
        foreach (var site in SurfaceSites.LaunchSites.Select(s => s.Site))
            Assert.Equal(site, RevertRule.ResolveSite(site.ToString(), SpawnSite.Pad));
        Assert.True(RevertRule.FromRunway("IslandRunway", SpawnSite.Pad));
        Assert.False(RevertRule.FromRunway("CovePad", SpawnSite.Runway));
    }

    [Fact]
    public void ABoundingSphere_HoldsTheWorld()
    {
        var world = new FacilityCollisionWorld();
        world.AddBox("a", false, -1, null, new Vec3(100, 0, 0), Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ, new Vec3(1, 1, 1));
        world.AddBox("b", false, -1, null, new Vec3(110, 20, 0), Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ, new Vec3(1, 1, 1));
        world.GetBoundingSphere(out var centre, out var radius);
        Assert.True((centre - new Vec3(105, 10, 0)).Magnitude < 1e-9);
        Assert.True(radius >= new Vec3(11, 21, 2).Magnitude * 0.5 - 1e-9);
        new FacilityCollisionWorld().GetBoundingSphere(out var emptyCentre, out var emptyRadius);
        Assert.Equal(0.0, emptyRadius);
        Assert.Equal(Vec3.Zero, emptyCentre);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void TheFlattens_AreTheIslandTheSecondCentreAndTheFourMobilePads_AndTheIslandIsPinnedToItsDeck()
    {
        if (KspCorpus.InstallRoot is not { } root || SharedElevation.Get(root) is not { } catalogue)
            return;
        var records = SurfaceObjectCatalogue.ReadInstall(root)!;
        var flattens = SurfaceSites.Flattens(records, catalogue.Sampler, 5, 600000);
        Assert.Equal(
            new[] { "Cove_Launch_Site", "Crater_Launch_Site", "GlacierLake_Launch_Site", "IslandAirfield", "KSC2", "MahiMahi_Launch_Site" },
            flattens.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray());
        var island = flattens.Single(f => f.Name == "IslandAirfield").Flatten;
        Assert.Equal(SurfaceSites.IslandDeckAltitudeMetres, island.CentreElevationMetres);
        Assert.Equal(SurfaceSites.IslandInnerRadiusMetres, island.InnerRadiusMetres);
        Assert.All(flattens.Where(f => f.Name != "IslandAirfield"), f => Assert.Null(f.Flatten.CentreElevationMetres));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void WithTheFlattensOn_TheGroundUnderTheIslandDeckIsTheDeckPlane_AndFarAwayItIsUntouched()
    {
        // Plan 2218: its own catalogue, because it registers flattens on the sampler; on the shared one every session of the run read them being added.
        if (KspCorpus.InstallRoot is not { } root || Periapsis.Data.Scene.BodyElevationCatalog.Load(root) is not { } catalogue)
            return;
        var sampler = catalogue.Sampler;
        var records = SurfaceObjectCatalogue.ReadInstall(root)!;
        var island = records.Single(r => r.Name == "IslandAirfield");
        var frame = SurfaceSites.FrameOf(island, 600000, sampler)!;

        // The deck plane's height at the origin's direction, and the deck's own height at the spawn point.
        var deckAtOrigin = frame.LocalToBodyFixed((0, SurfaceSites.IslandDeckLocalHeightMetres, 0)).Length - 600000;
        Assert.InRange(deckAtOrigin, SurfaceSites.IslandDeckAltitudeMetres - 1e-6, SurfaceSites.IslandDeckAltitudeMetres + 1e-6);

        var farPoint = frame.LocalToBodyFixed((0, 0, 4000));
        var (farLat, farLon) = SurfaceObjectFrames.ElevationLatLon(new GVec(farPoint.X, farPoint.Y, farPoint.Z));
        sampler.TryGetElevationMetres(5, farLat, farLon, out var farBefore);

        foreach (var (_, flatten) in SurfaceSites.Flattens(records, sampler, 5, 600000))
            sampler.AddSiteFlatten(flatten);

        // Under the deck (the spawn point and the deck's far corners), the ground is the deck's plane, as a flat tangent slab: within 0.05 m of the plane at that spot.
        foreach (var local in new (double X, double Z)[] { (-277, -66.2), (-100, -150), (-600, -350), (500, -300) })
        {
            var onDeck = frame.LocalToBodyFixed((local.X, SurfaceSites.IslandDeckLocalHeightMetres, local.Z));
            var (lat, lon) = SurfaceObjectFrames.ElevationLatLon(new GVec(onDeck.X, onDeck.Y, onDeck.Z));
            Assert.True(sampler.TryGetElevationMetres(5, lat, lon, out var ground));
            var planeHeight = onDeck.Length - 600000;
            _out.WriteLine($"deck point {local}: ground {ground:F3}, deck plane {planeHeight:F3}");
            Assert.InRange(ground - planeHeight, -0.05, 0.05);
        }
        sampler.TryGetElevationMetres(5, farLat, farLon, out var farAfter);
        Assert.Equal(farBefore, farAfter, 6);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void ARunwaySpawn_StandsOnTheDeck_FacingEast()
    {
        if (KspCorpus.InstallRoot is not { } root || SurfaceObjectSource.Open(root) is not { } source)
            return;
        var island = source.Records.Single(r => r.Name == "IslandAirfield");
        var frame = SurfaceSites.FrameOf(island, 600000, null)!;
        var marker = SurfaceObjectSource.FindMarker(source.Extract(island).RootNode!, "SpawnPoint")!;
        var at = frame.LocalToBodyFixed(marker.Position);
        var along = frame.LocalDirectionToBodyFixed(marker.AxisX);
        var geographic = SpaceCentreSiteFrame.Create(at, (0, 0, 0));
        var heading = geographic.HeadingDegrees(along);
        _out.WriteLine($"island spawn heading {heading:F2}, height above the datum {at.Length - 600000:F2}");
        // The reference reading of the original's terrain (OBS-2026-10-03, [P]) gives the island spawn point at (-1.529275, -71.885305); the stored vector's direction,
        // the heading rule and the marker's pose in the object put it there without having been fitted to it: the marker is 270 m from the object's origin.
        var latitude = System.Math.Asin(at.Z / at.Length) * 180.0 / System.Math.PI;
        var longitude = System.Math.Atan2(at.Y, at.X) * 180.0 / System.Math.PI;
        _out.WriteLine($"island spawn at {latitude:F6}, {longitude:F6}");
        Assert.InRange(latitude, -1.529275 - 0.0005, -1.529275 + 0.0005);
        Assert.InRange(longitude, -71.885305 - 0.0005, -71.885305 + 0.0005);
        Assert.InRange(heading, 89.0, 90.2);
        // The marker is 0.24 m above the deck, and the deck plane is tangent at the origin 222 m away (0.04 m of curvature).
        Assert.InRange(at.Length - 600000, SurfaceSites.IslandDeckAltitudeMetres + 0.2, SurfaceSites.IslandDeckAltitudeMetres + 0.45);
    }
}
