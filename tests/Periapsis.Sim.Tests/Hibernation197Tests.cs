// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 197: uncrewed command parts that support it can hibernate. Expected values are literals from the plan's census
/// of the install's parts (a part with the multiplier key, a part without it), not arithmetic on the code's constants.
/// </summary>
public class Hibernation197Tests
{
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;

    // Census values: a small stack probe (rate 0.05, multiplier 0.004) and an octo core (rate 0.020, no key).
    private const double SmallRate = 0.05, SmallMultiplier = 0.004, SmallAsleep = 0.0002;
    private const double OctoRate = 0.020, OctoAsleep = 0.00002;

    private static string Probe(string name, string extraKeys, string rate) => $$"""
        PART
        {
            name = {{name}}
            title = Probe
            category = Pods
            mass = 0.05
            MODULE
            {
                name = ModuleCommand
                minimumCrew = 0
                {{extraKeys}}
                RESOURCE
                {
                    name = ElectricCharge
                    rate = {{rate}}
                }
            }
        }
        """;

    private static readonly string PartsText =
        Probe("demo.small", "hasHibernation = True\nhibernationMultiplier = 0.004", "0.05")
        + Probe("demo.octo", "hasHibernation = True", "0.020")
        + Probe("demo.plain", "", "0.020")
        + """
        PART
        {
            name = demo.pod
            title = Pod
            category = Pods
            mass = 0.8
            CrewCapacity = 1
            MODULE
            {
                name = ModuleCommand
                minimumCrew = 1
            }
        }
        PART
        {
            name = demo.tank
            title = Tank
            category = FuelTank
            mass = 0.1
            RESOURCE
            {
                name = ElectricCharge
                amount = 500
                maxAmount = 1000
                flowMode = ALL_VESSEL
            }
        }
        """;

    private const string ResourcesText = """
        RESOURCE_DEFINITION
        {
            name = ElectricCharge
            density = 0
        }
        """;

    private static string Craft(string root, string rootModule = "", string second = "demo.tank")
    {
        var text = "ship = Probe Test\nversion = periapsis-test\ntype = VAB\n";
        text += "\nPART\n{\npart = " + root + "_1\npos = 0,0,0\nrot = 0,0,0,1\nlink = demo.tank_2\n" + rootModule + "}\n";
        text += "\nPART\n{\npart = " + second + "_2\npos = 0,1,0\nrot = 0,0,0,1\nlink = " + root + "_1\n}\n";
        return text;
    }

    private static DemoFreePlaySession Session(string craftText)
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(ResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-197-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "probe197.craft");
        File.WriteAllText(craftPath, craftText);
        return DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: 200_000,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
    }

    private static void Run(DemoFreePlaySession s, int steps, double dt = 0.02, double warp = 1.0)
    {
        for (var i = 0; i < steps; i++)
            s.Step(dt, warp);
    }

    // ── The data ──────────────────────────────────────────────────────────────────

    [Fact]
    public void Eligibility_and_multiplier_come_from_the_part_data()
    {
        var byName = PartCatalogue.FromText(PartsText).ByName;
        Assert.Equal(SmallMultiplier, CommandModuleData.ReadHibernation(byName["demo_small"])!.Value.DrawMultiplier, 12);
        Assert.Equal(0.001, CommandModuleData.ReadHibernation(byName["demo_octo"])!.Value.DrawMultiplier, 12); // [H] default
        Assert.Null(CommandModuleData.ReadHibernation(byName["demo_plain"]));
        Assert.Null(CommandModuleData.ReadHibernation(byName["demo_pod"]));
        Assert.Null(CommandModuleData.ReadHibernation(byName["demo_tank"]));
    }

    // ── Draw ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void Awake_draw_is_unchanged_and_asleep_draw_is_rate_times_multiplier()
    {
        var s = Session(Craft("demo.small"));
        Run(s, 5);
        Assert.Equal(SmallRate, s.LastEcDrawRate, 9);

        Assert.Null(s.SetHibernation(P, "demo.small_1", true));
        Run(s, 5);
        Assert.Equal(SmallAsleep, s.LastEcDrawRate, 9);
        var status = s.GetHibernationStatus(P, "demo.small_1")!.Value;
        Assert.True(status.Hibernating);
        Assert.Equal(SmallAsleep, status.EcPerSecond, 9);

        Assert.Null(s.SetHibernation(P, "demo.small_1", false));
        Run(s, 5);
        Assert.Equal(SmallRate, s.LastEcDrawRate, 9);
    }

    [Fact]
    public void A_part_without_the_multiplier_key_keeps_a_thousandth()
    {
        var s = Session(Craft("demo.octo"));
        Run(s, 5);
        Assert.Equal(OctoRate, s.LastEcDrawRate, 9);
        Assert.Null(s.SetHibernation(P, "demo.octo_1", true));
        Run(s, 5);
        Assert.Equal(OctoAsleep, s.LastEcDrawRate, 9);
    }

    [Fact]
    public void A_part_that_cannot_hibernate_refuses()
    {
        var s = Session(Craft("demo.plain"));
        Assert.Equal("cannot hibernate", s.SetHibernation(P, "demo.plain_1", true));
        Assert.Equal("cannot hibernate", s.SetHibernateOnWarp(P, "demo.plain_1", true));
        Assert.DoesNotContain(s.GetAvailableActions(P, "demo.plain_1"), a => a.ActionId == DemoFreePlaySession.ActionToggleHibernation);
        Assert.Null(s.GetHibernationStatus(P, "demo.plain_1"));
    }

    // ── Control ───────────────────────────────────────────────────────────────────

    [Fact]
    public void A_lone_hibernating_probe_gives_no_control_and_waking_restores_it()
    {
        var s = Session(Craft("demo.small"));
        Run(s, 5);
        Assert.True(s.HasControlAuthority);

        Assert.Null(s.SetHibernation(P, "demo.small_1", true));
        Assert.False(s.HasControlAuthority);
        Run(s, 2);
        Assert.NotNull(s.ControlLostReason);

        Assert.Null(s.SetHibernation(P, "demo.small_1", false));
        Assert.True(s.HasControlAuthority);
    }

    // ── Warp ──────────────────────────────────────────────────────────────────────

    [Fact]
    public void Hibernate_in_warp_follows_the_warp_rate_and_without_the_flag_warp_does_not_hibernate()
    {
        var s = Session(Craft("demo.small"));
        Assert.Null(s.SetHibernateOnWarp(P, "demo.small_1", true));

        Run(s, 5);
        Assert.Equal(SmallRate, s.LastEcDrawRate, 9);
        Assert.True(s.HasControlAuthority);

        s.Step(1.0, 100.0);
        Assert.Equal(SmallAsleep, s.LastEcDrawRate, 9);
        Assert.False(s.HasControlAuthority);
        Assert.True(s.GetHibernationStatus(P, "demo.small_1")!.Value.Hibernating);
        Assert.False(s.GetHibernationStatus(P, "demo.small_1")!.Value.Asleep);

        Run(s, 5);
        Assert.Equal(SmallRate, s.LastEcDrawRate, 9);
        Assert.True(s.HasControlAuthority);

        // Without the flag, the same warp leaves the probe awake.
        var unflagged = Session(Craft("demo.small"));
        unflagged.Step(1.0, 100.0);
        Assert.Equal(SmallRate, unflagged.LastEcDrawRate, 9);
    }

    // ── Actions, craft and save ───────────────────────────────────────────────────

    [Fact]
    public void The_part_window_actions_toggle_both_flags()
    {
        var s = Session(Craft("demo.small"));
        var actions = s.GetAvailableActions(P, "demo.small_1");
        Assert.Equal("Hibernate", actions.Single(a => a.ActionId == DemoFreePlaySession.ActionToggleHibernation).Label);
        Assert.Equal("Hibernate in warp: off", actions.Single(a => a.ActionId == DemoFreePlaySession.ActionToggleHibernateOnWarp).Label);

        Assert.Null(s.ExecuteAction(P, "demo.small_1", DemoFreePlaySession.ActionToggleHibernation));
        Assert.Null(s.ExecuteAction(P, "demo.small_1", DemoFreePlaySession.ActionToggleHibernateOnWarp));
        Assert.True(s.IsHibernationOn(P, "demo.small_1"));
        Assert.True(s.IsHibernateOnWarp(P, "demo.small_1"));
        actions = s.GetAvailableActions(P, "demo.small_1");
        Assert.Equal("Wake", actions.Single(a => a.ActionId == DemoFreePlaySession.ActionToggleHibernation).Label);
        Assert.Equal("Hibernate in warp: on", actions.Single(a => a.ActionId == DemoFreePlaySession.ActionToggleHibernateOnWarp).Label);
    }

    [Fact]
    public void A_craft_saved_hibernating_launches_asleep()
    {
        var s = Session(Craft("demo.small", "MODULE\n{\nname = ModuleCommand\nhibernation = True\nhibernateOnWarp = False\n}\n"));
        Assert.True(s.IsHibernationOn(P, "demo.small_1"));
        Assert.False(s.IsHibernateOnWarp(P, "demo.small_1"));
        Assert.False(s.HasControlAuthority);
    }

    [Fact]
    public void Both_flags_survive_a_flight_save()
    {
        var s = Session(Craft("demo.small"));
        Assert.Null(s.SetHibernation(P, "demo.small_1", true));
        Assert.Null(s.SetHibernateOnWarp(P, "demo.small_1", true));
        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        Assert.True(loaded.Vessels[0].HibernationStates!["demo.small_1"]);
        Assert.True(loaded.Vessels[0].HibernateOnWarp!["demo.small_1"]);

        s.World.SetHibernationStates(P, null);
        s.World.SetHibernateOnWarp(P, null);
        var cleared = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies).Vessels[0];
        Assert.Null(cleared.HibernationStates);
        Assert.Null(cleared.HibernateOnWarp);
    }

    [Fact]
    public void The_craft_writer_writes_both_keys_and_the_loader_reads_them_back()
    {
        var cat = PartCatalogue.FromText(PartsText);
        var draft = new EditorAssemblyDraft();
        var id = draft.PlaceRoot("demo.small", massTonnes: 0.05);
        draft.SetLaunchSettings(id, new PartLaunchSettings().WithHibernation(true, false));

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, cat, "Probe");
        var module = Assert.Single(doc.Parts[0].ChildNodes, n => n.GetValues("name").FirstOrDefault() == "ModuleCommand");
        Assert.Equal("True", module.GetValues("hibernation")[0]);
        Assert.Equal("False", module.GetValues("hibernateOnWarp")[0]);
        var (asleep, onWarp) = CraftDeployStates.ReadHibernationStates(doc);
        Assert.True(asleep[doc.Parts[0].PartValue]);
        Assert.Empty(onWarp);

        // Defaults write nothing, and a part that cannot hibernate never gets the block.
        var offDraft = new EditorAssemblyDraft();
        offDraft.PlaceRoot("demo.small", massTonnes: 0.05);
        Assert.DoesNotContain(EditorAssemblyDraftCraftWriter.Write(offDraft, cat, "Probe").Parts[0].ChildNodes,
            n => n.GetValues("name").FirstOrDefault() == "ModuleCommand");
        var plainDraft = new EditorAssemblyDraft();
        var plainId = plainDraft.PlaceRoot("demo.plain", massTonnes: 0.05);
        plainDraft.SetLaunchSettings(plainId, new PartLaunchSettings().WithHibernation(true, true));
        Assert.DoesNotContain(EditorAssemblyDraftCraftWriter.Write(plainDraft, cat, "Probe").Parts[0].ChildNodes,
            n => n.GetValues("name").FirstOrDefault() == "ModuleCommand");
    }
}
