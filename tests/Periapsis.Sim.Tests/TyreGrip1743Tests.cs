// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1743: a rolling tyre's sideways grip follows its slip angle (peak near 8 degrees, a fall-off to the install's limit share) and
/// its load (grip per newton falls as load rises). Unit checks on the curve, and a measurement of a settled four-wheel craft sliding
/// sideways at several slip angles.
/// </summary>
public class TyreGrip1743Tests
{
    private const double G = 9.81;
    private const double Mass = 1000;
    private const double Inertia = 1500;
    private const double OuterStep = 0.02;
    private const double Eps = 1e-9;

    private readonly ITestOutputHelper _output;

    public TyreGrip1743Tests(ITestOutputHelper output) => _output = output;

    private static double Rad(double degrees) => degrees * System.Math.PI / 180.0;

    // ── curve and load term ─────────────────────────────────────────────────────────────────

    [Fact]
    public void Slip_term_is_one_up_to_the_peak_and_falls_to_the_limit_share_at_the_limit_angle()
    {
        var ref1 = 2452.0;
        Assert.True(System.Math.Abs(GroundContactDynamics.TyreSidewaysGripFactor(ref1, ref1, 0.0) - 1.0) < Eps);
        Assert.True(System.Math.Abs(GroundContactDynamics.TyreSidewaysGripFactor(ref1, ref1, Rad(GroundContactDynamics.TyrePeakSlipDegrees)) - 1.0) < Eps);
        Assert.True(System.Math.Abs(GroundContactDynamics.TyreSidewaysGripFactor(ref1, ref1, Rad(GroundContactDynamics.TyreLimitSlipDegrees))
            - GroundContactDynamics.TyreLimitShare) < Eps);
        var midAngle = 0.5 * (GroundContactDynamics.TyrePeakSlipDegrees + GroundContactDynamics.TyreLimitSlipDegrees);
        Assert.True(System.Math.Abs(GroundContactDynamics.TyreSidewaysGripFactor(ref1, ref1, Rad(midAngle))
            - 0.5 * (1.0 + GroundContactDynamics.TyreLimitShare)) < Eps);
        Assert.True(System.Math.Abs(GroundContactDynamics.TyreSidewaysGripFactor(ref1, ref1, Rad(60.0)) - GroundContactDynamics.TyreLimitShare) < Eps);
    }

    [Fact]
    public void Load_term_falls_as_load_rises_and_is_bounded()
    {
        const double reference = 2452.0;
        var twice = GroundContactDynamics.TyreSidewaysGripFactor(2 * reference, reference, 0.0);
        Assert.True(System.Math.Abs(twice - System.Math.Pow(2.0, -GroundContactDynamics.TyreLoadExponent)) < Eps);
        Assert.True(twice < 1.0);
        var half = GroundContactDynamics.TyreSidewaysGripFactor(0.5 * reference, reference, 0.0);
        Assert.True(half > 1.0);
        Assert.True(System.Math.Abs(GroundContactDynamics.TyreSidewaysGripFactor(0.001 * reference, reference, 0.0)
            - GroundContactDynamics.TyreLoadFactorMax) < Eps);
        Assert.True(System.Math.Abs(GroundContactDynamics.TyreSidewaysGripFactor(1000 * reference, reference, 0.0)
            - GroundContactDynamics.TyreLoadFactorMin) < Eps);
        // Without a reference load the load term is one.
        Assert.True(System.Math.Abs(GroundContactDynamics.TyreSidewaysGripFactor(5000, 0, 0.0) - 1.0) < Eps);
    }

    // ── settled craft, sideways slide ───────────────────────────────────────────────────────

    private static ContactElement Wheel(string id, Vec3 anchor) =>
        new(id, WheelKind.Free, anchor, new Vec3(0, -1, 0), new Vec3(0, 0, 1), 0.2, 0.35, 50_000, 7_000,
            false, 0.0, 0.0, 0.0, ContactElement.WheelFrictionCoefficient, 1e5);

    private static ContactElement[] Craft() => new[]
    {
        Wheel("FL", new Vec3(-0.8, -0.2, 1.5)),
        Wheel("FR", new Vec3(0.8, -0.2, 1.5)),
        Wheel("RL", new Vec3(-0.8, -0.2, -1.5)),
        Wheel("RR", new Vec3(0.8, -0.2, -1.5)),
    };

    /// <summary>
    /// The sideways grip the craft exerts over one outer step, as a multiple of gravity per unit weight: the change of its sideways speed
    /// over the step (no steer, no drive, no brake) over g. The craft is settled at rest first, then given a speed at <paramref name="slipDegrees"/>
    /// from its heading. Four equal wheels, so the sideways grip is the friction of each wheel (the weight is shared evenly).
    /// </summary>
    private static double MeasureSidewaysMu(double slipDegrees, double speed = 6.0)
    {
        var elements = Craft();
        var states = new ContactElementState[elements.Length];
        var probe = new PlaneGroundProbe(Vec3.Zero, Vec3.UnitY);
        var gravity = new Vec3(0, -G, 0);
        var state = new GroundContactState(new Vec3(0, 1.0, 0), Vec3.Zero, Quat.Identity, Vec3.Zero);
        for (var i = 0; i < 3.0 / OuterStep; i++)
            (state, _) = GroundContactDynamics.Step(state, Mass, Inertia, gravity, elements, states, probe, DriveCommand.None, OuterStep);

        var angle = Rad(slipDegrees);
        // Heading is +Z (forward); the sideways direction is +X (the cross of the up axis and the heading).
        state = state with { Velocity = new Vec3(speed * System.Math.Sin(angle), 0, speed * System.Math.Cos(angle)) };
        var before = state.Velocity.X;
        (state, _) = GroundContactDynamics.Step(state, Mass, Inertia, gravity, elements, states, probe, DriveCommand.None, OuterStep);
        return -(state.Velocity.X - before) / (OuterStep * G);
    }

    [Fact]
    public void Settled_craft_sideways_grip_peaks_near_eight_degrees_and_falls_to_the_limit_share()
    {
        var angles = new[] { 2.0, 4.0, 6.0, 8.0, 10.0, 12.0, 15.0, 20.0, 30.0 };
        var mu = new double[angles.Length];
        for (var i = 0; i < angles.Length; i++)
        {
            mu[i] = MeasureSidewaysMu(angles[i]);
            _output.WriteLine($"slip {angles[i]:0} deg: sideways grip {mu[i]:0.000} per unit weight (friction coefficient {ContactElement.WheelFrictionCoefficient:0.00})");
        }

        var at8 = mu[Array.IndexOf(angles, 8.0)];
        var at20 = mu[Array.IndexOf(angles, 20.0)];
        var at30 = mu[Array.IndexOf(angles, 30.0)];
        Assert.True(at8 > 0.5, $"grip at 8 degrees was {at8}");
        Assert.True(System.Math.Abs(at8 - ContactElement.WheelFrictionCoefficient) < 0.03, $"grip at 8 degrees was {at8}, the peak should be the friction coefficient");
        Assert.True(System.Math.Abs(at20 - ContactElement.WheelFrictionCoefficient * GroundContactDynamics.TyreLimitShare) < 0.03,
            $"grip at 20 degrees was {at20}");
        Assert.True(at30 <= at20 + 0.01, "grip past the limit angle does not rise again");
    }
}
