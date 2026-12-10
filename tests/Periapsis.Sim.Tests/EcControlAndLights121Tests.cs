// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 121: an unmanned craft needs charge to be steered, lights draw charge, and the panels' tracking angle is
/// wrapped and saved. Fixtures follow AGENTS.md (pad launch for anything powered, a physics config); the orbital
/// fixture is used only where the claim is about rotation, which a landed craft does not show.
/// </summary>
public class EcControlAndLights121Tests
{
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;
    private const double Eps = 1e-6;
    private const double LampRate = 0.5;
    private const double RtgRate = 2.0;

    private const string PartsText = """
        PART
        {
            name = demo.probe
            title = Demo Probe
            category = Pods
            mass = 0.05
            MODULE
            {
                name = ModuleCommand
                minimumCrew = 0
            }
        }
        PART
        {
            name = demo.tank
            title = Demo Tank
            category = FuelTank
            mass = 0.1
            RESOURCE
            {
                name = LiquidFuel
                amount = 100
                maxAmount = 100
                flowMode = ALL_VESSEL
            }
            RESOURCE
            {
                name = ElectricCharge
                amount = 50
                maxAmount = 100
                flowMode = ALL_VESSEL
            }
        }
        PART
        {
            name = demo.wheel
            title = Demo Wheel
            category = Control
            mass = 0.05
            MODULE
            {
                name = ModuleReactionWheel
                PitchTorque = 5
                YawTorque = 5
                RollTorque = 5
                RESOURCE
                {
                    name = ElectricCharge
                    rate = 0.1
                }
            }
        }
        PART
        {
            name = demo.lamp
            title = Demo Lamp
            category = Utility
            mass = 0.001
            MODULE
            {
                name = ModuleLight
                resourceAmount = 0.5
            }
        }
        PART
        {
            name = demo.rtg
            title = Demo Generator
            category = Power
            mass = 0.04
            MODULE
            {
                name = ModuleGenerator
                isAlwaysActive = true
                OUTPUT_RESOURCE
                {
                    name = ElectricCharge
                    rate = 2
                }
            }
        }
        PART
        {
            name = demo.panel
            title = Demo Tracking Panel
            category = Power
            mass = 0.02
            MODULE
            {
                name = ModuleDeployableSolarPanel
                animationName = deploy
                chargeRate = 1
            }
        }
        PART
        {
            name = demo.decoupler
            title = Demo Decoupler
            category = Coupling
            mass = 0.02
            MODULE
            {
                name = ModuleDecouple
                ejectionForce = 10
            }
        }
        """;

    private const string ResourcesText = """
        RESOURCE_DEFINITION
        {
            name = LiquidFuel
            density = 0.005
        }
        RESOURCE_DEFINITION
        {
            name = ElectricCharge
            density = 0
        }
        """;

    private static string Craft(params string[] partLines)
    {
        var text = "ship = Ec Test\nversion = periapsis-test\ntype = VAB\n";
        foreach (var p in partLines)
            text += "\nPART\n{\n" + p + "\n}\n";
        return text;
    }

    private static readonly string BaseCraft = Craft(
        "part = demo.probe_1\npos = 0,0,0\nrot = 0,0,0,1\nlink = demo.tank_2\nlink = demo.wheel_3\nlink = demo.lamp_4",
        "part = demo.tank_2\npos = 0,1,0\nrot = 0,0,0,1\nlink = demo.probe_1",
        "part = demo.wheel_3\npos = 0,-1,0\nrot = 0,0,0,1\nlink = demo.probe_1",
        "part = demo.lamp_4\npos = 0.5,0,0\nrot = 0,0,0,1\nlink = demo.probe_1");

    private static readonly string RtgCraft = Craft(
        "part = demo.probe_1\npos = 0,0,0\nrot = 0,0,0,1\nlink = demo.tank_2\nlink = demo.wheel_3\nlink = demo.rtg_4",
        "part = demo.tank_2\npos = 0,1,0\nrot = 0,0,0,1\nlink = demo.probe_1",
        "part = demo.wheel_3\npos = 0,-1,0\nrot = 0,0,0,1\nlink = demo.probe_1",
        "part = demo.rtg_4\npos = 0.5,0,0\nrot = 0,0,0,1\nlink = demo.probe_1");

    // Upper piece: probe, tank, lamp, panel. Lower piece (below the decoupler, which fires at stage 0): tank, lamp, panel.
    private static readonly string SplitCraft = Craft(
        "part = demo.probe_1\npos = 0,0,0\nrot = 0,0,0,1\nlink = demo.tank_2\nlink = demo.lamp_3\nlink = demo.panel_4\nlink = demo.decoupler_5",
        "part = demo.tank_2\npos = 0,1,0\nrot = 0,0,0,1\nlink = demo.probe_1",
        "part = demo.lamp_3\npos = 0.5,0,0\nrot = 0,0,0,1\nlink = demo.probe_1",
        "part = demo.panel_4\npos = -0.5,0,0\nrot = 0,0,0,1\nlink = demo.probe_1",
        "part = demo.decoupler_5\npos = 0,-1,0\nrot = 0,0,0,1\nlink = demo.tank_6\nistg = 0",
        "part = demo.tank_6\npos = 0,-2,0\nrot = 0,0,0,1\nlink = demo.decoupler_5\nlink = demo.lamp_7\nlink = demo.panel_8",
        "part = demo.lamp_7\npos = 0.5,-2,0\nrot = 0,0,0,1\nlink = demo.tank_6",
        "part = demo.panel_8\npos = -0.5,-2,0\nrot = 0,0,0,1\nlink = demo.tank_6");

    private static DemoFreePlaySession Session(string craftText, bool orbit = false)
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(ResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-121-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "ec121.craft");
        File.WriteAllText(craftPath, craftText);
        var created = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: orbit ? 200_000 : 0,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: !orbit,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        created.SasRuleEnforced = false;
        return created;
    }

    /// <summary>Set every pool EC tank to <paramref name="fraction"/> of its capacity.</summary>
    private static void SetPool(DemoFreePlaySession s, double fraction)
    {
        var inv = s.PrimaryInventory!;
        var tanks = inv.Tanks.Select(t =>
            string.Equals(t.Definition.Name, "ElectricCharge", StringComparison.Ordinal)
                ? t.WithAmount(t.MaxAmount * fraction)
                : t).ToList();
        s.World.ReplaceInventory(P, inv.WithTanks(tanks));
    }

    private static double Pool(DemoFreePlaySession s) => s.PrimaryInventory!.PoolElectricCharge;

    private static void Run(DemoFreePlaySession s, int steps, double dt = 0.02)
    {
        for (var i = 0; i < steps; i++)
            s.Step(dt);
    }

    private static double AngleBetween(Quat a, Quat b)
    {
        var dot = System.Math.Abs(a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W);
        return 2.0 * System.Math.Acos(System.Math.Min(1.0, dot));
    }

    private static string RootId(DemoFreePlaySession s) => s.World.Vessels[P].AssemblyParts![0].PartInstanceId;

    // ── Control ───────────────────────────────────────────────────────────────────────

    [Fact]
    public void Unmanned_with_charge_keeps_control()
    {
        var s = Session(BaseCraft);
        Assert.True(Pool(s) > 1.0);
        s.SetControls(s.CurrentControls with { Throttle = 0.4, PitchRate = 0.5, YawRate = 0.25, RollRate = 0.125 });
        Run(s, 5);

        Assert.True(s.HasControlAuthority);
        Assert.Null(s.ControlLostReason);
        Assert.Equal(0.5, s.CurrentControls.PitchRate, 9);
        Assert.Equal(0.25, s.CurrentControls.YawRate, 9);
        Assert.Equal(0.4, s.CurrentControls.Throttle, 9);
    }

    [Fact]
    public void Unmanned_at_zero_charge_ignores_inputs_holds_the_throttle_and_refuses_staging()
    {
        var s = Session(SplitCraft);
        s.SetControls(s.CurrentControls with { Throttle = 0.4 });
        Run(s, 3);
        Assert.True(s.HasControlAuthority);

        SetPool(s, 0.0);
        s.SetControls(s.CurrentControls with
        {
            Throttle = 1.0, PitchRate = 0.5, YawRate = 0.5, RollRate = 0.5,
            TranslateRight = 1, TranslateUp = 1, TranslateForward = 1, StageRequested = true,
        });
        Run(s, 1);

        Assert.False(s.HasControlAuthority);
        Assert.Equal(DemoFreePlaySession.NoPowerNoControlMessage, s.ControlLostReason);
        var c = s.CurrentControls;
        Assert.Equal(0.0, c.PitchRate, 9);
        Assert.Equal(0.0, c.YawRate, 9);
        Assert.Equal(0.0, c.RollRate, 9);
        Assert.Equal(0.0, c.TranslateRight, 9);
        Assert.Equal(0.0, c.TranslateUp, 9);
        Assert.Equal(0.0, c.TranslateForward, 9);
        Assert.Equal(0.4, c.Throttle, 9);
        Assert.False(c.StageRequested);

        // Staging was refused: the decoupler at stage 0 did not fire, so there is still one vessel.
        Assert.Equal(1, s.VesselCount);
        Assert.Equal(DemoFreePlaySession.NoPowerStagingRefusedMessage, s.LastControlMessage!.Value.Message);

        // The throttle stays put while the player keeps asking for more.
        s.SetControls(s.CurrentControls with { Throttle = 1.0 });
        Run(s, 5);
        Assert.Equal(0.4, s.CurrentControls.Throttle, 9);
    }

    [Fact]
    public void The_same_staging_request_fires_with_charge()
    {
        var s = Session(SplitCraft);
        Assert.True(s.HasControlAuthority);
        s.SetControls(s.CurrentControls with { StageRequested = true });
        Run(s, 1);
        Assert.Equal(2, s.VesselCount);
    }

    [Fact]
    public void Control_loss_is_announced_once_not_every_step()
    {
        var s = Session(BaseCraft);
        Run(s, 2);
        Assert.Null(s.LastControlMessage);
        SetPool(s, 0.0);
        Run(s, 10);
        Assert.Equal(1, s.LastControlMessage!.Value.Serial);
        Assert.Equal(DemoFreePlaySession.NoPowerNoControlMessage, s.LastControlMessage.Value.Message);
    }

    [Fact]
    public void Crewed_at_zero_charge_keeps_control()
    {
        var s = Session(BaseCraft);
        s.World.SetCrew(P, new Dictionary<string, IReadOnlyList<string>> { [RootId(s)] = new[] { "Pilot" } });
        SetPool(s, 0.0);
        s.SetControls(s.CurrentControls with { Throttle = 0.7, PitchRate = 0.5 });
        Run(s, 3);

        Assert.True(s.HasControlAuthority);
        Assert.Null(s.ControlLostReason);
        Assert.Equal(0.5, s.CurrentControls.PitchRate, 9);
        Assert.Equal(0.7, s.CurrentControls.Throttle, 9);
    }

    [Fact]
    public void A_craft_with_no_charge_storage_is_not_judged()
    {
        // The plan 076 rule for out-of-power: no storage, no "out of charge" (fixtures and craft without an EC system).
        var s = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: 0, bodiesConfigText: TestCraftHelper.TestBodiesText, spawnOnPad: true,
            elevationSampler: null,
            externalCraftPath: WriteCraft(Craft(
                "part = demo.probe_1\npos = 0,0,0\nrot = 0,0,0,1\nlink = demo.wheel_3",
                "part = demo.wheel_3\npos = 0,-1,0\nrot = 0,0,0,1\nlink = demo.probe_1")),
            externalPartCatalogue: PartCatalogue.FromText(PartsText),
            externalResourceDensities: CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(ResourcesText)),
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        s.SetControls(s.CurrentControls with { PitchRate = 0.5 });
        Run(s, 3);
        Assert.True(s.HasControlAuthority);
        Assert.Equal(0.5, s.CurrentControls.PitchRate, 9);
    }

    private static string WriteCraft(string text)
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-121-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "ec121.craft");
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    public void Recharging_restores_control()
    {
        var s = Session(RtgCraft);
        SetPool(s, 0.0);
        s.SetControls(s.CurrentControls with { PitchRate = 0.5 });
        // The generator refills the pool during the first step, so control comes back on the next one.
        Run(s, 1);
        Assert.True(Pool(s) > 0.0);
        // The input layer sets the controls every frame; the lost step zeroed the ones it was given.
        s.SetControls(s.CurrentControls with { PitchRate = 0.5 });
        Run(s, 1);

        Assert.True(s.HasControlAuthority);
        Assert.Null(s.ControlLostReason);
        Assert.Equal(0.5, s.CurrentControls.PitchRate, 9);
    }

    [Fact]
    public void An_unpowered_probe_does_not_turn_and_a_powered_one_does()
    {
        // Orbital fixture: the claim is about rotation, which a craft standing on the pad does not show.
        var powered = Session(BaseCraft, orbit: true);
        var start = powered.EffectiveAttitude;
        powered.SetControls(powered.CurrentControls with { PitchRate = 1.0 });
        Run(powered, 100, 0.05);
        var turned = AngleBetween(start, powered.EffectiveAttitude);

        var dark = Session(BaseCraft, orbit: true);
        SetPool(dark, 0.0);
        var darkStart = dark.EffectiveAttitude;
        dark.SetControls(dark.CurrentControls with { PitchRate = 1.0 });
        Run(dark, 100, 0.05);
        var darkTurned = AngleBetween(darkStart, dark.EffectiveAttitude);

        Assert.True(turned > 0.05, $"powered probe turned only {turned:E3} rad");
        Assert.True(darkTurned < 1e-6, $"unpowered probe turned {darkTurned:E3} rad");
    }

    [Fact]
    public void Assist_is_suspended_while_control_is_lost_and_comes_back_with_the_power()
    {
        var s = Session(BaseCraft, orbit: true);
        Assert.True(s.StabilityAssistEnabled);
        Run(s, 5, 0.05);
        Assert.NotNull(s.HoldAttitude);

        SetPool(s, 0.0);
        Run(s, 2, 0.05);
        Assert.Null(s.HoldAttitude);
        // The player's choice is kept; only its effect is suspended.
        Assert.True(s.StabilityAssistEnabled);

        SetPool(s, 0.5);
        Run(s, 2, 0.05);
        Assert.NotNull(s.HoldAttitude);
    }

    // ── Lights ────────────────────────────────────────────────────────────────────────

    private const string Lamp = "demo.lamp_4";

    [Fact]
    public void Lights_start_off_and_a_light_that_is_on_draws_its_rate_and_off_draws_nothing()
    {
        var s = Session(BaseCraft);
        Assert.False(s.IsLightOn(P, Lamp));
        Run(s, 5);
        Assert.Equal(0.0, s.LastEcDrawRate, 9);

        Run(s, 2);
        Assert.Null(s.ExecuteAction(P, Lamp, DemoFreePlaySession.ActionToggleLight));
        Assert.True(s.IsLightOn(P, Lamp));
        var before = Pool(s);
        Run(s, 50, 0.02); // one second
        Assert.Equal(LampRate, s.LastEcDrawRate, 6);
        Assert.Equal(before - LampRate, Pool(s), 4);

        Assert.Null(s.ExecuteAction(P, Lamp, DemoFreePlaySession.ActionToggleLight));
        Assert.False(s.IsLightOn(P, Lamp));
        Run(s, 5);
        Assert.Equal(0.0, s.LastEcDrawRate, 9);
    }

    [Fact]
    public void The_part_action_reads_lights_on_then_lights_off()
    {
        var s = Session(BaseCraft);
        var on = s.GetAvailableActions(P, Lamp).Single(a => a.ActionId == DemoFreePlaySession.ActionToggleLight);
        Assert.Equal("Lights on", on.Label);
        Assert.True(on.Enabled);
        Assert.Null(s.ExecuteAction(P, Lamp, DemoFreePlaySession.ActionToggleLight));
        var off = s.GetAvailableActions(P, Lamp).Single(a => a.ActionId == DemoFreePlaySession.ActionToggleLight);
        Assert.Equal("Lights off", off.Label);

        // Only light parts offer it.
        Assert.DoesNotContain(s.GetAvailableActions(P, "demo.tank_2"), a => a.ActionId == DemoFreePlaySession.ActionToggleLight);
        Assert.NotNull(s.ExecuteAction(P, "demo.tank_2", DemoFreePlaySession.ActionToggleLight));
    }

    [Fact]
    public void An_empty_pool_turns_lights_off_and_refuses_to_turn_them_on()
    {
        var s = Session(BaseCraft);
        Assert.Null(s.SetLight(P, Lamp, true));
        Run(s, 2);
        Assert.True(s.IsLightOn(P, Lamp));

        SetPool(s, 0.0);
        Run(s, 2);
        Assert.False(s.IsLightOn(P, Lamp));
        Assert.Null(s.World.Vessels[P].LightStates);

        Assert.Equal("no power", s.SetLight(P, Lamp, true));
        var action = s.GetAvailableActions(P, Lamp).Single(a => a.ActionId == DemoFreePlaySession.ActionToggleLight);
        Assert.False(action.Enabled);
        Assert.Equal("no power", action.DisabledReason);

        // With charge back, it can be switched on again.
        SetPool(s, 0.5);
        Assert.Null(s.SetLight(P, Lamp, true));
    }

    [Fact]
    public void A_light_that_drains_the_pool_dry_goes_out()
    {
        var s = Session(BaseCraft);
        SetPool(s, 0.001); // 0.1 EC: two thirds of a second of one lamp
        Assert.Null(s.SetLight(P, Lamp, true));
        Run(s, 100, 0.02);
        Assert.False(s.IsLightOn(P, Lamp));
        Assert.True(Pool(s) < 1e-6);
    }

    [Fact]
    public void Light_state_survives_a_flight_save_and_a_split_keeps_each_piece_its_own()
    {
        var s = Session(SplitCraft);
        Assert.Null(s.SetLight(P, "demo.lamp_3", true));
        Assert.Null(s.SetLight(P, "demo.lamp_7", true));

        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        var v = loaded.Vessels[0];
        Assert.True(v.LightStates!["demo.lamp_3"]);
        Assert.True(v.LightStates["demo.lamp_7"]);

        // Both lamps on draw their rate; the draw counts only lights that are on.
        Run(s, 2);
        Assert.Equal(2 * LampRate, s.LastEcDrawRate, 6);

        Assert.Null(s.ExecuteAction(P, "demo.decoupler_5", DemoFreePlaySession.ActionDecoupleHere));
        Assert.Equal(2, s.VesselCount);
        var primary = s.World.Vessels[P];
        var debris = s.World.Vessels[1];
        Assert.True(primary.LightStates!["demo.lamp_3"]);
        Assert.False(primary.LightStates.ContainsKey("demo.lamp_7"));
        Assert.True(debris.LightStates!["demo.lamp_7"]);
        Assert.False(debris.LightStates.ContainsKey("demo.lamp_3"));

        // The lower lamp went with the lower piece: the primary draws one lamp's worth.
        Run(s, 2);
        Assert.Equal(LampRate, s.LastEcDrawRate, 6);

        // Clear: null round-trips as absent.
        s.World.SetLightStates(P, null);
        Assert.Null(SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies).Vessels[0].LightStates);
    }

    // ── Tracking angle ────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(1.0, 1.0)]
    [InlineData(System.Math.PI, System.Math.PI)]
    [InlineData(-System.Math.PI, System.Math.PI)]
    [InlineData(2 * System.Math.PI, 0.0)]
    [InlineData(3.5 * System.Math.PI, -0.5 * System.Math.PI)]
    [InlineData(1000.0, 1000.0 - 318 * System.Math.PI)]
    public void WrapAngle_maps_to_minus_pi_exclusive_to_pi_inclusive(double input, double expected)
    {
        var w = PanelTrackingState.WrapAngle(input);
        Assert.True(w > -System.Math.PI && w <= System.Math.PI, $"{input} wrapped to {w}");
        Assert.True(System.Math.Abs(w - expected) < 1e-9 || System.Math.Abs(System.Math.Abs(w - expected) - 2 * System.Math.PI) < 1e-9,
            $"{input} wrapped to {w}, expected {expected}");
    }

    [Fact]
    public void WrapAngle_of_a_non_finite_value_is_zero()
    {
        Assert.Equal(0.0, PanelTrackingState.WrapAngle(double.NaN), 12);
        Assert.Equal(0.0, PanelTrackingState.WrapAngle(double.PositiveInfinity), 12);
    }

    [Fact]
    public void Stepping_across_the_seam_wraps_the_angle_instead_of_growing_it()
    {
        var state = new PanelTrackingState();
        state.Set("p", new PanelTrackingEntry(3.1, Vec3.UnitY));
        // The sun sits at -3.1 rad about the pivot: the short way round from 3.1 crosses the seam at pi.
        var sun = Quat.FromAxisAngle(Vec3.UnitY, -3.1).Rotate(Vec3.UnitX);
        var next = state.StepTowardSun("p", Vec3.UnitY, Vec3.UnitX, sun, 5.0);

        Assert.True(next > -System.Math.PI && next <= System.Math.PI);
        Assert.True(System.Math.Abs(next - (-3.1)) < 1e-6, $"stepped to {next}");
        Assert.True(System.Math.Abs(state.Get("p")!.Value.CurrentAngleRadians - next) < 1e-12);
    }

    [Fact]
    public void A_long_tracking_run_never_leaves_the_wrapped_range()
    {
        var state = new PanelTrackingState();
        state.Set("p", new PanelTrackingEntry(0.0, Vec3.UnitY));
        var worst = 0.0;
        for (var i = 0; i < 4000; i++)
        {
            // The sun circles the pivot faster than the panel can follow, so the angle keeps chasing it.
            var sun = Quat.FromAxisAngle(Vec3.UnitY, i * 0.05).Rotate(Vec3.UnitX);
            var a = state.StepTowardSun("p", Vec3.UnitY, Vec3.UnitX, sun, 1.0);
            worst = System.Math.Max(worst, System.Math.Abs(a));
            Assert.True(a > -System.Math.PI && a <= System.Math.PI, $"step {i}: {a}");
        }
        Assert.True(worst > 1.0, "the panel never moved");
    }

    [Fact]
    public void Panel_angles_survive_a_flight_save_round_trip_exactly()
    {
        var s = Session(SplitCraft);
        s.World.SetPanelAngles(P, new Dictionary<string, double> { ["demo.panel_4"] = -2.5, ["demo.panel_8"] = 1.0e-5 });

        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        var angles = loaded.Vessels[0].PanelAngles!;
        Assert.Equal(-2.5, angles["demo.panel_4"], 12);
        Assert.Equal(1.0e-5, angles["demo.panel_8"], 15);

        s.World.SetPanelAngles(P, null);
        Assert.Null(SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies).Vessels[0].PanelAngles);
    }

    [Fact]
    public void A_split_keeps_each_panels_angle_with_its_piece()
    {
        var s = Session(SplitCraft);
        s.World.SetPanelAngles(P, new Dictionary<string, double> { ["demo.panel_4"] = -2.5, ["demo.panel_8"] = 1.5 });
        Assert.Null(s.ExecuteAction(P, "demo.decoupler_5", DemoFreePlaySession.ActionDecoupleHere));

        Assert.Equal(-2.5, s.World.Vessels[P].PanelAngles!["demo.panel_4"], 12);
        Assert.False(s.World.Vessels[P].PanelAngles!.ContainsKey("demo.panel_8"));
        Assert.Equal(1.5, s.World.Vessels[1].PanelAngles!["demo.panel_8"], 12);
    }

    [Fact]
    public void The_session_writes_its_live_angles_to_the_save_and_reads_them_back_on_load()
    {
        var s = Session(SplitCraft);
        Assert.NotNull(s.EcPanelTracking);
        // Both panels deploy and track, so the session holds an entry for each.
        Assert.NotNull(s.EcPanelTracking!.Get("demo.panel_4"));
        Assert.True(s.EcPanelTracking.SetAngle("demo.panel_4", 7.0)); // wrapped on the way in
        var live = s.EcPanelTracking.Get("demo.panel_4")!.Value.CurrentAngleRadians;
        Assert.True(live > -System.Math.PI && live <= System.Math.PI);

        s.PrepareWorldForSave();
        var text = s.World.ToFlightSaveText();
        Assert.Contains("PERIAPSIS_PANEL_ANGLES", text);

        // A fresh session stands in for the one a load creates; the loaded record replaces its vessels.
        var fresh = Session(SplitCraft);
        var loaded = SimWorld.FromFlightSave(text, fresh.World.Bodies);
        while (fresh.World.Vessels.Count > 0)
            fresh.World.RemoveVessel(fresh.World.Vessels.Count - 1);
        foreach (var v in loaded.Vessels)
            fresh.World.AddVessel(v);
        fresh.ApplyLoadedVesselState();

        Assert.Equal(live, fresh.EcPanelTracking!.Get("demo.panel_4")!.Value.CurrentAngleRadians, 12);
    }
}
