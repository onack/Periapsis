// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 437: the Munsplorer's transfer burn flown on the stability hold at 1x and 3x physics warp, and the ideal Hohmann cost from the install's constants.</summary>
[Trait("Tier", "Install")]
public class MunLeg437Tests
{
    private readonly ITestOutputHelper _out;
    public MunLeg437Tests(ITestOutputHelper o) => _out = o;

    private static (double Dv, double Apo, double Peri, double Seconds, double Mass0, double Mass1) Burn(string root, string craft, double warp, StabilityHoldMode mode, double target, bool raise)
    {
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root,
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root),
            CraftPath = craft,
            RequestRunway = false,
            SpawnOnPad = false,
            BodyId = FlightSessionBootstrap.HomeBodyId,
            AltitudeMetres = 100_000,
        });
        var s = result.Session;
        s.SasRuleEnforced = false;
        s.StabilityAssistEnabled = true;
        s.StabilityHoldMode = mode;
        for (var i = 0; i < 1200; i++) s.Step(1.0 / 60.0);
        var m0 = s.PrimaryInventory!.TotalMassKg;
        double dv = 0, t = 0;
        var first = true;
        var q = s.EffectiveAttitude;
        while (t < 900)
        {
            var hud = s.BuildFlightHudSnapshot()!.Value;
            var done = raise ? hud.ApoapsisAltitudeMetres >= target : hud.PeriapsisAltitudeMetres <= target;
            if (done) break;
            var mm = s.PrimaryInventory!.TotalMassKg;
            s.SetControls(new FlightControls(1, s.EffectiveAttitude, StageRequested: first));
            first = false;
            var dt = warp / 60.0;
            s.Step(dt, warp);
            dv += s.AppliedThrustNewtons / mm * dt;
            t += dt;
        }
        var h = s.BuildFlightHudSnapshot()!.Value;
        return (dv, h.ApoapsisAltitudeMetres ?? 0, h.PeriapsisAltitudeMetres, t, m0, s.PrimaryInventory!.TotalMassKg);
    }

    [InstallFact]
    public void Transfer_burn_on_the_prograde_hold_costs_the_same_at_1x_and_3x_warp()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var craft = Path.Combine(root, "Ships", "VAB", "PT Series Munsplorer.craft");
        Assert.True(File.Exists(craft), "missing in the install: " + craft);
        var one = Burn(root, craft, 1, StabilityHoldMode.Prograde, 11_400_000, true);
        var three = Burn(root, craft, 3, StabilityHoldMode.Prograde, 11_400_000, true);
        _out.WriteLine($"TRANSFER 1x: dV {one.Dv:F1} in {one.Seconds:F0}s apo {one.Apo:F0} mass {one.Mass0:F0}->{one.Mass1:F0}");
        _out.WriteLine($"TRANSFER 3x: dV {three.Dv:F1} in {three.Seconds:F0}s apo {three.Apo:F0} mass {three.Mass0:F0}->{three.Mass1:F0}");
        Assert.InRange(three.Dv, one.Dv * 0.99, one.Dv * 1.01);
        Assert.InRange(one.Dv, 800, 900);

        // The retrograde burn on the hold costs the same at 1x and 3x warp (the 3x cut lands one coarser step late: about 1 m/s).
        var retro1 = Burn(root, craft, 1, StabilityHoldMode.Retrograde, 20_000, false);
        var retro3 = Burn(root, craft, 3, StabilityHoldMode.Retrograde, 20_000, false);
        _out.WriteLine($"RETRO 1x: dV {retro1.Dv:F1} in {retro1.Seconds:F0}s peri {retro1.Peri:F0}");
        _out.WriteLine($"RETRO 3x: dV {retro3.Dv:F1} in {retro3.Seconds:F0}s peri {retro3.Peri:F0}");
        Assert.InRange(retro3.Dv, retro1.Dv - 3, retro1.Dv + 3);
    }
}
