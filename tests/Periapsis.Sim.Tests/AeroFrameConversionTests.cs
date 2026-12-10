// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// The frame contract on the parts handed to the aerodynamic sampler (plan 027 Block 3).
/// <para>
/// <c>VesselAeroSampler.Sample</c> names its parameter <c>comRelativeParts</c> and documents it as
/// CoM-relative, and <c>PhysicsIntegrator</c> rotates the airstream into the vessel BODY frame before
/// sampling. <c>DemoFreePlaySession</c> was handing it raw assembly parts instead — origin at the root
/// part, stack along +Y — which is wrong on both counts at once.
/// </para>
/// <para>
/// The cost, measured in flight on a pod + FL-T100 + LV-T45 at 152 m/s and 11 degrees angle of
/// attack: a 5,042 N.m drag moment with an application point of (0.000, -0.597, 0.101), against about
/// 300 N.m at an arm of 0.025 m when the same craft is sampled with correct poses. Sixteen times too
/// much aerodynamic moment — enough to saturate the craft's entire 6,923 N.m of control authority and
/// tumble it on every ascent. Drag MAGNITUDE was unaffected, which is exactly why it went unnoticed:
/// speed, altitude and drag all looked plausible while the lever arm was nonsense.
/// </para>
/// <para>
/// No test caught it, and none could: the aero wiring is unreachable from any fixture, because the
/// synthetic test craft has no drag cubes. Hence these tests assert on the conversion itself.
/// </para>
/// </summary>
public sealed class AeroFrameConversionTests
{
    /// <summary>The player's craft: assembly poses, stack along +Y, origin at the root pod.</summary>
    private static CraftAssemblyPart[] AssemblyParts() =>
        new[]
        {
            new CraftAssemblyPart("pod_1", "mk1pod_v2", new Pose(new Vec3(0, 0, 0), Quat.Identity), MassKg: 800.0),
            new CraftAssemblyPart("tank_1", "fuelTankSmall", new Pose(new Vec3(0, -0.960, 0), Quat.Identity), MassKg: 562.5),
            new CraftAssemblyPart("eng_1", "liquidEngine2_v2", new Pose(new Vec3(0, -1.5155, 0), Quat.Identity), MassKg: 1500.0),
        };

    /// <summary>
    /// Derived from the fixture, not written down. The first version of this test hardcoded −0.983
    /// and failed by 2.05e-4 m — the rounding, not the code. A CoM-relative assertion has to use the
    /// exact same CoM the conversion is given, or it measures the test's own arithmetic.
    /// </summary>
    private static Vec3 CentreOfMassOf(CraftAssemblyPart[] parts)
    {
        var weighted = Vec3.Zero;
        var total = 0.0;
        foreach (var p in parts)
        {
            var m = p.MassKg ?? 0;
            weighted += p.LocalPose.Position * m;
            total += m;
        }
        return weighted / total;
    }

    [Fact]
    public void Converted_parts_are_measured_from_the_centre_of_mass_and_run_along_the_body_thruster_axis_not_the_assembly_stack_axis()
    {
        // Mass-weighted centroid of the converted poses must be the origin. Asserted against zero —
        // a property of "CoM-relative" itself, independent of the conversion's algebra.
        var converted = DemoFreePlaySession.ToBodyFrameAboutCom(AssemblyParts(), CentreOfMassOf(AssemblyParts()));

        var weighted = Vec3.Zero;
        var total = 0.0;
        foreach (var p in converted)
        {
            var m = p.MassKg ?? 0;
            weighted += p.LocalPose.Position * m;
            total += m;
        }

        var centroid = weighted / total;
        Assert.True(
            centroid.Magnitude < 1e-9,
            $"the converted parts' centre of mass sits at {centroid}, not the origin. Aerodynamic " +
            "lever arms are being measured from the wrong point, which inflates every aero moment " +
            "by the root-to-CoM distance.");

        // Assembly stacks run along Y; the body frame's thruster axis is +Z (FlightControls'
        // convention, and the frame PhysicsIntegrator rotates the airstream into). After conversion
        // the spread must be along Z with nothing left on Y — the Y-dominant application point seen
        // in flight was this exact confusion.
        double spreadY = 0, spreadZ = 0;
        foreach (var p in converted)
        {
            spreadY = System.Math.Max(spreadY, System.Math.Abs(p.LocalPose.Position.Y));
            spreadZ = System.Math.Max(spreadZ, System.Math.Abs(p.LocalPose.Position.Z));
        }

        Assert.True(
            spreadZ > 0.4,
            $"the converted stack spans only {spreadZ:F3} m along the body thruster axis; a three-part " +
            "rocket must extend along Z.");
        Assert.True(
            spreadY < 1e-9,
            $"the converted stack still spans {spreadY:F3} m along body Y. Assembly axes have not " +
            "been rotated into body axes, so a purely axial airstream will cross a lateral lever arm " +
            "and manufacture a large aerodynamic moment out of nothing.");
    }

    [Fact]
    public void Part_identity_and_mass_survive_the_conversion()
    {
        // The drag-cube join is by part NAME, so losing or reordering names would silently drop a
        // part's aero contribution entirely.
        var assembly = AssemblyParts();
        var converted = DemoFreePlaySession.ToBodyFrameAboutCom(assembly, CentreOfMassOf(assembly));

        Assert.Equal(assembly.Length, converted.Count);
        for (var i = 0; i < assembly.Length; i++)
        {
            Assert.Equal(assembly[i].PartName, converted[i].PartName);
            Assert.Equal(assembly[i].PartInstanceId, converted[i].PartInstanceId);
            Assert.Equal(assembly[i].MassKg, converted[i].MassKg);
        }
    }
}
