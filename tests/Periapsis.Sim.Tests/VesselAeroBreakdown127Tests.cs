// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 127: the per-part aero breakdown sums to the totals and changes nothing when it is off.</summary>
public class VesselAeroBreakdown127Tests
{
    private static DragCube Cube(string label, double x, double y, double z)
    {
        var faces = new[]
        {
            new DragCubeFace(x, 0.5, 1.0), new DragCubeFace(x, 0.5, 1.0),
            new DragCubeFace(y, 0.5, 1.0), new DragCubeFace(y, 0.5, 1.0),
            new DragCubeFace(z, 0.5, 1.0), new DragCubeFace(z, 0.5, 1.0),
        };
        return new DragCube(label, faces, new Vec3d(0, 0.1, 0), new Vec3d(1, 1, 1));
    }

    private static CraftAssemblyPart Part(string id, string name, Vec3 position, Quat? rotation = null) =>
        new(id, name, new Pose(position, rotation ?? Quat.Identity), null);

    private static (List<CraftAssemblyPart> Parts, IReadOnlyDictionary<string, PartDragCubes> Cubes,
        IReadOnlyDictionary<string, LiftingSurfaceEntry> Wings, VesselDragOcclusion Occlusion) BuildCraft()
    {
        var parts = new List<CraftAssemblyPart>
        {
            Part("tank_1", "tank", new Vec3(0, 0, 0)),
            Part("nose_1", "nose", new Vec3(0, 1.0, 0)),
            Part("wingL_1", "wing", new Vec3(-1.5, 0.2, 0), new Quat(0, 0, 0.1, 0.995).Normalized),
            Part("wingR_1", "wing", new Vec3(1.5, 0.2, 0), new Quat(0, 0, -0.1, 0.995).Normalized),
        };
        var cubes = new Dictionary<string, PartDragCubes>
        {
            ["tank"] = new PartDragCubes("x/tank", new[] { Cube("Default", 1.2, 3.0, 4.0) }),
            ["nose"] = new PartDragCubes("x/nose", new[] { Cube("Default", 0.4, 0.8, 0.5) }),
            ["wing"] = new PartDragCubes("x/wing", new[] { Cube("Default", 0.3, 0.2, 1.6) }),
        };
        var wings = new Dictionary<string, LiftingSurfaceEntry>
        {
            ["wing"] = new LiftingSurfaceEntry("wing", 1.6, "Default"),
        };
        var occlusion = new VesselDragOcclusion(
            new Dictionary<string, double[]>
            {
                ["tank_1"] = new[] { 0.0, 0.0, 0.5, 0.5, 0.0, 0.0 },
                ["nose_1"] = new[] { 0.0, 0.0, 0.0, 0.8, 0.0, 0.0 },
            },
            new Dictionary<string, string>());
        return (parts, cubes, wings, occlusion);
    }

    private static VesselAeroResult Sample(
        VesselAeroBreakdown? sink, Vec3 flow, out List<CraftAssemblyPart> parts, bool useSinkOnOcclusion = false)
    {
        var (p, cubes, wings, occlusion) = BuildCraft();
        parts = p;
        if (useSinkOnOcclusion)
            occlusion = occlusion with { BreakdownSink = sink };
        return VesselAeroSampler.Sample(
            Quat.Identity, flow, 0.3, 1.2, p, cubes, DragCubeSamplerTests.Fixture(),
            liftingSurfacesByPartName: wings, dragOcclusion: occlusion,
            breakdown: useSinkOnOcclusion ? null : sink);
    }

    [Fact]
    public void Parts_sum_to_the_totals_for_a_multi_part_craft_with_a_wing()
    {
        var flow = new Vec3(8, -30, -110);
        var sink = new VesselAeroBreakdown();
        var result = Sample(sink, flow, out _);

        Assert.Equal(4, sink.Parts.Count);

        var cube = Vec3.Zero;
        var surface = Vec3.Zero;
        foreach (var p in sink.Parts)
        {
            cube += p.CubeForce;
            surface += p.SurfaceForce;
            Assert.Equal(p.CubeForce.Magnitude, p.CubeDragNewtons, 9);
        }

        Assert.True(result.DragForce.Magnitude > 1.0);
        Assert.True(result.LiftForce.Magnitude > 1.0);
        Assert.Equal(result.DragForce.X, cube.X, 6);
        Assert.Equal(result.DragForce.Y, cube.Y, 6);
        Assert.Equal(result.DragForce.Z, cube.Z, 6);
        Assert.Equal(result.LiftForce.X, surface.X, 6);
        Assert.Equal(result.LiftForce.Y, surface.Y, 6);
        Assert.Equal(result.LiftForce.Z, surface.Z, 6);

        // Only the wings are lifting surfaces; the scalars decompose the same force.
        foreach (var p in sink.Parts)
        {
            if (p.PartName == "wing")
            {
                Assert.True(p.LiftNewtons > 0);
                Assert.True(p.InducedDragNewtons > 0);
                var rebuilt = System.Math.Sqrt(p.LiftNewtons * p.LiftNewtons + p.InducedDragNewtons * p.InducedDragNewtons);
                // Lift is perpendicular to the flow and induced drag is along it, so they recompose the force length.
                Assert.Equal(p.SurfaceForce.Magnitude, rebuilt, 6);
            }
            else
            {
                Assert.Equal(0, p.LiftNewtons, 12);
                Assert.Equal(0, p.InducedDragNewtons, 12);
            }
        }

        // Plan 155: the part torques sum to the drag and lift torques.
        var cubeTorque = Vec3.Zero;
        var surfaceTorque = Vec3.Zero;
        foreach (var p in sink.Parts)
        {
            cubeTorque += p.CubeTorque;
            surfaceTorque += p.SurfaceTorque;
        }

        Assert.True(result.DragTorque.Magnitude > 1e-6);
        Assert.True(result.LiftTorque.Magnitude > 1e-6);
        Assert.Equal(result.DragTorque.X, cubeTorque.X, 6);
        Assert.Equal(result.DragTorque.Y, cubeTorque.Y, 6);
        Assert.Equal(result.DragTorque.Z, cubeTorque.Z, 6);
        Assert.Equal(result.LiftTorque.X, surfaceTorque.X, 6);
        Assert.Equal(result.LiftTorque.Y, surfaceTorque.Y, 6);
        Assert.Equal(result.LiftTorque.Z, surfaceTorque.Z, 6);
    }

    [Fact]
    public void A_sink_changes_no_result_and_the_sink_on_the_occlusion_record_fills_and_zero_airspeed_clears_it()
    {
        var flow = new Vec3(8, -30, -110);
        var without = Sample(null, flow, out _);
        var with = Sample(new VesselAeroBreakdown(), flow, out _);

        Assert.Equal(without.NetForce, with.NetForce);
        Assert.Equal(without.NetTorque, with.NetTorque);
        Assert.Equal(without.DragForce, with.DragForce);
        Assert.Equal(without.LiftForce, with.LiftForce);

        var sink = new VesselAeroBreakdown();
        Sample(sink, new Vec3(0, 0, -100), out _, useSinkOnOcclusion: true);
        Assert.Equal(4, sink.Parts.Count);

        Sample(sink, Vec3.Zero, out _, useSinkOnOcclusion: true);
        Assert.Empty(sink.Parts);
    }

    [Fact]
    public void Dominant_face_is_the_largest_term_and_its_area_is_after_occlusion()
    {
        var physics = DragCubeSamplerTests.Fixture();
        // A wide +Y/-Y pair and thin everything else; velocity along +Y makes the +Y face the leading one.
        var cube = Cube("Default", 0.1, 5.0, 0.1);
        var flow = new Vec3(0, 1, 0);

        var plain = DragCubeSampler.DominantFace(cube, flow, 100, 0.3, 1.2, physics);
        Assert.Equal(2, plain.Face);
        Assert.Equal(5.0, plain.Area, 9);
        Assert.Equal(5.0, plain.RawArea, 9);

        var covered = DragCubeSampler.DominantFace(cube, flow, 100, 0.3, 1.2, physics,
            new[] { 0.0, 0.0, 4.9, 0.0, 0.0, 0.0 });
        // +Y now exposes 0.1; the unoccluded -Y face is the biggest remaining term only if it weighs more, so
        // assert what is certain: the reported area is the post-occlusion area of whichever face won.
        Assert.True(covered.Face >= 0);
        var expectedArea = covered.Face == 2 ? 0.1 : cube.Faces[covered.Face].Area;
        Assert.Equal(expectedArea, covered.Area, 9);

        // The per-face terms add up to the sampler's own drag area, occlusion included.
        var reductions = new[] { 0.0, 0.0, 4.9, 1.0, 0.0, 0.0 };
        var dom = DragCubeSampler.DominantFace(cube, flow, 100, 0.3, 1.2, physics, reductions);
        var sample = DragCubeSampler.Sample(cube, flow, 100, 0.3, 1.2, physics, reductions);
        Assert.Equal(sample.DragArea, dom.DragArea, 12);
        Assert.InRange(dom.Share, 0.0, 1.0);
    }
}
