// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Aero;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Aerodynamic force and torque must be REPORTED, and the reported figure must be the applied one
/// (plan 027 Block 1).
/// <para>
/// Before 027, <c>FlightSession</c> declared <c>lastDragForceBodyFrame</c>,
/// <c>lastDragTorqueBodyFrame</c> and the lift equivalents and assigned them <c>Vec3.Zero</c> — and
/// never anything else. So drag and lift were reported as exactly zero at every speed, for the whole
/// life of the feature: the 025 overlay drew no aero arrow ever, and a 2,319-frame ascent log showed
/// <c>dragN = liftN = 0.000</c> while the craft was visibly being pitched over by aerodynamic forces
/// strong enough to saturate its entire control authority at 158 m/s.
/// </para>
/// <para>
/// The property that matters is not merely "non-zero". It is that reported aero and applied aero are
/// <b>one number</b>. A breakdown recomputed from a second <see cref="VesselAeroSampler"/> pass could
/// disagree with the force the craft actually felt — an overlay showing a plausible arrow that is not
/// the applied force is worse than an overlay showing nothing, because it is trusted. That is the
/// failure 025's own Risk table names, and it is what the sum and consistency assertions below pin.
/// </para>
/// </summary>
public sealed class AeroReportingTests
{
    [Fact]
    public void Drag_and_lift_forces_and_torques_sum_to_the_net_force_and_net_torque_the_sampler_reports()
    {
        // A conserved sum, independent of how either component is computed: whatever split the
        // sampler makes between drag and lift, the two must add up to the force it applies. If a
        // later change starts reporting one of them from a separate pass, this is what breaks.
        // The torque side is the half that actually rotates the craft and the half that was zeroed.
        var craft = AeroFixture.Craft();
        var result = VesselAeroSampler.Sample(
            Quat.Identity,
            new Vec3(0, 12.0, 150.0),        // 150 m/s along the body axis with a small crossflow
            mach: 0.44,
            density: 1.0,
            craft.Parts,
            craft.DragCubes,
            AeroFixture.Physics);

        var forceSum = result.DragForce + result.LiftForce;
        Assert.True(
            (forceSum - result.NetForce).Magnitude < 1e-6 * System.Math.Max(1.0, result.NetForce.Magnitude),
            $"drag {result.DragForce} + lift {result.LiftForce} = {forceSum}, but the net force " +
            $"applied is {result.NetForce}. The reported breakdown is not the applied force.");

        var componentSum = result.DragTorque + result.LiftTorque;
        Assert.True(
            (componentSum - result.NetTorque).Magnitude < 1e-6 * System.Math.Max(1.0, result.NetTorque.Magnitude),
            $"drag torque {result.DragTorque} + lift torque {result.LiftTorque} = {componentSum}, " +
            $"but the net torque applied is {result.NetTorque}.");
    }

    [Fact]
    public void At_flight_speed_in_atmosphere_the_reported_drag_is_not_zero()
    {
        // The regression guard for the actual defect. Zero here was the shipped behaviour.
        var craft = AeroFixture.Craft();
        var result = VesselAeroSampler.Sample(
            Quat.Identity,
            new Vec3(0, 0, 150.0),
            mach: 0.44,
            density: 1.0,
            craft.Parts,
            craft.DragCubes,
            AeroFixture.Physics);

        Assert.True(
            result.DragForce.Magnitude > 1.0,
            $"drag at 150 m/s in sea-level-density air came out {result.DragForce.Magnitude:F3} N. " +
            "Reporting zero drag at flight speed is the 027 defect exactly.");
    }

    [Fact]
    public void In_vacuum_every_reported_aero_component_is_exactly_zero()
    {
        // The converse, so "non-zero" can never be satisfied by a constant.
        var craft = AeroFixture.Craft();
        var result = VesselAeroSampler.Sample(
            Quat.Identity,
            new Vec3(0, 0, 2_000.0),
            mach: 0,
            density: 0,
            craft.Parts,
            craft.DragCubes,
            AeroFixture.Physics);

        Assert.Equal(0.0, result.DragForce.Magnitude, precision: 12);
        Assert.Equal(0.0, result.LiftForce.Magnitude, precision: 12);
        Assert.Equal(0.0, result.DragTorque.Magnitude, precision: 12);
        Assert.Equal(0.0, result.LiftTorque.Magnitude, precision: 12);
    }

    [Fact]
    public void The_aero_application_point_lies_inside_the_airframe()
    {
        // The check that is decisive on its own, and needs no comparison with anything: a centre of
        // pressure outside the craft's own extent is impossible, whatever the reference game does.
        //
        // Measured on the player's craft, the moment arm backed out of an ascent log came to roughly
        // 1.5 m on an airframe spanning about 2.8 m with its centre of mass 0.98 m from the nose —
        // which would put the centre of pressure at or beyond the nose cap. That is the suspicion
        // 027 Block 2 exists to settle; this test states the bound in a form that cannot drift.
        var craft = AeroFixture.Craft();
        var result = VesselAeroSampler.Sample(
            Quat.Identity,
            new Vec3(0, 12.0, 150.0),
            mach: 0.44,
            density: 1.0,
            craft.Parts,
            craft.DragCubes,
            AeroFixture.Physics);

        if (result.DragForce.Magnitude < 1e-6)
            return;   // nothing to place

        // Application point from force and torque, the same reconstruction BuildForceSnapshot uses.
        var arm = Vec3.Cross(result.DragForce, result.DragTorque).Magnitude
                  / result.DragForce.SqrMagnitude;

        Assert.True(
            arm <= AeroFixture.AirframeHalfExtentMetres,
            $"the drag application point sits {arm:F3} m from the centre of mass, outside the " +
            $"{AeroFixture.AirframeHalfExtentMetres:F3} m the airframe actually extends. A centre of " +
            "pressure beyond the craft cannot be right, and it would explain an aerodynamic moment " +
            "large enough to overwhelm the craft's full control authority.");
    }
}
