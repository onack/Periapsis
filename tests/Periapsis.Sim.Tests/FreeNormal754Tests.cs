// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 754 (owner, 2026-10-29): with the angle snap off a part laid on a tank's side must still face straight out of the hull. Plan 655 squared the normal to the radial direction without a limit
/// only in the snap branch; free, the mesh's facet normal (up to half a facet off the radial direction, 15 degrees on a 12-sided tank) was left alone beyond 12 degrees.
/// </summary>
public class FreeNormal754Tests
{
    private static Vec3 Out(Pose parent, double degrees)
    {
        var x = parent.Rotation.Rotate(Vec3.UnitX);
        var z = Vec3.Cross(parent.Rotation.Rotate(Vec3.UnitY), x);
        return x * System.Math.Cos(degrees * System.Math.PI / 180) + z * System.Math.Sin(degrees * System.Math.PI / 180);
    }

    [Theory]
    [InlineData(0.0, 15.0)]
    [InlineData(77.0, -15.0)]
    [InlineData(200.0, -15.0)]
    public void A_free_hit_on_a_faceted_hull_takes_the_radial_normal_not_the_facets(double hitAzimuth, double facetErrorDegrees)
    {
        var parent = new Pose(new Vec3(0.2, 0.3, -0.1), Quat.FromAxisAngle(Vec3.UnitX, 0.7));
        var axis = parent.Rotation.Rotate(Vec3.UnitY);
        var radialDir = Out(parent, hitAzimuth);
        var point = parent.Position + radialDir * 0.625 + axis * 0.1;
        var facetNormal = (radialDir * System.Math.Cos(facetErrorDegrees * System.Math.PI / 180) + Vec3.Cross(axis, radialDir) * System.Math.Sin(facetErrorDegrees * System.Math.PI / 180)).Normalized;
        EditorMeshProbe facets = (Vec3 origin, Vec3 direction, out Vec3 p, out Vec3 n) =>
        {
            p = point;
            n = facetNormal;
            return true;
        };
        var hit = EditorSurfaceAttach.Resolve(parent, point, facetNormal, point + radialDir * 3, -radialDir, false, facets);
        Assert.True((hit.Normal - radialDir).Magnitude < 1e-9, $"normal ({hit.Normal.X:F3},{hit.Normal.Y:F3},{hit.Normal.Z:F3}) against the radial ({radialDir.X:F3},{radialDir.Y:F3},{radialDir.Z:F3})");
        Assert.True((hit.Point - point).Magnitude < 1e-12, "free: the point stays where the cursor is");
    }

    [Fact]
    public void A_free_hit_on_a_cone_keeps_its_slope_along_the_axis()
    {
        var parent = Pose.Identity;
        var slope = 0.3;
        var r = Out(parent, 20);
        var heading = (r * System.Math.Cos(15 * System.Math.PI / 180) + Vec3.Cross(Vec3.UnitY, r) * System.Math.Sin(15 * System.Math.PI / 180)).Normalized;
        var normal = (heading * System.Math.Sqrt(1 - slope * slope) + Vec3.UnitY * slope).Normalized;
        var point = r * 0.5 + new Vec3(0, 0.2, 0);
        EditorMeshProbe cone = (Vec3 origin, Vec3 direction, out Vec3 p, out Vec3 n) =>
        {
            p = point;
            n = normal;
            return true;
        };
        var hit = EditorSurfaceAttach.Resolve(parent, point, normal, point + r * 3, -r, false, cone);
        Assert.Equal(slope, Vec3.Dot(hit.Normal, Vec3.UnitY), 9);
        Assert.True(((hit.Normal - Vec3.UnitY * slope).Normalized - r).Magnitude < 1e-9);
    }

    [Fact]
    public void A_free_hit_on_a_wings_face_keeps_the_face_normal()
    {
        // A flat plate's face: the normal is across the part's axis, not away from it, so nothing is squared (plan 353).
        var parent = Pose.Identity;
        var point = new Vec3(0.4, 0.0, 0.05);
        var normal = Vec3.UnitZ;
        var hit = EditorSurfaceAttach.Resolve(parent, point, normal, point + Vec3.UnitZ * 3, -Vec3.UnitZ, false, null);
        Assert.True((hit.Normal - normal).Magnitude < 1e-12);
    }
}
