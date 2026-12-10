// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 075: per-part launch settings (deploy state, resource fills, thrust limit)
/// round-trip through writer → text → loader, symmetry-wide set, and stock craft preservation.</summary>
public class PartLaunchSettingsTests
{
    private const string PartsWithResources = """
        PART
        {
            name = testPod
            mass = 0.8
            title = Test Pod
            RESOURCE
            {
                name = LiquidFuel
                amount = 200
                maxAmount = 200
            }
            RESOURCE
            {
                name = Oxidizer
                amount = 100
                maxAmount = 100
            }
        }
        PART
        {
            name = testEngine
            mass = 1.0
            title = Test Engine
            MODULE
            {
                name = ModuleEngines
            }
        }
        PART
        {
            name = testPanel
            mass = 0.1
            title = Test Panel
            MODULE
            {
                name = ModuleDeployableSolarPanel
                animationName = deploy
            }
        }
        PART
        {
            name = testAntenna
            mass = 0.05
            title = Test Antenna
            MODULE
            {
                name = ModuleDeployableAntenna
                animationName = deploy
            }
        }
        PART
        {
            name = testLeg
            mass = 0.05
            MODULE
            {
                name = ModuleWheelBase
                wheelType = LEG
                radius = 0.1
            }
            MODULE
            {
                name = ModuleWheelDeployment
            }
        }
        """;

    private static PartCatalogue Catalogue => PartCatalogue.FromText(PartsWithResources);

    // --- Deploy state round-trip ---

    /// <summary>Panel extended, antenna retracted and leg (through its wheel module) extended each round-trip their deploy state.</summary>
    [Fact]
    public void Deploy_state_panel_antenna_and_leg_round_trip()
    {
        var catalogue = Catalogue;
        var cases = new (string Part, double Mass, PartLaunchSettings.DeployChoice Deploy)[]
        {
            ("testPanel", 0.1, PartLaunchSettings.DeployChoice.Extended),
            ("testAntenna", 0.05, PartLaunchSettings.DeployChoice.Retracted),
            ("testLeg", 0.05, PartLaunchSettings.DeployChoice.Extended),
        };
        foreach (var (part, mass, deploy) in cases)
        {
            var draft = new EditorAssemblyDraft();
            var entryId = draft.PlaceRoot(part, massTonnes: mass);
            draft.SetLaunchSettings(entryId, new PartLaunchSettings { Deploy = deploy });

            var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Test");
            var text = ConfigWriter.WriteToString(doc.ToConfigFile());
            var reloaded = CraftDocument.Parse(text);
            var loadResult = EditorAssemblyDraftCraftLoader.Load(reloaded, catalogue);

            var success = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(loadResult);
            var loaded = Assert.Single(success.Draft.Entries);
            Assert.NotNull(loaded.LaunchSettings);
            Assert.Equal(deploy, loaded.LaunchSettings!.Value.Deploy);
        }
    }

    // --- Thrust limit round-trip ---

    [Fact]
    public void Thrust_limit_round_trips()
    {
        var catalogue = Catalogue;
        var draft = new EditorAssemblyDraft();
        var entryId = draft.PlaceRoot("testEngine", massTonnes: 1.0);
        draft.SetLaunchSettings(entryId, new PartLaunchSettings
        {
            ThrustLimit = 0.6,
        });

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Test");
        var text = ConfigWriter.WriteToString(doc.ToConfigFile());
        var reloaded = CraftDocument.Parse(text);
        var loadResult = EditorAssemblyDraftCraftLoader.Load(reloaded, catalogue);

        var success = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(loadResult);
        var loaded = Assert.Single(success.Draft.Entries);
        Assert.NotNull(loaded.LaunchSettings);
        Assert.NotNull(loaded.LaunchSettings!.Value.ThrustLimit);
        Assert.InRange(loaded.LaunchSettings.Value.ThrustLimit!.Value, 0.59, 0.61);
    }

    // --- Resource fills round-trip ---

    [Fact]
    public void Resource_fills_round_trip()
    {
        var catalogue = Catalogue;
        var draft = new EditorAssemblyDraft();
        var entryId = draft.PlaceRoot("testPod", massTonnes: 0.8);
        draft.SetLaunchSettings(entryId, new PartLaunchSettings
        {
            ResourceFills = new Dictionary<string, double>
            {
                ["LiquidFuel"] = 100,
                ["Oxidizer"] = 50,
            },
        });

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Test");
        var text = ConfigWriter.WriteToString(doc.ToConfigFile());
        var reloaded = CraftDocument.Parse(text);
        var loadResult = EditorAssemblyDraftCraftLoader.Load(reloaded, catalogue);

        var success = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(loadResult);
        var loaded = Assert.Single(success.Draft.Entries);
        Assert.NotNull(loaded.LaunchSettings);
        var fills = loaded.LaunchSettings!.Value.ResourceFills;
        Assert.NotNull(fills);
        Assert.Equal(100.0, fills!["LiquidFuel"], 1);
        Assert.Equal(50.0, fills["Oxidizer"], 1);
    }

    // --- Unset writes nothing ---

    [Fact]
    public void Unset_settings_write_no_module_or_resource_nodes()
    {
        var catalogue = Catalogue;
        var draft = new EditorAssemblyDraft();
        draft.PlaceRoot("testPod", massTonnes: 0.8);

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Test");
        // No launch settings → no RESOURCE or MODULE child nodes on the part
        Assert.Empty(doc.Parts[0].ChildNodes);
    }

    // --- Symmetry-wide set ---

    [Fact]
    public void SetLaunchSettings_applies_to_symmetry_group()
    {
        var catalogue = Catalogue;
        var draft = new EditorAssemblyDraft();
        // Use PlaceFree for both — symmetry doesn't require attachment
        var childA = draft.PlaceFree("testEngine", new Pose(new Vec3(0, 0, 0), Quat.Identity), massTonnes: 1.0);
        var childB = draft.PlaceFree("testEngine", new Pose(new Vec3(1, 0, 0), Quat.Identity), massTonnes: 1.0);

        draft.FormGroup(new List<string> { childA, childB });
        draft.SetLaunchSettings(childA, new PartLaunchSettings { ThrustLimit = 0.5 });

        // Both symmetry members should have the same settings
        var entryA = draft.Entries.First(e => e.EntryId == childA);
        var entryB = draft.Entries.First(e => e.EntryId == childB);
        Assert.NotNull(entryA.LaunchSettings);
        Assert.NotNull(entryB.LaunchSettings);
        Assert.Equal(0.5, entryA.LaunchSettings!.Value.ThrustLimit);
        Assert.Equal(0.5, entryB.LaunchSettings!.Value.ThrustLimit);
    }

    // --- Stock craft preservation ---

    [Fact]
    public void Stock_craft_with_resources_preserves_amounts_through_load_save()
    {
        var catalogue = Catalogue;
        var stockCraft = """
            ship = Stock Craft
            version = 1.0
            type = VAB
            PART
            {
                part = testPod_1
                pos = 0,0,0
                rot = 0,0,0,1
                RESOURCE
                {
                    name = LiquidFuel
                    amount = 80
                    maxAmount = 200
                }
                RESOURCE
                {
                    name = Oxidizer
                    amount = 40
                    maxAmount = 100
                }
            }
            """;

        var craft = CraftDocument.Parse(stockCraft);
        var loadResult = EditorAssemblyDraftCraftLoader.Load(craft, catalogue);
        var success = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(loadResult);

        // Write it back
        var doc = EditorAssemblyDraftCraftWriter.Write(success.Draft, catalogue, "Stock Craft");
        var text = ConfigWriter.WriteToString(doc.ToConfigFile());
        var reloaded = CraftDocument.Parse(text);

        // Check the RESOURCE nodes are preserved
        var part = reloaded.Parts[0];
        var resourceNodes = new List<ConfigNode>();
        foreach (var node in part.ChildNodes)
        {
            if (node.Name == "RESOURCE")
                resourceNodes.Add(node);
        }
        Assert.Equal(2, resourceNodes.Count);

        var fuel = resourceNodes.First(n => n.GetValues("name")[0] == "LiquidFuel");
        Assert.Equal("80", fuel.GetValues("amount")[0]);
        Assert.Equal("200", fuel.GetValues("maxAmount")[0]);
    }

    [Fact]
    public void Stock_craft_with_deploy_state_preserves_through_load_save()
    {
        var catalogue = Catalogue;
        var stockCraft = """
            ship = Deployed Ship
            version = 1.0
            type = VAB
            PART
            {
                part = testPanel_1
                pos = 0,0,0
                rot = 0,0,0,1
                MODULE
                {
                    name = ModuleDeployableSolarPanel
                    deployState = EXTENDED
                }
            }
            """;

        var craft = CraftDocument.Parse(stockCraft);
        var loadResult = EditorAssemblyDraftCraftLoader.Load(craft, catalogue);
        var success = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(loadResult);

        var entry = Assert.Single(success.Draft.Entries);
        Assert.NotNull(entry.LaunchSettings);
        Assert.Equal(PartLaunchSettings.DeployChoice.Extended, entry.LaunchSettings!.Value.Deploy);

        // Write back and verify the MODULE is preserved
        var doc = EditorAssemblyDraftCraftWriter.Write(success.Draft, catalogue, "Deployed Ship");
        var text = ConfigWriter.WriteToString(doc.ToConfigFile());
        var reloaded = CraftDocument.Parse(text);
        var module = Assert.Single(reloaded.Parts[0].ChildNodes);
        Assert.Equal("ModuleDeployableSolarPanel", module.GetValues("name")[0]);
        Assert.Equal("EXTENDED", module.GetValues("deployState")[0]);
    }

    // --- PartLaunchSettings value semantics ---

    [Fact]
    public void IsEmpty_only_for_default_and_builders_set_deploy_and_fills()
    {
        Assert.True(new PartLaunchSettings().IsEmpty);
        var deployed = new PartLaunchSettings { Deploy = PartLaunchSettings.DeployChoice.Extended };
        Assert.False(deployed.IsEmpty);
        Assert.Equal(PartLaunchSettings.DeployChoice.Retracted, new PartLaunchSettings().WithDeploy(PartLaunchSettings.DeployChoice.Retracted).Deploy);

        var s = new PartLaunchSettings()
            .WithResourceFill("LiquidFuel", 100)
            .WithResourceFill("Oxidizer", 50);
        Assert.NotNull(s.ResourceFills);
        Assert.Equal(2, s.ResourceFills!.Count);
        Assert.Equal(100.0, s.ResourceFills["LiquidFuel"], 1);
        Assert.Equal(50.0, s.ResourceFills["Oxidizer"], 1);
    }
}
