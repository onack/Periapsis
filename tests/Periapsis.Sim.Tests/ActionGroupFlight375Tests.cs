// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 375 through the session: the trigger, the defaults, the Abort group, persistence through save, split and dock.</summary>
public class ActionGroupFlight375Tests
{
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;

    private const string PartsText = """
        PART { name = a.probe
            title = Probe
            category = Pods
            mass = 0.05
            MODULE { name = ModuleCommand
                minimumCrew = 0 }
            RESOURCE { name = ElectricCharge
                amount = 100
                maxAmount = 100
                flowMode = ALL_VESSEL }
        }
        PART { name = a.tank
            title = Tank
            category = FuelTank
            mass = 0.1
            RESOURCE { name = LiquidFuel
                amount = 100
                maxAmount = 100
                flowMode = ALL_VESSEL }
        }
        PART { name = a.lamp
            title = Lamp
            category = Utility
            mass = 0.001
            MODULE { name = ModuleLight
                resourceAmount = 0.5 }
        }
        PART { name = a.cabin
            title = Cabin
            category = Utility
            mass = 0.01
            MODULE { name = ModuleColorChanger
                shaderProperty = _EmissiveColor
                defaultActionGroup = Light }
        }
        PART { name = a.leg
            title = Leg
            category = Ground
            mass = 0.05
            MODULE { name = ModuleWheelBase
                wheelType = LEG
                radius = 0.1 }
            MODULE { name = ModuleWheelSuspension
                suspensionDistance = 0.3 }
            MODULE { name = ModuleWheelDeployment }
        }
        PART { name = a.panel
            title = Panel
            category = Electrical
            mass = 0.02
            MODULE { name = ModuleDeployableSolarPanel
                animationName = deploy
                retractable = true
                chargeRate = 1.0 }
        }
        PART { name = a.decoupler
            title = Decoupler
            category = Coupling
            mass = 0.02
            MODULE { name = ModuleDecouple
                ejectionForce = 10 }
        }
        PART { name = a.engine
            title = Engine
            category = Engine
            mass = 0.1
            MODULE { name = ModuleEnginesFX
                maxThrust = 50
                atmosphereCurve
                {
                    key = 0 350
                    key = 1 280
                }
                PROPELLANT { name = LiquidFuel
                    ratio = 1 }
            }
        }
        """;

    private const string ResourcesText = """
        RESOURCE_DEFINITION { name = LiquidFuel
            density = 0.005 }
        RESOURCE_DEFINITION { name = ElectricCharge
            density = 0 }
        """;

    private const string Probe = "a.probe_1", Tank = "a.tank_2", Lamp1 = "a.lamp_3", Lamp2 = "a.lamp_4", Leg = "a.leg_5", Panel = "a.panel_6",
        Dec = "a.decoupler_7", Tank2 = "a.tank_8", Engine = "a.engine_9", Cabin = "a.cabin_10";

    private static string Craft() =>
        "ship = Groups\nversion = periapsis-test\ntype = VAB\n" + string.Concat(new[]
        {
            "part = a.probe_1\npos = 0,0,0\nrot = 0,0,0,1\nlink = a.tank_2\nlink = a.lamp_3\nlink = a.lamp_4\nlink = a.leg_5\nlink = a.panel_6\nlink = a.decoupler_7\nlink = a.cabin_10",
            "part = a.tank_2\npos = 0,1,0\nrot = 0,0,0,1\nlink = a.probe_1",
            "part = a.lamp_3\npos = 0.5,0,0\nrot = 0,0,0,1\nlink = a.probe_1",
            "part = a.lamp_4\npos = -0.5,0,0\nrot = 0,0,0,1\nlink = a.probe_1",
            "part = a.leg_5\npos = 0.5,-0.5,0\nrot = 0,0,0,1\nlink = a.probe_1",
            "part = a.panel_6\npos = 0,0,0.5\nrot = 0,0,0,1\nlink = a.probe_1",
            "part = a.decoupler_7\npos = 0,-1,0\nrot = 0,0,0,1\nlink = a.tank_8\nistg = 0",
            "part = a.tank_8\npos = 0,-2,0\nrot = 0,0,0,1\nlink = a.engine_9",
            "part = a.engine_9\npos = 0,-3,0\nrot = 0,0,0,1",
            "part = a.cabin_10\npos = 0,0.5,0.5\nrot = 0,0,0,1\nlink = a.probe_1",
        }.Select(p => "\nPART\n{\n" + p + "\n}\n"));

    private static DemoFreePlaySession Session()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(ResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-375-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "groups.craft");
        File.WriteAllText(craftPath, Craft());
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

    private static readonly ActionKey ShutdownKey = new("ModuleEnginesFX", 0, "ShutdownAction");
    private static readonly ActionKey ActivateKey = new("ModuleEnginesFX", 0, "ActivateAction");
    private static readonly ActionKey ToggleEngineKey = new("ModuleEnginesFX", 0, "OnAction");
    private static readonly ActionKey DecoupleKey = new("ModuleDecouple", 0, "DecoupleAction");
    private static readonly ActionKey PanelKey = new("ModuleDeployableSolarPanel", 0, "ExtendPanelsAction");

    private static void Assign(DemoFreePlaySession s, string part, ActionKey key, ActionGroupFlags flags)
    {
        var map = new Dictionary<string, ActionAssignments>(s.World.Vessels[P].ActionAssignmentsByPart ?? new Dictionary<string, ActionAssignments>());
        var def = s.World.Vessels[P].AssemblyParts!.Single(p => p.PartInstanceId == part).PartName!;
        var catalogue = PartCatalogue.FromText(PartsText).ByName[def];
        var action = ActionCatalogue.For(catalogue).Single(a => a.Key == key);
        map[part] = ActionCatalogue.Set(map.TryGetValue(part, out var existing) ? existing : null, action, flags);
        s.World.SetActionAssignments(P, map);
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    [Fact]
    public void Lamps_and_legs_are_in_Light_and_Gear_without_any_editing_and_the_Light_group_switches_every_lamp_together_and_the_Gear_group_the_legs()
    {
        var s = Session();
        Assert.Equal(3, s.ActionGroupEntries(P, ActionGroupFlags.Light).Count); // two lamps and the cabin light (plan 373)
        Assert.Single(s.ActionGroupEntries(P, ActionGroupFlags.Gear));
        Assert.Empty(s.ActionGroupEntries(P, ActionGroupFlags.Custom01));
        Assert.Contains("Toggle light: Light", s.PartGroupLines(P, Lamp1));
        Assert.False(s.IsLightOn(P, Lamp1));
        var on = s.TriggerActionGroup(ActionGroupFlags.Light);
        Assert.Null(on.Message);
        Assert.True(on.State);
        Assert.Equal(3, on.Ran);
        Assert.True(s.IsLightOn(P, Lamp1) && s.IsLightOn(P, Lamp2) && s.IsLightOn(P, Cabin));
        Assert.True(s.ActionGroupState(ActionGroupFlags.Light));
        // One lamp put out by hand: the next press still moves them to one state (any on: all off).
        Assert.Null(s.SetLight(P, Lamp2, false));
        Assert.False(s.TriggerActionGroup(ActionGroupFlags.Light).State);
        Assert.False(s.IsLightOn(P, Lamp1) || s.IsLightOn(P, Lamp2) || s.IsLightOn(P, Cabin));

        var gearBefore = s.GearDown;
        Assert.False(gearBefore);
        var down = s.TriggerActionGroup(ActionGroupFlags.Gear);
        Assert.Null(down.Message);
        Assert.True(down.State);
        Assert.Equal(DeployPhase.Extending, s.DeployStateOf(s.World.Vessels[P], Leg).Phase);
        Assert.True(s.GearDown);
        Assert.False(s.TriggerActionGroup(ActionGroupFlags.Gear).State);
    }

    [Fact]
    public void A_group_with_nothing_in_it_flips_its_state_and_records_the_time()
    {
        var s = Session();
        var r = s.TriggerActionGroup(ActionGroupFlags.Custom05);
        Assert.True(r.State);
        Assert.Equal(0, r.Ran);
        Assert.Null(r.Message);
        Assert.True(s.ActionGroupState(ActionGroupFlags.Custom05));
        Assert.True(s.World.Vessels[P].ActionGroups!.IsOn(ActionGroupFlags.Custom05));
        Assert.False(s.TriggerActionGroup(ActionGroupFlags.Custom05).State);
    }

    [Fact]
    public void A_custom_group_runs_its_assigned_panel_toggle_once_per_press()
    {
        var s = Session();
        Assign(s, Panel, PanelKey, ActionGroupFlags.Custom01);
        Assert.Single(s.ActionGroupEntries(P, ActionGroupFlags.Custom01));
        var first = s.TriggerActionGroup(ActionGroupFlags.Custom01);
        Assert.Equal(1, first.Ran);
        Assert.Equal(DeployPhase.Extending, s.DeployStateOf(s.World.Vessels[P], Panel).Phase);
        Run(s, 6);
        Assert.Equal(DeployPhase.Extended, s.DeployStateOf(s.World.Vessels[P], Panel).Phase);
        s.TriggerActionGroup(ActionGroupFlags.Custom01);
        Assert.Equal(DeployPhase.Retracting, s.DeployStateOf(s.World.Vessels[P], Panel).Phase);
    }

    [Fact]
    public void Abort_shuts_the_engine_and_decouples_and_with_nothing_assigned_says_so_once()
    {
        var s = Session();
        var none = s.TriggerActionGroup(ActionGroupFlags.Abort);
        Assert.Equal(0, none.Ran);
        Assert.Contains("no abort", none.Message);
        Assert.Null(s.TriggerActionGroup(ActionGroupFlags.Abort).Message);

        Assert.Null(s.ExecuteAction(P, Engine, DemoFreePlaySession.ActionActivatePart));
        Assert.True(s.ThrustForceNewtons > 0);
        Assign(s, Engine, ShutdownKey, ActionGroupFlags.Abort);
        Assign(s, Dec, DecoupleKey, ActionGroupFlags.Abort);
        var r = s.TriggerActionGroup(ActionGroupFlags.Abort);
        Assert.Null(r.Message);
        Assert.Equal(2, r.Ran);
        Assert.Equal(2, s.VesselCount);
        // The engine is on the piece that was cut away; the controlled craft keeps none of it.
        Assert.DoesNotContain(s.World.Vessels[P].AssemblyParts!, p => p.PartInstanceId == Engine);
    }

    private static bool Running(DemoFreePlaySession s) => s.GetPartInfo(P, Engine)!.Value.Engine!.Value.IsActive;

    [Fact]
    public void An_engine_toggle_action_starts_and_stops_the_engine()
    {
        var s = Session();
        Assign(s, Engine, ToggleEngineKey, ActionGroupFlags.Custom02);
        // Whatever the spawn left it as, each press flips it.
        var start = Running(s);
        s.TriggerActionGroup(ActionGroupFlags.Custom02);
        Assert.Equal(!start, Running(s));
        s.TriggerActionGroup(ActionGroupFlags.Custom02);
        Assert.Equal(start, Running(s));
        // Shut it down, then an Activate action relights it, and again is not an error.
        Assign(s, Engine, ShutdownKey, ActionGroupFlags.Custom04);
        s.TriggerActionGroup(ActionGroupFlags.Custom04);
        Assert.False(Running(s));
        Assign(s, Engine, ActivateKey, ActionGroupFlags.Custom03);
        s.TriggerActionGroup(ActionGroupFlags.Custom03);
        Assert.True(Running(s));
        Assert.True(s.ThrustForceNewtons > 0);
        Assert.Null(s.TriggerActionGroup(ActionGroupFlags.Custom03).Message);
    }

    [Fact]
    public void Removing_a_default_takes_the_part_out_of_the_group()
    {
        var s = Session();
        Assign(s, Lamp1, new ActionKey("ModuleLight", 0, "ToggleLightAction"), ActionGroupFlags.None);
        Assert.Equal(2, s.ActionGroupEntries(P, ActionGroupFlags.Light).Count);
        s.TriggerActionGroup(ActionGroupFlags.Light);
        Assert.False(s.IsLightOn(P, Lamp1));
        Assert.True(s.IsLightOn(P, Lamp2));
    }

    [Fact]
    public void Stage_state_flips_with_each_stage_press_and_assignments_and_states_survive_a_save()
    {
        var s = Session();
        Assign(s, Panel, PanelKey, ActionGroupFlags.Custom07 | ActionGroupFlags.Abort);
        s.TriggerActionGroup(ActionGroupFlags.Custom04);
        s.PrepareWorldForSave();
        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        var v = loaded.Vessels[0];
        Assert.Equal(ActionGroupFlags.Custom07 | ActionGroupFlags.Abort,
            v.ActionAssignmentsByPart![Panel].GetOr(PanelKey, ActionGroupFlags.None));
        Assert.True(v.ActionGroups!.IsOn(ActionGroupFlags.Custom04));
        Assert.True(v.ActionGroups.IsOn(ActionGroupFlags.SAS));
        Assert.False(v.ActionGroups.IsOn(ActionGroupFlags.Gear));

        // Empty node and absent node: tolerated, nothing set.
        s.World.SetActionGroups(P, null);
        s.World.SetActionAssignments(P, null);
        var bare = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies).Vessels[0];
        Assert.Null(bare.ActionAssignmentsByPart);
        Assert.Null(bare.ActionGroups);
    }

    [Fact]
    public void A_split_gives_each_piece_its_own_assignments_and_both_keep_the_states()
    {
        var s = Session();
        Assign(s, Panel, PanelKey, ActionGroupFlags.Custom01);
        Assign(s, Engine, ShutdownKey, ActionGroupFlags.Abort);
        s.TriggerActionGroup(ActionGroupFlags.Custom06);
        Assert.Null(s.ExecuteAction(P, Dec, DemoFreePlaySession.ActionDecoupleHere));
        Assert.Equal(2, s.VesselCount);
        var primary = s.World.Vessels[P];
        var debris = s.World.Vessels[1];
        Assert.True(primary.ActionAssignmentsByPart!.ContainsKey(Panel));
        Assert.False(primary.ActionAssignmentsByPart.ContainsKey(Engine));
        Assert.True(debris.ActionAssignmentsByPart!.ContainsKey(Engine));
        Assert.False(debris.ActionAssignmentsByPart.ContainsKey(Panel));
        Assert.True(primary.ActionGroups!.IsOn(ActionGroupFlags.Custom06));
        Assert.True(debris.ActionGroups!.IsOn(ActionGroupFlags.Custom06));
    }

    [Fact]
    public void A_stock_actiongroups_node_restores_SAS_and_RCS_on_resume_and_a_fresh_launch_keeps_the_defaults()
    {
        var s = Session();
        var fresh = s.StabilityAssistEnabled;
        Assert.True(fresh);
        var states = ActionGroupStates.AllOff.With(ActionGroupFlags.SAS, false, 5).With(ActionGroupFlags.RCS, true, 6).With(ActionGroupFlags.Brakes, true, 7);
        s.World.SetActionGroups(P, states);
        s.RestoreActionGroupSwitches();
        Assert.False(s.StabilityAssistEnabled);
        Assert.True(s.RcsEnabled);
        Assert.True(s.BrakeLatched);
        Assert.True(s.ActionGroupState(ActionGroupFlags.Brakes));
        Assert.False(s.ActionGroupState(ActionGroupFlags.SAS));
    }

    [Fact]
    public void SAS_and_RCS_groups_are_the_assist_and_thruster_switches_themselves()
    {
        var s = Session();
        var sas = s.StabilityAssistEnabled;
        var r = s.TriggerActionGroup(ActionGroupFlags.SAS);
        Assert.Equal(!sas, s.StabilityAssistEnabled);
        Assert.Equal(!sas, r.State);
        var rcs = s.RcsEnabled;
        Assert.Equal(!rcs, s.TriggerActionGroup(ActionGroupFlags.RCS).State);
        Assert.Equal(!rcs, s.RcsEnabled);
        Assert.Equal(ActionGroupFlags.RCS | (s.StabilityAssistEnabled ? ActionGroupFlags.SAS : 0), s.ActionGroupsOn() & (ActionGroupFlags.RCS | ActionGroupFlags.SAS));
    }
}
