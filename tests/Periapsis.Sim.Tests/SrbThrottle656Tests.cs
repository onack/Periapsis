// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 656: a lit solid booster burns at full thrust whatever the throttle, beside a liquid engine that follows it (sim force and the engine readout).</summary>
[Trait("Tier", "Install")]
public class SrbThrottle656Tests
{
    private readonly ITestOutputHelper _out;
    public SrbThrottle656Tests(ITestOutputHelper o) => _out = o;

    private const string Craft = """
        ship = srb and liquid
        version = Periapsis 0.1
        type = VAB
        rot = 0,0,0,1
        PART
        {
        	part = mk1pod_v2_1
        	pos = 0,0,0
        	rot = 0,0,0,1
        	link = solidBooster_v2_2
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        PART
        {
        	part = solidBooster_v2_2
        	pos = 0,-2.0,0
        	rot = 0,0,0,1
        	link = fuelTank_3
        	attN = node_stack_top,mk1pod_v2_1
        	istg = 0
        	dstg = 0
        	sqor = 0
        }
        PART
        {
        	part = fuelTank_3
        	pos = 0,-4.5,0
        	rot = 0,0,0,1
        	link = liquidEngine2_6
        	attN = top,solidBooster_v2_2
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        PART
        {
        	part = liquidEngine2_6
        	pos = 0,-6.4,0
        	rot = 0,0,0,1
        	attN = top,fuelTank_3
        	istg = 0
        	dstg = 0
        	sqor = 0
        }
        """;

    [InstallFact]
    public void A_lit_booster_beside_a_liquid_engine_keeps_full_thrust_at_any_throttle()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var dir = Path.Combine(TestTemp.Root, "periapsis-srb656-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "srb.craft");
            File.WriteAllText(path, Craft);
            var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Periapsis.Sim.Tests.SharedElevation.Get(root), CraftPath = path, RequestRunway = false, SpawnOnPad = true }).Session;
            for (var i = 0; i < 50; i++)
                s.Step(0.02);
            s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
            for (var i = 0; i < 100; i++)
                s.Step(0.02);
            var rows = s.EngineReadouts();
            var srb = rows.First(r => r.PartName.StartsWith("solidBooster"));
            var liquid = rows.First(r => r.PartName.StartsWith("liquidEngine"));
            Assert.True(srb.Activated && liquid.Activated);

            var results = new List<(double Throttle, double Applied, double SrbOut, double LiquidOut)>();
            foreach (var throttle in new[] { 1.0, 0.5, 0.0 })
            {
                s.SetControls(s.CurrentControls with { Throttle = throttle });
                for (var i = 0; i < 100; i++)
                    s.Step(0.02);
                var r = s.EngineReadouts();
                var sOut = r.First(x => x.PartName.StartsWith("solidBooster")).Output;
                var lOut = r.First(x => x.PartName.StartsWith("liquidEngine")).Output;
                results.Add((throttle, s.AppliedThrustNewtons, sOut, lOut));
                _out.WriteLine($"throttle {throttle}: applied {s.AppliedThrustNewtons:F0} N, booster output {sOut:F3}, liquid output {lOut:F3}");
            }

            foreach (var row in results)
                Assert.InRange(row.SrbOut, 0.99, 1.01);
            Assert.InRange(results[1].LiquidOut, 0.45, 0.55);
            Assert.InRange(results[2].LiquidOut, 0.0, 0.01);
            // The booster's own share of the force stays the same: the force falls only by the liquid engine's part of it.
            // Only the liquid engine's share moves with the throttle: the force falls in equal steps from 1 to 0.5 to 0, and what is left at 0 is the booster's.
            var firstStep = results[0].Applied - results[1].Applied;
            var secondStep = results[1].Applied - results[2].Applied;
            Assert.InRange(secondStep / firstStep, 0.95, 1.05);
            Assert.True(results[2].Applied > firstStep * 2.0 * 0.9, $"force at throttle 0 is {results[2].Applied} N, the liquid engine's whole share {firstStep * 2.0}");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
