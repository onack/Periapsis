// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Tests;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Resources;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1280: a fuel line is a directed flow. Outer stacks (radial decoupler, tank, engine) are lined into a core that is either the stock Twin-Boar (a part that is
/// both tank and engine) or an ordinary tank with an engine. A line carries fuel from its source to its target: with the line running outer to core, the outer tanks
/// drain before the core's own tank whatever the decoupler's stage says; the outer engines burn their own stacks, not the core's tank; with the line running core to
/// outer, the core cannot reach the outer tanks.
/// </summary>
[Trait("Tier", "Install")]
public class FuelLineIntoEngineTank1280Tests
{
    private readonly ITestOutputHelper _out;
    public FuelLineIntoEngineTank1280Tests(ITestOutputHelper o) => _out = o;

    private static readonly Dictionary<string, double> Dens = new() { ["LiquidFuel"] = 5.0, ["Oxidizer"] = 5.0 };

    private static string Craft(bool outerToCore, bool boar, int decouplerStage)
    {
        // Ids: pod_1, core_2, decouplers 3 and 4, outer tanks 5 and 6, outer engines 7 and 8, lines 9 and 10, core engine 11 (ordinary core only).
        var coreName = boar ? "Size2LFB" : "fuelTank_long";
        static string Part(string name, int id, string links, int stage) =>
            $"PART\n{{\n part = {name}_{id}\n pos = 0,0,0\n rot = 0,0,0,1\n istg = {stage}\n{links}}}\n";
        string Line(int id, int parent, string parentName, int target) =>
            $"PART\n{{\n part = fuelLine_{id}\n pos = 0,0,0\n rot = 0,0,0,1\n istg = -1\n srfN = srfAttach,{parentName}_{parent}\n PARTDATA\n {{\n  tgt = {target}\n }}\n}}\n";
        var coreLinks = " link = radialDecoupler_3\n link = radialDecoupler_4\n" + (boar ? "" : " link = liquidEngine2_11\n") + (outerToCore ? "" : " link = fuelLine_9\n link = fuelLine_10\n");
        var text = "ship = T\nversion = 1.12.5\ntype = VAB\n";
        text += Part("mk1pod_v2", 1, " link = " + coreName + "_2\n", -1);
        text += Part(coreName, 2, coreLinks, 2);
        text += Part("radialDecoupler", 3, " link = fuelTank_long_5\n", decouplerStage);
        text += Part("radialDecoupler", 4, " link = fuelTank_long_6\n", decouplerStage);
        text += Part("fuelTank_long", 5, " link = liquidEngine2_7\n" + (outerToCore ? " link = fuelLine_9\n" : ""), 2);
        text += Part("fuelTank_long", 6, " link = liquidEngine2_8\n" + (outerToCore ? " link = fuelLine_10\n" : ""), 2);
        text += Part("liquidEngine2", 7, "", 2) + Part("liquidEngine2", 8, "", 2);
        if (!boar)
            text += Part("liquidEngine2", 11, "", 2);
        text += outerToCore ? Line(9, 5, "fuelTank_long", 2) + Line(10, 6, "fuelTank_long", 2) : Line(9, 2, coreName, 5) + Line(10, 2, coreName, 6);
        return text;
    }

    private static double Level(ResourceInventory inv, string owner)
    {
        double s = 0;
        foreach (var t in inv.Tanks)
            if (t.OwnerPartInstanceId == owner && t.Definition.Name == "LiquidFuel") s += t.Amount;
        return s;
    }

    private static PartCatalogueHolder Load() => new();

    private sealed class PartCatalogueHolder
    {
        public readonly Periapsis.Data.Parts.PartCatalogue Cat = InstallCache.PartCatalogueFrom(Path.Combine(KspCorpus.InstallRootRequired, "GameData", "Squad", "Parts")).Catalogue;
    }

    private void BurnAll(bool outerToCore, bool boar, int decouplerStage)
    {
        var cat = Load().Cat;
        var craft = CraftDocument.Parse(Craft(outerToCore, boar, decouplerStage));
        var asm = CraftAssembly.Build(craft, cat, Dens);
        var inv = CraftResourceBuilder.BuildInventory(craft, cat, Dens, currentStage: 3).Inventory;
        var parts = asm.Parts.ToList();
        var decouplers = new PartCrossfeed.DecouplerNameSet(cat.Parts.Where(Periapsis.Sim.Presentation.PartStagingEligibility.IsDecouplerOrClamp));
        var engines = new HashSet<string>(StringComparer.Ordinal) { boar ? "Size2LFB_2" : "liquidEngine2_11", "liquidEngine2_7", "liquidEngine2_8" };
        var coreMax = Level(inv, "fuelTank_long_2") + Level(inv, "Size2LFB_2");
        double coreMin = coreMax;
        var outer0 = Level(inv, "fuelTank_long_5");
        var outerSteps = 0;
        for (var step = 0; step < 2000; step++)
        {
            var groups = ActiveEngines.BuildThrusterGroups(parts, engines, cat.ByName, decouplers, inv, Dens);
            foreach (var g in ActiveEngines.LiveGroups(groups, inv))
                inv = inv.DrainMix(g.Thruster.PropellantMix, g.Thruster.PropellantMassFlowKgPerSec * 0.1, g.FeedTankIndices);
            var o5 = Level(inv, "fuelTank_long_5");
            var o6 = Level(inv, "fuelTank_long_6");
            var core = Level(inv, "fuelTank_long_2") + Level(inv, "Size2LFB_2");
            if (step % 100 == 0) _out.WriteLine($"step {step}: outer5 {o5:F1} outer6 {o6:F1} core {core:F1}");
            if (o5 <= 1e-6 && o6 <= 1e-6) break;
            coreMin = System.Math.Min(coreMin, core);
            outerSteps++;
        }
        Assert.True(outerSteps > 5 && outer0 > 0);
        Assert.True(System.Math.Abs(coreMin - coreMax) < 1e-6, $"the core's own tank drew fuel ({coreMax - coreMin:F1} units) while an outer tank still held some");
    }

    [InstallFact]
    public void Line_outer_to_core_drains_the_outer_tanks_first_and_keeps_the_core_full()
    {
        // Both core variants (Twin-Boar, and an ordinary tank with its own engine), decoupler stage 1.
        foreach (var boar in new[] { true, false })
            BurnAll(outerToCore: true, boar, decouplerStage: 1);
    }

    [InstallFact]
    public void Line_core_to_outer_does_not_let_the_core_reach_the_outer_tanks()
    {
        var cat = Load().Cat;
        var decouplers = new PartCrossfeed.DecouplerNameSet(cat.Parts.Where(Periapsis.Sim.Presentation.PartStagingEligibility.IsDecouplerOrClamp));
        foreach (var boar in new[] { true, false })
        {
            var craft = CraftDocument.Parse(Craft(false, boar, 1));
            var asm = CraftAssembly.Build(craft, cat, Dens);
            var inv = CraftResourceBuilder.BuildInventory(craft, cat, Dens, currentStage: 3).Inventory;
            var coreEngine = boar ? "Size2LFB_2" : "liquidEngine2_11";
            var groups = ActiveEngines.BuildThrusterGroups(asm.Parts.ToList(), new HashSet<string>(StringComparer.Ordinal) { coreEngine }, cat.ByName, decouplers, inv, Dens);
            var core = Assert.Single(groups);
            var owners = core.FeedTankIndices.Select(i => inv.Tanks[i].OwnerPartInstanceId).Where(o => o!.StartsWith("fuelTank_long") || o.StartsWith("Size2LFB")).ToHashSet();
            Assert.DoesNotContain("fuelTank_long_5", owners);
            Assert.DoesNotContain("fuelTank_long_6", owners);
        }
    }
}
