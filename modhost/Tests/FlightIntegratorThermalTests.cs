// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.World;
using UnityEngine;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2359 (slice A): the flight integrator's thermal step as a heating mod's override sees it. A subclass stands in for the mod: its hook edits the
/// external temperature and halves the coefficient before the base records them. Install-free: the integrator is a stand-in with an empty vessel.
/// </summary>
public sealed class FlightIntegratorThermalTests
{
    /// <summary>The heating mod's hook: sets the shock temperature and halves the convective coefficient, then the base records them.</summary>
    private sealed class HookedIntegrator : FlightIntegrator
    {
        public void Step() => FixedUpdate();

        protected override void UpdateThermodynamics()
        {
            externalTemperature = 5000;
            convectiveCoefficient *= 0.5;
            base.UpdateThermodynamics();
        }
    }

    /// <summary>An integrator whose hook changes nothing.</summary>
    private sealed class QuietIntegrator : FlightIntegrator
    {
        public void Step() => FixedUpdate();
    }

    private static readonly ExternalThermalFlowIn Flow = new(
        AmbientKelvin: 220, RecoveryKelvin: 29040, CoefficientWm2K: 3020, Density: 8.3e-5, Speed: 7600, Mach: 25.6,
        StaticPressureKpa: 0.0083, DynamicPressureKpa: 2.4);

    private static (Vessel Vessel, HookedIntegrator Integrator) HookedOnVessel()
    {
        var vessel = new Vessel();
        var integrator = new HookedIntegrator { vessel = vessel };
        return (vessel, integrator);
    }

    [Fact]
    public void The_hook_edit_is_the_override_and_the_coefficient_ratio()
    {
        var (_, integrator) = HookedOnVessel();
        NativeModuleProvider.WriteThermalFlow(integrator, Flow);
        integrator.Step();
        Assert.True(integrator.PeriapsisThermoRan);
        var over = NativeModuleProvider.ThermalFlowOf(integrator, Flow);
        Assert.NotNull(over);
        Assert.True(Math.Abs(over!.ExternalKelvin - 5000) < 1e-12, $"external {over.ExternalKelvin}");
        Assert.True(Math.Abs(over.CoefficientMultiplier - 0.5) < 1e-12, $"ratio {over.CoefficientMultiplier}");
    }

    [Fact]
    public void A_hook_that_changes_nothing_gives_no_override()
    {
        var vessel = new Vessel();
        var integrator = new QuietIntegrator { vessel = vessel };
        NativeModuleProvider.WriteThermalFlow(integrator, Flow);
        integrator.Step();
        Assert.True(integrator.PeriapsisThermoRan);
        Assert.Null(NativeModuleProvider.ThermalFlowOf(integrator, Flow));
    }

    [Fact]
    public void The_constants_the_hook_saw_are_the_ones_sent()
    {
        var (_, integrator) = HookedOnVessel();
        NativeModuleProvider.WriteThermalFlow(integrator, Flow);
        Assert.True(Math.Abs(integrator.density - Flow.Density) < 1e-12);
        Assert.True(Math.Abs(integrator.spd - Flow.Speed) < 1e-12);
        Assert.True(Math.Abs(integrator.mach - Flow.Mach) < 1e-12);
        Assert.True(Math.Abs(integrator.atmosphericTemperature - Flow.AmbientKelvin) < 1e-12);
        Assert.True(Math.Abs(integrator.convectiveCoefficient - Flow.CoefficientWm2K / 1000.0) < 1e-12);
        integrator.Step();
        Assert.True(Math.Abs(integrator.PeriapsisCoefficientBefore - Flow.CoefficientWm2K / 1000.0) < 1e-12);
    }

    [Fact]
    public void No_step_run_gives_no_override()
    {
        var integrator = new HookedIntegrator();
        Assert.Null(NativeModuleProvider.ThermalFlowOf(integrator, Flow));
    }
}
