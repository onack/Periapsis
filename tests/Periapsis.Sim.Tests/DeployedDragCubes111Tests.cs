// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Craft;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 111: deployables (gear, legs, antennas, radiators, panels) fly the drag cube of their deploy state,
/// blended while they move.
/// </summary>
public class DeployedDragCubes111Tests
{
    private readonly ITestOutputHelper _out;
    public DeployedDragCubes111Tests(ITestOutputHelper o) => _out = o;

    private static DragCube Cube(string label, double area)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new DragCubeFace(area, 0.5, 1.0);
        return new DragCube(label, faces, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));
    }

    private static PartDragCubes Set(params DragCube[] cubes) => new("x/y", cubes);

    [Fact]
    public void Gear_family_blends_retracted_to_deployed()
    {
        var set = Set(Cube("Default", 7), Cube("Retracted", 2), Cube("Deployed", 10));
        Assert.Equal(2.0, DragCubeBlend.ForDeployFraction(set, 0.0)!.Faces[0].Area, 12);
        Assert.Equal(6.0, DragCubeBlend.ForDeployFraction(set, 0.5)!.Faces[0].Area, 12);
        Assert.Equal(10.0, DragCubeBlend.ForDeployFraction(set, 1.0)!.Faces[0].Area, 12);
        // The fraction is clamped to zero..one.
        Assert.Equal(2.0, DragCubeBlend.ForDeployFraction(set, -3)!.Faces[0].Area, 12);
        Assert.Equal(10.0, DragCubeBlend.ForDeployFraction(set, 4)!.Faces[0].Area, 12);
    }

    [Fact]
    public void Extendable_family_prefers_extended_a_and_falls_back_to_b()
    {
        var withA = Set(Cube("RETRACTED", 1), Cube("EXTENDED_A", 5), Cube("EXTENDED_B", 9));
        Assert.Equal(3.0, DragCubeBlend.ForDeployFraction(withA, 0.5)!.Faces[0].Area, 12);
        Assert.Equal(5.0, DragCubeBlend.ForDeployFraction(withA, 1.0)!.Faces[0].Area, 12);

        var onlyB = Set(Cube("RETRACTED", 1), Cube("EXTENDED_B", 9));
        Assert.Equal(9.0, DragCubeBlend.ForDeployFraction(onlyB, 1.0)!.Faces[0].Area, 12);
        Assert.Equal(1.0, DragCubeBlend.ForDeployFraction(onlyB, 0.0)!.Faces[0].Area, 12);
    }

    [Fact]
    public void Unknown_label_sets_resolve_to_null()
    {
        Assert.Null(DragCubeBlend.ForDeployFraction(Set(Cube("Default", 1)), 1.0));
        Assert.Null(DragCubeBlend.ForDeployFraction(Set(Cube("A", 1), Cube("B", 2)), 0.5));
        Assert.Null(DragCubeBlend.ForDeployFraction(Set(Cube("RETRACTED", 1)), 1.0));
        Assert.Null(DragCubeBlend.ForDeployFraction(Set(Cube("Retracted", 1)), 1.0));
        // Case matters: the labels are byte-matched data literals.
        Assert.Null(DragCubeBlend.ForDeployFraction(Set(Cube("retracted", 1), Cube("deployed", 2)), 1.0));
    }

    private const string RadiatorCraft = """
        ship = radiator test
        version = Periapsis 0.1
        type = VAB
        rot = 0,0,0,1
        PART
        {
        	part = foldingRadLarge
        	pos = 0,0,0
        	rot = 0,0,0,1
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        """;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Deployed_large_folding_radiator_drags_more_than_stowed_by_the_cube_ratio()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;

        var physics = PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg"));
        var dragCubes = VesselAeroSampler.ResolveByPartName(
            DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        var catalogue = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts")).Catalogue;
        var assembly = CraftAssembly.Build(CraftDocument.Parse(RadiatorCraft), catalogue.ByName);
        var part = Assert.Single(assembly.Parts);

        Assert.True(dragCubes.TryGetValue("foldingRadLarge", out var cubes));
        var stowedCube = cubes!.ByLabel["RETRACTED"];
        var deployedCube = cubes.ByLabel["EXTENDED_A"];

        var bodyParts = assembly.Parts
            .Select(p => p with { LocalPose = CraftAssembly.AssemblyToBodyPose(p.LocalPose) })
            .ToList();

        // A slanted flow so every face meets the air.
        var velocity = new Vec3(1, 1, 1).Normalized * 100.0;
        const double mach = 0.3, rho = 1.225;

        double DragAt(double fraction)
        {
            var overrides = new Dictionary<string, DragCube>(StringComparer.Ordinal)
            {
                [part.PartInstanceId] = DragCubeBlend.ForDeployFraction(cubes, fraction)!,
            };
            var occlusion = new VesselDragOcclusion(
                new Dictionary<string, double[]>(), new Dictionary<string, string>(), CubeOverrides: overrides);
            return VesselAeroSampler.Sample(Quat.Identity, velocity, mach, rho, bodyParts, dragCubes, physics,
                dragOcclusion: occlusion).DragForce.Magnitude;
        }

        // Expected: the shipped cubes themselves, sampled straight (no resolver, no blend, no override).
        // The part's own rotation is identity, so the part-frame wind is the body-basis inverse of the wind.
        var wind = CraftAssembly.BodyToAssemblyPosition(velocity);
        double Raw(DragCube c) => DragCubeSampler.Sample(c, wind, velocity.Magnitude, mach, rho, physics, null)
            .Force.Magnitude;
        var expectedStowed = Raw(stowedCube);
        var expectedDeployed = Raw(deployedCube);

        var stowed = DragAt(0.0);
        var deployed = DragAt(1.0);
        var half = DragAt(0.5);
        _out.WriteLine($"foldingRadLarge drag stowed={stowed:F3} N, deployed={deployed:F3} N, half={half:F3} N, " +
                       $"ratio={deployed / stowed:F3}, expected ratio={expectedDeployed / expectedStowed:F3}");

        Assert.True(deployed > stowed);
        Assert.Equal(expectedStowed, stowed, 6);
        Assert.Equal(expectedDeployed, deployed, 6);
        Assert.Equal(expectedDeployed / expectedStowed, deployed / stowed, 6);
        Assert.InRange(half, System.Math.Min(stowed, deployed), System.Math.Max(stowed, deployed));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Census_label_sets_resolve_on_the_shipped_cube_data()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;

        var dragCubes = VesselAeroSampler.ResolveByPartName(
            DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        Assert.True(dragCubes.TryGetValue("GearLarge", out var gear));
        Assert.True(dragCubes.TryGetValue("commDish", out var dish));
        Assert.True(dragCubes.TryGetValue("Magnetometer", out var mag));

        double Sum(DragCube c) => c.Faces.Sum(f => f.Area);
        foreach (var (cubes, retracted, extended) in new[]
                 {
                     (gear!, "Retracted", "Deployed"),
                     (dish!, "RETRACTED", "EXTENDED_A"),
                     (mag!, "RETRACTED", "EXTENDED_A"),
                 })
        {
            Assert.Equal(Sum(cubes.ByLabel[retracted]), Sum(DragCubeBlend.ForDeployFraction(cubes, 0)!), 9);
            Assert.Equal(Sum(cubes.ByLabel[extended]), Sum(DragCubeBlend.ForDeployFraction(cubes, 1)!), 9);
        }
    }
}
