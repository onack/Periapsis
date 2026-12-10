// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 369: a jet flames out below 5 % of rated air thrust (zero thrust, no propellant or intake air, no effects) and relights above 7 %.
/// The rule tests need no install; the Aeris tests return early without one (<see cref="Plane355"/>).
/// </summary>
[Trait("Tier", "Slow")]
public class JetFlameout369Tests
{
    private readonly ITestOutputHelper _out;
    public JetFlameout369Tests(ITestOutputHelper o) => _out = o;
    private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

    [InstallFact]
    public void Rule_flames_out_under_5_percent_and_relights_at_7()
    {
        Assert.True(JetFlameout.FlameoutFraction < JetFlameout.RelightFraction);
        Assert.False(JetFlameout.Next(false, 0.051));
        Assert.True(JetFlameout.Next(false, 0.049));
        Assert.True(JetFlameout.Next(true, 0.06));   // hysteresis: still out between the two
        Assert.True(JetFlameout.Next(true, 0.0699));
        Assert.False(JetFlameout.Next(true, 0.07));
        Assert.Equal(0.0, JetThrust.EngineScale(new JetEngineTerm(1.0, null, null, null, FlamedOut: true), new JetConditions(1, 1)));

        AssertTextOfTheJetAirRow();
    }

    // Text of the jet air row (called from the flame-out rule test).
    private static void AssertTextOfTheJetAirRow()
    {
        Assert.Equal("12% of rated", ResourceRows.JetAirText(new JetAirInfo(0.12, 2, 0)));
        Assert.Equal("6% of rated, 1 flamed out", ResourceRows.JetAirText(new JetAirInfo(0.06, 2, 1)));
        Assert.Equal("flamed out", ResourceRows.JetAirText(new JetAirInfo(0.01, 2, 2)));
    }

    private static void Run(DemoFreePlaySession s, double alt, double speed, int steps)
    {
        Plane355.Place(s, alt, speed, 1);
        for (var i = 0; i < steps; i++)
        {
            s.SetControls(new FlightControls(1, s.CurrentControls.Attitude, 0, 0, 0));
            s.Step(1.0 / 60);
        }
    }

    [InstallFact]
    public void Aeris_climb_flames_out_and_descent_relights()
    {
        var s = Plane355.Make();
        Assert.NotNull(s);
        s.StabilityAssistEnabled = true;
        s.SetControls(new FlightControls(1, s.CurrentControls.Attitude, 0, 0, 0, StageRequested: true));
        s.Step(1.0 / 60);
        var engines = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!
            .Where(p => p.PartName == "turboFanEngine").Select(p => p.PartInstanceId).ToList();
        Assert.Equal(2, engines.Count);

        double? outAlt = null, litAlt = null;
        for (var alt = 20000.0; alt <= 45000 && outAlt is null; alt += 250)
        {
            Run(s, alt, 700, 20);
            if (s.JetFlamedOutPartIds.Count == 2) outAlt = alt;
        }
        Assert.NotNull(outAlt);
        _out.WriteLine(string.Format(Ci, "flamed out at {0:F0} m (air thrust under 5 %)", outAlt));

        // Flamed out: zero thrust, nothing burns, no air or propellant drawn, readouts say so.
        Run(s, outAlt!.Value, 700, 30);
        Assert.Equal(2, s.JetFlamedOutPartIds.Count);
        Assert.True(s.AppliedThrustNewtons < 1.0, "thrust " + s.AppliedThrustNewtons);
        Assert.Empty(s.BurningEnginePartIds.Intersect(engines));
        Assert.Equal(0.0, s.LastJetAirDemandUnitsPerSecond, 9);
        foreach (var id in engines)
        {
            var info = s.GetPartInfo(DemoFreePlaySession.PrimaryVesselIndex, id)!.Value.Engine!.Value;
            Assert.True(info.ThinAirFlameout);
            Assert.Equal(0.0, info.CurrentThrustNewtons, 6);
            Assert.Contains("Flamed out (thin air)", PartWindowModel.EngineText(info));
        }
        var summary = s.BuildResourceSummary();
        Assert.DoesNotContain(summary.Rows, r => r.Name == IntakeAir.ResourceName);
        Assert.True(summary.JetAir!.Value.AllFlamedOut);

        // One flame-out message, no more however long it stays out.
        Run(s, outAlt.Value + 500, 700, 60);
        Assert.Equal(1, s.Messages.NewestFirst().Count(m => m.Title.StartsWith("Flame-out", StringComparison.Ordinal)));

        // Descending: it stays out above the relight line (hysteresis) and relights by itself below it.
        for (var alt = outAlt.Value; alt >= 15000 && litAlt is null; alt -= 250)
        {
            Run(s, alt, 700, 20);
            if (s.JetFlamedOutPartIds.Count == 0) litAlt = alt;
        }
        Assert.NotNull(litAlt);
        Assert.True(litAlt < outAlt, "relights lower than it flamed out");
        _out.WriteLine(string.Format(Ci, "relit at {0:F0} m (air thrust back above 7 %)", litAlt));
        Run(s, litAlt!.Value, 700, 60);
        Assert.True(s.AppliedThrustNewtons > 1000.0, "thrust " + s.AppliedThrustNewtons);
        Assert.NotEmpty(s.BurningEnginePartIds.Intersect(engines));
        Assert.Equal(1, s.Messages.NewestFirst().Count(m => m.Title.StartsWith("Relit", StringComparison.Ordinal)));
        Assert.False(s.BuildResourceSummary().JetAir!.Value.AllFlamedOut);
    }

    private static double Generation(DemoFreePlaySession s, double alt, double speed, double throttle, out double thrust)
    {
        Plane355.Place(s, alt, speed, 1);
        for (var i = 0; i < 30; i++)
        {
            s.SetControls(new FlightControls(throttle, s.CurrentControls.Attitude, 0, 0, 0));
            s.Step(1.0 / 60);
        }
        thrust = s.AppliedThrustNewtons;
        return s.LastEcGenerationRate;
    }

    /// <summary>The turbofan's alternator (5 EC/s each) follows the thrust it gives: nothing in orbit or flamed out, full in dense air.</summary>
    [InstallFact]
    public void Alternator_follows_actual_jet_thrust_not_the_throttle()
    {
        var s = Plane355.Make();
        Assert.NotNull(s);
        s.StabilityAssistEnabled = true;
        s.SetControls(new FlightControls(1, s.CurrentControls.Attitude, 0, 0, 0, StageRequested: true));
        s.Step(1.0 / 60);

        // In orbit (no air): full throttle gives no thrust and no charge beyond what the craft makes with the engines idle.
        var orbitIdle = Generation(s, 150000, 7800, 0, out _);
        var orbitFull = Generation(s, 150000, 7800, 1, out var orbitThrust);
        Assert.True(orbitThrust < 1.0, "thrust " + orbitThrust);
        Assert.Equal(orbitIdle, orbitFull, 6);

        // Flamed out in thin air: the same.
        var thinIdle = Generation(s, 40000, 700, 0, out _);
        var thinFull = Generation(s, 40000, 700, 1, out _);
        Assert.Equal(2, s.JetFlamedOutPartIds.Count);
        Assert.Equal(thinIdle, thinFull, 6);

        // Low and fast, the two alternators give their rate times the thrust fraction (under the 10 EC/s of two at full thrust, over zero).
        var lowIdle = Generation(s, 5000, 450, 0, out _);
        var lowFull = Generation(s, 5000, 450, 1, out var lowThrust);
        Assert.True(lowThrust > 100_000);
        Assert.InRange(lowFull - lowIdle, 1.0, 10.0 + 1e-6);
    }
}
