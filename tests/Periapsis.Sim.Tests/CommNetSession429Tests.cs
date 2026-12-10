// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Sim.Career;
using Periapsis.Sim.CommNet;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 429 (commnet steps 05 to 08) in a session: a probe on the pad loses control when it loses its connection (partial control, or none when signal is required), a crewed vessel never
/// does, science is sent only over a connection, at a rate that follows the signal, and pauses and resumes with the link; the difficulty block drives the network (switch, range and DSN
/// multipliers, extra stations) and the DSN power follows the limits table as soon as a row is filled. Install-backed (the stock craft on the pad); the DSN figures are fixtures, not game
/// values (the install holds none, <c>docs/38</c> section 4).
/// </summary>
[Trait("Tier", "Install")]
public class CommNetSession429Tests
{
    private readonly ITestOutputHelper _out;

    public CommNetSession429Tests(ITestOutputHelper output) => _out = output;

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

    /// <summary>A fixture table with one figure for each tracking station level (not game values).</summary>
    private static FacilityLimitsTable Figures(double l1 = 1_000_000, double l2 = 2_000_000, double l3 = 4_000_000)
    {
        var text = FormattableString.Invariant($"TrackingStation 1 dsnPower {l1}\nTrackingStation 2 dsnPower {l2}\nTrackingStation 3 dsnPower {l3}\n");
        var table = FacilityLimitsTable.Parse(text, "[OBS] test fixture", out var problems);
        Assert.Empty(problems);
        return table;
    }

    /// <summary>Career facilities with the fixture figures, or with a deep space network of zero power (no station links with anything: the old "none recorded" state).</summary>
    private static void Dsn(DemoFreePlaySession s, bool recorded, FacilityLimitsTable? table = null)
    {
        var state = CareerState.ForNewGame("Career", DifficultyPresets.ForMode("Career"));
        s.Facilities = new FacilityLevels("Career", state, 3, FacilityPrices.None, null, null, recorded ? table ?? Figures() : Figures(0, 0, 0));
    }

    private static GameDifficulty On(bool require = false, Action<CommNetOptions>? tune = null)
    {
        var d = DifficultyPresets.ForMode("Career");
        d.CommNet.Enabled = true;
        d.CommNet.RequireSignalForControl = require;
        tune?.Invoke(d.CommNet);
        return d;
    }

    private static void Steer(DemoFreePlaySession s, double throttle, double pitch = 0, double translate = 0, bool stage = false) =>
        s.SetControls(new FlightControls(throttle, s.CurrentControls.Attitude, pitch, 0, 0, StageRequested: stage, TranslateRight: translate));

    // ---- control -----------------------------------------------------------------------------------------------------------------

    [InstallFact]
    public void Install_a_probe_without_a_connection_takes_partial_control_or_none_by_the_option_and_gets_it_back()
    {
        var s = Pad("Viewmatic Survey Satellite.craft");
        if (s == null)
            return;
        s.Difficulty = On();
        Dsn(s, true);
        Run(s, 3);
        Assert.False(s.IsCrewedForControl(0));
        Assert.True(s.IsConnectedHome(0));
        Assert.Equal(ControlState.Full, s.PrimaryControlState);
        Steer(s, 0.6, pitch: 0.3);
        s.Step(0.02);
        Assert.Equal(0.6, s.CurrentControls.Throttle, 6);
        Assert.Equal(0.3, s.CurrentControls.PitchRate, 6);

        // The network goes away: after the hold (two solves) the probe has partial control (plan 444, the wiki): the assist's lock and a throttle of zero or full; no steering, translation or
        // staging. An unchanged throttle holds where it was; any other is snapped to zero or full.
        Dsn(s, false);
        Run(s, 0.5);
        Assert.Equal(ControlState.Full, s.PrimaryControlState); // not yet: the state holds for two solves
        Run(s, 3);
        Assert.Equal(ControlState.Partial, s.PrimaryControlState);
        Steer(s, 0.6, pitch: 0.0);
        s.Step(0.02);
        Assert.Equal(0.6, s.CurrentControls.Throttle, 6);
        Steer(s, 1.0, pitch: 0.5, translate: 1.0, stage: true);
        s.Step(0.02);
        Assert.Equal(1.0, s.CurrentControls.Throttle, 6);
        Assert.Equal(0.0, s.CurrentControls.PitchRate, 6);
        Assert.Equal(0.0, s.CurrentControls.TranslateRight, 6);
        Assert.False(s.CurrentControls.StageRequested);
        Assert.Contains("partial control", s.LastControlMessage!.Value.Message);
        Steer(s, 0.3);
        s.Step(0.02);
        Assert.Equal(0.0, s.CurrentControls.Throttle, 6);

        // Signal required: none at all.
        s.Difficulty = On(require: true);
        Run(s, 3);
        Assert.Equal(ControlState.None, s.PrimaryControlState);
        Steer(s, 1.0, pitch: 0.5);
        s.Step(0.02);
        Assert.Equal(0.0, s.CurrentControls.PitchRate, 6);
        Assert.Contains("cannot be commanded", s.ControlRefusal(ControlAction.Attitude));

        // The connection returns: full control after the hold.
        Dsn(s, true);
        Run(s, 3);
        Assert.Equal(ControlState.Full, s.PrimaryControlState);
        Steer(s, 1.0, pitch: 0.5);
        s.Step(0.02);
        Assert.Equal(1.0, s.CurrentControls.Throttle, 6);
        Assert.Equal(0.5, s.CurrentControls.PitchRate, 6);

        // A burning engine keeps burning when the signal goes (merged from Install_a_burning_engine_keeps_burning_when_the_signal_goes).
        Steer(s, 0.8);
        Run(s, 0.5);
        Dsn(s, false);
        Run(s, 4);
        Assert.Equal(ControlState.None, s.PrimaryControlState);
        Steer(s, 0.0); // the player's cut is ignored
        Run(s, 0.5);
        Assert.Equal(0.8, s.CurrentControls.Throttle, 6);
    }

    [InstallFact]
    public void Install_a_crewed_vessel_is_never_locked_and_is_probe_like_without_its_crew()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return;
        Run(s, 1);
        _out.WriteLine("crew: " + string.Join(", ", (s.World.Vessels[0].Crew ?? new Dictionary<string, IReadOnlyList<string>>()).Select(p => p.Key + "=" + string.Join("+", p.Value))));
        s.Difficulty = On(require: true);
        Dsn(s, false); // no DSN power is recorded: nothing can connect
        Run(s, 4);
        Assert.False(s.IsConnectedHome(0));
        Assert.True(s.IsCrewedForControl(0));
        Assert.Equal(ControlState.Full, s.PrimaryControlState);
        Steer(s, 0.7, pitch: 0.2);
        s.Step(0.02);
        Assert.Equal(0.7, s.CurrentControls.Throttle, 6);
        // The same pod with nobody in it is a probe: no command part has its minimum crew.
        s.World.SetCrew(0, null);
        Assert.False(s.IsCrewedForControl(0));
        Assert.Equal(ControlState.None, s.PrimaryControlState);
    }

    [InstallFact]
    public void Install_with_the_network_off_nothing_changes()
    {
        var s = Pad("Viewmatic Survey Satellite.craft");
        if (s == null)
            return;
        Assert.False(s.CommNetEnabled);
        Run(s, 6);
        Assert.Equal(ControlState.Full, s.PrimaryControlState);
        Steer(s, 0.9, pitch: 0.4, translate: 0.5, stage: false);
        s.Step(0.02);
        Assert.Equal(0.9, s.CurrentControls.Throttle, 6);
        Assert.Equal(0.5, s.CurrentControls.TranslateRight, 6);
        Assert.DoesNotContain(s.Messages.NewestFirst(), m => m.Title.StartsWith("Signal", StringComparison.Ordinal));
        Assert.False(s.CommNetHud().Enabled);
        Assert.Same(NetworkOverlayModel.Empty, s.NetworkOverlayNow(NetworkOverlayMode.All));
        Assert.Null(s.ScienceLink.Refusal("anything"));

        // The difficulty drives the switch, and a hand-set switch stands until the difficulty is set again (merged from
        // Install_the_network_follows_the_difficulty_and_a_hand_set_switch_stands_until_the_difficulty_is_set_again).
        s.Difficulty = On();
        Assert.True(s.CommNetEnabled);
        s.CommNetEnabled = false;
        Assert.False(s.CommNetEnabled);
        s.Difficulty = On();
        Assert.True(s.CommNetEnabled);
        s.Difficulty = DifficultyPresets.ForMode("Career");
        Assert.False(s.CommNetEnabled);

        // The network does not wake a hibernating probe (merged from Install_the_network_does_not_wake_a_hibernating_probe).
        var hibernating = s.World.Vessels[0].AssemblyParts!.FirstOrDefault(p => p.PartName is not null && s.IsHibernationPart(p.PartName));
        s.Difficulty = On();
        Dsn(s, true);
        Run(s, 3);
        Assert.Null(s.SetHibernation(0, hibernating.PartInstanceId, true));
        Dsn(s, false);
        Run(s, 4);
        Dsn(s, true);
        Run(s, 4);
        Assert.True(s.IsHibernationOn(0, hibernating.PartInstanceId));
    }

    [InstallFact]
    public void Install_loss_and_regain_raise_one_event_and_post_one_message_each_and_a_flicker_raises_none()
    {
        var s = Pad("Viewmatic Survey Satellite.craft");
        if (s == null)
            return;
        s.Difficulty = On();
        Dsn(s, true);
        Run(s, 3);
        var events = new List<ConnectionChange>();
        s.ConnectionChanged += events.Add;
        // A flicker: gone for a second, back for a second, repeatedly: the hold swallows it.
        for (var i = 0; i < 4; i++)
        {
            Dsn(s, false);
            Run(s, 1.0);
            Dsn(s, true);
            Run(s, 1.0);
        }
        Assert.Empty(events);
        Dsn(s, false);
        Run(s, 4);
        var lost = Assert.Single(events);
        Assert.False(lost.Connected);
        Assert.Single(s.Messages.NewestFirst(), m => m.Title.StartsWith("Signal lost", StringComparison.Ordinal));
        Dsn(s, true);
        Run(s, 4);
        Assert.Equal(2, events.Count);
        Assert.True(events[1].Connected);
        Assert.Single(s.Messages.NewestFirst(), m => m.Title.StartsWith("Signal regained", StringComparison.Ordinal));
        Assert.All(s.Messages.NewestFirst().Where(m => m.Title.StartsWith("Signal", StringComparison.Ordinal)), m => Assert.Equal(MessageCategory.Vessel, m.Category));
    }

    [InstallFact]
    public void Install_action_groups_and_burns_are_refused_without_a_connection_and_the_assist_stays_in_partial_control()
    {
        var s = Pad("Viewmatic Survey Satellite.craft");
        if (s == null)
            return;
        s.Difficulty = On();
        Dsn(s, true);
        s.UpgradeAllFacilities(); // mission control at its top level plans manoeuvres
        Run(s, 3);
        Assert.Null(s.ManeuverFacilityRefusal());
        Dsn(s, false);
        s.UpgradeAllFacilities(); // the zero-power table starts at level 1 again
        Run(s, 4);
        Assert.Equal(ControlState.Partial, s.PrimaryControlState);
        Assert.Contains("partial control", s.TriggerActionGroup(ActionGroupFlags.Light).Message);
        Assert.DoesNotContain("partial control", s.TriggerActionGroup(ActionGroupFlags.SAS).Message ?? "");
        Assert.Contains("partial control", s.ManeuverControlRefusal()); // plan 444: no nodes in partial control
        Assert.NotNull(s.ManeuverFacilityRefusal());
        Assert.Contains("partial control", s.ControlRefusal(ControlAction.Throttle));
        Assert.Null(s.ControlRefusal(ControlAction.ThrottleFullOrCut));
        Assert.Null(s.ExecuteSelectedManoeuvre()); // a burn needs the throttle
        s.Difficulty = On(require: true);
        Run(s, 3);
        Assert.Equal(ControlState.None, s.PrimaryControlState);
        Assert.Contains("cannot be commanded", s.TriggerActionGroup(ActionGroupFlags.SAS).Message);
        Assert.Contains("cannot be commanded", s.ManeuverFacilityRefusal());
    }

    // ---- the options drive the network ---------------------------------------------------------------------------------------------

    [InstallFact]
    public void Install_the_range_and_dsn_multipliers_and_the_extra_stations_option_scale_the_solve_and_the_dsn_power_follows_the_table_by_level()
    {
        var s = Pad("Viewmatic Survey Satellite.craft");
        if (s == null)
            return;
        // The shipped table has the wiki's figures (plan 444 [P]): a game without facility levels reads the top level and connects (merged from
        // Install_the_dsn_power_follows_the_limits_table_by_level_as_soon_as_a_row_is_filled, which runs first on this pad).
        s.Difficulty = On();
        Assert.All(FacilityLimitsTable.Default.Rows.Where(r => r.Key == FacilityLimitKeys.DsnPower), r => Assert.StartsWith("[P] ", r.Source));
        Assert.Equal(2.5e11, s.DsnPowerNow!.Value, 3);
        Run(s, 2);
        Assert.True(s.CommNetConnectionOf(0)!.Connected);
        Assert.DoesNotContain(s.CommNetReadout(0), l => l.Contains("no DSN power is recorded", StringComparison.Ordinal));
        // A filled row replaces it at once, and the level's own figure applies after an upgrade.
        Dsn(s, true, Figures(1_000_000, 2_000_000, 4_000_000));
        Assert.Equal(1_000_000.0, s.DsnPowerNow!.Value, 6);
        s.UpgradeAllFacilities();
        Assert.Equal(4_000_000.0, s.DsnPowerNow!.Value, 6);
        Run(s, 2);
        Assert.Equal(4_000_000.0, s.CommNetNow().Nodes.First(n => n.IsStation).BestMetres, 6);
        Assert.True(s.CommNetConnectionOf(0)!.Connected);

        Dsn(s, true);
        Run(s, 2);
        var baseline = s.CommNetNow();
        var station = baseline.Nodes.First(n => n.IsStation).BestMetres;
        var vessel = baseline.Nodes.Single(n => !n.IsStation).BestMetres;
        Assert.Equal(s.DsnPowerNow!.Value, station, 6);
        Assert.Equal(6, baseline.Nodes.Count(n => n.IsStation));
        var range = baseline.Links.First(l => l.A.StartsWith("station-", StringComparison.Ordinal) || l.B.StartsWith("station-", StringComparison.Ordinal)).RangeMetres;
        Assert.Equal(System.Math.Sqrt(station * vessel), range, 3);

        s.Difficulty = On(tune: o => { o.RangeMultiplier = 4.0; o.DsnMultiplier = 0.25; });
        Run(s, 2);
        var scaled = s.CommNetNow();
        Assert.Equal(station * 0.25, scaled.Nodes.First(n => n.IsStation).BestMetres, 6);
        Assert.Equal(vessel * 4.0, scaled.Nodes.Single(n => !n.IsStation).BestMetres, 6);
        // Four times the antennas and a quarter of the DSN: the vessel-to-station range is unchanged (sqrt(4 x 0.25) = 1).
        Assert.Equal(range, scaled.Links.First(l => l.A.StartsWith("station-", StringComparison.Ordinal) || l.B.StartsWith("station-", StringComparison.Ordinal)).RangeMetres, 3);

        s.Difficulty = On(tune: o => o.ExtraGroundStations = false);
        Run(s, 2);
        var home = s.CommNetNow();
        Assert.Equal(1, home.Nodes.Count(n => n.IsStation));
        Assert.True(home.Nodes.Single(n => n.IsStation).IsHome);
    }

    [InstallFact]
    public void Install_a_pad_craft_has_no_link_through_the_home_planet()
    {
        var s = Pad("Viewmatic Survey Satellite.craft");
        if (s == null)
            return;
        Dsn(s, true);
        s.Difficulty = On();
        Run(s, 3);
        var solution = s.CommNetNow();
        var bodies = s.CommNetOccluders;
        var homeBody = s.World.Bodies.Single(x => x.Id == s.World.Vessels[0].Vessel.DominantBodyId);
        var home = bodies.Single(b => b.Id == homeBody.Id);
        Assert.True(home.RadiusMetres >= homeBody.EquatorialRadius!.Value);
        var positions = solution.Nodes.ToDictionary(n => n.Id, n => n.Position);
        Assert.Equal(6, solution.Nodes.Count(n => n.IsStation));
        foreach (var link in solution.Links)
            Assert.False(Occlusion.Blocked(positions[link.A], positions[link.B], bodies), link.A + " -> " + link.B + " passes through a body");
        // Some station is on the far side or below the pad's horizon: it is blocked, never linked.
        Assert.NotEmpty(solution.Blocked);
        Assert.All(solution.Blocked, b => Assert.Equal(home.Id, b.BodyId));

        // The occlusion multipliers scale the radius each body blocks with (merged from Install_the_occlusion_multipliers_scale_the_radius_each_body_blocks_with).
        s.Difficulty = On();
        var withAir = s.World.Bodies.First(b => b.AtmosphereTopAltitude is > 0 && b.EquatorialRadius is > 0);
        var airless = s.World.Bodies.First(b => b.AtmosphereTopAltitude is null or 0 && b.EquatorialRadius is > 0 && b.ParentId is not null);
        double RadiusOf(int id) => s.CommNetOccluders.Single(o => o.Id == id).RadiusMetres;
        // The shipped blocks' modal values: 0.75 for a body with an atmosphere (plan 565: it scales the air above the surface, never the surface itself), 0.9 for one without.
        Assert.Equal(withAir.EquatorialRadius!.Value + withAir.AtmosphereTopAltitude!.Value * 0.75, RadiusOf(withAir.Id), 3);
        Assert.Equal(airless.EquatorialRadius!.Value * 0.9, RadiusOf(airless.Id), 3);
        s.Difficulty = On(tune: o => { o.OcclusionAtmosphere = 0.0; o.OcclusionVacuum = 0.0; });
        Assert.Equal(withAir.EquatorialRadius.Value, RadiusOf(withAir.Id), 3);
        Assert.Equal(0.0, RadiusOf(airless.Id), 6);
    }

    // ---- science -----------------------------------------------------------------------------------------------------------------

    private static (DemoFreePlaySession S, string Goo, ScienceData Data)? Goo()
    {
        var s = Pad("Science Jr.craft");
        if (s == null)
            return null;
        Run(s, 1);
        s.World.SetCrew(0, null); // an uncrewed vessel: the network applies to it as to any probe
        var goo = s.World.Vessels[0].AssemblyParts!.First(p => p.PartName == "GooExperiment").PartInstanceId;
        Assert.Null(s.RunExperiment(0, goo, 0));
        return (s, goo, s.ScienceStateOf(0, goo).Module(0).Data!);
    }

    [InstallFact]
    public void Install_a_transmission_needs_a_connection_pauses_with_the_link_and_resumes_without_loss()
    {
        if (Goo() is not { } f)
            return;
        var (s, goo, data) = f;
        s.Difficulty = On();
        Dsn(s, false);
        Run(s, 3);
        Assert.Equal("no connection", s.TransmitRefusal(0, data));
        Assert.Equal("no connection", s.StartTransmission(0, goo, 0, data));
        Assert.Equal(0, s.ScienceTransmissionsInProgress);

        Dsn(s, true);
        Run(s, 3);
        Assert.Null(s.TransmitRefusal(0, data));
        Assert.Null(s.StartTransmission(0, goo, 0, data));
        Run(s, 3);
        string Status() => s.GetScienceInfoLines(0, goo).Last(l => l.Key == "ScienceTransmit").Value;
        var before = Status();
        _out.WriteLine(before);
        Assert.DoesNotContain("paused", before);

        // The link goes: the transmission pauses, the data stays in its holder and nothing is banked.
        Dsn(s, false);
        Run(s, 5);
        var paused = Status();
        Assert.Contains("paused: no connection", paused);
        Run(s, 20);
        Assert.Equal(paused, Status());
        Assert.Equal(1, s.ScienceTransmissionsInProgress);
        Assert.NotNull(s.ScienceStateOf(0, goo).Module(0).Data);
        Assert.DoesNotContain(s.StubLedger!.Events, e => e.Kind == ScienceEventKind.Transmitted);
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title.StartsWith("Transmission paused", StringComparison.Ordinal));

        // The link returns: it resumes where it was and banks exactly once at the end.
        Dsn(s, true);
        Run(s, 60);
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title.StartsWith("Transmission resumed", StringComparison.Ordinal));
        Assert.Equal(0, s.ScienceTransmissionsInProgress);
        Assert.Null(s.ScienceStateOf(0, goo).Module(0).Data);
        var sent = Assert.Single(s.StubLedger!.Events, e => e.Kind == ScienceEventKind.Transmitted);
        Assert.Equal(10.0, sent.DataMits, 9);
    }

    [InstallFact]
    public void Install_the_rate_scales_with_the_signal_strength_and_the_full_rate_is_the_antennas()
    {
        if (Goo() is not { } f)
            return;
        var (s, goo, data) = f;
        s.Difficulty = On();
        Dsn(s, true);
        Run(s, 3);
        var connection = s.CommNetConnectionOf(0)!;
        Assert.True(connection.Connected);
        var distance = connection.PathDistances[0];
        var vessel = s.AntennaSummaryOf(0).BestCombinedMetres;
        // A station whose range with this vessel is twice their distance: a signal of one half (1 - d / range), a fixture figure chosen for that arithmetic.
        var stationPower = 4.0 * distance * distance / vessel;
        Dsn(s, true, Figures(stationPower, stationPower, stationPower));
        Run(s, 3);
        var strength = s.CommNetConnectionOf(0)!.SignalStrength;
        _out.WriteLine($"distance {distance:F2} m, vessel {vessel:F0} m, station {stationPower:F4} m, strength {strength:F4}");
        Assert.Equal(0.5, strength, 2);
        Assert.Equal(strength, s.ScienceLink.RateScale(s.World.Vessels[0].Vessel.Name ?? ""), 2);
        Assert.Null(s.StartTransmission(0, goo, 0, data));
        var line = s.GetScienceInfoLines(0, goo).Last(l => l.Key == "ScienceTransmit").Value;
        var total = int.Parse(line.Split('/')[1].Split(' ')[0], System.Globalization.CultureInfo.InvariantCulture);
        _out.WriteLine(line);
        // At the full rate the packets take total x interval; at half the signal twice that: not done at 1.3 x, done by 2.3 x. The interval is read from the first packet's arrival.
        double? interval = null;
        var t = 0.0;
        int Sent() => int.Parse(s.GetScienceInfoLines(0, goo).Last(l => l.Key == "ScienceTransmit").Value.Split(':')[1].Trim().Split('/')[0], System.Globalization.CultureInfo.InvariantCulture);
        while (interval is null && t < 60)
        {
            Run(s, 0.02);
            t += 0.02;
            if (Sent() >= 1)
                interval = t;
        }
        Assert.NotNull(interval);
        var fullSeconds = interval!.Value * 0.5 * total; // the first packet came after one interval at half rate
        _out.WriteLine($"first packet after {interval:F2} s at half rate, {total} packets: full rate would take {fullSeconds:F1} s");
        Run(s, fullSeconds * 1.3 - t);
        Assert.Equal(1, s.ScienceTransmissionsInProgress);
        Run(s, fullSeconds * 2.3 - (fullSeconds * 1.3));
        Assert.Equal(0, s.ScienceTransmissionsInProgress);
    }

    [InstallFact]
    public void Install_with_the_network_off_a_transmission_needs_no_connection_as_before()
    {
        if (Goo() is not { } f)
            return;
        var (s, goo, data) = f;
        Assert.False(s.CommNetEnabled);
        Assert.Null(s.TransmitRefusal(0, data));
        Assert.Null(s.StartTransmission(0, goo, 0, data));
        Run(s, 40);
        Assert.Equal(0, s.ScienceTransmissionsInProgress);
        Assert.Single(s.StubLedger!.Events, e => e.Kind == ScienceEventKind.Transmitted);
    }

    // ---- the indicator and the overlay ---------------------------------------------------------------------------------------------

    [InstallFact]
    public void Install_the_hud_state_and_the_overlay_follow_the_connection()
    {
        var s = Pad("Viewmatic Survey Satellite.craft");
        if (s == null)
            return;
        s.Difficulty = On();
        Dsn(s, true);
        Run(s, 3);
        var hud = s.CommNetHud();
        Assert.True(hud.Enabled);
        Assert.True(hud.Connected);
        Assert.Equal(hud.BarCount, hud.Bars);
        Assert.Equal(ControlState.Full, hud.Control);
        Assert.StartsWith("signal ", hud.Summary);
        Assert.Contains(" -> ", hud.PathText);
        var overlay = s.NetworkOverlayNow(NetworkOverlayMode.ActiveVessel);
        Assert.Single(overlay.Links, l => l.OnActivePath);
        Assert.Contains(overlay.Nodes, n => n.IsStation && n.BodyId >= 0);
        Assert.Equal(hud.Summary, overlay.Summary);

        Dsn(s, false);
        Run(s, 4);
        hud = s.CommNetHud();
        Assert.False(hud.Connected);
        Assert.Equal(0, hud.Bars);
        Assert.Equal(ControlState.Partial, hud.Control);
        Assert.StartsWith("no connection", hud.Summary);
        Assert.Empty(s.NetworkOverlayNow(NetworkOverlayMode.ActiveVessel).Links);
        Assert.Same(NetworkOverlayModel.Empty, s.NetworkOverlayNow(NetworkOverlayMode.Off));
    }
}
