// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests for plan 042 Block 2: vessel collision shape derivation.
/// Pure sim/ types, no Unity references.
/// </summary>
public class VesselCollisionShapeTests
{
    /// <summary>A drag cube with the given FULL bounding-box side lengths and six inert faces.</summary>
    private static Data.Parts.DragCube MakeCube(double x, double y, double z)
    {
        var faces = new Data.Parts.DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new Data.Parts.DragCubeFace(1.0, 1.0, 1.0);
        return new Data.Parts.DragCube(
            "Default", faces,
            new Data.Geometry.Vec3d(0, 0, 0),
            new Data.Geometry.Vec3d(x, y, z));
    }

    private static CraftAssemblyPart MakePart(string id, Vec3 position, double? mass = 100.0, double? aftExtent = 1.0)
        => new(PartInstanceId: id, PartName: "testPart", LocalPose: new Pose(position, Quat.Identity),
            MassKg: mass, AftExtentBelowOrigin: aftExtent);

    [Fact]
    public void Empty_assembly_and_empty_list_yield_single_bounding_sphere()
    {
        var (spheres, level) = VesselCollisionShape.Derive(null);

        Assert.Equal(VesselCollisionShapeLevel.BoundingSphere, level);
        Assert.Single(spheres);
        Assert.Equal(Vec3.Zero, spheres[0].CentreBodyMetres);
        Assert.True(spheres[0].RadiusMetres > 0);

        var (fromEmptyList, emptyLevel) = VesselCollisionShape.Derive(Array.Empty<CraftAssemblyPart>());
        Assert.Equal(VesselCollisionShapeLevel.BoundingSphere, emptyLevel);
        Assert.Single(fromEmptyList);
    }

    [Fact]
    public void Collision_mesh_bounds_take_precedence_over_visual()
    {
        var parts = new[]
        {
            MakePart("p1", new Vec3(0, 0, 0)),
        };

        var collisionBounds = new Dictionary<string, (Vec3, Vec3)>
        {
            ["p1"] = (new Vec3(0, 0, 0), new Vec3(2, 2, 2)),
        };
        var visualBounds = new Dictionary<string, (Vec3, Vec3)>
        {
            ["p1"] = (new Vec3(0, 0, 0), new Vec3(5, 5, 5)),
        };

        var (spheres, level) = VesselCollisionShape.Derive(parts, collisionBounds, visualBounds);

        Assert.Equal(VesselCollisionShapeLevel.CollisionMeshBounds, level);
        Assert.Single(spheres);
        // Radius should be based on collision bounds (magnitude of half-extents), not visual.
        var expectedRadius = new Vec3(2, 2, 2).Magnitude;
        Assert.Equal(expectedRadius, spheres[0].RadiusMetres, 1e-12);
    }

    [Fact]
    public void Falls_back_to_visual_bounds_when_no_collision_meshes()
    {
        var parts = new[]
        {
            MakePart("p1", new Vec3(0, 0, 0)),
        };

        var visualBounds = new Dictionary<string, (Vec3, Vec3)>
        {
            ["p1"] = (new Vec3(0, 0, 0), new Vec3(3, 3, 3)),
        };

        var (spheres, level) = VesselCollisionShape.Derive(parts, null, visualBounds);

        Assert.Equal(VesselCollisionShapeLevel.VisualBounds, level);
        Assert.Single(spheres);
        var expectedRadius = new Vec3(3, 3, 3).Magnitude;
        Assert.Equal(expectedRadius, spheres[0].RadiusMetres, 1e-12);
    }

    [Fact]
    public void Falls_back_to_bounding_sphere_when_no_bounds_at_all()
    {
        var parts = new[]
        {
            MakePart("p1", new Vec3(0, 0, 0)),
        };

        var (spheres, level) = VesselCollisionShape.Derive(parts, null, null);

        Assert.Equal(VesselCollisionShapeLevel.BoundingSphere, level);
        Assert.Single(spheres);
    }

    [Fact]
    public void Sphere_centres_are_offset_by_CoM()
    {
        var parts = new[]
        {
            MakePart("p1", new Vec3(0, 0, 0), mass: 100.0),
            MakePart("p2", new Vec3(10, 0, 0), mass: 100.0),
        };

        // CoM should be at (5, 0, 0).
        var collisionBounds = new Dictionary<string, (Vec3, Vec3)>
        {
            ["p1"] = (new Vec3(0, 0, 0), new Vec3(1, 1, 1)),
            ["p2"] = (new Vec3(10, 0, 0), new Vec3(1, 1, 1)),
        };

        var (spheres, _) = VesselCollisionShape.Derive(parts, collisionBounds);

        Assert.Equal(2, spheres.Count);
        // p1 centre relative to CoM: (0,0,0) - (5,0,0) = (-5,0,0)
        Assert.Equal(-5.0, spheres[0].CentreBodyMetres.X, 1e-9);
        // p2 centre relative to CoM: (10,0,0) - (5,0,0) = (5,0,0)
        Assert.Equal(5.0, spheres[1].CentreBodyMetres.X, 1e-9);

        // Three parts on a line, collision bounds: one sphere per part.
        var three = new[]
        {
            MakePart("p1", new Vec3(0, 0, 0)),
            MakePart("p2", new Vec3(5, 0, 0)),
            MakePart("p3", new Vec3(10, 0, 0)),
        };
        var threeBounds = new Dictionary<string, (Vec3, Vec3)>
        {
            ["p1"] = (new Vec3(0, 0, 0), new Vec3(1, 1, 1)),
            ["p2"] = (new Vec3(5, 0, 0), new Vec3(2, 2, 2)),
            ["p3"] = (new Vec3(10, 0, 0), new Vec3(1, 1, 1)),
        };
        var (threeSpheres, threeLevel) = VesselCollisionShape.Derive(three, threeBounds);
        Assert.Equal(VesselCollisionShapeLevel.CollisionMeshBounds, threeLevel);
        Assert.Equal(3, threeSpheres.Count);
    }

    // ---------------------------------------------------------------------------------------
    // Coverage. Plan 042's own task doc asked for this and it was never written; the seven tests
    // above check precedence, CoM offset and sphere COUNT, none of which can fail when the spheres
    // are too small to touch anything. Measured in the editor: eight per-part spheres of radius
    // 0.30-0.51 m on a craft whose own bounding sphere is 2.55 m, reporting zero hits against a
    // runway that the single bounding sphere hits. Facility collision could not fire at all.
    // ---------------------------------------------------------------------------------------

    /// <summary>
    /// A part is covered when every corner of its own bounding box lies inside some sphere. Asserted
    /// against the part's declared extent — data the derivation is given — not against anything the
    /// derivation computes, so a derivation that invents radii cannot satisfy it.
    /// </summary>
    private static (bool Covered, double WorstGap, string Where) CoverageOf(
        IReadOnlyList<CollisionSphere> spheres, Vec3 partCentre, Vec3 halfExtents)
    {
        var worst = double.NegativeInfinity;
        var where = "";
        for (var i = 0; i < 8; i++)
        {
            var corner = new Vec3(
                partCentre.X + ((i & 1) == 0 ? -halfExtents.X : halfExtents.X),
                partCentre.Y + ((i & 2) == 0 ? -halfExtents.Y : halfExtents.Y),
                partCentre.Z + ((i & 4) == 0 ? -halfExtents.Z : halfExtents.Z));

            // Distance outside the nearest sphere; <= 0 means covered.
            var best = double.PositiveInfinity;
            foreach (var s in spheres)
                best = System.Math.Min(best, (corner - s.CentreBodyMetres).Magnitude - s.RadiusMetres);

            if (best > worst) { worst = best; where = corner.ToString(); }
        }
        return (worst <= 1e-9, worst, where);
    }

    [Fact]
    public void Spheres_cover_every_part_when_extents_are_known()
    {
        // A rover-ish spread: a body and four wheels out at the corners.
        var parts = new[]
        {
            MakePart("body", new Vec3(0, 0, 0), mass: 500.0, aftExtent: 0.4),
            MakePart("w1", new Vec3( 1.2, 0,  1.5), mass: 50.0, aftExtent: 0.4),
            MakePart("w2", new Vec3(-1.2, 0,  1.5), mass: 50.0, aftExtent: 0.4),
            MakePart("w3", new Vec3( 1.2, 0, -1.5), mass: 50.0, aftExtent: 0.4),
            MakePart("w4", new Vec3(-1.2, 0, -1.5), mass: 50.0, aftExtent: 0.4),
        };

        // DragCube.Extent is the FULL bounding-box side length (docs/09 §1.5.1 Result 1).
        var extents = new Dictionary<string, Data.Parts.DragCube>
        {
            ["testPart"] = MakeCube(1.6, 1.0, 1.6),
        };

        var (spheres, level) = VesselCollisionShape.Derive(parts, partExtentsByPartName: extents);

        Assert.Equal(VesselCollisionShapeLevel.PartExtents, level);
        Assert.Equal(parts.Length, spheres.Count);

        // Mass-weighted centroid, computed here rather than borrowed from the code under test.
        var totalMass = 0.0;
        var weighted = Vec3.Zero;
        foreach (var part in parts)
        {
            var m = part.MassKg ?? 0.0;
            totalMass += m;
            weighted += part.LocalPose.Position * m;
        }
        var com = totalMass > 0 ? weighted / totalMass : Vec3.Zero;
        var half = new Vec3(0.8, 0.5, 0.8);
        foreach (var part in parts)
        {
            var centre = part.LocalPose.Position - com;
            var (covered, gap, where) = CoverageOf(spheres, centre, half);
            Assert.True(covered,
                $"part '{part.PartInstanceId}' is not covered: corner {where} sits {gap:F3} m " +
                "outside every sphere");
        }
    }

    [Fact]
    public void Spheres_reach_at_least_as_far_as_the_craft_bounding_radius()
    {
        // The measured symptom in one assertion: the union of the per-part spheres must extend at
        // least as far from the CoM as VesselActivationRanges.CollisionRadius says the craft does.
        // Eight spheres that all sit well inside that radius cannot touch anything the craft touches.
        var parts = new[]
        {
            MakePart("body", new Vec3(0, 0, 0), mass: 500.0, aftExtent: 0.4),
            MakePart("nose", new Vec3(0, 3.0, 0), mass: 100.0, aftExtent: 0.4),
            MakePart("tail", new Vec3(0, -3.0, 0), mass: 100.0, aftExtent: 0.4),
        };
        var extents = new Dictionary<string, Data.Parts.DragCube>
        {
            ["testPart"] = MakeCube(1.2, 1.2, 1.2),
        };

        var (spheres, _) = VesselCollisionShape.Derive(parts, partExtentsByPartName: extents);

        var declared = VesselActivationRanges.CollisionRadius(parts);
        var reach = 0.0;
        foreach (var s in spheres)
            reach = System.Math.Max(reach, s.CentreBodyMetres.Magnitude + s.RadiusMetres);

        Assert.True(reach >= declared - 1e-9,
            $"spheres reach {reach:F3} m from the CoM but the craft's own collision radius is " +
            $"{declared:F3} m — the shape is smaller than the craft");
    }
}
