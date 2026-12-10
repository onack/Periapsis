// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Sim.Career;
using Periapsis.Sim.CommNet;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 661: the plasma blackout. The rule (threshold and hysteresis), the option's presets, and in a session: a probe loses control in the plasma, a crewed craft keeps it, a transmission is refused, a message says why, and the option off changes nothing.</summary>
public class PlasmaBlackout661Tests
{
    private readonly ITestOutputHelper _out;

    public PlasmaBlackout661Tests(ITestOutputHelper output) => _out = output;

    // ---- the rule --------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_blackout_starts_at_the_on_level_ends_below_the_off_level_and_holds_between()
    {
        Assert.False(PlasmaBlackoutRules.Next(true, false, PlasmaBlackoutRules.OnLevel - 0.01));
        Assert.True(PlasmaBlackoutRules.Next(true, false, PlasmaBlackoutRules.OnLevel));
        Assert.True(PlasmaBlackoutRules.Next(true, true, (PlasmaBlackoutRules.OnLevel + PlasmaBlackoutRules.OffLevel) / 2));
        Assert.False(PlasmaBlackoutRules.Next(true, false, (PlasmaBlackoutRules.OnLevel + PlasmaBlackoutRules.OffLevel) / 2));
        Assert.False(PlasmaBlackoutRules.Next(true, true, PlasmaBlackoutRules.OffLevel - 0.01));
        Assert.True(PlasmaBlackoutRules.OffLevel < PlasmaBlackoutRules.OnLevel);

        // With the option off there is never a blackout.
        Assert.False(PlasmaBlackoutRules.Next(false, true, 1.0));
        Assert.False(PlasmaBlackoutRules.Next(false, false, 1.0));
    }

    [Fact]
    public void A_low_orbit_reentry_reaches_the_blackout_level_in_the_bright_part_and_a_climb_never_does()
    {
        // Plan 657's reference states: a 2.5 km/s capsule at 42 km, and a 1 km/s climb at 50 km.
        double Level(double density, double speed, double mach) => AeroFxRules.Levels(null, density, speed, mach).Plasma;
        var reentry = Level(0.0075, 2500, 8.0);
        var climb = Level(0.0014, 1000, 3.0);
        _out.WriteLine("re-entry " + reentry + ", climb " + climb);
        Assert.True(reentry >= PlasmaBlackoutRules.OnLevel);
        Assert.True(climb < PlasmaBlackoutRules.OffLevel);
    }

    // ---- the presets -----------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Easy", false)]
    [InlineData("Moderate", false)]
    [InlineData("Hard", true)]
    public void The_option_is_on_from_Hard_upward(string preset, bool expected) => Assert.Equal(expected, DifficultyPresets.Create(preset).CommNet.PlasmaBlackout);

    [Fact]
    public void The_difficulty_page_shows_the_option_and_it_takes_effect()
    {
        var row = DifficultyOptions.Find("commNetPlasmaBlackout")!;
        Assert.Equal(DifficultyEffect.Active, row.Effect);
        Assert.Contains(DifficultyOptions.For("Career"), o => o.Id == "commNetPlasmaBlackout");
    }

    [Fact]
    public void The_option_round_trips_in_the_stored_difficulty()
    {
        var d = DifficultyPresets.Create("Hard");
        var back = Newtonsoft.Json.JsonConvert.DeserializeObject<GameDifficulty>(Newtonsoft.Json.JsonConvert.SerializeObject(d))!;
        Assert.True(back.CommNet.PlasmaBlackout);
    }

    // ---- the session -----------------------------------------------------------------------------------------------------------------

    private static DemoFreePlaySession? Pad(string craft)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        return FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", craft),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true,
        }).Session;
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private static GameDifficulty Hard(bool blackout = true)
    {
        var d = DifficultyPresets.ForMode("Career");
        d.CommNet.Enabled = true;
        d.CommNet.PlasmaBlackout = blackout;
        return d;
    }

    private static void Dsn(DemoFreePlaySession s)
    {
        var table = FacilityLimitsTable.Parse("TrackingStation 1 dsnPower 1000000\nTrackingStation 2 dsnPower 1000000\nTrackingStation 3 dsnPower 1000000\n", "[OBS] test fixture", out var problems);
        Assert.Empty(problems);
        s.Facilities = new FacilityLevels("Career", CareerState.ForNewGame("Career", DifficultyPresets.ForMode("Career")), 3, FacilityPrices.None, null, null, table);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_probe_loses_control_in_the_plasma_and_gets_it_back_and_a_message_says_why()
    {
        var s = Pad("Viewmatic Survey Satellite.craft");
        if (s == null)
            return;
        s.Difficulty = Hard();
        Dsn(s);
        var plasma = 0.0;
        s.PlasmaLevelOverride = () => plasma;
        Run(s, 3);
        Assert.False(s.PlasmaBlackoutActive);
        Assert.Equal(ControlState.Full, s.PrimaryControlState);

        plasma = 0.8;
        Run(s, 4);
        Assert.True(s.PlasmaBlackoutActive);
        Assert.False(s.IsConnectedHome(0));
        Assert.NotEqual(ControlState.Full, s.PrimaryControlState); // a probe with no crew: partial control (none when the game requires a signal)
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title.StartsWith("Radio blackout", StringComparison.Ordinal));
        var hud = s.CommNetHud();
        Assert.False(hud.Connected);
        Assert.Contains("plasma", hud.Summary);

        // Between the two levels the blackout holds.
        plasma = (PlasmaBlackoutRules.OnLevel + PlasmaBlackoutRules.OffLevel) / 2;
        Run(s, 4);
        Assert.True(s.PlasmaBlackoutActive);

        plasma = 0.0;
        Run(s, 5);
        Assert.False(s.PlasmaBlackoutActive);
        Assert.True(s.IsConnectedHome(0));
        Assert.Equal(ControlState.Full, s.PrimaryControlState);
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title.StartsWith("Blackout over", StringComparison.Ordinal));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_with_the_signal_required_a_probe_in_the_plasma_has_no_control()
    {
        var s = Pad("Viewmatic Survey Satellite.craft");
        if (s == null)
            return;
        var d = Hard();
        d.CommNet.RequireSignalForControl = true;
        s.Difficulty = d;
        Dsn(s);
        s.PlasmaLevelOverride = () => 0.9;
        Run(s, 5);
        Assert.Equal(ControlState.None, s.PrimaryControlState);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_crewed_craft_keeps_control_in_the_plasma()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        s.Difficulty = Hard();
        Dsn(s);
        s.PlasmaLevelOverride = () => 0.9;
        Run(s, 5);
        Assert.True(s.PlasmaBlackoutActive);
        Assert.False(s.IsConnectedHome(0));
        Assert.True(s.IsCrewedForControl(0));
        Assert.Equal(ControlState.Full, s.PrimaryControlState);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_transmission_is_refused_in_the_plasma_and_allowed_after()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        Run(s, 1);
        s.World.SetCrew(0, null);
        var goo = s.World.Vessels[0].AssemblyParts!.First(p => p.PartName == "GooExperiment").PartInstanceId;
        Assert.Null(s.RunExperiment(0, goo, 0));
        var data = s.ScienceStateOf(0, goo).Module(0).Data!;
        s.Difficulty = Hard();
        Dsn(s);
        var plasma = 0.9;
        s.PlasmaLevelOverride = () => plasma;
        Run(s, 4);
        Assert.Equal(PlasmaBlackoutRules.Reason, s.TransmitRefusal(0, data));
        Assert.Equal(PlasmaBlackoutRules.Reason, s.StartTransmission(0, goo, 0, data));
        plasma = 0.0;
        Run(s, 5);
        Assert.Null(s.TransmitRefusal(0, data));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_with_the_option_off_the_plasma_changes_nothing()
    {
        var s = Pad("Viewmatic Survey Satellite.craft");
        if (s == null)
            return;
        s.Difficulty = Hard(blackout: false);
        Dsn(s);
        s.PlasmaLevelOverride = () => 1.0;
        Run(s, 5);
        Assert.False(s.PlasmaBlackoutActive);
        Assert.True(s.IsConnectedHome(0));
        Assert.Equal(ControlState.Full, s.PrimaryControlState);
        Assert.DoesNotContain(s.Messages.NewestFirst(), m => m.Title.StartsWith("Radio blackout", StringComparison.Ordinal));
    }
}
