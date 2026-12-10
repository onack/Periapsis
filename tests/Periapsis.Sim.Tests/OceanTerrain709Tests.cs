// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Math;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 709: the home body's terrain with this project's procedural relief. Land (the elevation map at or over sea level) is never drawn under the
/// sea, and the sea keeps its map height (the relief used to lift a map sea into land with puddles, and dip a low desert under the water).
/// </summary>
public class OceanTerrain709Tests
{
    private const double D = System.Math.PI / 180;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Home_body_land_never_dips_under_the_sea_and_the_sea_is_not_raised()
    {
        if (Periapsis.Data.Tests.KspCorpus.InstallRoot is not { } root) return;
        var plain = BodyElevationCatalog.Load(root)!.Sampler;
        var relief = BodyElevationCatalog.Load(root)!.Sampler;
        relief.SetTerrainDetail(5, new TerrainDetail(256));
        int land = 0, sea = 0;
        // Plan 2218: a quarter of the points of the first grid (0.07 by 0.11 degrees, 7.5 million points twice); still 1.9 million, and the steps stay off the map's own pixel grid.
        for (double lat = -80; lat <= 80; lat += 0.14)
            for (double lon = -180; lon < 180; lon += 0.22)
            {
                plain.TryGetElevationMetres(5, lat * D, lon * D, out var map);
                relief.TryGetElevationMetres(5, lat * D, lon * D, out var drawn);
                if (map >= 0)
                {
                    land++;
                    Assert.True(drawn >= map - 1e-9, $"lat {lat:F2} lonE {lon:F2}: land {map:F2} m drawn at {drawn:F2} m");
                }
                else
                {
                    sea++;
                    Assert.True(System.Math.Abs(drawn - map) < 1e-9, $"lat {lat:F2} lonE {lon:F2}: sea {map:F2} m drawn at {drawn:F2} m");
                }
            }
        Assert.True(land > 100_000 && sea > 100_000, $"land {land}, sea {sea}");
    }

    [Fact]
    public void Camera_clearance_leaves_a_camera_under_the_sea_alone()
    {
        // The head measures the camera's height over the drawn ground (the sea bed), not over the sea: 10 m under a sea 50 m deep is 40 m of clear water.
        var sea = new Vec3(0, 0, 50);
        Func<Vec3, double> aboveGround = p => p.Z; // the bed is the plane z = 0; the sea surface is at z = 50
        var target = new Vec3(0, 0, 45);
        var desired = new Vec3(10, 0, 40);
        var allowed = CameraClearance.Constrain(target, desired, new Vec3(0, 0, 1), aboveGround, null);
        Assert.True((allowed - desired).Magnitude < 1e-9);
        Assert.True(allowed.Z < sea.Z);
        // The bed still holds it: a camera pulled under the bed is lifted to the clearance above the bed, not to the sea.
        var low = CameraClearance.Constrain(target, new Vec3(10, 0, -5), new Vec3(0, 0, 1), aboveGround, null);
        Assert.True(low.Z < sea.Z - 20);
    }
}
