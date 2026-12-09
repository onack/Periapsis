// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Diagnostics;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1577: a solar panel that has another part of its craft between it and the sun makes nothing (the original's ray from the panel's raycast transform), and the part
/// window says which part blocks it. The directions are written in the assembly frame and taken to the body frame with the same map the code uses.
/// </summary>
public class SolarPanelShadeTests
{
    private readonly ITestOutputHelper _out;

    public SolarPanelShadeTests(ITestOutputHelper o) => _out = o;

    private static DragCube Box(double x, double y, double z)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new DragCubeFace(1.0, 0.5, 1.0);
        return new DragCube("Default", faces, new Vec3d(0, 0, 0), new Vec3d(x, y, z));
    }

    private static readonly IReadOnlyDictionary<string, DragCube> Extents = new Dictionary<string, DragCube>(StringComparer.Ordinal)
    {
        ["solarPanel"] = Box(1.0, 0.1, 1.0),
        ["tank"] = Box(1.0, 1.0, 1.0),
    };

    private static CraftAssemblyPart Part(string id, string name, Vec3 assemblyPosition) =>
        new(id, name, new Pose(assemblyPosition, Quat.Identity), MassKg: 100.0);

    /// <summary>A direction written in the assembly frame, as the body frame sees it.</summary>
    private static Vec3 Body(double x, double y, double z) => CraftAssembly.AssemblyToBodyPosition(new Vec3(x, y, z).Normalized);

    private static EcPoolSnapshot Snapshot(List<CraftAssemblyPart> parts, bool tracking, ResourceInventory inventory)
    {
        var solar = new Dictionary<string, SolarPanelEntry>
        {
            ["solarPanel"] = new SolarPanelEntry(GenerationRate: 10.0, IsDeployable: false, IsTracking: tracking, IsRetractable: false),
        };
        return ElectricalSystem.BuildSnapshot(parts, inventory, solar, new Dictionary<string, GeneratorEntry>(), new Dictionary<string, CommandModuleEntry>(),
            new Dictionary<string, ReactionWheelEcEntry>());
    }

    private static ResourceInventory Inventory() =>
        new(1.0, new[] { ResourceTank.Create(ResourceDefinition.ElectricCharge, 0, 100000, stage: 0, ecFlowMode: EcFlowMode.PoolOnly) });

    private static SimWorldHolder World() => new();

    /// <summary>A star far along +Z of an otherwise empty world (what the electrical tests use).</summary>
    private sealed class SimWorldHolder
    {
        public readonly Periapsis.Sim.World.World Value;

        public SimWorldHolder()
        {
            var bodies = new List<BodyRecord> { new BodyRecord(0, Mu: 1.0, SphereOfInfluenceRadius: 1e9, ParentId: null) with { Name = "Sun" } };
            Value = new Periapsis.Sim.World.World(bodies, new Dictionary<int, Vec3> { [0] = new Vec3(0, 0, 1e10) });
        }
    }

    private static IReadOnlyDictionary<string, string> Shade(IReadOnlyList<CraftAssemblyPart> parts, IReadOnlyList<EcVariableGenerator> gens, Vec3 sun) =>
        SolarPanelShade.Compute(parts, gens, sun, Extents).Blocked;

    [Fact]
    public void A_panel_with_a_part_between_it_and_the_sun_is_shaded_and_names_that_part()
    {
        var parts = new List<CraftAssemblyPart> { Part("panel", "solarPanel", Vec3.Zero), Part("tankA", "tank", new Vec3(0, 2, 0)) };
        var snapshot = Snapshot(parts, tracking: false, Inventory());

        var shade = Shade(parts, snapshot.VariableGenerators, Body(0, 1, 0));

        Assert.Single(shade);
        Assert.Equal("tankA", shade["panel"]);
    }

    [Fact]
    public void A_panel_with_a_clear_view_is_not_shaded_whichever_way_the_other_part_lies_off_the_ray()
    {
        var parts = new List<CraftAssemblyPart> { Part("panel", "solarPanel", Vec3.Zero), Part("tankA", "tank", new Vec3(0, 2, 0)) };
        var snapshot = Snapshot(parts, tracking: false, Inventory());

        Assert.Empty(Shade(parts, snapshot.VariableGenerators, Body(0, -1, 0))); // away from the tank
        Assert.Empty(Shade(parts, snapshot.VariableGenerators, Body(1, 0, 0))); // sideways: the ray passes beside the tank
        Assert.Empty(Shade(parts, snapshot.VariableGenerators, Body(1, 0.3, 0))); // tank is 2 up; the ray is only 0.3 up at one metre
    }

    [Fact]
    public void A_part_the_panel_is_mounted_into_or_a_launch_clamp_never_shades_it()
    {
        var overlapping = new List<CraftAssemblyPart> { Part("panel", "solarPanel", Vec3.Zero), Part("tankA", "tank", new Vec3(0, 0.2, 0)) };
        var snapshot = Snapshot(overlapping, tracking: false, Inventory());
        Assert.Empty(Shade(overlapping, snapshot.VariableGenerators, Body(0, 1, 0)));

        var apart = new List<CraftAssemblyPart> { Part("panel", "solarPanel", Vec3.Zero), Part("tankA", "tank", new Vec3(0, 2, 0)) };
        var clamps = new HashSet<string>(StringComparer.Ordinal) { "tank" };
        Assert.Empty(SolarPanelShade.Compute(apart, snapshot.VariableGenerators, Body(0, 1, 0), Extents, clamps).Blocked);
    }

    [Fact]
    public void The_nearest_of_two_parts_in_the_way_is_named()
    {
        var parts = new List<CraftAssemblyPart>
        {
            Part("panel", "solarPanel", Vec3.Zero), Part("far", "tank", new Vec3(0, 5, 0)), Part("near", "tank", new Vec3(0, 2, 0)),
        };
        var snapshot = Snapshot(parts, tracking: false, Inventory());
        Assert.Equal("near", Shade(parts, snapshot.VariableGenerators, Body(0, 1, 0))["panel"]);
    }

    [Fact]
    public void A_shaded_panel_makes_nothing_and_an_unshaded_one_its_rate()
    {
        var parts = new List<CraftAssemblyPart> { Part("panel", "solarPanel", Vec3.Zero), Part("tankA", "tank", new Vec3(0, 2, 0)) };
        var inventory = Inventory();
        var snapshot = Snapshot(parts, tracking: false, inventory);
        var gen = snapshot.VariableGenerators[0];
        var sun = gen.NormalBodyFrame.Normalized; // the panel faces the sun
        var world = World().Value;

        var open = ElectricalSystem.StepPool(snapshot, inventory, sun, new PanelTrackingState(), 1.0, world, Vec3.Zero, sunBodyId: 0);
        Assert.True(open.TotalGeneration > 9.0, $"unshaded {open.TotalGeneration}");

        var shaded = new Dictionary<string, string> { ["panel"] = "tankA" };
        var blocked = ElectricalSystem.StepPool(snapshot, inventory, sun, new PanelTrackingState(), 1.0, world, Vec3.Zero, sunBodyId: 0, shadedPanels: shaded);
        Assert.Equal(0.0, blocked.TotalGeneration, 9);
    }

    [Fact]
    public void A_tracking_panel_turns_toward_a_sun_it_cannot_see_and_makes_power_once_it_is_out_of_the_shade()
    {
        var parts = new List<CraftAssemblyPart> { Part("panel", "solarPanel", Vec3.Zero), Part("tankA", "tank", new Vec3(0, 2, 0)) };
        var inventory = Inventory();
        var snapshot = Snapshot(parts, tracking: true, inventory);
        var gen = snapshot.VariableGenerators[0];
        Assert.True(gen.IsTracking);
        var world = World().Value;
        var tracking = new PanelTrackingState();
        var cache = new SolarPanelShadeCache();

        // The sun is straight over the tank: the ray from the panel meets it, whatever way the panel turns.
        var behind = Body(0, 1, 0);
        var shade = cache.Update(parts, snapshot.VariableGenerators, behind, 1.0, Extents, null).Blocked;
        Assert.True(shade.ContainsKey("panel"));
        var step1 = ElectricalSystem.StepPool(snapshot, inventory, behind, tracking, 100.0, world, Vec3.Zero, sunBodyId: 0, shadedPanels: shade);
        Assert.Equal(0.0, step1.TotalGeneration, 9);
        var angleInShade = tracking.Get("panel")!.Value.CurrentAngleRadians;

        // The craft turns: the sun is now off to the side of the tank. Past the cache interval the rays are cast again, the panel is clear, and it makes power at its tracking angle.
        // A direction the panel can turn to (perpendicular to its pivot axis) and perpendicular to the way to the tank, so the ray passes beside it.
        var axis = gen.TrackingAxisBodyFrame.Normalized;
        var cross = Vec3.Cross(axis, behind);
        if (cross.Magnitude < 1e-6)
            cross = Vec3.Cross(axis, Body(1, 0, 0));
        var clear = cross.Normalized;
        shade = cache.Update(parts, snapshot.VariableGenerators, clear, SolarPanelShadeCache.IntervalSeconds + 0.01, Extents, null).Blocked;
        Assert.False(shade.ContainsKey("panel"));
        var step2 = ElectricalSystem.StepPool(snapshot, inventory, clear, tracking, 100.0, world, Vec3.Zero, sunBodyId: 0, shadedPanels: shade);
        Assert.True(step2.TotalGeneration > 0.0, $"clear of the shade it makes power: {step2.TotalGeneration} (angle in shade {angleInShade}, now {tracking.Get("panel")!.Value.CurrentAngleRadians})");
    }

    [Fact]
    public void The_cache_casts_the_rays_a_few_times_a_second_not_every_step_and_at_once_for_a_changed_craft()
    {
        var parts = new List<CraftAssemblyPart> { Part("panel", "solarPanel", Vec3.Zero), Part("tankA", "tank", new Vec3(0, 2, 0)) };
        var snapshot = Snapshot(parts, tracking: false, Inventory());
        var cache = new SolarPanelShadeCache();
        var sun = Body(0, 1, 0);

        cache.Update(parts, snapshot.VariableGenerators, sun, 0.02, Extents, null);
        Assert.Equal(1, cache.Measurements);
        // The craft turns a lot over the next 0.1 s at 50 Hz: no new measurement before the interval is up.
        for (var i = 0; i < 10; i++)
            cache.Update(parts, snapshot.VariableGenerators, Body(1, 0.1 * i, 0), 0.01, Extents, null);
        Assert.Equal(1, cache.Measurements);
        // The interval is up and the sun has moved: measured again; with the sun where it was, a long wait measures nothing.
        cache.Update(parts, snapshot.VariableGenerators, Body(1, 0.9, 0), 0.3, Extents, null);
        Assert.Equal(2, cache.Measurements);
        cache.Update(parts, snapshot.VariableGenerators, Body(1, 0.9, 0), 0.3, Extents, null);
        Assert.Equal(2, cache.Measurements);

        // A part leaves (a stage press): answered at once.
        var fewer = new List<CraftAssemblyPart> { parts[0] };
        var shadeAfter = cache.Update(fewer, snapshot.VariableGenerators, Body(0, 1, 0), 0.001, Extents, null).Blocked;
        Assert.Equal(3, cache.Measurements);
        Assert.Empty(shadeAfter);
    }

    [Fact]
    public void The_window_text_names_the_part_that_blocks_the_panel()
    {
        var text = PartWindowModel.SunText(new SolarPanelExposure(0.0, false, null, false, 0.0, "Mk1 Pod"));
        Assert.Contains("Blocked by Mk1 Pod", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<<", text, StringComparison.Ordinal);
        // A panel turned away says so before it says anything is in the way.
        Assert.Contains("facing away", PartWindowModel.SunText(new SolarPanelExposure(0.0, false, null, true, 0.0, "Mk1 Pod")), StringComparison.Ordinal);
    }

    /// <summary>
    /// Plan 1703: one panel, the sun from twelve directions round it. A part on the far side of the panel from the sun never shades it; a part between the panel and the sun
    /// always does. The directions are in the assembly frame, mostly +Y and tilted round the panel; each part stands 2 m out along the sun from the panel.
    /// </summary>
    [Fact]
    public void Plan1703_a_part_behind_a_panel_never_shades_it_and_one_between_it_and_the_sun_always_does_from_every_direction()
    {
        for (var i = 0; i < 12; i++)
        {
            var angle = i * System.Math.PI / 6;
            var away = new Vec3(System.Math.Cos(angle), System.Math.Sin(angle), 0.0);
            var sunAssembly = new Vec3(0.2 * away.X, 1.0, 0.2 * away.Y).Normalized;
            var sun = Body(sunAssembly.X, sunAssembly.Y, sunAssembly.Z);

            var behind = new List<CraftAssemblyPart> { Part("panel", "solarPanel", Vec3.Zero), Part("tankA", "tank", -sunAssembly * 2.0) };
            var snapshotBehind = Snapshot(behind, tracking: false, Inventory());
            Assert.Empty(Shade(behind, snapshotBehind.VariableGenerators, sun));

            var between = new List<CraftAssemblyPart> { Part("panel", "solarPanel", Vec3.Zero), Part("tankA", "tank", sunAssembly * 2.0) };
            var snapshotBetween = Snapshot(between, tracking: false, Inventory());
            var shade = SolarPanelShade.Compute(between, snapshotBetween.VariableGenerators, sun, Extents);
            Assert.Equal("tankA", shade.Blocked["panel"]);
        }
    }

    // Plan 1695: the owner's 1x6 on an FL-100, the sun 10 degrees off the nose. The panel's part (bracket and stowed base) sits beside the tank; its sun-catching
    // surface is out on the arm, 1.55 m from the part's origin, and its nine samples are the centres of a 3 by 3 grid over that surface (index 4 the centre).
    private static readonly IReadOnlyDictionary<string, DragCube> ArmExtents = new Dictionary<string, DragCube>(StringComparer.Ordinal)
    {
        ["solarPanel"] = Box(1.0, 2.0, 1.0), // the whole part: reaches from the tank's skin out to 1.7 m, the bracket included
        ["tank"] = Box(2.5, 3.75, 2.5),      // the FL-100's 2.5 m drum
        ["pin"] = Box(0.2, 0.2, 0.2),        // a small part set across the sun
    };

    private static readonly (double X, double Y, double Z)[] ArmSamples =
    {
        (1.55, -1.0, -1.0 / 3.0), (1.55, -1.0, 0.0), (1.55, -1.0, 1.0 / 3.0),
        (1.55, 0.0, -1.0 / 3.0), (1.55, 0.0, 0.0), (1.55, 0.0, 1.0 / 3.0),
        (1.55, 1.0, -1.0 / 3.0), (1.55, 1.0, 0.0), (1.55, 1.0, 1.0 / 3.0),
    };

    private static Vec3 Sun10DegreesOffNose() => Body(-System.Math.Sin(10 * System.Math.PI / 180), System.Math.Cos(10 * System.Math.PI / 180), 0);

    private static EcPoolSnapshot ArmSnapshot(List<CraftAssemblyPart> parts, bool tracking) =>
        ElectricalSystem.BuildSnapshot(parts, Inventory(), new Dictionary<string, SolarPanelEntry>
        {
            ["solarPanel"] = new SolarPanelEntry(GenerationRate: 10.0, IsDeployable: false, IsTracking: tracking, IsRetractable: false, SunSamples: ArmSamples),
        }, new Dictionary<string, GeneratorEntry>(), new Dictionary<string, CommandModuleEntry>(), new Dictionary<string, ReactionWheelEcEntry>());

    [Fact]
    public void Plan1695_a_panel_on_an_arm_past_its_tank_is_not_shaded_though_its_bracket_sits_beside_the_tank()
    {
        var parts = new List<CraftAssemblyPart> { Part("tank", "tank", Vec3.Zero), Part("panel", "solarPanel", new Vec3(1.2, 0, 0)) };
        var snapshot = ArmSnapshot(parts, tracking: false);
        var shade = SolarPanelShade.Compute(parts, snapshot.VariableGenerators, Sun10DegreesOffNose(), ArmExtents);
        Assert.Empty(shade.Blocked);
        Assert.Equal(1.0, shade.ShareOf("panel"), 9);
    }

    [Fact]
    public void Plan1695_a_part_across_one_ninth_of_the_surface_shades_one_ninth_and_the_panel_names_it()
    {
        var parts = new List<CraftAssemblyPart>
        {
            Part("tank", "tank", Vec3.Zero),
            Part("panel", "solarPanel", new Vec3(1.2, 0, 0)),
            // On the assembly-frame ray from the surface's upper outer sample (2.75, 1.0, 1/3) one metre toward the sun: only that ray meets it.
            Part("pin", "pin", new Vec3(2.75 - System.Math.Sin(10 * System.Math.PI / 180), 1.0 + System.Math.Cos(10 * System.Math.PI / 180), 1.0 / 3.0)),
        };
        var snapshot = ArmSnapshot(parts, tracking: false);
        var shade = SolarPanelShade.Compute(parts, snapshot.VariableGenerators, Sun10DegreesOffNose(), ArmExtents);
        Assert.Empty(shade.Blocked);
        Assert.Equal(8.0 / 9.0, shade.ShareOf("panel"), 9);
        Assert.Equal("pin", shade.ShadedBy["panel"]);
    }

    [Fact]
    public void Plan1695_the_window_names_the_part_shading_a_partly_lit_panel_with_the_share_that_sees_the_sun()
    {
        var text = PartWindowModel.SunText(new SolarPanelExposure(0.5, false, null, false, 0.6, "Mk1 Pod", 0.62));
        Assert.Contains("Sun: 62% (shaded by Mk1 Pod)", text, StringComparison.Ordinal);
        Assert.DoesNotContain("<<", text, StringComparison.Ordinal);
        Assert.Contains("Blocked by Mk1 Pod", PartWindowModel.SunText(new SolarPanelExposure(0.0, false, null, false, 0.0, "Mk1 Pod", 0.0)), StringComparison.Ordinal);
    }

    [Fact]
    public void Plan1695_a_tracking_panel_that_turns_is_measured_again_though_the_sun_has_not_moved()
    {
        var parts = new List<CraftAssemblyPart> { Part("tank", "tank", Vec3.Zero), Part("panel", "solarPanel", new Vec3(1.2, 0, 0)) };
        var snapshot = ArmSnapshot(parts, tracking: true);
        var sun = Sun10DegreesOffNose();
        var angle = 0.0;
        double AngleOf(string id) => angle;
        var cache = new SolarPanelShadeCache();
        cache.Update(parts, snapshot.VariableGenerators, sun, 0.02, ArmExtents, null, null, AngleOf);
        Assert.Equal(1, cache.Measurements);
        angle = 0.5;
        cache.Update(parts, snapshot.VariableGenerators, sun, SolarPanelShadeCache.IntervalSeconds + 0.01, ArmExtents, null, null, AngleOf);
        Assert.Equal(2, cache.Measurements);
        cache.Update(parts, snapshot.VariableGenerators, sun, 0.3, ArmExtents, null, null, AngleOf);
        Assert.Equal(2, cache.Measurements);
    }

    /// <summary>The cost of one measurement on the 600-part benchmark shape: a column of tanks with 40 panels round it.</summary>
    /// <remarks>Plan 2206: a timing test, so it is Slow (out of the quick tier); the bound is a ratio to a shape build timed in the same run.</remarks>
    [Fact]
    [Trait("Tier", "Slow")]
    public void One_measurement_on_a_600_part_craft_costs_a_few_shape_builds_not_a_scan_per_ray()
    {
        var parts = new List<CraftAssemblyPart>();
        for (var i = 0; i < 560; i++)
            parts.Add(Part("t" + i, "tank", new Vec3((i % 8) * 1.2, (i / 8) * 1.2, 0)));
        for (var i = 0; i < 40; i++)
            parts.Add(Part("p" + i, "solarPanel", new Vec3(-1.5 - (i % 5) * 1.2, (i / 5) * 3.0, 0)));
        var snapshot = Snapshot(parts, tracking: false, Inventory());
        Assert.Equal(40, snapshot.VariableGenerators.Count);
        var sun = Body(1, 0.4, 0.2);

        // Plan 1677: the parts as mesh hulls (a 24-sided tank skin, a flat panel), the shape the flight uses when the install's models read.
        var hulls = new Dictionary<string, Vec3d[]>(StringComparer.Ordinal) { ["tank"] = Cylinder(0.5, 1.0, 24), ["solarPanel"] = Slab(1.0, 0.1, 1.0) };
        foreach (var (label, h) in new[] { ("boxes", (Dictionary<string, Vec3d[]>?)null), ("hulls", hulls) })
        {
            var shapes = SolarPanelShade.BuildShapes(parts, Extents, null, h);
            var last = SolarPanelShade.Clear;
            for (var i = 0; i < 40; i++) // warm-up (JIT): the first 30 calls run as unoptimised tier-0 code (plan 1672)
            {
                last = SolarPanelShade.Compute(parts, snapshot.VariableGenerators, sun, shapes);
                SolarPanelShade.BuildShapes(parts, Extents, null, h);
            }
            // Plan 2206: a load-independent figure. The cast is compared with one shape build of the same craft, timed in the same run on this thread,
            // so a loaded machine slows both alike (absolute figures on this shared machine swung 2x between runs). The shapes are built once per part
            // list (plan 1677), so a cast is a few shape builds at most; a cast that scans the craft per ray would be many.
            var rays = FastestMs(5, 40, () => last = SolarPanelShade.Compute(parts, snapshot.VariableGenerators, sun, shapes));
            var build = FastestMs(5, 40, () => SolarPanelShade.BuildShapes(parts, Extents, null, h));
            var casts = rays / build;
            _out.WriteLine($"600 parts, 40 panels, {label}: rays {rays:0.000} ms, shapes {build:0.000} ms, a cast is {casts:0.00} shape builds, {last.Blocked.Count} panels blocked, {last.LitShare.Count} partly lit");
            // Measured 0.5 to 2.8 shape builds here (the hull case is the high one, under load). A cast that scanned the craft per ray would be well past 6.
            Assert.True(casts < 6.0, $"{label}: a cast is {casts:0.00} shape builds ({rays} ms against {build} ms)");
        }
    }

    /// <summary>The fastest of <paramref name="batches"/> batches of <paramref name="runs"/> calls, in ms a call (a load spike lands in one batch, not in the figure).</summary>
    private static double FastestMs(int batches, int runs, Action action)
    {
        var best = double.MaxValue;
        for (var batch = 0; batch < batches; batch++)
        {
            var watch = Stopwatch.StartNew();
            for (var i = 0; i < runs; i++)
                action();
            watch.Stop();
            best = System.Math.Min(best, watch.Elapsed.TotalMilliseconds / runs);
        }
        return best;
    }

    private static Vec3d[] Cylinder(double radius, double height, int sides)
    {
        var list = new List<Vec3d>();
        for (var i = 0; i < sides; i++)
        {
            var a = 2 * System.Math.PI * i / sides;
            list.Add(new Vec3d(radius * System.Math.Cos(a), -height / 2, radius * System.Math.Sin(a)));
            list.Add(new Vec3d(radius * System.Math.Cos(a), height / 2, radius * System.Math.Sin(a)));
        }
        return list.ToArray();
    }

    private static Vec3d[] Slab(double x, double y, double z)
    {
        var list = new List<Vec3d>();
        for (var sx = -1; sx <= 1; sx += 2)
            for (var sy = -1; sy <= 1; sy += 2)
                for (var sz = -1; sz <= 1; sz += 2)
                    list.Add(new Vec3d(sx * x / 2, sy * y / 2, sz * z / 2));
        return list.ToArray();
    }

    /// <summary>Plan 1677: a part covering one edge of a panel takes only that share of its output; the round tank's hull lets a ray pass that its square box stopped.</summary>
    [Fact]
    public void A_part_over_one_edge_of_the_panel_takes_a_share_and_a_round_hull_lets_a_grazing_ray_pass()
    {
        var hulls = new Dictionary<string, Vec3d[]>(StringComparer.Ordinal) { ["tank"] = Cylinder(0.5, 1.0, 24), ["solarPanel"] = Slab(1.0, 0.1, 1.0) };
        // A tank 2 m over the panel, moved 0.6 m along X: it covers the panel's +X edge only (one column of three of the 3 x 3 rays).
        var parts = new List<CraftAssemblyPart> { Part("panel", "solarPanel", Vec3.Zero), Part("tankA", "tank", new Vec3(0.6, 2, 0)) };
        var snapshot = Snapshot(parts, tracking: false, Inventory());
        var shade = SolarPanelShade.Compute(parts, snapshot.VariableGenerators, Body(0, 1, 0), Extents, null, hulls);
        Assert.Empty(shade.Blocked);
        var share = shade.ShareOf("panel");
        _out.WriteLine($"lit share {share:0.000}");
        Assert.Equal(6.0 / 9.0, share, 9);

        // The same panel output through the pool: that share of the open panel's.
        var inventory = Inventory();
        var gen = snapshot.VariableGenerators[0];
        var sunAtPanel = gen.NormalBodyFrame.Normalized;
        var world = World().Value;
        var open = ElectricalSystem.StepPool(snapshot, inventory, sunAtPanel, new PanelTrackingState(), 1.0, world, Vec3.Zero, sunBodyId: 0);
        var partly = ElectricalSystem.StepPool(snapshot, inventory, sunAtPanel, new PanelTrackingState(), 1.0, world, Vec3.Zero, sunBodyId: 0,
            shadedPanels: shade.Blocked, panelLitShare: shade.LitShare);
        Assert.Equal(open.TotalGeneration * share, partly.TotalGeneration, 6);

        // A round tank straight over the panel and wider than it blocks every ray: blocked and named, with hulls as with boxes. One no wider than the panel leaves its corners lit.
        var over = new List<CraftAssemblyPart> { Part("panel", "solarPanel", Vec3.Zero), Part("tankA", "tank", new Vec3(0, 2, 0)) };
        var wide = new Dictionary<string, Vec3d[]>(StringComparer.Ordinal) { ["tank"] = Cylinder(0.75, 1.0, 24), ["solarPanel"] = Slab(1.0, 0.1, 1.0) };
        Assert.Equal("tankA", SolarPanelShade.Compute(over, snapshot.VariableGenerators, Body(0, 1, 0), Extents, null, wide).Blocked["panel"]);
        Assert.Equal(4.0 / 9.0, SolarPanelShade.Compute(over, snapshot.VariableGenerators, Body(0, 1, 0), Extents, null, hulls).ShareOf("panel"), 9);

        // A ray past the round tank's 45-degree side: a 0.5 m skin is 0.354 m out along each axis there, the drag box (1 m, shrunk to 0.85) 0.425 m.
        var small = new Dictionary<string, Vec3d[]>(StringComparer.Ordinal) { ["tank"] = Cylinder(0.5, 1.0, 24), ["solarPanel"] = Slab(0.02, 0.02, 0.02) };
        var corner = new List<CraftAssemblyPart> { Part("panel", "solarPanel", new Vec3(0.39, 0, 0.39)), Part("tankA", "tank", new Vec3(0, 2, 0)) };
        var cornerSnap = Snapshot(corner, tracking: false, Inventory());
        var tankAsBox = new Dictionary<string, Vec3d[]>(StringComparer.Ordinal) { ["solarPanel"] = Slab(0.02, 0.02, 0.02) };
        Assert.True(SolarPanelShade.Compute(corner, cornerSnap.VariableGenerators, Body(0, 1, 0), Extents, null, tankAsBox).Blocked.ContainsKey("panel"), "the box stops it");
        Assert.Equal(1.0, SolarPanelShade.Compute(corner, cornerSnap.VariableGenerators, Body(0, 1, 0), Extents, null, small).ShareOf("panel"), 9);
    }

    private static Vec3d[] Corners(double x0, double x1, double y0, double y1, double z0, double z1) =>
        new[] { new Vec3d(x0, y0, z0), new Vec3d(x1, y0, z0), new Vec3d(x0, y1, z0), new Vec3d(x1, y1, z0), new Vec3d(x0, y0, z1), new Vec3d(x1, y0, z1), new Vec3d(x0, y1, z1), new Vec3d(x1, y1, z1) };

    /// <summary>
    /// Plan 1707: a deployable panel blocks other panels from its deployed shape while it is extended and from its folded shape while it is retracted. Panel B sits at the
    /// origin; panel A, 4 m away, has its folded hull out of B's way and its deployed hull (a plate over B, between B and the sun above). A extended: B is shaded by A.
    /// Retracted, or with no deployed hull, B is lit. A cache that sees A settle into its deployed pose measures again at once, without a sun move or an interval.
    /// </summary>
    [Fact]
    public void Plan1707_a_deployed_panel_shades_the_panel_behind_it_from_its_deployed_hull_and_a_folded_one_does_not()
    {
        var parts = new List<CraftAssemblyPart> { Part("panelB", "solarPanel", Vec3.Zero), Part("panelA", "solarPanel", new Vec3(0, 0, 4)) };
        var sun = Body(0, 1, 0);
        var generators = Snapshot(parts, tracking: false, Inventory()).VariableGenerators;
        var stored = new Dictionary<string, Vec3d[]>(StringComparer.Ordinal) { ["solarPanel"] = Corners(-1, 1, -0.1, 0.1, -1, 1) };
        // The deployed plate: 0.5 to 1.5 m above panel A's origin, over B (A's origin is z = 4, so the plate is at z -1 to 1 in the assembly).
        var deployed = new Dictionary<string, Vec3d[]>(StringComparer.Ordinal) { ["solarPanel"] = Corners(-1, 1, 0.5, 1.5, -5, -3) };
        var extended = new Dictionary<string, DeployState>(StringComparer.Ordinal)
        {
            ["panelA"] = new DeployState(DeployPhase.Extended, 1.0),
            ["panelB"] = new DeployState(DeployPhase.Retracted, 0.0),
        };
        var retracted = new Dictionary<string, DeployState>(StringComparer.Ordinal)
        {
            ["panelA"] = new DeployState(DeployPhase.Retracted, 0.0),
            ["panelB"] = new DeployState(DeployPhase.Retracted, 0.0),
        };

        var deployedShade = SolarPanelShade.Compute(parts, generators, sun, Extents, null, stored, null, extended, deployed);
        Assert.Equal("panelA", deployedShade.Blocked["panelB"]);
        Assert.False(SolarPanelShade.Compute(parts, generators, sun, Extents, null, stored, null, retracted, deployed).Blocked.ContainsKey("panelB"), "folded: the stored hull is out of the way");
        Assert.False(SolarPanelShade.Compute(parts, generators, sun, Extents, null, stored, null, extended, null).Blocked.ContainsKey("panelB"), "no deployed hull: the stored one stays");
        Assert.False(deployedShade.Blocked.ContainsKey("panelA"), "a panel is never shaded by its own part");

        // The cache: the same list, sun and interval; only A's state changes, so the shape is measured again at once.
        var cache = new SolarPanelShadeCache();
        Assert.False(cache.Update(parts, generators, sun, 0.0, Extents, null, stored, null, retracted, deployed).Blocked.ContainsKey("panelB"));
        Assert.True(cache.Update(parts, generators, sun, 0.0, Extents, null, stored, null, extended, deployed).Blocked.ContainsKey("panelB"), "A settled into its deployed pose");
        Assert.False(cache.Update(parts, generators, sun, 0.0, Extents, null, stored, null, retracted, deployed).Blocked.ContainsKey("panelB"), "and back to folded");
    }

    /// <summary>
    /// Plan 1710: any deployable part (here an antenna, not a panel) blocks a panel from its deployed shape while it is extended, and from its folded shape while it is retracted.
    /// </summary>
    [Fact]
    public void Plan1710_a_deployed_antenna_blocks_a_panel_from_its_deployed_shape_and_a_folded_one_does_not()
    {
        var parts = new List<CraftAssemblyPart> { Part("panelB", "solarPanel", Vec3.Zero), Part("dish", "longAntenna", new Vec3(0, 0, 4)) };
        var sun = Body(0, 1, 0);
        var generators = Snapshot(parts, tracking: false, Inventory()).VariableGenerators;
        // The antenna's folded hull is far from the sun's path; its deployed hull lies over panel B (the same place as the plate of plan 1707).
        var stored = new Dictionary<string, Vec3d[]>(StringComparer.Ordinal)
        {
            ["solarPanel"] = Corners(-1, 1, -0.1, 0.1, -1, 1),
            ["longAntenna"] = Corners(-0.2, 0.2, 0.5, 1.5, 3, 4),
        };
        var deployed = new Dictionary<string, Vec3d[]>(StringComparer.Ordinal)
        {
            ["longAntenna"] = Corners(-1, 1, 0.5, 1.5, -5, -3),
        };
        var extended = new Dictionary<string, DeployState>(StringComparer.Ordinal) { ["dish"] = new DeployState(DeployPhase.Extended, 1.0) };
        var retracted = new Dictionary<string, DeployState>(StringComparer.Ordinal) { ["dish"] = new DeployState(DeployPhase.Retracted, 0.0) };

        Assert.Equal("dish", SolarPanelShade.Compute(parts, generators, sun, Extents, null, stored, null, extended, deployed).Blocked["panelB"]);
        Assert.False(SolarPanelShade.Compute(parts, generators, sun, Extents, null, stored, null, retracted, deployed).Blocked.ContainsKey("panelB"), "folded: the stored hull is out of the way");
        Assert.False(SolarPanelShade.Compute(parts, generators, sun, Extents, null, stored, null, extended, null).Blocked.ContainsKey("panelB"), "no deployed hull: the stored one stays");
    }

    /// <summary>
    /// Plan 1710: a part in motion takes its deployed shape from the halfway point of its transition, not from its end: an extending part before the halfway point has its folded
    /// shape, a retracting one its deployed shape until it has passed the halfway point.
    /// </summary>
    [Fact]
    public void Plan1710_the_shape_switches_at_the_halfway_point_of_a_transition()
    {
        var parts = new List<CraftAssemblyPart> { Part("panelB", "solarPanel", Vec3.Zero), Part("panelA", "solarPanel", new Vec3(0, 0, 4)) };
        var sun = Body(0, 1, 0);
        var generators = Snapshot(parts, tracking: false, Inventory()).VariableGenerators;
        var stored = new Dictionary<string, Vec3d[]>(StringComparer.Ordinal) { ["solarPanel"] = Corners(-1, 1, -0.1, 0.1, -1, 1) };
        var deployed = new Dictionary<string, Vec3d[]>(StringComparer.Ordinal) { ["solarPanel"] = Corners(-1, 1, 0.5, 1.5, -5, -3) };

        bool BlockedAt(DeployState a) =>
            SolarPanelShade.Compute(parts, generators, sun, Extents, null, stored, null, new Dictionary<string, DeployState>(StringComparer.Ordinal) { ["panelA"] = a }, deployed)
                .Blocked.ContainsKey("panelB");

        Assert.False(BlockedAt(new DeployState(DeployPhase.Extending, 0.4)), "extending, before the halfway point: folded");
        Assert.True(BlockedAt(new DeployState(DeployPhase.Extending, 0.6)), "extending, past the halfway point: deployed");
        Assert.True(BlockedAt(new DeployState(DeployPhase.Retracting, 0.4)), "retracting, before the halfway point: still deployed");
        Assert.False(BlockedAt(new DeployState(DeployPhase.Retracting, 0.6)), "retracting, past the halfway point: folded");

        // The cache rebuilds once when the part crosses the halfway point, and not on the steps in between.
        var cache = new SolarPanelShadeCache();
        Assert.False(cache.Update(parts, generators, sun, 0.0, Extents, null, stored, null, Single("panelA", new DeployState(DeployPhase.Extending, 0.4)), deployed).Blocked.ContainsKey("panelB"));
        var measured = cache.Measurements;
        Assert.False(cache.Update(parts, generators, sun, 0.0, Extents, null, stored, null, Single("panelA", new DeployState(DeployPhase.Extending, 0.45)), deployed).Blocked.ContainsKey("panelB"));
        Assert.Equal(measured, cache.Measurements);
        Assert.True(cache.Update(parts, generators, sun, 0.0, Extents, null, stored, null, Single("panelA", new DeployState(DeployPhase.Extending, 0.55)), deployed).Blocked.ContainsKey("panelB"), "past the halfway point at once");
    }

    private static Dictionary<string, DeployState> Single(string id, DeployState state) =>
        new(StringComparer.Ordinal) { [id] = state };

    /// <summary>Plan 1718: a flat 1 m by 6 m panel, 2 cm thick, as a box shape (its long side along the assembly Z).</summary>
    private static readonly IReadOnlyDictionary<string, DragCube> FlatExtents = new Dictionary<string, DragCube>(StringComparer.Ordinal)
    {
        ["flat"] = Box(1.0, 0.02, 6.0),
    };

    /// <summary>
    /// Plan 1718: the nine ray origins of a panel cover its face (at least 80 % of its length and its width, measured on its own axes) and lie on the face plane
    /// (within 2 cm), whether the sun is square to the face or edge-on to it. The old grid took the axis most along the sun as the face normal, so an edge-on panel's
    /// origins spanned its width and its thickness and bunched along one edge.
    /// </summary>
    [Theory]
    [InlineData(0.0, 0.0, 1.0)]
    [InlineData(0.0, 1.0, 0.0)]
    [InlineData(1.0, 0.0, 0.0)]
    public void Plan1718_the_ray_origins_of_a_panel_cover_its_face_and_lie_on_it_whatever_the_sun_does(double sx, double sy, double sz)
    {
        var parts = new List<CraftAssemblyPart> { Part("panel", "flat", Vec3.Zero) };
        var shapes = SolarPanelShade.BuildShapes(parts, FlatExtents, null);
        var sun = Body(sx, sy, sz);
        Span<Vec3> origins = stackalloc Vec3[SolarPanelShade.SamplesPerPanel];
        var count = SolarPanelShade.SampleOrigins(shapes, 0, sun, origins, out _);
        Assert.Equal(SolarPanelShade.SamplesPerPanel, count);

        var at = shapes.Start[0];
        var centre = shapes.Centre[0];
        // The thinnest of the panel's three axes is its normal: every origin is on the face plane through the centre.
        var normal = 0;
        for (var k = 1; k < 3; k++)
            if (shapes.Hi[at + k] - shapes.Lo[at + k] < shapes.Hi[at + normal] - shapes.Lo[at + normal])
                normal = k;
        for (var i = 0; i < count; i++)
            Assert.True(System.Math.Abs(Vec3.Dot(origins[i] - centre, shapes.Axis[at + normal])) <= 0.02, $"origin {i} is off the face plane");

        for (var k = 0; k < 3; k++)
        {
            if (k == normal)
                continue;
            var lo = double.MaxValue;
            var hi = double.MinValue;
            for (var i = 0; i < count; i++)
            {
                var d = Vec3.Dot(origins[i] - centre, shapes.Axis[at + k]);
                lo = System.Math.Min(lo, d);
                hi = System.Math.Max(hi, d);
            }
            var side = shapes.Hi[at + k] - shapes.Lo[at + k];
            Assert.True((hi - lo) >= 0.8 * side - 1e-9,
                $"the origins span {(hi - lo) / side:0.00} of the side {k} (sun {sx},{sy},{sz}); at least 0.80 is needed");
        }
    }

    /// <summary>
    /// Plan 1718: every ray the overlay draws (<see cref="SolarPanelShade.DebugRays"/>, the rays the shade is cast with) runs parallel to the sun within 0.5 degrees, in
    /// the body frame. The head maps the body frame to the drawn one with a linear map (<c>GodotFrames.Position</c>), which keeps parallel lines parallel.
    /// </summary>
    [Fact]
    public void Plan1718_every_drawn_shade_ray_is_parallel_to_the_sun_within_half_a_degree()
    {
        var parts = new List<CraftAssemblyPart>
        {
            Part("tank", "tank", Vec3.Zero),
            Part("p0", "solarPanel", new Vec3(1.2, 0, 0)),
            Part("p1", "solarPanel", new Vec3(-1.2, 0, 0)),
            Part("p2", "solarPanel", new Vec3(0, 0, 1.2)),
            Part("p3", "solarPanel", new Vec3(0, 0, -1.2)),
        };
        var snapshot = Snapshot(parts, tracking: false, Inventory());
        var sun = Body(0.7, 0.7, 0.2);
        var shapes = SolarPanelShade.BuildShapes(parts, Extents, null);
        var fans = SolarPanelShade.DebugRays(parts, snapshot.VariableGenerators, sun, shapes, null, 3.0);
        Assert.Equal(4, fans.Length);
        var cos = System.Math.Cos(0.5 * System.Math.PI / 180.0);
        var rays = 0;
        foreach (var fan in fans)
            for (var s = 0; s < fan.Origins.Length; s++)
            {
                var dir = (fan.Ends[s] - fan.Origins[s]).Normalized;
                Assert.True(Vec3.Dot(dir, sun) >= cos, $"panel {fan.PartInstanceId} ray {s} is {System.Math.Acos(System.Math.Min(1.0, Vec3.Dot(dir, sun))) * 180.0 / System.Math.PI:0.00} degrees off the sun");
                rays++;
            }
        Assert.Equal(36, rays);
    }
}
