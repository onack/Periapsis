// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 291: the editor's stage delta-v and the flight stage stack agree for the same craft, with launch settings set.</summary>
public class EditorFlightDvAgreementTests
{
    private readonly ITestOutputHelper _out;
    public EditorFlightDvAgreementTests(ITestOutputHelper o) => _out = o;

    private const string PartsText = """
        PART { name = synthPod
          mass = 0.8 }
        PART { name = synthTank
          mass = 0.5
          RESOURCE { name = LiquidFuel
            amount = 100
            maxAmount = 100 }
          RESOURCE { name = Oxidizer
            amount = 120
            maxAmount = 120 } }
        PART { name = synthDecoupler
          mass = 0.05
          MODULE { name = ModuleAnchoredDecoupler
            ejectionForce = 10 } }
        PART { name = synthEngine
          mass = 0.5
          MODULE { name = ModuleEngines
            maxThrust = 60
            atmosphereCurve { key = 0 345
              key = 1 300 }
            PROPELLANT { name = LiquidFuel
              ratio = 0.9 }
            PROPELLANT { name = Oxidizer
              ratio = 1.1 } } }
        """;

    private static readonly Dictionary<string, double> Densities = new() { ["LiquidFuel"] = 5.0, ["Oxidizer"] = 5.0 };

    private static (double editor, double flight) Both(double? limit, double? lfFill, bool boosters)
    {
        var cat = PartCatalogue.FromText(PartsText);
        var (draft, _, _) = EditorStageAnalysisTests.BuildSyntheticSingleStageCraft();
        draft = new EditorAssemblyDraft();
        var top = AttachmentNodeFor("node_stack_top", 1);
        var bottom = AttachmentNodeFor("node_stack_bottom", -1);
        var pod = draft.PlaceRoot("synthPod", 0.8);
        draft.AddStage();
        var tank = draft.Attach(pod, bottom, "synthTank", top, childMassTonnes: 0.5);
        var engine = draft.Attach(tank, bottom, "synthEngine", top, childMassTonnes: 0.5);
        draft.AssignStage(engine, 0);
        if (boosters)
        {
            Assert.True(AttachmentNode.TryParse("node_stack_side", "1,0,0,1,0,0", out var side));
            draft.AddStage();
            var dec = draft.Attach(tank, side, "synthDecoupler", top, childMassTonnes: 0.05);
            draft.AssignStage(dec, 1);
            var booster = draft.Attach(dec, bottom, "synthTank", top, childMassTonnes: 0.5);
            _ = booster;
        }
        if (lfFill is double f)
            draft.SetLaunchSettings(tank, new PartLaunchSettings().WithResourceFill("LiquidFuel", f));
        if (limit is double l)
            draft.SetLaunchSettings(engine, new PartLaunchSettings { ThrustLimit = l });

        var none = new HashSet<string>(StringComparer.Ordinal) { "synthDecoupler" };
        var rows = EditorStageAnalysis.Analyse(draft, cat.ByName, Densities, 3.5316e12, 600000, none, null);
        var editor = EditorStageAnalysis.TotalDeltaV(rows);

        var text = ConfigWriter.WriteToString(EditorAssemblyDraftCraftWriter.Write(draft, cat, "T").ToConfigFile());
        var craft = CraftDocument.Parse(text);
        var asm = CraftAssembly.Build(craft, cat, Densities);
        var inv = CraftResourceBuilder.BuildInventory(craft, cat, Densities, currentStage: boosters ? 1 : 0).Inventory;
        var activated = asm.Parts.Where(p => p.PartName == "synthEngine").Select(p => p.PartInstanceId).ToHashSet(StringComparer.Ordinal);
        var flight = FlightStageAnalysis.Analyse(asm.Parts, inv, activated, boosters ? 1 : 0, cat.ByName, none, Densities).CraftTotalDeltaVMetresPerSecond;
        return (editor, flight);
    }

    private static AttachmentNode AttachmentNodeFor(string key, double y)
    {
        Assert.True(AttachmentNode.TryParse(key, $"0,{y},0,0,{y},0", out var n));
        return n;
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(0.5, null, false)]
    [InlineData(null, 25.0, false)]
    [InlineData(null, null, true)]
    [InlineData(0.5, 25.0, true)]
    public void Editor_and_flight_dv_agree(double? limit, double? lfFill, bool boosters)
    {
        var (editor, flight) = Both(limit, lfFill, boosters);
        _out.WriteLine($"limit={limit} lfFill={lfFill}: editor {editor:F4} flight {flight:F4}");
        Assert.Equal(editor, flight, precision: 3);
    }

    [Fact]
    public void Dropped_booster_and_thrust_limit_give_the_rocket_equation_in_both()
    {
        var (editor, flight) = Both(0.5, null, boosters: true);
        // By hand: the booster (decoupler 50 kg + full tank 500 + 1100 kg) leaves first. Left: pod 800 + tank 500 + engine 500
        // = 1800 kg dry, 100 LF + 120 Ox (5 kg each) = 1100 kg. The 0.9:1.1 mix burns the 120 Ox with 98.18 LF; the limit changes the flow, not the delta-v.
        var burned = (120 + 120 * 0.9 / 1.1) * 5.0;
        var dv = 345 * 9.80665 * System.Math.Log(2900.0 / (2900.0 - burned));
        Assert.Equal(dv, editor, precision: 3);
        Assert.Equal(dv, flight, precision: 3);
    }
}
