// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using GVec = Periapsis.Data.Geometry.Vec3d;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 262: the space-centre site frame. The expectations are independent of the implementation: east and north come from
/// cross products with the pole, and the runway numbers are marker offsets read from the install (docs/17 §7.1), written out here.
/// </summary>
public class SpaceCentreSiteFrameTests
{
    // The sim's pad position as latitude/longitude (DemoFreePlaySession.StockPad*Degrees) at a radius a little above the surface.
    private const double PadLatitudeDegrees = -0.096910;
    private const double PadLongitudeDegrees = -74.557674;
    private const double PadRadiusMetres = 600_140.0;

    // Tier-3 pad marker in the site: LaunchPad node (450, 24.8, 0) turned 90 degrees about y, marker (0, 4.9, -2.64) in LaunchPadLevel4.
    private static readonly (double X, double Y, double Z) PadMarkerLocal = (447.36, 29.70, 0.0);

    // Tier-3 runway ends in the site (docs/17 §7.1: node (-150, 24.8, 490.75) turned 90 degrees about y; End09 (-6.13, 0.14, -1153.03),
    // End27 (-5.95, 0.06, 1274.73) inside RunwayLevel3).
    private static readonly (double X, double Y, double Z) End09Local = (-1303.03, 24.94, 496.88);
    private static readonly (double X, double Y, double Z) End27Local = (1124.73, 24.86, 496.70);

    private static GVec Cartesian(double latitudeDegrees, double longitudeDegrees, double radius)
    {
        var lat = latitudeDegrees * Math.PI / 180.0;
        var lon = longitudeDegrees * Math.PI / 180.0;
        return new GVec(radius * Math.Cos(lat) * Math.Cos(lon), radius * Math.Cos(lat) * Math.Sin(lon), radius * Math.Sin(lat));
    }

    private static SpaceCentreSiteFrame PadFrame() =>
        SpaceCentreSiteFrame.Create(Cartesian(PadLatitudeDegrees, PadLongitudeDegrees, PadRadiusMetres), PadMarkerLocal);

    private static void AssertNear(GVec expected, GVec actual, double tolerance, string what)
    {
        var d = (expected - actual).Length;
        Assert.True(d < tolerance, $"{what}: expected ({expected.X:F6}, {expected.Y:F6}, {expected.Z:F6}), got ({actual.X:F6}, {actual.Y:F6}, {actual.Z:F6}), off by {d:E3}");
    }

    [Fact]
    public void Axes_AreOrthonormal_AndEastNorthUpIsRightHanded()
    {
        var f = PadFrame();
        Assert.True(Math.Abs(f.East.Length - 1) < 1e-12);
        Assert.True(Math.Abs(f.North.Length - 1) < 1e-12);
        Assert.True(Math.Abs(f.Up.Length - 1) < 1e-12);
        Assert.True(Math.Abs(f.East.Dot(f.North)) < 1e-12);
        Assert.True(Math.Abs(f.East.Dot(f.Up)) < 1e-12);
        Assert.True(Math.Abs(f.North.Dot(f.Up)) < 1e-12);
        AssertNear(f.Up, f.East.Cross(f.North), 1e-12, "east x north = up");
        // Plan 2218 merge: up is the radial direction at the anchor (was Up_IsTheRadialDirectionAtTheAnchor).
        Up_IsTheRadialDirectionAtTheAnchor();
    }

    private static void Up_IsTheRadialDirectionAtTheAnchor()
    {
        var anchor = Cartesian(PadLatitudeDegrees, PadLongitudeDegrees, PadRadiusMetres);
        var f = SpaceCentreSiteFrame.Create(anchor, PadMarkerLocal);
        AssertNear(anchor * (1.0 / anchor.Length), f.Up, 1e-12, "up = radial");
    }

    [Fact]
    public void EastAndNorth_MatchTheirDefinitionByCrossProductWithThePole()
    {
        var f = PadFrame();
        var pole = new GVec(0, 0, 1);
        // East is perpendicular to both the pole and the radial, and points the way longitude increases (+Y at longitude 0).
        var expectedEast = pole.Cross(f.Up).Normalized();
        AssertNear(expectedEast, f.East, 1e-12, "east");
        // North is the horizontal direction toward the pole: the pole with its radial part removed.
        var towardPole = (pole - f.Up * pole.Dot(f.Up)).Normalized();
        AssertNear(towardPole, f.North, 1e-12, "north");

        // Spot values for lat -0.0969, lon -74.5577: east is mostly +X-ish/+Y (sin/cos of the longitude), north mostly +Z.
        Assert.Equal(-Math.Sin(PadLongitudeDegrees * Math.PI / 180.0), f.East.X, 1e-12);
        Assert.Equal(Math.Cos(PadLongitudeDegrees * Math.PI / 180.0), f.East.Y, 1e-12);
        Assert.True(f.North.Z > 0.99999);
    }

    [Fact]
    public void TheAnchorMapsToItself_AndLocalToBodyFixedRoundTrips()
    {
        var anchor = Cartesian(PadLatitudeDegrees, PadLongitudeDegrees, PadRadiusMetres);
        var f = SpaceCentreSiteFrame.Create(anchor, PadMarkerLocal);
        AssertNear(anchor, f.LocalToBodyFixed(PadMarkerLocal), 1e-9, "marker -> anchor");

        var p = (X: -200.0, Y: 24.8, Z: 0.0);
        var back = f.BodyFixedToLocal(f.LocalToBodyFixed(p));
        Assert.True(Math.Abs(back.X - p.X) < 1e-9 && Math.Abs(back.Y - p.Y) < 1e-9 && Math.Abs(back.Z - p.Z) < 1e-9);
    }

    [Fact]
    public void LocalAxes_AreEastUpNorth_AndTheMapIsAMirror()
    {
        var f = PadFrame();
        AssertNear(f.East, f.LocalDirectionToBodyFixed((1, 0, 0)), 1e-15, "site +X");
        AssertNear(f.Up, f.LocalDirectionToBodyFixed((0, 1, 0)), 1e-15, "site +Y");
        AssertNear(f.North, f.LocalDirectionToBodyFixed((0, 0, 1)), 1e-15, "site +Z");

        // Determinant of the map's matrix: the triple product of the images of x, y, z. -1 means the prefab numbers are left-handed
        // against the body-fixed frame (the reflection the .mu import takes).
        var determinant = f.LocalDirectionToBodyFixed((1, 0, 0)).Dot(
            f.LocalDirectionToBodyFixed((0, 1, 0)).Cross(f.LocalDirectionToBodyFixed((0, 0, 1))));
        Assert.Equal(-1.0, determinant, 1e-12);
    }

    private static void TheRunway_FromEnd09ToEnd27_HeadsEast_AndIsAbout2428MetresLong()
    {
        var f = PadFrame();
        var d = f.LocalToBodyFixed(End27Local) - f.LocalToBodyFixed(End09Local);
        var heading = f.HeadingDegrees(d);
        Assert.InRange(heading, 90.0 - 0.5, 90.0 + 0.5);
        Assert.InRange(d.Length, 2427.0, 2428.5);
    }

    [Fact]
    public void TheRunway_heads_east_and_the_pad_lies_east_of_the_assembly_building_with_the_runway_north_of_it()
    {
        // Plan 2218 merge: the pad check (was ThePad_LiesEastOfTheAssemblyBuilding_AndTheRunwayNorthOfThePad) runs after the runway's.
        TheRunway_FromEnd09ToEnd27_HeadsEast_AndIsAbout2428MetresLong();
        ThePad_LiesEastOfTheAssemblyBuilding_AndTheRunwayNorthOfThePad();
    }

    private static void ThePad_LiesEastOfTheAssemblyBuilding_AndTheRunwayNorthOfThePad()
    {
        var f = PadFrame();
        var vab = f.LocalToBodyFixed((-200.0, 24.8, 0.0));
        var pad = f.LocalToBodyFixed(PadMarkerLocal);
        var heading = f.HeadingDegrees(pad - vab);
        Assert.InRange(heading, 90.0 - 0.5, 90.0 + 0.5);

        var threshold = f.LocalToBodyFixed(End09Local);
        Assert.True((threshold - pad).Dot(f.North) > 400.0, "the runway threshold is hundreds of metres north of the pad");
    }

    [Fact]
    public void AtAPole_EastAndNorthAreUndefined()
    {
        Assert.Throws<ArgumentException>(() => SpaceCentreSiteFrame.Create(new GVec(0, 0, 600_000), (0, 0, 0)));
        Assert.Throws<ArgumentException>(() => SpaceCentreSiteFrame.Create(new GVec(0, 0, 0), (0, 0, 0)));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void FromTheInstall_TheRunwayMarkersAndThePadMarkerAgreeWithTheLiteralsAbove()
    {
        if (KspCorpus.InstallRoot == null)
            return;
        var source = FacilitySiteSource.Open(KspCorpus.InstallRoot);
        if (source == null)
            return;

        Assert.True(source.TryGetSpawnMarkerSiteOffset("LaunchPad", 3, "LaunchPad_spawn", null, out var pad));
        Assert.True(source.TryGetSpawnMarkerSiteOffset("Runway", 3, "SpawnPoint", "End09", out var end09));
        Assert.True(source.TryGetSpawnMarkerSiteOffset("Runway", 3, "SpawnPoint", "End27", out var end27));
        Assert.Equal(PadMarkerLocal.X, pad.X, 0.02);
        Assert.Equal(PadMarkerLocal.Y, pad.Y, 0.02);
        Assert.Equal(PadMarkerLocal.Z, pad.Z, 0.02);
        Assert.Equal(End09Local.X, end09.X, 0.05);
        Assert.Equal(End09Local.Z, end09.Z, 0.05);
        Assert.Equal(End27Local.X, end27.X, 0.05);
        Assert.Equal(End27Local.Z, end27.Z, 0.05);

        // Built from the install's own numbers, the runway still heads east.
        var f = SpaceCentreSiteFrame.Create(Cartesian(PadLatitudeDegrees, PadLongitudeDegrees, PadRadiusMetres), pad);
        var d = f.LocalToBodyFixed(end27) - f.LocalToBodyFixed(end09);
        Assert.InRange(f.HeadingDegrees(d), 90.0 - 0.5, 90.0 + 0.5);
    }

    [Fact]
    public void SwappedAxes_GiveTheUnityAnchorBasis_WithoutAYawCorrection()
    {
        // Plan 294: the Unity head builds the anchor with LookRotation(forward = north, up = up) on the Z-up to Y-up swapped
        // axes. Unity's LookRotation puts right = cross(up, forward) (left-handed component formula), and the swap mirrors, so
        // for the basis to be (east, up, north) that cross product must be the swapped east exactly.
        var f = PadFrame();
        static (double X, double Y, double Z) Swap(GVec v) => (v.X, v.Z, v.Y);
        var up = Swap(f.Up);
        var fwd = Swap(f.North);
        var right = (X: up.Y * fwd.Z - up.Z * fwd.Y, Y: up.Z * fwd.X - up.X * fwd.Z, Z: up.X * fwd.Y - up.Y * fwd.X);
        var east = Swap(f.East);
        Assert.True(Math.Abs(right.X - east.X) < 1e-12 && Math.Abs(right.Y - east.Y) < 1e-12 && Math.Abs(right.Z - east.Z) < 1e-12,
            $"cross(up, north) {right} vs east {east}");
        // East is true east: horizontal, no pole component, pointing toward increasing longitude.
        Assert.Equal(0.0, f.East.Z, 12);
        Assert.True(f.East.Dot(new GVec(-Math.Sin(f.LongitudeRadians), Math.Cos(f.LongitudeRadians), 0)) > 1 - 1e-12);
    }
}
