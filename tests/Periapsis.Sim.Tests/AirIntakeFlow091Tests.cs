// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 091 Block 2: <c>ignoreForIsp</c> fuel flow and jet thrust curves. The expected numbers are the cfg keys of the
/// stock turbofan (130 kN, Isp 4000 s, <c>IntakeAir</c> ratio 8, <c>velCurve</c> 0.72 to 1.716, <c>atmCurve</c> 0.16 to
/// 0.5) and the stock densities (5 kg per unit for both fuel and air), not figures read back from the code.
/// </summary>
public class AirIntakeFlow091Tests
{
    private const double Eps = 1e-9;
    private const double G0 = SimpleThruster.StandardGravity;

    private const string PartsText = """
        PART
        {
            name = fan
            mass = 2.5
            MODULE
            {
                name = ModuleEnginesFX
                maxThrust = 130
                useVelCurve = True
                useAtmCurve = True
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 1
                }
                PROPELLANT
                {
                    name = IntakeAir
                    ratio = 8
                    ignoreForIsp = True
                }
                atmosphereCurve
                {
                    key = 0 4000
                }
                velCurve
                {
                    key = 0 1
                    key = 0.72 1.716
                    key = 2.4 0.6
                }
                atmCurve
                {
                    key = 0 0
                    key = 0.16 0.5
                    key = 1 1
                }
            }
        }

        PART
        {
            name = rocket
            mass = 1.5
            MODULE
            {
                name = ModuleEnginesFX
                maxThrust = 200
                atmosphereCurve
                {
                    key = 0 320
                    key = 1 250
                }
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 0.9
                }
                PROPELLANT
                {
                    name = Oxidizer
                    ratio = 1.1
                }
            }
        }
        """;

    private static readonly Dictionary<string, double> Densities = new()
    {
        ["LiquidFuel"] = 5.0,
        ["Oxidizer"] = 5.0,
        ["IntakeAir"] = 5.0,
    };

    private static PartCatalogue Catalogue() => PartCatalogue.FromText(PartsText);

    private static CraftAssemblyPart[] Parts(string partName) => new[]
    {
        new CraftAssemblyPart("eng", partName, new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0),
    };

    private static HashSet<string> Active() => new(StringComparer.Ordinal) { "eng" };

    private static ResourceInventory JetInventory(double fuelUnits, double airUnits) => new(1000, new[]
    {
        ResourceTank.Create(ResourceDefinition.Create("LiquidFuel", 5.0), fuelUnits, 1000),
        ResourceTank.Create(ResourceDefinition.Create("IntakeAir", 5.0), airUnits, 10000),
    });

    // Sea-level density 1.225 kg/m3, 5.6 km scale height, on a 600 km body.
    private static readonly AtmosphereSource Atm =
        AtmosphereSource.FromExponential(ExponentialAtmosphere.Create(1.225, 5600, 70000, 600000));

    private const double BodyRadius = 600000;

    // ── Fuel flow ─────────────────────────────────────────────────────────────

    [Fact]
    public void Turbofan_burns_fuel_at_F_over_Isp_g0_and_air_at_eight_times_that_in_units()
    {
        var thruster = ActiveEngines.BuildThruster(Parts("fan"), Active(), Catalogue().ByName, Densities)!;

        var fuelKgPerSec = 130_000.0 / (4000.0 * G0);
        Assert.True(System.Math.Abs(thruster.ThrustForceNewtons - 130_000.0) < 1e-6);
        Assert.True(System.Math.Abs(thruster.SpecificImpulseSeconds - 4000.0) < 1e-6);

        // Equal densities: the fuel is one share in nine of the mix mass, so the whole flow is 9x the fuel's.
        Assert.True(System.Math.Abs(thruster.PropellantMassFlowKgPerSec - 9 * fuelKgPerSec) < 1e-9);
        Assert.True(System.Math.Abs(thruster.IspPropellantMassFlowKgPerSec - fuelKgPerSec) < 1e-9);

        var fuel = thruster.PropellantMix.Single(e => e.Name == "LiquidFuel").MassFraction;
        var air = thruster.PropellantMix.Single(e => e.Name == "IntakeAir").MassFraction;
        Assert.True(System.Math.Abs(thruster.PropellantMassFlowKgPerSec * fuel - fuelKgPerSec) < 1e-9);
        // Same density, so the unit ratio equals the mass ratio: 8 air units per fuel unit.
        Assert.True(System.Math.Abs(air / fuel - 8.0) < 1e-9);

        // The estimate's mix has no air in it.
        var estimateMix = Assert.Single(thruster.IspPropellantMix);
        Assert.Equal("LiquidFuel", estimateMix.Name);
        Assert.True(System.Math.Abs(estimateMix.MassFraction - 1.0) < Eps);
    }

    [Fact]
    public void Rocket_is_bit_for_bit_what_it_was()
    {
        var thruster = ActiveEngines.BuildThruster(Parts("rocket"), Active(), Catalogue().ByName, Densities)!;

        var mdot = 200_000.0 / (320.0 * G0);
        Assert.Equal(mdot, thruster.PropellantMassFlowKgPerSec);
        Assert.Equal(1.0, thruster.IspMassFlowFraction);
        Assert.Equal(mdot, thruster.IspPropellantMassFlowKgPerSec);
        Assert.Null(thruster.JetTerms);
        Assert.Null(thruster.IgnoredForIspNames);
        Assert.Same(thruster.PropellantMix, thruster.IspPropellantMix);

        // The pre-091 expressions, evaluated the way the old code did.
        var isp = 200_000.0 / (mdot * G0);
        Assert.Equal(isp, thruster.SpecificImpulseSeconds);
        Assert.Equal(isp * G0 * mdot, thruster.ThrustForceNewtons);
        Assert.Equal(320.0, thruster.VacuumIspSeconds);
        Assert.Equal(250.0, thruster.SeaLevelIspSeconds);

        var mix = DemoEngineModule.BuildPropellantMix(
            new[] { new PropellantEntry("LiquidFuel", 0.9), new PropellantEntry("Oxidizer", 1.1) }, Densities);
        Assert.Equal(mix.Count, thruster.PropellantMix.Count);
        for (var i = 0; i < mix.Count; i++)
            Assert.Equal(mix[i].MassFraction, thruster.PropellantMix[i].MassFraction);
    }

    [Fact]
    public void Rocket_step_has_no_jet_scaling_and_burns_at_full_flow()
    {
        var inv = new ResourceInventory(1000, new[]
        {
            ResourceTank.Create(ResourceDefinition.Create("LiquidFuel", 5.0), 360, 360),
            ResourceTank.Create(ResourceDefinition.Create("Oxidizer", 5.0), 440, 440),
        });
        var groups = ActiveEngines.BuildThrusterGroups(
            Parts("rocket"), Active(), Catalogue().ByName, null, inv, Densities);
        var combined = ActiveEngines.BuildThruster(Parts("rocket"), Active(), Catalogue().ByName, Densities)!;

        var state = new PhysicsState(1, new Vec3(BodyRadius + 1e6, 0, 0), Vec3.Zero, 0, inv.TotalMassKg);
        var (after, invAfter, _) = PoweredPhysics.Step(
            state, inv, mu: 0, deltaTime: 1.0, thruster: combined, firing: true,
            thrustDirectionOverride: Vec3.UnitX, thrusterGroups: groups);

        var burned = inv.TotalMassKg - invAfter.TotalMassKg;
        Assert.True(System.Math.Abs(burned - 200_000.0 / (320.0 * G0)) < 1e-9);
        Assert.True(System.Math.Abs(after.Velocity.X - 200_000.0 / inv.TotalMassKg) < 1e-6);
    }

    // ── Thrust curves ─────────────────────────────────────────────────────────

    [Fact]
    public void Thrust_scale_at_the_cfg_keys_equals_the_cfg_values_and_zero_density_gives_zero_jet_thrust()
    {
        var terms = ActiveEngines.BuildThruster(Parts("fan"), Active(), Catalogue().ByName, Densities)!.JetTerms;
        Assert.NotNull(terms);

        // velCurve 0.72 -> 1.716 with full density (atmCurve 1 -> 1); atmCurve 0.16 -> 0.5 at rest (velCurve 0 -> 1).
        Assert.True(System.Math.Abs(JetThrust.Scale(terms, new JetConditions(0.72, 1.0)) - 1.716) < Eps);
        Assert.True(System.Math.Abs(JetThrust.Scale(terms, new JetConditions(0.0, 0.16)) - 0.5) < Eps);
        Assert.True(System.Math.Abs(JetThrust.Scale(terms, new JetConditions(0.72, 0.16)) - 1.716 * 0.5) < Eps);
        // Past the last key the curve holds its last value.
        Assert.True(System.Math.Abs(JetThrust.Scale(terms, new JetConditions(9.0, 1.0)) - 0.6) < Eps);

        Assert.True(JetThrust.Scale(terms, new JetConditions(0.0, 0.0)) < Eps);
        Assert.True(JetThrust.Scale(terms, new JetConditions(1.5, 0.0)) < Eps);
        // No atmosphere at all.
        var vacuum = JetThrust.ConditionsAt(new Vec3(BodyRadius + 1000, 0, 0), Vec3.Zero, null, null);
        Assert.True(vacuum.DensityRatio < Eps);
        Assert.True(JetThrust.Scale(terms, vacuum) < Eps);
    }

    [Fact]
    public void Conditions_read_density_ratio_and_mach_from_the_atmosphere()
    {
        // 340 m/s sound speed when the sample carries no temperature: 170 m/s is Mach 0.5.
        var c = JetThrust.ConditionsAt(new Vec3(BodyRadius, 0, 0), new Vec3(170, 0, 0), Atm, null);
        Assert.True(System.Math.Abs(c.DensityRatio - 1.0) < 1e-9);
        Assert.True(System.Math.Abs(c.Mach - 0.5) < 1e-9);

        var high = JetThrust.ConditionsAt(new Vec3(BodyRadius + 5600, 0, 0), Vec3.Zero, Atm, null);
        Assert.True(System.Math.Abs(high.DensityRatio - System.Math.Exp(-1.0)) < 1e-6);
    }

    [Fact]
    public void Jet_in_vacuum_neither_pushes_nor_burns()
    {
        var inv = JetInventory(200, 1600);
        var groups = ActiveEngines.BuildThrusterGroups(Parts("fan"), Active(), Catalogue().ByName, null, inv, Densities);
        var combined = ActiveEngines.BuildThruster(Parts("fan"), Active(), Catalogue().ByName, Densities)!;
        var state = new PhysicsState(1, new Vec3(BodyRadius + 1000, 0, 0), Vec3.Zero, 0, inv.TotalMassKg);

        var (after, invAfter, _) = PoweredPhysics.Step(
            state, inv, mu: 0, deltaTime: 1.0, thruster: combined, firing: true,
            thrustDirectionOverride: Vec3.UnitX, thrusterGroups: groups);

        Assert.True(System.Math.Abs(after.Velocity.X) < Eps);
        Assert.True(System.Math.Abs(inv.TotalMassKg - invAfter.TotalMassKg) < Eps);
    }

    // ── The seam: drained flow follows the scaled thrust ──────────────────────

    [Fact]
    public void Fuel_drained_equals_the_integral_of_thrust_over_Isp_g0_while_the_curves_scale_it()
    {
        // 1 t dry, 1 t of fuel, 8 t of air: light enough to pass Mach 0.72 (where velCurve peaks) in 20 s, and the
        // climb along +X also thins the air, so both curves move.
        var inv = JetInventory(200, 1600);
        var groups = ActiveEngines.BuildThrusterGroups(Parts("fan"), Active(), Catalogue().ByName, null, inv, Densities);
        var combined = ActiveEngines.BuildThruster(Parts("fan"), Active(), Catalogue().ByName, Densities)!;
        var state = new PhysicsState(1, new Vec3(BodyRadius, 0, 0), Vec3.Zero, 0, inv.TotalMassKg);

        const double dt = 0.05;
        const int steps = 400;
        var fuelStart = inv.PropellantMass("LiquidFuel");
        var airStart = inv.PropellantMass("IntakeAir");
        var integral = 0.0;
        double minThrust = double.MaxValue, maxThrust = 0;
        var firstThrust = 0.0;

        for (var i = 0; i < steps; i++)
        {
            var m0 = inv.TotalMassKg;
            var vBefore = state.Velocity.X;
            (state, inv, _) = PoweredPhysics.Step(
                state, inv, mu: 0, deltaTime: dt, thruster: combined, firing: true, atmosphere: Atm, aeroProfile: AeroProfile.Create(0, 0),
                thrustDirectionOverride: Vec3.UnitX, thrusterGroups: groups);

            // Constant acceleration over the step at the start mass, so F = dv * m0 / dt exactly.
            var thrust = (state.Velocity.X - vBefore) * m0 / dt;
            if (i == 0)
                firstThrust = thrust;
            minThrust = System.Math.Min(minThrust, thrust);
            maxThrust = System.Math.Max(maxThrust, thrust);
            integral += thrust / (4000.0 * G0) * dt;
        }

        // At rest at sea level both curves read 1, so the first step is the full cfg thrust.
        Assert.True(System.Math.Abs(firstThrust - 130_000.0) < 130_000.0 * 1e-3, $"first step {firstThrust}");
        // The curves must actually have scaled it, or this test measures nothing.
        Assert.True(maxThrust > minThrust * 1.2, $"thrust only ranged {minThrust}..{maxThrust}");

        var fuelDrained = fuelStart - inv.PropellantMass("LiquidFuel");
        var airDrained = airStart - inv.PropellantMass("IntakeAir");
        Assert.True(System.Math.Abs(fuelDrained - integral) < integral * 0.01,
            $"fuel drained {fuelDrained} kg vs integral {integral} kg");
        // Air is drawn at 8x the fuel by units, and units weigh the same, so by mass too.
        Assert.True(System.Math.Abs(airDrained / fuelDrained - 8.0) < 0.08);
    }

    // ── Estimates ─────────────────────────────────────────────────────────────

    [Fact]
    public void Burn_estimate_for_a_jet_counts_fuel_only_and_is_not_limited_by_the_air_tank()
    {
        var thruster = ActiveEngines.BuildThruster(Parts("fan"), Active(), Catalogue().ByName, Densities)!;
        var inv = JetInventory(200, 0);   // fuel aboard, no air: air is gathered in flight, not carried

        var estimate = BurnEstimate.Compute(thruster, inv, deltaVMagnitude: 100);

        Assert.True(estimate.DurationSeconds > 0);
        // Capacity is the rocket equation over the fuel alone: ve = 4000 s * g0, m0 = 2000 kg, m_fuel = 1000 kg.
        var expected = 4000.0 * G0 * System.Math.Log(2000.0 / 1000.0);
        Assert.True(System.Math.Abs(estimate.StageDeltaVCapacity - expected) < 1e-6 * expected);
    }
}
