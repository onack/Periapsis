// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Sim.Craft;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 075 Block C: launch reads every deploy family and thrust limits; editor dV/TWR
/// use per-part fills and thrust limits; settings compare by value.</summary>
public class PartLaunchSettingsLaunchTests
{
    private const double HomeBodyMu = 3.5316e12;
    private const double HomeBodyRadius = 600000;

    private const string Parts = """
        PART
        {
            name = test.panel
            mass = 0.1
            MODULE
            {
                name = ModuleDeployableSolarPanel
                animationName = deploy
            }
        }
        PART
        {
            name = test.staticPanel
            mass = 0.1
            MODULE
            {
                name = ModuleDeployableSolarPanel
            }
        }
        PART
        {
            name = test.radiator
            mass = 0.1
            MODULE
            {
                name = ModuleDeployableRadiator
                animationName = deploy
            }
        }
        PART
        {
            name = test.engine
            mass = 0.5
            MODULE
            {
                name = ModuleEngines
                maxThrust = 60
            }
        }
        """;

    [Fact]
    public void Launch_seeds_panel_radiator_states_and_thrust_limits_from_written_craft()
    {
        var catalogue = Periapsis.Data.Parts.PartCatalogue.FromText(Parts);
        var draft = new EditorAssemblyDraft();
        var root = draft.PlaceRoot("test.engine", 0.5);
        var panel = draft.PlaceFree("test.panel", default, 0.1);
        draft.SetLaunchSettings(root, new PartLaunchSettings { ThrustLimit = 0.6 });

        var text = Periapsis.Data.Config.ConfigWriter.WriteToString(
            EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "T").ToConfigFile());
        var craft = CraftDocument.Parse(text);
        var limits = CraftDeployStates.ReadThrustLimits(craft);
        Assert.Equal(0.6, Assert.Single(limits.Values), precision: 9);

        var craft2 = CraftDocument.Parse("""
            ship = Panels
            PART
            {
                part = test.panel_1
                pos = 0,0,0
                rot = 0,0,0,1
                link = test.radiator_2
                link = test.staticPanel_3
                MODULE
                {
                    name = ModuleDeployableSolarPanel
                    deployState = EXTENDED
                }
            }
            PART
            {
                part = test.radiator_2
                pos = 1,0,0
                rot = 0,0,0,1
            }
            PART
            {
                part = test.staticPanel_3
                pos = 2,0,0
                rot = 0,0,0,1
            }
            """);
        var assembly = CraftAssembly.Build(craft2, catalogue);
        var states = CraftDeployStates.ForLaunch(craft2, assembly.Parts, catalogue.ByName);
        Assert.Equal(DeployPhase.Extended, states["test.panel_1"].Phase);
        Assert.Equal(DeployPhase.Retracted, states["test.radiator_2"].Phase);
        Assert.False(states.ContainsKey("test.staticPanel_3")); // nothing to deploy
        _ = panel;
    }

    [Fact]
    public void Editor_dv_and_twr_use_half_tank_and_sixty_percent_engine()
    {
        var (draft, catalogue, densities) = EditorStageAnalysisTests.BuildSyntheticSingleStageCraft();
        var tankId = draft.Entries[1].EntryId;
        var engineId = draft.Entries[2].EntryId;
        draft.SetLaunchSettings(tankId, new PartLaunchSettings()
            .WithResourceFill("LiquidFuel", 50).WithResourceFill("Oxidizer", 50));
        draft.SetLaunchSettings(engineId, new PartLaunchSettings { ThrustLimit = 0.6 });

        var rows = EditorStageAnalysis.Analyse(draft, catalogue, densities, HomeBodyMu, HomeBodyRadius,
            new HashSet<string>(StringComparer.Ordinal), null);
        var row = Assert.Single(rows);

        // By hand: dry 1800 kg + 100 units × 5 kg = 2300 kg wet; Isp 345 s (vacuum).
        var dv = 345 * 9.80665 * System.Math.Log(2300.0 / 1800.0);
        Assert.Equal(dv, row.DeltaVMetresPerSecond, precision: 6);
        // TWR: 0.6 × 60 kN over 2300 kg at g = mu / R².
        var g = HomeBodyMu / (HomeBodyRadius * HomeBodyRadius);
        Assert.Equal(0.6 * 60000 / (2300 * g), row.VacuumThrustToWeightRatio, precision: 6);
    }
}
