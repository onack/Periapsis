// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Data.Craft;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2168: a part a DLL module rescaled (TweakScale) is drawn and given its hull at the size the editor shows. The craft build and a resumed flight carry the module's
/// size ratio on the part (<see cref="CraftAssemblyPart.ModelScale"/>, which the head scales the model by) and in its extent key (the hull and box tables answer at that size).
/// </summary>
public sealed class ModelScaleTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null; // a test puts back the process-wide value it changed (the setter also clears the module hooks)

    private const string PartText = @"
PART
{
    name = booster
    mass = 0.1
    node_stack_top = 0, 0.5, 0, 0, 1, 0, 1
    node_stack_bottom = 0, -0.5, 0, 0, -1, 0, 1
    MODULE
    {
        name = TweakScale
        type = stack
    }
}";

    private const string CraftText = @"
ship = Scaled
version = periapsis-test
type = VAB

PART
{
    part = booster_1
    pos = 0,0,0
    rot = 0,0,0,1
    MODULE
    {
        name = TweakScale
        currentScale = 2.5
    }
}
PART
{
    part = booster_2
    pos = 0,-3,0
    rot = 0,0,0,1
}";

    private static CraftAssembly Build() => CraftAssembly.Build(CraftDocument.Parse(CraftText), PartCatalogue.FromText(PartText).ByName, null);

    [Fact]
    public void A_part_a_module_rescaled_carries_its_ratio_and_a_size_extent_key()
    {
        ExternalModules.Provider = new Sizing(2.5);
        var parts = Build().Parts;
        Assert.True(System.Math.Abs(parts[0].ModelScale - 2.5) < 1e-9);
        Assert.Equal("sz=2.5", parts[0].B9Key);
        // The second part saved no module state, so the module gives it no size.
        Assert.True(System.Math.Abs(parts[1].ModelScale - 1.0) < 1e-9);
        Assert.Null(parts[1].B9Key);
    }

    [Fact]
    public void Without_a_provider_every_part_is_at_stock_size()
    {
        ExternalModules.Provider = null;
        var parts = Build().Parts;
        Assert.All(parts, p => Assert.True(System.Math.Abs(p.ModelScale - 1.0) < 1e-9));
        Assert.All(parts, p => Assert.Null(p.B9Key));
    }

    [Fact]
    public void A_resumed_flights_parts_get_their_size_from_the_saved_module_state()
    {
        ExternalModules.Provider = new Sizing(2.0);
        var catalogue = PartCatalogue.FromText(PartText);
        var kept = new List<Periapsis.Data.Config.ConfigNode>();
        var module = new Periapsis.Data.Config.ConfigNode("MODULE");
        module.Add(new Periapsis.Data.Config.ConfigPair("name", "TweakScale"));
        kept.Add(module);
        var saved = new List<CraftAssemblyPart>
        {
            new("a", "booster", new Pose(Vec3.Zero, Quat.Identity), 100.0, KeptModules: kept),
            new("b", "booster", new Pose(Vec3.Zero, Quat.Identity), 100.0),
        };
        var sized = CraftModuleMass.WithModelScales(saved, catalogue);
        Assert.True(System.Math.Abs(sized[0].ModelScale - 2.0) < 1e-9);
        Assert.Equal("sz=2", sized[0].B9Key);
        Assert.True(System.Math.Abs(sized[1].ModelScale - 1.0) < 1e-9);
        Assert.Equal(saved[1], sized[1]);
    }

    [Fact]
    public void A_stock_size_part_leaves_the_list_as_it_was()
    {
        ExternalModules.Provider = new Sizing(1.0);
        var catalogue = PartCatalogue.FromText(PartText);
        var kept = new List<Periapsis.Data.Config.ConfigNode> { new("MODULE") };
        var saved = new List<CraftAssemblyPart> { new("a", "booster", new Pose(Vec3.Zero, Quat.Identity), 100.0, KeptModules: kept) };
        Assert.Same(saved, CraftModuleMass.WithModelScales(saved, catalogue));
    }

    [Fact]
    public void The_hull_a_rescaled_part_stands_on_is_its_stock_hull_at_its_size()
    {
        var hulls = new ScaledPartTable<Vec3d[]>(
            new Dictionary<string, Vec3d[]> { ["booster"] = new[] { new Vec3d(0.0, -0.5, 0.25), new Vec3d(0.0, 0.5, -0.25) } },
            ScaledPartTable<Vec3d[]>.ScaleHull);
        var stock = new CraftAssemblyPart("a", "booster", new Pose(Vec3.Zero, Quat.Identity), 100.0);
        var big = stock with { B9Key = PartExtentKey.WithSize(null, 2.5) };

        Assert.True(SupportPointCache.TryHullOf(hulls, stock, out var stockHull));
        Assert.True(System.Math.Abs(stockHull[0].Y + 0.5) < 1e-9);
        Assert.True(SupportPointCache.TryHullOf(hulls, big, out var bigHull));
        Assert.True(System.Math.Abs(bigHull[0].Y + 1.25) < 1e-9);
        Assert.True(System.Math.Abs(bigHull[0].Z - 0.625) < 1e-9);
        // The second lookup is the kept one.
        Assert.True(SupportPointCache.TryHullOf(hulls, big, out var again));
        Assert.Same(bigHull, again);
    }

    [Fact]
    public void A_size_key_on_a_part_with_variant_and_b9_entries_scales_the_most_specific_stock_entry()
    {
        var table = new ScaledPartTable<double>(
            new Dictionary<string, double> { ["tank"] = 1.0, ["tank~b9=cap"] = 3.0 }, (v, r) => v * r);
        Assert.True(PartExtentKey.TryGet(table, "tank", null, PartExtentKey.WithSize("b9=cap", 2.0), out var withB9));
        Assert.True(System.Math.Abs(withB9 - 6.0) < 1e-9);
        Assert.True(PartExtentKey.TryGet(table, "tank", null, PartExtentKey.WithSize(null, 2.0), out var plain));
        Assert.True(System.Math.Abs(plain - 2.0) < 1e-9);
        // A stock size key is the key as it was.
        Assert.Null(PartExtentKey.WithSize(null, 1.0));
    }

    /// <summary>Plan 2184: the attach-node extent below the origin (the aft end the vessel's clearance reads) is the stock part's at its size, from the build and from a resume.</summary>
    [Fact]
    public void A_rescaled_part_has_its_aft_extent_at_its_size_from_the_build_and_from_a_resume()
    {
        ExternalModules.Provider = new Sizing(2.5);
        // The unscaled part (no module state) gives the stock extent; the scaled one is that stock extent at the ratio.
        var stock = Build().Parts[1].AftExtentBelowOrigin!.Value;
        Assert.True(stock > 0);
        Assert.Equal(stock * 2.5, Build().Parts[0].AftExtentBelowOrigin!.Value, 9);

        ExternalModules.Provider = new Sizing(2.0);
        var kept = new List<Periapsis.Data.Config.ConfigNode> { new("MODULE", new Periapsis.Data.Config.ConfigElement[] { new Periapsis.Data.Config.ConfigPair("name", "TweakScale") }) };
        // A save read without a catalogue carries a stale extent: the resume sets it from the stock part at the ratio.
        var saved = new List<CraftAssemblyPart> { new("a", "booster", new Pose(Vec3.Zero, Quat.Identity), 100.0, KeptModules: kept, AftExtentBelowOrigin: 0.25) };
        var sized = CraftModuleMass.WithModelScales(saved, PartCatalogue.FromText(PartText))[0];
        Assert.Equal(stock * 2.0, sized.AftExtentBelowOrigin!.Value, 9);
    }

    /// <summary>Plan 2184: a rescaled part's drag cube is looked up under its size key and is the stock cube with its box, centre, face areas and lengths at that size.</summary>
    [Fact]
    public void A_rescaled_parts_drag_cube_is_the_stock_one_at_its_size()
    {
        var faces = new List<DragCubeFace>();
        for (var i = 0; i < 6; i++)
            faces.Add(new DragCubeFace(2.0, 0.2, 1.0));
        var stock = new PartDragCubes("parts/booster", new[] { new DragCube("Default", faces, new Vec3d(0, 1, 0), new Vec3d(1, 2, 1)) });
        var table = new ScaledPartTable<PartDragCubes>(
            new Dictionary<string, PartDragCubes> { ["booster"] = stock }, ScaledPartTable<PartDragCubes>.ScalePartCubes);

        Assert.True(table.TryGetValue("booster", out var plain) && ReferenceEquals(plain, stock));
        Assert.True(table.TryGetValue("booster~sz=2", out var sized));
        var cube = sized.Cubes[0];
        Assert.Equal("Default", cube.Label);
        Assert.True(System.Math.Abs(cube.Centre.Y - 2.0) < 1e-9);
        Assert.True(System.Math.Abs(cube.Extent.X - 2.0) < 1e-9);
        Assert.True(System.Math.Abs(cube.Faces[0].Area - 8.0) < 1e-9); // area by the square of the ratio
        Assert.True(System.Math.Abs(cube.Faces[0].Length - 2.0) < 1e-9);
        Assert.True(System.Math.Abs(cube.Faces[0].Coefficient - 0.2) < 1e-9); // a shape number is kept
        Assert.True(System.Math.Abs(stock.Cubes[0].Faces[0].Area - 2.0) < 1e-9); // the stock cube is untouched
    }

    /// <summary>Plan 2194: a booster's stock cubes: a "Default" cube for the body and the three deflection labels of a control surface, all one box.</summary>
    private static PartDragCubes BoosterCubes()
    {
        var faces = new List<DragCubeFace>();
        for (var i = 0; i < 6; i++)
            faces.Add(new DragCubeFace(2.0, 0.2, 1.0));
        DragCube Labelled(string label) => new(label, faces, new Vec3d(0, 1, 0), new Vec3d(1, 2, 1));
        return new PartDragCubes("parts/booster", new[]
        {
            Labelled("Default"), Labelled("neutral"), Labelled("fullDeflectionPos"), Labelled("fullDeflectionNeg"),
        });
    }

    [Fact]
    public void A_rescaled_parts_drag_cubes_are_looked_up_by_its_size_key_and_a_stock_part_keeps_its_own()
    {
        var stock = BoosterCubes();
        var table = new ScaledPartTable<PartDragCubes>(
            new Dictionary<string, PartDragCubes> { ["booster"] = stock }, ScaledPartTable<PartDragCubes>.ScalePartCubes);

        Assert.True(PartExtentKey.TryGetDragCubes(table, "booster", null, out var plain) && ReferenceEquals(plain, stock));
        Assert.True(PartExtentKey.TryGetDragCubes(table, "booster", "b9=x", out var otherB9) && ReferenceEquals(otherB9, stock));
        Assert.True(PartExtentKey.TryGetDragCubes(table, "booster", "sz=2", out var sized));
        Assert.True(System.Math.Abs(sized.ByLabel["neutral"].Centre.Y - 2.0) < 1e-9);
        Assert.True(System.Math.Abs(sized.ByLabel["fullDeflectionPos"].Extent.X - 2.0) < 1e-9);
        Assert.True(System.Math.Abs(stock.ByLabel["neutral"].Centre.Y - 1.0) < 1e-9); // the stock cubes are untouched
    }

    [Fact]
    public void A_rescaled_control_surface_deflects_the_drag_cube_of_its_size()
    {
        var table = new ScaledPartTable<PartDragCubes>(
            new Dictionary<string, PartDragCubes> { ["booster"] = BoosterCubes() }, ScaledPartTable<PartDragCubes>.ScalePartCubes);

        Assert.True(PartExtentKey.TryGetDragCubes(table, "booster", "sz=2", out var sized));
        var deflected = DragCubeBlend.ForDeflection(sized, 0.5, 1.0);
        Assert.NotNull(deflected);
        Assert.True(System.Math.Abs(deflected!.Extent.X - 2.0) < 1e-9); // the blend of the sized cubes, at its size
        Assert.True(System.Math.Abs(deflected.Faces[0].Area - 8.0) < 1e-9);
    }

    [Fact]
    public void A_rescaled_parts_occlusion_flies_its_label_cube_at_its_size_and_a_stock_part_its_stock_cube()
    {
        var table = new ScaledPartTable<PartDragCubes>(
            new Dictionary<string, PartDragCubes> { ["booster"] = BoosterCubes() }, ScaledPartTable<PartDragCubes>.ScalePartCubes);
        var parts = new List<CraftAssemblyPart>
        {
            new("a", "booster", new Pose(Vec3.Zero, Quat.Identity), 100.0, B9Key: "sz=2"),
            new("b", "booster", new Pose(new Vec3(0, -3, 0), Quat.Identity), 100.0),
        };

        var state = DragOcclusion.ComputeState(parts, new Dictionary<string, PartDefinition>(), table, "Default");

        Assert.NotNull(state.Cubes[0]);
        Assert.True(System.Math.Abs(state.Cubes[0]!.Centre.Y - 2.0) < 1e-9);
        Assert.NotNull(state.Cubes[1]);
        Assert.True(System.Math.Abs(state.Cubes[1]!.Centre.Y - 1.0) < 1e-9);
    }

    private sealed class Sizing : IExternalModuleProvider
    {
        private readonly double _ratio;

        public Sizing(double ratio) => _ratio = ratio;

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public bool SuppliesModule(string moduleName) => moduleName == "TweakScale"; // its module nodes ride the craft file (plan 1616)

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
        {
        }

        public ExternalPartScale? PartScale(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) =>
            craftModules is { Count: > 0 } ? new ExternalPartScale(_ratio, 0.1 * _ratio * _ratio * _ratio, new Dictionary<string, double>()) : null;
    }
}
