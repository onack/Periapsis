// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 370: attitude control draws electric charge and stops without it (the stock <c>Aeris 4A</c> in vacuum, corpus-guarded).</summary>
public class AttitudeEc370Tests
{
    private readonly ITestOutputHelper _out;
    public AttitudeEc370Tests(ITestOutputHelper o) => _out = o;

    private static double Ec(DemoFreePlaySession s) =>
        s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Inventory!.PoolElectricCharge;

    private static void SetEc(DemoFreePlaySession s, double amount)
    {
        var index = DemoFreePlaySession.PrimaryVesselIndex;
        var inv = s.World.Vessels[index].Inventory!;
        var tanks = new List<Periapsis.Sim.Resources.ResourceTank>(inv.Tanks);
        for (var i = 0; i < tanks.Count; i++)
            if (tanks[i].Definition.Name == "ElectricCharge")
                tanks[i] = tanks[i].WithAmount(System.Math.Min(tanks[i].MaxAmount, amount * tanks[i].MaxAmount / System.Math.Max(1e-9, inv.PoolElectricChargeCapacity)));
        s.World.ReplaceInventory(index, inv.WithTanks(tanks));
    }

    private static DemoFreePlaySession? Vacuum()
    {
        var s = Plane355.Make();
        if (s is null) return null;
        Plane355.Place(s, 100_000, 2246, 0);
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        return s;
    }

    private static double Run(DemoFreePlaySession s, double stick, double seconds)
    {
        var ec = Ec(s);
        for (var i = 0; i < (int)(seconds * 60); i++)
        {
            s.SetControls(new FlightControls(0, s.CurrentControls.Attitude, stick, 0, 0));
            s.Step(1.0 / 60);
        }
        return ec - Ec(s);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Wheels_draw_charge_while_turning_and_none_while_idle()
    {
        var s = Vacuum();
        Assert.NotNull(s);
        s.StabilityAssistEnabled = false;
        var idle = Run(s, 0.0, 2.0);
        var full = Run(s, 1.0, 1.0);
        Assert.True(s.AngularVelocity.Magnitude > 0.05, $"the craft turned: {s.AngularVelocity.Magnitude}");
        Assert.True(full - idle / 2.0 > 0.3, $"full stick drew {full:F3} EC in a second against {idle / 2.0:F3} idle");

        // With nothing commanded and the assist off the wheels draw nothing: only the cockpit's own small constant draw remains.
        Assert.True(idle / 2.0 < 0.1, $"idle draw {idle / 2.0:F3} EC/s");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_craft_coasting_on_rails_draws_charge_for_its_wheels_too()
    {
        // The owner's report: in orbit, SAS turned the stock plane and the charge never moved, until a trip outside and back.
        // On rails the draw read its torque from a flight session that does not exist there, and the rails electrical step never passed the wheel demand at all.
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        var craft = root is null ? null : Path.Combine(root, "Ships", "SPH", "Aeris 4A.craft");
        if (craft is null || !File.Exists(craft)) return;
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root!, Data = Periapsis.Sim.Tests.SharedElevation.Data(root!), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craft, AltitudeMetres = 100_000,
        }).Session;
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        s.StabilityAssistEnabled = true;
        s.RcsEnabled = false; // with RCS on the stick is flown by the thrusters, and the wheels only damp
        Run(s, 0.0, 20.0);
        Assert.Equal(FlightMode.Rails, s.FlightMode);
        SetEc(s, 500); // below the cap, so nothing hides the draw
        var drawn = Run(s, 1.0, 1.0);
        Assert.True(s.AngularVelocity.Magnitude > 0.05, "it turned");
        Assert.True(drawn > 0.3, $"wheels on rails drew {drawn:F3} EC in a second");
    }

    private static DemoFreePlaySession? OrbitSession()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        var craft = root is null ? null : Path.Combine(root, "Ships", "SPH", "Aeris 4A.craft");
        if (craft is null || !File.Exists(craft)) return null;
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root!, Data = Periapsis.Sim.Tests.SharedElevation.Data(root!), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craft, AltitudeMetres = 100_000,
        }).Session;
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        s.StabilityAssistEnabled = true;
        s.RcsEnabled = false;
        Run(s, 0.0, 20.0);
        SetEc(s, 500);
        return s;
    }

    private static double Warp(DemoFreePlaySession s, double warp, double seconds, double stick)
    {
        var ec = Ec(s);
        for (var i = 0; i < (int)(seconds * 60); i++)
        {
            s.SetControls(new FlightControls(0, s.CurrentControls.Attitude, stick, 0, 0));
            s.Step(warp / 60.0, warp);
        }
        return (ec - Ec(s)) / (seconds * warp);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Rails_warp_after_torquing_drains_only_the_steady_consumers()
    {
        // Plan 1523: the wheel demand of the last 1x step was held through the warp (the rails step integrated it at the last rate).
        var torqued = OrbitSession();
        var idle = OrbitSession();
        if (torqued is null || idle is null) return;
        Assert.True(Run(torqued, 1.0, 1.0) > 0.3, "the wheels drew while torquing");
        Run(idle, 0.0, 1.0);
        var withWheels = Warp(torqued, 100, 2.0, 0.0);
        var without = Warp(idle, 100, 2.0, 0.0);
        _out.WriteLine($"rails warp drain per sim second: after torque {withWheels:F4}, idle {without:F4}");
        Assert.Equal(FlightMode.Rails, torqued.FlightMode);
        Assert.True(System.Math.Abs(withWheels - without) < 0.02, $"{withWheels:F4} against {without:F4} EC/s");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Physics_warp_still_draws_charge_for_the_wheels()
    {
        var s = OrbitSession();
        if (s is null) return;
        var drawn = Warp(s, 2, 1.0, 1.0);
        Assert.True(drawn > 0.3, $"wheels at physics warp 2x drew {drawn:F3} EC/s");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Assist_damping_a_spin_draws_charge()
    {
        var s = Vacuum();
        Assert.NotNull(s);
        s.StabilityAssistEnabled = true;
        Run(s, 1.0, 1.5);
        var spin = s.AngularVelocity.Magnitude;
        Assert.True(spin > 0.1);
        var drawn = Run(s, 0.0, 1.0);
        Assert.True(s.AngularVelocity.Magnitude < spin, "assist slows the spin");
        Assert.True(drawn > 0.3, $"damping drew {drawn:F3} EC in a second");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void An_idle_craft_in_vacuum_with_charge_does_not_turn_by_itself()
    {
        var s = Vacuum();
        Assert.NotNull(s);
        s.StabilityAssistEnabled = false;
        Run(s, 0.0, 3.0);
        Assert.True(s.AngularVelocity.Magnitude < 1e-3, $"free torque: {s.AngularVelocity.Magnitude}");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Without_charge_the_wheels_give_no_torque()
    {
        var s = Vacuum();
        Assert.NotNull(s);
        s.StabilityAssistEnabled = true;
        SetEc(s, 0.0);
        s.Step(1.0 / 60);
        Run(s, 1.0, 2.0);
        Assert.True(s.AngularVelocity.Magnitude < 1e-4, $"turned with no charge: {s.AngularVelocity.Magnitude}");
        Assert.True(Ec(s) < 1e-6);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Rcs_translation_burns_propellant()
    {
        var s = Vacuum();
        Assert.NotNull(s);
        s.RcsEnabled = true;
        double Mono() => s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Inventory!.Tanks
            .Where(t => t.Definition.Name == "MonoPropellant").Sum(t => t.Amount);
        var before = Mono();
        Assert.True(before > 0, "the Aeris carries monopropellant");
        for (var i = 0; i < 120; i++)
        {
            s.SetControls(new FlightControls(0, s.CurrentControls.Attitude, 0, 0, 0, false, 1.0, 0, 0));
            s.Step(1.0 / 60);
        }
        Assert.True(before - Mono() > 1e-4, $"RCS used {before - Mono()} units");
    }

    [Fact]
    public void Jet_length_and_opacity_follow_the_thrust_fraction_and_the_nozzle()
    {
        Assert.True(RcsPuffRules.JetLengthMetres(1.0) > RcsPuffRules.JetLengthMetres(0.5));
        Assert.True(RcsPuffRules.JetLengthMetres(0.5) > RcsPuffRules.JetLengthMetres(0.01));
        Assert.True(RcsPuffRules.JetOpacity(1.0) > RcsPuffRules.JetOpacity(0.2));
        Assert.True(System.Math.Abs(RcsPuffRules.JetLengthMetres(1.0) - RcsPuffRules.JetFullLengthMetres) < 1e-9);
        Assert.True(RcsPuffRules.JetLengthMetres(1.0, 12_000) > RcsPuffRules.JetLengthMetres(1.0, 100));
        Assert.True(RcsPuffRules.ThrustScale(1e9) <= 1.8 + 1e-9 && RcsPuffRules.ThrustScale(1e-3) >= 0.3 - 1e-9);
    }
}
