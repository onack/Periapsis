// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Thermal;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2359 (slice B): a heating mod's change to the flow (<see cref="ExternalThermalFlow"/>) replaces the shock temperature and scales the
/// convective coefficient of our flow; everything else of the flow stays ours. Install-free: the pure rule, <see cref="ModHeatFlow.Apply"/>.
/// </summary>
public class ExternalThermalFlowTests
{
    private static readonly ThermalFlow Flow = new(AmbientKelvin: 220, RecoveryKelvin: 29040, ConvectiveCoefficient: 3020, Density: 8.3e-5,
        Speed: 7600, Mach: 25.6);

    [Fact]
    public void A_mod_override_replaces_the_recovery_temperature_and_halves_the_coefficient()
    {
        var applied = ModHeatFlow.Apply(Flow, new ExternalThermalFlow(5000, 0.5));
        Assert.True(System.Math.Abs(applied.RecoveryKelvin - 5000) < 1e-9);
        Assert.True(System.Math.Abs(applied.ConvectiveCoefficient - 1510) < 1e-9);
        Assert.True(System.Math.Abs(applied.AmbientKelvin - 220) < 1e-12);
        Assert.True(System.Math.Abs(applied.Density - Flow.Density) < 1e-15);
        Assert.True(System.Math.Abs(applied.Mach - Flow.Mach) < 1e-12);
    }

    [Fact]
    public void No_override_returns_the_flow_unchanged()
    {
        Assert.Equal(Flow, ModHeatFlow.Apply(Flow, null));
    }

    [Fact]
    public void In_vacuum_an_override_changes_nothing()
    {
        var vacuum = ThermalFlow.Vacuum(3.0);
        Assert.Equal(vacuum, ModHeatFlow.Apply(vacuum, new ExternalThermalFlow(5000, 0.5)));
    }
}
