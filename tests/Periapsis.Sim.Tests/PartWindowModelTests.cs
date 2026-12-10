// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>
/// The part action window's rows (plan 268). The text cases are hand values; the window cases need the reference install (Kerbal X)
/// and return early without one. The expected rows come from the Unity head's window as it was before the model moved to sim: the
/// section order, an engine's thrust limit as the slider instead of a button, the action labels the session gives.
/// </summary>
public class PartWindowModelTests
{
    [Fact]
    public void Texts_by_hand_for_resources_sun_converter_drill_and_power_line_rates()
    {
        Assert.Equal("LiquidFuel: 180.0 / 360.0  (50%)", PartWindowModel.ResourceText("LiquidFuel", 180, 360));
        Assert.Equal("Oxidizer: 0.0 / 0.0  (0%)", PartWindowModel.ResourceText("Oxidizer", 0, 0));
        Assert.Equal("50%", PartWindowModel.PercentText(0.5));
        Assert.Equal("100%", PartWindowModel.PercentText(1.0));
        Assert.Equal("0%", PartWindowModel.PercentText(0.004));
        Assert.Equal("Temp: 300 K / 2000 K", PartWindowModel.TempText(300.2, 2000));
        Assert.Equal("Engine: 0 / 215 kN", PartWindowModel.EngineText(new PartEngineInfo(215000, 0, false, false)));
        Assert.Equal("Engine: 100 / 215 kN [active]", PartWindowModel.EngineText(new PartEngineInfo(215000, 100000, true, false)));
        Assert.Equal("Engine: 0 / 215 kN [flamed out]", PartWindowModel.EngineText(new PartEngineInfo(215000, 0, false, true)));
        Assert.Equal("Engine: 10 / 20 kN [active], 1.50 EC/s", PartWindowModel.EngineText(new PartEngineInfo(20000, 10000, true, false, 1.5)));

        Assert.Equal("Sun: 0% (retracted)", PartWindowModel.SunText(new SolarPanelExposure(0, true, null, false)));
        Assert.Equal("Sun: eclipsed by the home body", PartWindowModel.SunText(new SolarPanelExposure(0, false, 5, false)));
        Assert.Equal("Sun: 0% (facing away)", PartWindowModel.SunText(new SolarPanelExposure(0, false, null, true)));
        Assert.Equal("Sun: 85%, 1.20 EC/s", PartWindowModel.SunText(new SolarPanelExposure(0.85, false, null, false, 1.2)));
        Assert.Equal("Converter: off", PartWindowModel.ConverterText(new ConverterStatus(false, 0, 0, 0)));
        Assert.Equal("Converter: on, output 100%, 1.20 EC/s", PartWindowModel.ConverterText(new ConverterStatus(true, 1.0, 1.2, 1.2)));
        Assert.Equal("on, stowed, ore 0.0000/s, 0.00 EC/s, abundance 12.5%",
            PartWindowModel.DrillText(new DrillStatus(true, false, true, 0.125, 0, 0, 0)));
        Assert.Equal("Hibernation: asleep, 0.01 EC/s, in warp: on",
            PartWindowModel.HibernationText(new HibernationStatus(true, true, true, 1.0, 0.005)));

        Assert.Equal("Alternator: makes 8.33 EC/s", PartWindowModel.PowerLineText(new PartPowerLine("Alternator", 8.3333333, false, "")));
        Assert.Equal("Command: draws 0.05 EC/s (hibernating)", PartWindowModel.PowerLineText(new PartPowerLine("Command", 0.0499, true, "hibernating")));
        Assert.Equal("Engine: 10 / 20 kN [active], 8.33 EC/s", PartWindowModel.EngineText(new PartEngineInfo(20000, 10000, true, false, 8.3333333)));
    }

    [Fact]
    public void Deploy_label_by_hand_and_button_texts_name_the_reason_when_disabled()
    {
        Assert.Equal("Deploy panel", PartWindowModel.DeployLabel(new DeployState(DeployPhase.Retracted, 0), "Deploy panel"));
        Assert.Equal("Retract panel (extending 40%)", PartWindowModel.DeployLabel(new DeployState(DeployPhase.Extending, 0.4), "Retract panel"));
        Assert.Equal("Deploy panel (retracting 25%)", PartWindowModel.DeployLabel(new DeployState(DeployPhase.Retracting, 0.25), "Deploy panel"));
        // No action left: the state is shown instead.
        Assert.Equal("Extended", PartWindowModel.DeployLabel(new DeployState(DeployPhase.Extended, 1.0), null));
        Assert.Equal("extending 60%", PartWindowModel.DeployLabel(new DeployState(DeployPhase.Extending, 0.6), null));
        Assert.Equal("Unknown", PartWindowModel.DeployLabel(null, null));

        // Plan 539: a refused action keeps its label; the reason is the tooltip.
        Assert.Equal("Cut parachute", new PartWindowActionRow("ParachuteCut", "Cut parachute", false, "not deployed").Text);
        Assert.Equal("Activate engine", new PartWindowActionRow("ActivatePart", "Activate engine", true, null).Text);
        Assert.Equal("Retract leg (carrying load)", new PartWindowDeployRow(true, "Retract leg", false, "carrying load", "RetractLeg").Text);
        Assert.Equal("Deploy leg", new PartWindowDeployRow(false, "Deploy leg", true, null, "DeployLeg").Text);
    }

    [Fact]
    public void Snapshot_only_model_orders_tanks_temp_engine_parachute_and_crew()
    {
        var info = new PartInfoSnapshot(
            0, "p1", "Test Part", "testPart",
            new[] { new PartTankInfo("LiquidFuel", 90, 180) },
            300.0, 2000.0,
            new[] { "Jebediah" },
            new PartEngineInfo(200000, 0, false, false),
            ParachutePhase.Stowed,
            false, false, false, false);
        var model = PartWindowModel.Build(null, info);

        Assert.Equal("Test Part", model.Title);
        Assert.Single(model.Resources);
        Assert.Equal("LiquidFuel: 90.0 / 180.0  (50%)", model.Resources[0].Text);
        Assert.Equal(new[] { "Temp", "Engine", "Parachute" }, model.Info.Select(i => i.Key));
        Assert.Equal(new[] { "Temp: 300 K / 2000 K", "Engine: 0 / 200 kN", "Parachute: Stowed" }, model.Info.Select(i => i.Text));
        Assert.Equal(new[] { "Jebediah" }, model.Crew);
        Assert.Empty(model.Actions);
        Assert.Null(model.Thrust);
        Assert.Null(model.Deploy);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Structure_key_changes_with_rows_not_values()
    {
        static PartWindowModel Make(double amount, bool enabled)
        {
            var m = new PartWindowModel();
            m.Resources.Add(new PartWindowResourceRow("LiquidFuel", amount, 100));
            m.Actions.Add(new PartWindowActionRow("ActivatePart", "Activate engine", enabled, enabled ? null : "already active"));
            return m;
        }
        Assert.Equal(Make(10, true).StructureKey(), Make(90, true).StructureKey());
        Assert.NotEqual(Make(10, true).StructureKey(), Make(10, false).StructureKey());
    }

    private static (DemoFreePlaySession Session, PartInfoSnapshot Info)? Find(System.Func<PartInfoSnapshot, bool> predicate)
    {
        var corpus = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (corpus == null) return null;
        var craft = Path.Combine(corpus, "Ships", "VAB", "Kerbal X.craft");
        if (!File.Exists(craft)) return null;
        var boot = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = corpus, Data = Periapsis.Sim.Tests.SharedElevation.Data(corpus), ElevationCatalog = Periapsis.Sim.Tests.SharedElevation.Get(corpus), CraftPath = craft, BodyId = FlightSessionBootstrap.HomeBodyId, SpawnOnPad = true,
        });
        var session = boot.Session;
        foreach (var part in session.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!)
        {
            if (session.GetPartInfo(DemoFreePlaySession.PrimaryVesselIndex, part.PartInstanceId) is { } info && predicate(info))
                return (session, info);
        }
        Assert.Fail("no part of Kerbal X matches the window case");
        return null;
    }

    [Trait("Tier", "Install")]
    [Fact]
    public void Engine_window_has_the_thrust_slider_and_one_activate_button()
    {
        var found = Find(i => i.Engine.HasValue && i.Engine.Value.MaxThrustNewtons > 0 && !i.IsDecoupler);
        if (found is not { } f) return;
        var model = PartWindowModel.Build(f.Session, f.Info);

        Assert.Equal(f.Info.DisplayName, model.Title);
        // The thrust limit is the slider, never a button; at launch it is full.
        Assert.NotNull(model.Thrust);
        Assert.Equal(1.0, model.Thrust!.Value.Limit, 1e-9);
        Assert.Equal("100%", model.Thrust.Value.Text);
        Assert.DoesNotContain(model.Actions, a => a.Id == DemoFreePlaySession.ActionThrustLimit);
        // The first button is Activate engine, enabled on the controlled vessel.
        Assert.Equal(DemoFreePlaySession.ActionActivatePart, model.Actions[0].Id);
        Assert.Equal("Activate engine", model.Actions[0].Label);
        Assert.True(model.Actions[0].Enabled);
        // The engine line is one of the info lines, after the temperature line when there is one.
        var keys = model.Info.Select(i => i.Key).ToList();
        Assert.Contains("Engine", keys);
        if (keys.Contains("Temp"))
            Assert.True(keys.IndexOf("Temp") < keys.IndexOf("Engine"));
        Assert.Null(model.Deploy);
    }

    [Fact]
    public void Parachute_window_lists_arm_deploy_cut_in_order()
    {
        var found = Find(i => i.PartName == "parachuteLarge");
        if (found is not { } f) return;
        var model = PartWindowModel.Build(f.Session, f.Info);

        Assert.Equal(
            new[] { DemoFreePlaySession.ActionActivatePart, DemoFreePlaySession.ActionParachuteDeploy, DemoFreePlaySession.ActionParachuteCut, DemoFreePlaySession.ActionChuteMode },
            model.Actions.Select(a => a.Id));
        // Plan 693: the last row is the Deploy mode button, named for the current mode (When Safe by default).
        Assert.Equal(new[] { "Arm parachute", "Deploy parachute", "Cut parachute", "Deploy mode: When Safe" }, model.Actions.Select(a => a.Label));
        // Stowed on the pad: arm, deploy and the mode are available, cut says why it is not.
        Assert.Equal(new[] { true, true, false, true }, model.Actions.Select(a => a.Enabled));
        Assert.Equal("not deployed", model.Actions[2].DisabledReason);
        // A stowed chute has no phase entry in the session yet, so the window has no Parachute line until it is armed.
        Assert.DoesNotContain(model.Info, i => i.Key == "Parachute");
        Assert.Null(model.Thrust);
    }

    [Trait("Tier", "Install")]
    [Fact]
    public void Decoupler_window_lists_stage_and_decouple()
    {
        // Plan 493: a heat shield names its own button ("Jettison Heat Shield"), so it is not the plain decoupler this test is about.
        var found = Find(i => i.IsDecoupler && !i.Engine.HasValue && !i.PartName.Contains("HeatShield", System.StringComparison.OrdinalIgnoreCase));
        if (found is not { } f) return;
        var model = PartWindowModel.Build(f.Session, f.Info);

        // Plan 634: a decoupler with a crossfeed toggle also lists "Crossfeed: On/Off".
        var actions = model.Actions.Where(a => a.Id != DemoFreePlaySession.ActionToggleCrossfeed).ToList();
        Assert.Equal(
            new[] { DemoFreePlaySession.ActionActivatePart, DemoFreePlaySession.ActionDecoupleHere },
            actions.Select(a => a.Id));
        Assert.Equal(new[] { "Stage decoupler", "Decouple here" }, actions.Select(a => a.Label));
        Assert.All(model.Actions, a => Assert.True(a.Enabled));
        Assert.Null(model.Thrust);
        Assert.Null(model.Deploy);
    }
}
