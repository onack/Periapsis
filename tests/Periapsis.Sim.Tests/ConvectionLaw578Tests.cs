// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using Periapsis.Sim.Thermal;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 578: <c>Physics.cfg</c>'s convective law and the two-node (skin and interior) part model.</summary>
public class ConvectionLaw578Tests
{
    private static readonly ConvectionLaw Law = new();

    [Fact]
    public void High_and_low_mach_forms_are_the_configs_with_the_fitted_unit()
    {
        const double rhoHigh = 0.0027, vHigh = 1770;
        var high = ConvectionLaw.DefaultUnitScale * 7.0 * System.Math.Sqrt(rhoHigh) * System.Math.Pow(vHigh / 1000.0, 3);
        Assert.Equal(high, Law.Coefficient(rhoHigh, vHigh, 6.0), 6);

        const double rhoLow = 0.4, vLow = 250;
        var low = ConvectionLaw.DefaultUnitScale * 8.14 * 4.0 * System.Math.Sqrt(rhoLow) * (vLow / 1000.0);
        Assert.Equal(low, Law.Coefficient(rhoLow, vLow, 0.7), 6);
    }

    [Fact]
    public void The_blend_goes_from_the_low_form_at_mach_2_to_the_high_form_at_mach_5_slowly_at_first()
    {
        const double rho = 0.05, v = 1200;
        var low = Law.Coefficient(rho, v, 2.0);
        var high = Law.Coefficient(rho, v, 5.0);
        var mid = Law.Coefficient(rho, v, 3.5); // the lerp fraction 0.5 raised to 3 = 0.125
        Assert.Equal(low + 0.125 * (high - low), mid, 6);
        Assert.Equal(0.0, Law.Coefficient(0, v, 5), 12);
    }

    [Fact]
    public void Turbulent_multiplier_ramps_between_the_pseudo_reynolds_limits()
    {
        // Pseudo-Reynolds number = speed x density x the stand-in drag coefficient (0.5).
        Assert.Equal(0.5, ConvectionLaw.TurbulenceDragCoefficient, 12);
        Assert.Equal(1.0, Law.Turbulence(100, 1.0), 9); // 50
        Assert.Equal(50.0, Law.Turbulence(1000, 1.0), 9); // 500
        Assert.Equal(1 + 0.5 * 49, Law.Turbulence(300, 1.0), 9); // 150, halfway between 100 and 200
    }

    [Fact]
    public void Area_goes_from_wetted_to_cross_section_across_the_transonic_band_and_a_shielded_part_gets_none()
    {
        Assert.Equal(6.0, Law.Area(1.0, 6.0, 0.5), 9);
        Assert.Equal(1.0, Law.Area(1.0, 6.0, 1.5), 9);
        Assert.Equal(1.0, Law.Area(1.0, 6.0, 6.0), 9);
        var mid = Law.Area(1.0, 6.0, 1.15);
        Assert.InRange(mid, 1.0, 6.0);
        Assert.Equal(0.0, Law.Area(0.0, 6.0, 0.5), 12);
        Assert.Equal(1.0 + 0.0, Law.Area(1.0, 6.0, 3.0, wetShare: 0.0), 9);
    }

    private static PartThermalInput Capsule(double exposed) =>
        new("pod", 7.5e5, 1200, 0.4, exposed, 6.4, 0, SkinCapacity: 5100, SkinLimitKelvin: 2200,
            SkinConductance: 700);

    [Fact]
    public void The_skin_follows_the_flow_in_seconds_and_the_interior_in_minutes()
    {
        var parts = new[] { Capsule(1.2) };
        var flow = new ThermalFlow(250, 5000, 200, 0.003, 1800, 5.5, Law);
        var t = new[] { 300.0 };
        var skin = new[] { 300.0 };
        var over = new System.Collections.Generic.List<int>();
        var ablator = new double[1];
        var lost = new double[1];
        for (var i = 0; i < 200; i++) // 10 s
            PartThermalModel.StepInPlace(parts, null, flow, 0.05, t, ablator, lost, over, skin);
        Assert.True(skin[0] > 1000, $"skin {skin[0]}");
        Assert.True(t[0] < 330, $"interior {t[0]}");
        Assert.True(skin[0] < flow.RecoveryKelvin);
    }

    [Fact]
    public void Heat_the_skin_loses_to_the_interior_is_the_heat_the_interior_gains_and_the_part_over_its_skin_limit_is_reported()
    {
        // No flow, no radiation (emissivity 0): the pair only exchanges heat, so the energy is conserved at any step size.
        var part = new PartThermalInput("p", 1e5, 1200, 0, 0, 5, 0, SkinCapacity: 4000, SkinLimitKelvin: 900, SkinConductance: 300);
        var t = new[] { 300.0 };
        var skin = new[] { 1000.0 };
        var before = 4000.0 * skin[0] + 1e5 * t[0];
        var over = new System.Collections.Generic.List<int>();
        PartThermalModel.StepInPlace(new[] { part }, null, ThermalFlow.Vacuum(280), 2.0, t, new double[1], new double[1], over, skin);
        var after = 4000.0 * skin[0] + 1e5 * t[0];
        Assert.InRange(after, before - 1e5, before + 1e5); // within the substep's semi-implicit error (0.1 % of 1e8 J)
        Assert.True(skin[0] < 1000 && t[0] > 300);
        // The skin limit counts: a skin still above 900 K is over.
        Assert.Contains(0, over);
    }

    [Fact]
    public void A_part_without_a_skin_is_the_lumped_part_it_was()
    {
        var lumped = new PartThermalInput("p", 2e5, 1500, 0.4, 1.0, 5.0, 0);
        var flow = new ThermalFlow(250, 3000, 80);
        var a = PartThermalModel.Step(new[] { lumped }, new[] { 300.0 }, null, flow, 1.0).Temperatures[0];
        var b = PartThermalModel.Step(new[] { lumped with { WetShare = 0.3 } }, new[] { 300.0 }, null, flow, 1.0).Temperatures[0];
        Assert.Equal(a, b, 12); // no law: the wet share is not read
    }

    [Fact]
    public void Skin_conductance_follows_the_configs_factors()
    {
        // 0.005 x 120 x mult x conductivity x area x the fitted unit.
        var g = Law.SkinInternalConductance(0.1, 0.625, 6.4);
        Assert.Equal(0.005 * 120 * 0.625 * 0.1 * 6.4 * ConvectionLaw.SkinInternalUnitScale, g, 6);
        Assert.InRange(g, 650, 760); // the capsule reading's 685 W/K on its 6.39 m^2
    }
}
