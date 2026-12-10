// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Aero;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Thermal;

namespace Periapsis.Sim.Tests;

public class ThermalModelTests
{
    private static readonly ThermalProfile Profile = ThermalProfile.Create(
        heatCapacity: 5e4,       // J/K
        radiatingArea: 2.0,      // m²
        emissivity: 0.8,
        maxTemperature: 2000);   // K

    private static readonly AtmosphereSource DenseAtm = AtmosphereSource.FromExponential(ExponentialAtmosphere.Create(
        seaLevelDensity: 1.2,
        scaleHeight: 8000,
        topAltitude: 100_000,
        bodyRadius: 6e6));

    private static readonly AeroProfile Aero = AeroProfile.Create(1.0, referenceArea: 2.0);

    [Fact]
    public void Vacuum_hot_temperature_decreases_and_a_cool_craft_in_vacuum_does_not_falsely_fail()
    {
        var thermal = ThermalState.Create(800);
        var pos = new Vec3(7e6, 0, 0);
        var vel = new Vec3(0, 100, 0);

        for (var i = 0; i < 100; i++)
        {
            thermal = ThermalModel.Step(
                thermal, Profile, pos, vel,
                atmosphere: null,
                deltaTime: 1.0,
                referenceArea: Aero.ReferenceArea);
        }

        Assert.True(thermal.Temperature < 800, $"T={thermal.Temperature} should cool in vacuum");
        Assert.False(thermal.IsFailed);
        Assert.True(thermal.Temperature >= ThermalModel.MinTemperatureKelvin);

        // Low speed in vacuum: a cool craft cools and does not fail.
        var cool = ThermalState.Create(290);
        var slowPos = new Vec3(8e6, 0, 0);
        var slowVel = new Vec3(0, 50, 0);
        for (var i = 0; i < 50; i++)
        {
            cool = ThermalModel.Step(
                cool, Profile, slowPos, slowVel,
                atmosphere: null,
                deltaTime: 1.0,
                referenceArea: Aero.ReferenceArea);
        }

        Assert.False(cool.IsFailed);
        Assert.True(cool.Temperature < 290);
    }

    [Fact]
    public void Dense_air_high_speed_heats_more_than_vacuum()
    {
        var t0 = ThermalState.Create(400);
        var pos = new Vec3(6e6 + 5_000, 0, 0);
        var vel = new Vec3(0, 3000, 0);

        var vacuum = t0;
        var air = t0;
        const double dt = 0.5;
        for (var i = 0; i < 40; i++)
        {
            vacuum = ThermalModel.Step(
                vacuum, Profile, pos, vel, atmosphere: null, deltaTime: dt, referenceArea: Aero.ReferenceArea);
            air = ThermalModel.Step(
                air, Profile, pos, vel, atmosphere: DenseAtm, deltaTime: dt, referenceArea: Aero.ReferenceArea);
        }

        Assert.True(air.Temperature > vacuum.Temperature,
            $"air T={air.Temperature} should exceed vacuum T={vacuum.Temperature}");
    }

    [Fact]
    public void Extreme_convective_coefficient_reaches_failed()
    {
        var thermal = ThermalState.Create(300);
        var pos = new Vec3(6e6 + 1000, 0, 0);
        var vel = new Vec3(0, 5000, 0);

        for (var i = 0; i < 200 && !thermal.IsFailed; i++)
        {
            thermal = ThermalModel.Step(
                thermal, Profile, pos, vel,
                atmosphere: DenseAtm,
                deltaTime: 0.25,
                referenceArea: Aero.ReferenceArea,
                convectiveCoefficient: 1.0);
        }

        Assert.True(thermal.IsFailed, $"expected fail; T={thermal.Temperature}");
    }

    [Fact]
    public void StepCoastThermal_updates_physics_and_thermal()
    {
        var state = new PhysicsState(1, new Vec3(6.01e6, 0, 0), new Vec3(0, 2500, 0), 0, Mass: 1000);
        var thermal = ThermalState.Create(500);
        var t0 = thermal.Temperature;

        (state, thermal) = PoweredPhysics.StepCoastThermal(
            state, mu: 1e14, deltaTime: 1.0, mass: 1000,
            thermal, Profile, DenseAtm, Aero);

        Assert.True(state.UniversalTime > 0);
        Assert.True(System.Math.Abs(thermal.Temperature - t0) > 1e-6, $"T should change: {t0} → {thermal.Temperature}");
    }
}
