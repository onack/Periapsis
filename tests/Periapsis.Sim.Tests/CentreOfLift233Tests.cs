// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 233: a lifting surface's force acts at the part origin plus its rotated <c>CoLOffset</c>.</summary>
public class CentreOfLift233Tests
{
    private static VesselAeroResult Sample(Vec3 position, Quat rotation, IReadOnlyDictionary<string, Vec3>? offsets, Vec3 velocity)
    {
        var physics = DragCubeSamplerTests.Fixture();
        var parts = new List<CraftAssemblyPart> { new("w_1", "wing", new Pose(position, rotation), null) };
        var occlusion = new VesselDragOcclusion(
            new Dictionary<string, double[]>(), new Dictionary<string, string>(), CentreOfLiftOffsets: offsets);
        return VesselAeroSampler.Sample(
            Quat.Identity, velocity, 0.3, 1.2, parts, new Dictionary<string, PartDragCubes>(), physics,
            liftingSurfacesByPartName: new Dictionary<string, LiftingSurfaceEntry>
                { ["wing"] = new LiftingSurfaceEntry("surface", 50, "Default") },
            dragOcclusion: occlusion);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(40.0)]
    public void Torque_is_the_cross_product_of_origin_plus_rotated_offset_with_the_force(double rotationDegrees)
    {
        var position = new Vec3(0.5, 0.2, -3);
        var rotation = Quat.FromAxisAngle(Vec3.UnitY, rotationDegrees * System.Math.PI / 180.0);
        var offset = new Vec3(-1.2, 0.4, 0);
        var velocity = ControlSurfaces112M2Tests.PositiveAoaVelocity(200, 5);

        var plain = Sample(position, rotation, null, velocity);
        var moved = Sample(position, rotation, new Dictionary<string, Vec3> { ["w_1"] = offset }, velocity);

        Assert.True(plain.NetForce.Magnitude > 1.0);
        Assert.Equal(plain.NetForce.X, moved.NetForce.X, 6);
        Assert.Equal(plain.NetForce.Y, moved.NetForce.Y, 6);
        Assert.Equal(plain.NetForce.Z, moved.NetForce.Z, 6);

        var lever = position + (rotation * Quat.Identity).Rotate(CraftAssembly.AssemblyToBodyPosition(offset));
        var expected = Vec3.Cross(lever, moved.NetForce);
        Assert.Equal(expected.X, moved.NetTorque.X, 4);
        Assert.Equal(expected.Y, moved.NetTorque.Y, 4);
        Assert.Equal(expected.Z, moved.NetTorque.Z, 4);
        Assert.True((moved.NetTorque - plain.NetTorque).Magnitude > 1.0);
    }

    [Fact]
    public void The_key_is_parsed_in_part_axes_zero_or_absent_is_null_and_a_part_without_the_key_is_unchanged()
    {
        static PartDefinition Def(params ConfigElement[] pairs) =>
            new("p", 1.0, "p", "Parts", null, new ConfigNode("PART", pairs));
        var v = DragOcclusion.ReadCentreOfLiftOffset(Def(new ConfigPair("CoLOffset", "-1.2, 0.4, 0")));
        Assert.Equal(new Vec3(-1.2, 0.4, 0), v);
        Assert.Null(DragOcclusion.ReadCentreOfLiftOffset(Def(new ConfigPair("CoLOffset", "0, 0, 0"))));
        Assert.Null(DragOcclusion.ReadCentreOfLiftOffset(Def(new ConfigPair("name", "p"))));

        // Merged from A_part_without_the_key_is_unchanged: an offset under another part's name leaves this wing's torque alone.
        var velocity = ControlSurfaces112M2Tests.PositiveAoaVelocity(200, 5);
        var a = Sample(new Vec3(0, 0, -3), Quat.Identity, null, velocity);
        var b = Sample(new Vec3(0, 0, -3), Quat.Identity, new Dictionary<string, Vec3> { ["other_1"] = new Vec3(1, 1, 1) }, velocity);
        Assert.Equal(a.NetTorque.X, b.NetTorque.X, 9);
        Assert.Equal(a.NetTorque.Y, b.NetTorque.Y, 9);
        Assert.Equal(a.NetTorque.Z, b.NetTorque.Z, 9);
    }
}
