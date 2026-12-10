// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Craft;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 396: servo position cubes, variants with a shroud, and the label sets that need no state.</summary>
public class DeployedDragCubes396Tests
{
    private static DragCube Cube(string label, double area, double coeff = 0.5, double length = 1.0)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new DragCubeFace(area, coeff, length);
        return new DragCube(label, faces, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));
    }

    private static PartDragCubes Set(params DragCube[] cubes) => new("x/y", cubes);

    private const string PartsText = """
        PART
        {
            name = demoHinge
            mass = 1
            node_stack_top = 0, 1, 0, 0, 1, 0, 2
            MODULE { name = ModuleRoboticServoHinge
                hardMinMaxLimits = 0, 180
                targetAngle = 90 }
        }
        PART
        {
            name = demoHingeSwing
            mass = 1
            MODULE { name = ModuleRoboticServoHinge
                hardMinMaxLimits = -90, 90
                targetAngle = 45 }
        }
        PART
        {
            name = demoPiston
            mass = 1
            MODULE { name = ModuleRoboticServoPiston
                hardMinMaxLimits = 0, 1.6 }
        }
        PART
        {
            name = demoPistonOut
            mass = 1
            MODULE { name = ModuleRoboticServoPiston
                hardMinMaxLimits = 0, 2
                targetExtension = 1.5 }
        }
        PART
        {
            name = demoPlain
            mass = 1
            node_stack_top = 0, 1, 0, 0, 1, 0, 2
            node_stack_bottom = 0, -1, 0, 0, -1, 0, 2
        }
        PART
        {
            name = demoEngine
            mass = 1
            node_stack_top = 0, 1, 0, 0, 1, 0, 2
            node_stack_bottom = 0, -1, 0, 0, -1, 0, 2
            MODULE { name = ModulePartVariants
                baseVariant = Full
                VARIANT { name = Full }
                VARIANT { name = Bare } }
        }
        """;

    private static IReadOnlyDictionary<string, PartDefinition> Defs() => PartCatalogue.FromText(PartsText).ByName;

    [Fact]
    public void Servo_launch_fraction_comes_from_the_target_inside_the_hard_limits()
    {
        var d = Defs();
        Assert.Equal(0.5, ServoDragCubes.InitialFraction(d["demoHinge"])!.Value, 9);
        Assert.Equal(0.75, ServoDragCubes.InitialFraction(d["demoHingeSwing"])!.Value, 9);
        Assert.Equal(0.0, ServoDragCubes.InitialFraction(d["demoPiston"])!.Value, 9);
        Assert.Equal(0.75, ServoDragCubes.InitialFraction(d["demoPistonOut"])!.Value, 9);
        Assert.Null(ServoDragCubes.InitialFraction(d["demoPlain"]));

        // The servo cube blends through the three stored positions.
        var set = Set(Cube("0", 2), Cube("50", 6), Cube("100", 4));
        Assert.Equal(2.0, ServoDragCubes.ForFraction(set, 0)!.Faces[0].Area, 9);
        Assert.Equal(4.0, ServoDragCubes.ForFraction(set, 0.25)!.Faces[0].Area, 9);
        Assert.Equal(6.0, ServoDragCubes.ForFraction(set, 0.5)!.Faces[0].Area, 9);
        Assert.Equal(5.0, ServoDragCubes.ForFraction(set, 0.75)!.Faces[0].Area, 9);
        Assert.Equal(4.0, ServoDragCubes.ForFraction(set, 1)!.Faces[0].Area, 9);
        Assert.Null(ServoDragCubes.ForFraction(Set(Cube("0", 1), Cube("1", 2)), 0.5));
    }

    [Fact]
    public void A_placed_servo_flies_its_launch_position_cube()
    {
        var cubes = new Dictionary<string, PartDragCubes>(StringComparer.Ordinal)
        {
            ["demoHinge"] = Set(Cube("100", 4), Cube("50", 6), Cube("0", 2)),
            ["demoPiston"] = Set(Cube("100", 4), Cube("50", 6), Cube("0", 2)),
        };
        var parts = new[]
        {
            new CraftAssemblyPart("h", "demoHinge", new Pose(new Vec3(0, 0, 0), Quat.Identity), 1.0),
            new CraftAssemblyPart("p", "demoPiston", new Pose(new Vec3(0, 2, 0), Quat.Identity), 1.0),
        };
        var occ = DragOcclusion.Compute(parts, Defs(), cubes, "Default");
        Assert.Equal(6.0, occ.StaticCubes!["h"].Faces[0].Area, 9);   // 90 of 0..180: the middle cube
        Assert.Equal(2.0, occ.StaticCubes["p"].Faces[0].Area, 9);    // extension 0: the first cube
    }

    [Fact]
    public void A_shroud_adds_its_difference_to_a_non_default_variant_and_equals_Fairing_for_the_default()
    {
        var clean = Cube("Clean", 4, 0.9, 2);
        var fairing = Cube("Fairing", 7, 0.95, 3);
        var same = DragCubeBlend.WithShroud(Cube("0", 4, 0.9, 2), clean, fairing);
        Assert.Equal(7.0, same.Faces[2].Area, 9);
        Assert.Equal(0.95, same.Faces[2].Coefficient, 9);
        Assert.Equal(3.0, same.Faces[2].Length, 9);
        var bare = DragCubeBlend.WithShroud(Cube("1", 2.5), clean, fairing);
        Assert.Equal(5.5, bare.Faces[0].Area, 9);
        Assert.Equal(0.5 + 0.05, bare.Faces[0].Coefficient, 9);
        // never negative
        Assert.Equal(0.0, DragCubeBlend.WithShroud(Cube("1", 0.1), Cube("Clean", 9), Cube("Fairing", 7)).Faces[0].Area, 9);
    }

    [Fact]
    public void A_variant_under_a_shroud_flies_variant_plus_shroud_and_without_one_its_own_cube()
    {
        var cubes = new Dictionary<string, PartDragCubes>(StringComparer.Ordinal)
        {
            ["demoEngine"] = Set(Cube("0", 4), Cube("1", 2), Cube("Clean", 4), Cube("Fairing", 7)),
            ["demoPlain"] = Set(Cube("Default", 1)),
        };
        var selected = new Dictionary<string, string>(StringComparer.Ordinal) { ["e"] = "Bare" };
        var withLoad = new[]
        {
            new CraftAssemblyPart("e", "demoEngine", new Pose(new Vec3(0, 0, 0), Quat.Identity), 1.0,
                AttachLinks: new[] { new CraftAttachLink("node_stack_bottom", "b", false) }),
            new CraftAssemblyPart("b", "demoPlain", new Pose(new Vec3(0, -2, 0), Quat.Identity), 1.0,
                AttachLinks: new[] { new CraftAttachLink("node_stack_top", "e", false) }),
        };
        var occ = DragOcclusion.Compute(withLoad, Defs(), cubes, "Default", null, selected);
        Assert.Equal(5.0, occ.StaticCubes!["e"].Faces[0].Area, 9);

        var alone = DragOcclusion.Compute(new[] { withLoad[0] with { AttachLinks = null } }, Defs(), cubes, "Default", null, selected);
        Assert.Null(alone.StaticCubes);
        Assert.Equal("1", alone.CubeLabels["e"]);
    }

    private static double Area(DragCube c) => c.Faces.Sum(f => f.Area);

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Stock_servos_and_the_large_engine_fly_the_cubes_this_plan_picks()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var cubes = VesselAeroSampler.ResolveByPartName(
            DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        var defs = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData")).Catalogue.ByName;
        CraftAssemblyPart P(string id, string name, double y, params CraftAttachLink[] links) =>
            new(id, name, new Pose(new Vec3(0, y, 0), Quat.Identity), 1.0, AttachLinks: links.Length == 0 ? null : links);

        var servos = DragOcclusion.Compute(new[] { P("h", "hinge_03", 0), P("p", "piston_01", 3) }, defs, cubes, "Default");
        Assert.Equal(Area(cubes["hinge_03"].ByLabel["50"]), Area(servos.StaticCubes!["h"]), 6);
        Assert.Equal(Area(cubes["piston_01"].ByLabel["0"]), Area(servos.StaticCubes["p"]), 6);

        // liquidEngineMainsail_v2: Full (0), Mid (1), Bare (2), with a part on its bottom (fairing) node.
        var load = new[] { P("e", "liquidEngineMainsail_v2", 0, new CraftAttachLink("node_stack_bottom", "t", false)),
            P("t", "Rockomax64_BW", -3, new CraftAttachLink("node_stack_top", "e", false)) };
        var m = cubes["liquidEngineMainsail_v2"].ByLabel;
        double AreaOf(string variant)
        {
            var sel = new Dictionary<string, string>(StringComparer.Ordinal) { ["e"] = variant };
            var o = DragOcclusion.Compute(load, defs, cubes, "Default", null, sel);
            return o.StaticCubes != null && o.StaticCubes.TryGetValue("e", out var c) ? Area(c) : Area(m[o.CubeLabels["e"]]);
        }
        Assert.Equal(Area(m["Fairing"]), AreaOf("Full"), 6);
        Assert.Equal(Area(m["1"]) + Area(m["Fairing"]) - Area(m["Clean"]), AreaOf("Mid"), 6);
        Assert.Equal(Area(m["2"]) + Area(m["Fairing"]) - Area(m["Clean"]), AreaOf("Bare"), 6);
    }
}
