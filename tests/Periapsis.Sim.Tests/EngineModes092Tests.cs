// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Craft;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 092 Milestone 1: <c>MultiModeEngine</c> and the spool-rate keys parse, and the mode-aware engine parse
/// picks the module of the selected mode. Corpus denominators come from scanning the raw part nodes, and agree
/// with <c>analysis-tools/enginemodecensus.py</c> (2 multi-mode parts; 18 modules with an acceleration key).
/// </summary>
[Collection(SerialCollection.Name)] // one test listens on the static EngineModes.FileOrderFallback event
public class EngineModes092Tests
{
    private readonly ITestOutputHelper _out;
    public EngineModes092Tests(ITestOutputHelper o) => _out = o;

    private const double Eps = 1e-9;

    private static string Engine(string id, double thrust, string? extra = null) => $@"
    MODULE
    {{
        name = ModuleEnginesFX
        engineID = {id}
        maxThrust = {thrust}
        {extra}
        PROPELLANT
        {{
            name = LiquidFuel
            ratio = 1
        }}
        atmosphereCurve
        {{
            key = 0 4000
        }}
    }}";

    private static string MultiMode(string primary, string secondary, string? extra = null) => $@"
    MODULE
    {{
        name = MultiModeEngine
        primaryEngineID = {primary}
        secondaryEngineID = {secondary}
        {extra}
    }}";

    private static PartDefinition Part(string body, string name = "testPart") =>
        PartDefinition.Parse($"PART\n{{\n    name = {name}\n{body}\n}}");

    [Fact]
    public void Dry_then_Wet_in_file_order_primary_is_first()
    {
        var def = Part(Engine("Dry", 85, "engineAccelerationSpeed = 0.5\nengineDecelerationSpeed = 0.4")
                       + Engine("Wet", 130, "engineAccelerationSpeed = 0.8")
                       + MultiMode("Dry", "Wet", "autoSwitchAvailable = False"));
        Assert.True(EngineModes.IsMultiMode(def));
        Assert.True(DemoEngineModule.TryParseStockEngine(def, false, out var p));
        Assert.True(DemoEngineModule.TryParseStockEngine(def, true, out var s));
        Assert.Equal("Dry", p!.EngineId);
        Assert.Equal(85, p.MaxThrustKiloNewtons, Eps);
        Assert.Equal(0.5, p.AccelerationRate!.Value, Eps);
        Assert.Equal(0.4, p.DecelerationRate!.Value, Eps);
        Assert.Equal("Wet", s!.EngineId);
        Assert.Equal(130, s.MaxThrustKiloNewtons, Eps);
        Assert.Equal(0.8, s.AccelerationRate!.Value, Eps);
        Assert.Null(s.DecelerationRate);

        Assert.True(EngineModes.TryReadMultiMode(def, out var mm));
        Assert.Equal("Dry", mm!.PrimaryEngineId);
        Assert.Equal("Wet", mm.SecondaryEngineId);
        Assert.False(mm.AutoSwitchAvailable);
    }

    [Fact]
    public void Ids_pick_modes_when_the_file_lists_the_secondary_first()
    {
        var def = Part(Engine("ClosedCycle", 180) + Engine("AirBreathing", 105) + MultiMode("AirBreathing", "ClosedCycle"));
        var modes = EngineModes.ListModes(def);
        Assert.Equal(2, modes.Count);
        Assert.Equal("AirBreathing", modes[0].EngineId);
        Assert.Equal("ClosedCycle", modes[1].EngineId);
        Assert.True(DemoEngineModule.TryParseStockEngine(def, out var primary));
        Assert.Equal("AirBreathing", primary!.EngineId);
        Assert.True(EngineModes.TryReadMultiMode(def, out var mm));
        Assert.True(mm!.AutoSwitchAvailable);
    }

    [Fact]
    public void Part_without_MultiModeEngine_has_one_mode_and_ignores_the_flag()
    {
        var def = Part(Engine("Only", 215));
        Assert.False(EngineModes.IsMultiMode(def));
        Assert.False(EngineModes.TryReadMultiMode(def, out var mm));
        Assert.Null(mm);
        Assert.Single(EngineModes.ListModes(def));
        Assert.True(DemoEngineModule.TryParseStockEngine(def, true, out var s));
        Assert.True(DemoEngineModule.TryParseStockEngine(def, out var p));
        Assert.Equal("Only", s!.EngineId);
        Assert.Equal(p!.MaxThrustKiloNewtons, s.MaxThrustKiloNewtons, Eps);
        Assert.Null(s.AccelerationRate);
        Assert.Null(s.DecelerationRate);
    }

    [Fact]
    public void Engine_without_an_engineID_has_null_id()
    {
        var def = Part(@"
    MODULE
    {
        name = ModuleEngines
        maxThrust = 50
    }");
        Assert.True(DemoEngineModule.TryParseStockEngine(def, out var spec));
        Assert.Null(spec!.EngineId);
    }

    [Fact]
    public void Id_mismatch_falls_back_to_file_order_and_reports_once()
    {
        var name = "mismatchPart_" + Guid.NewGuid().ToString("N");
        var def = Part(Engine("A", 10) + Engine("B", 20) + MultiMode("X", "Y"), name);
        var reports = new List<string>();
        void Handler(string n) { lock (reports) reports.Add(n); }
        EngineModes.FileOrderFallback += Handler;
        try
        {
            Assert.True(DemoEngineModule.TryParseStockEngine(def, false, out var p));
            Assert.True(DemoEngineModule.TryParseStockEngine(def, true, out var s));
            Assert.Equal(10, p!.MaxThrustKiloNewtons, Eps);
            Assert.Equal(20, s!.MaxThrustKiloNewtons, Eps);
            Assert.Single(reports, r => r == name);
        }
        finally
        {
            EngineModes.FileOrderFallback -= Handler;
        }
    }

    [Fact]
    public void Part_with_no_engine_module_does_not_parse()
    {
        var def = Part(MultiMode("A", "B"));
        Assert.False(DemoEngineModule.TryParseStockEngine(def, true, out var spec));
        Assert.Null(spec);
    }

    /// <summary>
    /// Corpus: 2/2 multi-mode parts resolve both modes by ID with different thrust (turbojet 85 vs 130; RAPIER's
    /// closed-cycle mode burns an oxidizer), and 18/18 engine modules that carry <c>engineAccelerationSpeed</c> parse it.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_multi_mode_parts_and_spool_rates_parse()
    {
        var root = KspCorpus.InstallRootRequired;
        var gameDataPath = Path.Combine(root, "GameData");
        Assert.True(Directory.Exists(gameDataPath), "missing in the install: " + gameDataPath);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameDataPath);

        int mmDenominator = 0, mmResolved = 0, accelDenominator = 0, accelParsed = 0;
        // Parts, not ListedParts: 2 of the 18 acceleration keys sit in zDeprecated parts the editor list hides.
        foreach (var part in catalogue.Parts)
        {
            var moduleNodes = part.SourceNode.Nodes
                .Where(n => n.Name == "MODULE" && n.GetValues("name") is { Count: > 0 })
                .ToList();
            if (moduleNodes.Any(n => n.GetValues("name")[0].Trim() == "MultiModeEngine"))
            {
                mmDenominator++;
                StockEngineSpec? p = null, s = null;
                MultiModeSpec? mm = null;
                var ok = DemoEngineModule.TryParseStockEngine(part, false, out p) && p is not null
                         && DemoEngineModule.TryParseStockEngine(part, true, out s) && s is not null
                         && p.EngineId is not null && s.EngineId is not null && p.EngineId != s.EngineId
                         && System.Math.Abs(p.MaxThrustKiloNewtons - s.MaxThrustKiloNewtons) > Eps
                         && EngineModes.TryReadMultiMode(part, out mm) && mm is not null
                         && p.EngineId == mm.PrimaryEngineId && s.EngineId == mm.SecondaryEngineId;
                if (ok)
                {
                    mmResolved++;
                    _out.WriteLine($"{part.Name}: {p!.EngineId} {p.MaxThrustKiloNewtons} kN / {s!.EngineId} {s.MaxThrustKiloNewtons} kN");
                    if (part.Name == "turboJet")
                    {
                        Assert.Equal(85, p.MaxThrustKiloNewtons, Eps);
                        Assert.Equal(130, s.MaxThrustKiloNewtons, Eps);
                    }
                    if (part.Name == "RAPIER")
                    {
                        Assert.Contains(s.Propellants, x => x.Name == "Oxidizer");
                        Assert.DoesNotContain(p.Propellants, x => x.Name == "Oxidizer");
                    }
                }
                else
                {
                    _out.WriteLine($"multi-mode not resolved: {part.Name}");
                }
            }

            foreach (var module in moduleNodes)
            {
                var moduleName = module.GetValues("name")[0].Trim();
                if ((moduleName != "ModuleEngines" && moduleName != "ModuleEnginesFX")
                    || module.GetValues("engineAccelerationSpeed").Count == 0)
                    continue;
                accelDenominator++;
                var id = module.GetValues("engineID") is { Count: > 0 } ids ? ids[0].Trim() : null;
                var modes = EngineModes.ListModes(part);
                var match = modes.FirstOrDefault(m => m.EngineId == id) ?? modes.FirstOrDefault();
                var expected = double.Parse(module.GetValues("engineAccelerationSpeed")[0], CultureInfo.InvariantCulture);
                if (match?.AccelerationRate is { } rate && System.Math.Abs(rate - expected) < Eps)
                    accelParsed++;
                else
                    _out.WriteLine($"accel not parsed: {part.Name} {id}");
            }
        }

        _out.WriteLine($"multi-mode parts resolved: {mmResolved} of {mmDenominator}");
        _out.WriteLine($"engineAccelerationSpeed parsed: {accelParsed} of {accelDenominator}");
        Assert.Equal(2, mmDenominator);
        Assert.Equal(mmDenominator, mmResolved);
        Assert.Equal(18, accelDenominator);
        Assert.Equal(accelDenominator, accelParsed);
    }
}
