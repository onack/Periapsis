// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Curves;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Session-level rotation behaviour — the checks that would have caught 021d shipping "wired up but
/// inert": rotation that reaches the presentation layer, costs inertia, and is bounded by real
/// reaction-wheel capacity. Isolated <c>sim/Physics</c> unit tests all passed while none of this did.
/// </summary>
public sealed class DemoFreePlayRotationTests
{
    private const string BodiesText = TestCraftHelper.TestBodiesText;

    /// <summary>Config numbers are invariant-culture; interpolating a double directly would emit
    /// "0,001" under a comma-decimal locale, which the invariant-culture parsers then read as 0.</summary>
    private static string Num(double value) =>
        value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Two-part craft whose pod carries a reaction wheel; tank mass sets the inertia.</summary>
    private static string PartsText(double wheelTorqueKiloNewtonMetres, double tankMassTonnes) => $$"""
        PART
        {
            name = demo.probeCore
            title = Demo Probe Core
            category = Pods
            mass = 0.0015
            MODULE
            {
                name = ModuleReactionWheel
                PitchTorque = {{Num(wheelTorqueKiloNewtonMetres)}}
                YawTorque = {{Num(wheelTorqueKiloNewtonMetres)}}
                RollTorque = {{Num(wheelTorqueKiloNewtonMetres)}}
            }
            MODULE
            {
                name = demo.engine
                resource = LiquidFuel
                isp = 250
                massFlow = 0.059
            }
        }

        PART
        {
            name = demo.fuelTank
            title = Demo Fuel Tank
            category = FuelTank
            mass = {{Num(tankMassTonnes)}}
            RESOURCE
            {
                name = LiquidFuel
                amount = 30
                maxAmount = 30
                flowMode = ALL_VESSEL
                stage = 1
            }
        }
        """;

    /// <summary>Minimal physics config — only its presence and aero scalars matter here.</summary>
    internal static PhysicsConfig MinimalPhysics()
    {
        var flat = new[] { new Keyframe(0, 1, 0, 0, false), new Keyframe(1, 1, 0, 0, false) };
        return new PhysicsConfig(
            dragMultiplier: 1.0,
            dragCubeMultiplier: 1.0,
            angularDragMultiplier: 1.0,
            liftMultiplier: 1.0,
            liftDragMultiplier: 1.0,
            bodyLiftMultiplier: 1.0,
            partRBMassMin: 0.001,
            dragTip: flat,
            dragSurface: flat,
            dragTail: flat,
            dragMultiplierCurve: flat,
            dragCd: flat,
            dragCdPower: flat,
            dragPseudoReynolds: flat,
            liftingSurfaceCurves: new Dictionary<string, LiftingSurfaceCurveSet>(),
            machTemperatureScalar: 21.0,
            machTemperatureVelocityExponent: 0.75,
            thermalMaxIntegrationWarp: 100.0,
            analyticLerpRateSkin: 0.003);
    }

    internal static DemoFreePlaySession CreateSession(
        double wheelTorqueKiloNewtonMetres = 5,
        double tankMassTonnes = 0.004,
        bool withPhysicsConfig = true)
    {
        var partsText = PartsText(wheelTorqueKiloNewtonMetres, tankMassTonnes);
        var catalogue = PartCatalogue.FromText(partsText);
        var densities = CraftResourceBuilder.DensityMap(
            ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));

        var dir = Path.Combine(TestTemp.Root, "periapsis-rot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "test-craft.craft");
        File.WriteAllText(craftPath, TestCraftHelper.TestCraftText);

        return DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: BodiesText,
            spawnOnPad: false,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: withPhysicsConfig ? MinimalPhysics() : null);
    }

    private static double AngleBetween(Quat a, Quat b)
    {
        var axis = a.Rotate(Vec3.UnitZ);
        var other = b.Rotate(Vec3.UnitZ);
        var dot = System.Math.Clamp(Vec3.Dot(axis.Normalized, other.Normalized), -1.0, 1.0);
        return System.Math.Acos(dot);
    }

    private static void HoldPitch(DemoFreePlaySession session, double rate, int steps, double dt = 0.05)
    {
        session.SetControls(session.CurrentControls with { PitchRate = rate });
        for (var i = 0; i < steps; i++)
            session.Step(dt);
    }

    [Fact]
    public void Attitude_dynamics_is_actually_active_for_a_resolvable_craft()
    {
        var session = CreateSession();
        HoldPitch(session, rate: 0.5, steps: 1);

        Assert.True(
            session.AttitudeDynamicsActive,
            "a craft with a resolvable assembly and a physics config must not fall back to the "
            + "kinematic rotation path");
        Assert.True(session.MomentOfInertiaAboutCom > 0);
        // Computing I about the vessel's INERTIAL position instead of its centre of mass gives
        // ~mass × (600 km)² ≈ 1e12 kg·m² for this craft, which zeroes every torque in the sim.
        // A two-part craft a couple of metres long is nowhere near that.
        Assert.InRange(session.MomentOfInertiaAboutCom, 0, 1e6);
    }

    [Fact]
    public void Held_rotation_command_ramps_in_rather_than_snapping()
    {
        // The symptom that motivated the whole 021 series: holding a rotation key spun any craft at
        // the commanded rate instantly. Under real dynamics the first step must fall well short of
        // rate × dt, because torque is finite.
        var session = CreateSession();
        var start = session.EffectiveAttitude;

        const double rate = 1.0;
        const double dt = 0.05;
        HoldPitch(session, rate, steps: 1, dt: dt);

        var firstStep = AngleBetween(start, session.EffectiveAttitude);
        Assert.True(
            firstStep < rate * dt * 0.5,
            $"first step rotated {firstStep} rad; a kinematic snap would be ~{rate * dt} rad");

        // Sustained: holding the command for longer does eventually turn the craft.
        HoldPitch(session, rate: 1.0, steps: 199, dt: dt);
        Assert.True(
            AngleBetween(start, session.EffectiveAttitude) > 0.05,
            "holding a rotation command must actually rotate the craft");
    }

    [Fact]
    public void Rendered_frame_follows_the_dynamics_attitude()
    {
        // CaptureFrame used to hand the presentation layer FlightControls.Attitude unconditionally,
        // so the physics could rotate the vessel all it liked and nothing on screen would change.
        var session = CreateSession();
        HoldPitch(session, rate: 1.0, steps: 100);

        var frame = session.CaptureFrame();
        var rendered = frame.Vessels[DemoFreePlaySession.PrimaryVesselIndex];

        var expected = session.EffectiveAttitude.Rotate(Vec3.UnitZ).Normalized;
        var renderedForward = rendered.CameraLocalForward;
        var actual = new Vec3(renderedForward.X, renderedForward.Y, renderedForward.Z).Normalized;

        Assert.True(
            Vec3.Dot(expected, actual) > 0.999,
            $"rendered forward {actual} does not match dynamics attitude {expected}");
    }

    [Fact]
    public void When_wheels_are_saturated_the_higher_inertia_craft_spins_up_more_slowly()
    {
        // The property `controlGain: momentOfInertia` destroyed by cancelling I out of τ/I.
        //
        // Note the precondition in the name: with authority to spare, a rate controller reaches the
        // commanded rate in its response time whatever the craft masses — that is what a controller
        // is for. Inertia shows up once demand exceeds capacity, so this fixture deliberately uses
        // wheels far too weak for either craft, and compares the resulting angular accelerations.
        var light = CreateSession(wheelTorqueKiloNewtonMetres: 0.001, tankMassTonnes: 0.004);
        var heavy = CreateSession(wheelTorqueKiloNewtonMetres: 0.001, tankMassTonnes: 4.0);

        HoldPitch(light, rate: 1.0, steps: 1);
        HoldPitch(heavy, rate: 1.0, steps: 1);

        Assert.True(
            heavy.MomentOfInertiaAboutCom > light.MomentOfInertiaAboutCom,
            $"fixture is wrong: heavy I={heavy.MomentOfInertiaAboutCom}, light I={light.MomentOfInertiaAboutCom}");

        var lightRate = light.AngularVelocity.Magnitude;
        var heavyRate = heavy.AngularVelocity.Magnitude;

        Assert.True(lightRate > 0, "the light craft should have started rotating");
        Assert.True(
            heavyRate < lightRate,
            $"heavy craft reached {heavyRate} rad/s, light craft {lightRate} rad/s — inertia must matter "
            + "once torque saturates");
    }

    [Fact]
    public void More_reaction_wheel_capacity_turns_the_same_craft_faster()
    {
        // 0.0005 kN·m is well under this craft's torque demand, so the weak craft stays saturated
        // and its rate is capacity-limited; the strong one is not.
        var weak = CreateSession(wheelTorqueKiloNewtonMetres: 0.0005);
        var strong = CreateSession(wheelTorqueKiloNewtonMetres: 5);

        HoldPitch(weak, rate: 1.0, steps: 20);
        HoldPitch(strong, rate: 1.0, steps: 20);

        Assert.True(
            strong.AngularVelocity.Magnitude > weak.AngularVelocity.Magnitude,
            $"strong craft reached {strong.AngularVelocity.Magnitude} rad/s, weak craft "
            + $"{weak.AngularVelocity.Magnitude} rad/s — more torque must turn faster");
    }

    [Fact]
    public void A_craft_with_no_wheels_and_no_rcs_does_not_respond_to_rotation_input()
    {
        var session = CreateSession(wheelTorqueKiloNewtonMetres: 0);
        var start = session.EffectiveAttitude;

        HoldPitch(session, rate: 1.0, steps: 200);

        Assert.True(
            AngleBetween(start, session.EffectiveAttitude) < 1e-9,
            "with no torque source at all the craft must not turn");
    }

    [Fact]
    public void Rcs_toggle_is_off_by_default_and_round_trips()
    {
        var session = CreateSession();
        Assert.False(session.RcsEnabled);
        Assert.True(session.ToggleRcs());
        Assert.True(session.RcsEnabled);
        Assert.False(session.ToggleRcs());
    }
}
