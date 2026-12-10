// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Parts;
using Periapsis.Data.Parts.Modules;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1398: a module's saved setting tunes the part's engine modules (synthetic parts, no install).</summary>
public class ModuleEngineTuningTests
{
    private const string Vasimr = @"PART
{
    name = vasimrTest
    mass = 1
    MODULE
    {
        name = ModuleEnginesFX
        engineID = ArgonMode
        maxThrust = 73.5
        atmosphereCurve
        {
            key = 0 6000
            key = 1 60
        }
    }
    MODULE
    {
        name = ModuleEnginesFX
        engineID = XenonMode
        maxThrust = 124.45
        atmosphereCurve
        {
            key = 0 4000
            key = 1 40
        }
    }
    MODULE
    {
        name = VariableISPEngine
        EnergyUsage = 1999.9
        CurThrustSetting = 50
        VARIABLEISPMODE
        {
            IspThrustCurve
            {
                key = 3500 134.60
                key = 6000 73.50
                key = 8500 42.50
            }
        }
        VARIABLEISPMODE
        {
            IspThrustCurve
            {
                key = 2000 279.00
                key = 4000 124.45
                key = 6000 66.80
            }
        }
    }
}";

    private const string Pit = @"PART
{
    name = pitTest
    mass = 1
    MODULE
    {
        name = ModuleEnginesFX
        maxThrust = 41.1
        atmosphereCurve
        {
            key = 0 5500
            key = 1 55
        }
    }
    MODULE
    {
        name = VariablePowerEngine
        ConstantThrust = 41.1
        PowerCurve
        {
            key = 0 999.99
            key = 1 1999.9
        }
        IspCurve
        {
            key = 0 5500
            key = 1 9380
        }
    }
}";

    private static double Num(string? text) => double.Parse(text!.Trim(), CultureInfo.InvariantCulture);

    private static (double Thrust, double Isp, double? Ec) EngineOf(PartDefinition part, int index)
    {
        var engine = part.SourceNode.Nodes.Where(n => n.Name == "MODULE" && n.GetValues("name")[0].Trim() == "ModuleEnginesFX").ElementAt(index);
        var curve = engine.Nodes.First(n => n.Name == "atmosphereCurve").GetValues("key").First(k => k.Trim().StartsWith("0 ", StringComparison.Ordinal));
        var ec = engine.GetValues(ModuleEngineTuning.EcRateKey);
        return (Num(engine.GetValues("maxThrust")[0]), Num(curve.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1]), ec.Count > 0 ? Num(ec[0]) : null);
    }

    private static IReadOnlyList<Periapsis.Data.Config.ConfigNode> Kept(string module, string key, double value) =>
        ModuleEngineTuning.WithSetting(null, module, key, value);

    [Fact]
    public void A_part_with_no_saved_setting_keeps_its_own_engine_values()
    {
        var part = PartDefinition.Parse(Vasimr.Replace("\r\n", "\n"));
        Assert.Same(part, part.WithSavedB9(null));
        Assert.Equal((73.5, 6000.0, (double?)null), EngineOf(part, 0));

        // A setting is written back into the kept node and replaced by the next.
        var first = ModuleEngineTuning.WithSetting(null, "VariableISPEngine", "CurThrustSetting", 70);
        var second = ModuleEngineTuning.WithSetting(first, "VariableISPEngine", "CurThrustSetting", 80);
        Assert.Single(second);
        Assert.Equal("80", second[0].GetValues("CurThrustSetting").Single());
        Assert.Equal("70", first[0].GetValues("CurThrustSetting").Single());
    }
}
