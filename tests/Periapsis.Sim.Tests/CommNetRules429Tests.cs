// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Newtonsoft.Json;
using Periapsis.Sim.Career;
using Periapsis.Sim.CommNet;
using Periapsis.Sim.Math;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 429 (commnet steps 05 to 08), the pure rules: the control state matrix and what each state allows, the connection hysteresis, the signal indicator's bars and bands, the overlay
/// model of a hand-built network, and the network options (defaults with their sources, the stored form, the difficulty rows). Every rule that is a hypothesis is labelled <c>[H]</c> in
/// <c>docs/38</c>; the figures here are arithmetic on those rules, not game values.
/// </summary>
public class CommNetRules429Tests
{
    // ---- control state -------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(false, false, false, false, ControlState.Full)] // the network is off: nothing changes
    [InlineData(false, false, false, true, ControlState.Full)]
    [InlineData(true, true, false, true, ControlState.Full)] // a crewed vessel is never locked, even when signal is required
    [InlineData(true, true, false, false, ControlState.Full)]
    [InlineData(true, false, true, true, ControlState.Full)] // a connected probe is flown
    [InlineData(true, false, true, false, ControlState.Full)]
    [InlineData(true, false, false, false, ControlState.Partial)] // an unconnected probe: partial control unless signal is required
    [InlineData(true, false, false, true, ControlState.None)]
    public void The_control_state_is_the_matrix_of_network_crew_connection_and_the_option(bool on, bool crewed, bool connected, bool require, ControlState expected) =>
        Assert.Equal(expected, ControlRules.Evaluate(on, crewed, connected, require));

    [Fact]
    public void What_each_state_allows_is_the_wikis_matrix()
    {
        foreach (var action in Enum.GetValues<ControlAction>())
        {
            Assert.True(ControlRules.Allows(ControlState.Full, action));
            Assert.False(ControlRules.Allows(ControlState.None, action));
            Assert.Null(ControlRules.Refusal(ControlState.Full, action));
            Assert.Contains("cannot be commanded", ControlRules.Refusal(ControlState.None, action));
        }
        // Plan 444 [P]: partial control is the assist's lock and the throttle at zero or full; no manoeuvre nodes, no free throttle, staging, translation or other group.
        var kept = new[] { ControlAction.Assist, ControlAction.ThrottleFullOrCut };
        foreach (var action in Enum.GetValues<ControlAction>())
            Assert.Equal(kept.Contains(action), ControlRules.Allows(ControlState.Partial, action));
        Assert.Contains("partial control", ControlRules.Refusal(ControlState.Partial, ControlAction.Throttle));
        Assert.Contains("partial control", ControlRules.Refusal(ControlState.Partial, ControlAction.ManoeuvreNode));
    }

    [Theory]
    [InlineData(0.0, 0.0)]
    [InlineData(0.49, 0.0)]
    [InlineData(0.5, 1.0)]
    public void Partial_control_snaps_the_throttle_to_zero_or_full(double asked, double given) => Assert.Equal(given, ControlRules.PartialThrottle(asked), 9);

    [Theory]
    [InlineData(ControlState.Full, true, true, true, false)] // connected crew: nodes fine
    [InlineData(ControlState.Full, true, false, false, true)] // a crew without a connection and without a pilot cannot create or delete nodes
    [InlineData(ControlState.Full, true, false, true, false)] // with a pilot aboard it can
    [InlineData(ControlState.Full, false, true, false, false)] // the network off or a connected vessel
    [InlineData(ControlState.Partial, false, false, false, true)] // a probe in partial control: no nodes
    public void Node_creation_needs_control_and_a_pilot_when_a_crewed_vessel_has_no_connection(ControlState state, bool crewed, bool connected, bool pilot, bool refused) =>
        Assert.Equal(refused, ControlRules.NodeRefusal(state, true, crewed, connected, pilot) is not null);

    // ---- connection hysteresis -----------------------------------------------------------------------------------------------------

    private static CommNetSolution Solution(params (string Id, bool Connected)[] vessels)
    {
        var nodes = vessels.Select(v => CommNode.Vessel(v.Id, "name-" + v.Id, Vec3.Zero, 1e6, 0.0)).ToList();
        var connections = vessels.Select(v => new CommConnection(v.Id, v.Connected, v.Connected ? 0.5 : 0.0, Array.Empty<string>(), Array.Empty<double>(), Array.Empty<double>(), -1, v.Connected ? 0 : 1, null, null)).ToList();
        return new CommNetSolution(nodes, Array.Empty<CommLink>(), Array.Empty<CommBlockedLink>(), connections);
    }

    [Fact]
    public void A_state_flips_only_after_it_held_for_the_hold_count_of_solves_and_the_first_sight_is_silent()
    {
        var watcher = new ConnectionWatcher();
        Assert.False(watcher.IsConnected("a")); // unknown
        Assert.Empty(watcher.Update(Solution(("a", true)), 2)); // first sight: no event
        Assert.True(watcher.IsConnected("a"));
        Assert.Empty(watcher.Update(Solution(("a", false)), 2)); // one differing solve: still connected
        Assert.True(watcher.IsConnected("a"));
        Assert.Empty(watcher.Update(Solution(("a", true)), 2)); // it came back: the count restarts
        Assert.Empty(watcher.Update(Solution(("a", false)), 2));
        var lost = watcher.Update(Solution(("a", false)), 2); // two in a row: lost
        Assert.Equal(new ConnectionChange("a", "name-a", false), Assert.Single(lost));
        Assert.False(watcher.IsConnected("a"));
        Assert.Empty(watcher.Update(Solution(("a", false)), 2));
        Assert.Empty(watcher.Update(Solution(("a", true)), 2));
        var back = watcher.Update(Solution(("a", true)), 2);
        Assert.Equal(new ConnectionChange("a", "name-a", true), Assert.Single(back));
    }

    [Fact]
    public void A_flicker_at_the_range_edge_raises_no_event_and_a_hold_of_one_follows_at_once()
    {
        var watcher = new ConnectionWatcher();
        watcher.Update(Solution(("a", true)), 2);
        var events = 0;
        for (var i = 0; i < 20; i++)
            events += watcher.Update(Solution(("a", i % 2 == 0)), 2).Count;
        Assert.Equal(0, events);
        Assert.True(watcher.IsConnected("a"));
        var quick = new ConnectionWatcher();
        quick.Update(Solution(("a", true)), 1);
        Assert.Single(quick.Update(Solution(("a", false)), 1));
    }

    [Fact]
    public void A_vessel_that_leaves_the_network_is_forgotten_and_a_cleared_watcher_starts_over()
    {
        var watcher = new ConnectionWatcher();
        watcher.Update(Solution(("a", true), ("b", true)), 2);
        watcher.Update(Solution(("a", true)), 2); // b has no antenna now
        Assert.False(watcher.IsConnected("b"));
        Assert.Empty(watcher.Update(Solution(("a", true), ("b", false)), 2)); // b is first seen again: silent, and not connected
        Assert.False(watcher.IsConnected("b"));
        watcher.Clear();
        Assert.False(watcher.IsConnected("a"));
    }

    // ---- the signal indicator ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0.0, true, 1)] // connected: at least one bar
    [InlineData(0.26, true, 2)]
    [InlineData(0.5, true, 2)]
    [InlineData(0.51, true, 3)]
    [InlineData(0.76, true, 4)]
    [InlineData(1.0, true, 4)]
    [InlineData(0.9, false, 0)] // not connected: none, whatever the strength
    public void Bars_rise_with_the_signal_over_the_tables_bar_count(double strength, bool connected, int bars) =>
        Assert.Equal(bars, SignalDisplay.Bars(strength, connected, CommNetTuning.Default));

    [Theory]
    [InlineData(0.0, SignalBand.Weak)]
    [InlineData(0.33, SignalBand.Weak)]
    [InlineData(0.34, SignalBand.Fair)]
    [InlineData(0.67, SignalBand.Strong)]
    [InlineData(1.0, SignalBand.Strong)]
    public void Bands_are_cut_at_the_tables_thirds(double strength, SignalBand band) => Assert.Equal(band, SignalDisplay.Band(strength, CommNetTuning.Default));

    [Fact]
    public void The_new_tuning_rows_are_labelled_hypotheses_with_their_defaults()
    {
        var t = CommNetTuning.Default;
        Assert.Equal(2, t.ConnectionHoldSolves);
        Assert.True(t.TransmitRateScalesWithSignal);
        Assert.Equal(4, t.SignalBars);
        Assert.Equal(1.0 / 3.0, t.WeakSignalBelow, 9);
        Assert.Equal(2.0 / 3.0, t.StrongSignalFrom, 9);
        Assert.All(t.Rows.Where(r => r.Key is not (CommNetTuning.StrengthCurveKey or CommNetTuning.DefaultCombinableExponentKey)), r => Assert.Equal("[H]", r.Source));
    }

    // The hand-solved figures below are written for the linear curve; the shipped default is the wiki's eased one (plan 444).
    private static readonly CommNetTuning Linear = new(CommNetTuning.Default.Rows.Select(r => r.Key == CommNetTuning.StrengthCurveKey ? r with { Value = 0.0 } : r));

    // ---- the overlay model ---------------------------------------------------------------------------------------------------------

    // A hand-built network on a line: station S at 0, relay R at 100 km, probe P at 150 km, a second relay R2 at 100 km off the line, and a probe Q behind a body linked to R2 only.
    private static CommNetSolution Network(out string probe)
    {
        probe = "P";
        var nodes = new[]
        {
            CommNode.Station("S", "Home", true, new Vec3(0, 0, 0), 1e6),
            CommNode.Vessel("R", "Relay 3", new Vec3(100_000, 0, 0), 1e6, 1e6),
            CommNode.Vessel("P", "Probe", new Vec3(150_000, 0, 0), 1e6, 0.0),
            CommNode.Vessel("R2", "Relay 4", new Vec3(0, 100_000, 0), 1e6, 1e6),
            CommNode.Vessel("Q", "Other", new Vec3(0, 180_000, 0), 1e6, 0.0),
        };
        return CommNetwork.Solve(nodes, Array.Empty<CommOccluder>(), Linear);
    }

    [Fact]
    public void The_active_vessels_mode_draws_its_path_and_the_links_that_touch_it_and_marks_the_stations()
    {
        var solution = Network(out var probe);
        var model = NetworkOverlayModel.Build(solution, probe, NetworkOverlayMode.ActiveVessel);
        // P reaches S through R (0.95 x 0.9 = 0.855, just over the direct 0.85 and the 0.738 through R2): the two links of that path are flagged, and the links of P to S (150 km) and to R2 (180 km) are drawn because they
        // touch P; the links among R2, Q, R and S that touch neither P nor its path are not.
        Assert.Equal(4, model.Links.Count);
        Assert.Equal(2, model.Links.Count(l => l.OnActivePath));
        Assert.Contains(model.Links, l => l.OnActivePath && (l.A, l.B) is ("S", "R") or ("R", "S"));
        Assert.Contains(model.Links, l => l.OnActivePath && (l.A, l.B) is ("R", "P") or ("P", "R"));
        Assert.Contains(model.Links, l => !l.OnActivePath && (l.A, l.B) is ("R2", "P") or ("P", "R2"));
        Assert.Contains(model.Links, l => !l.OnActivePath && (l.A, l.B) is ("S", "P") or ("P", "S"));
        Assert.DoesNotContain(model.Links, l => l.A is "Q" || l.B is "Q");
        // The path home, S - R - P: product of the two links' strengths.
        var c = solution.Of("P")!;
        Assert.True(c.Connected);
        Assert.Equal("signal " + (c.SignalStrength * 100.0).ToString("F0", System.Globalization.CultureInfo.InvariantCulture) + " %, path via Relay 3", model.Summary);
        // Nodes: the station, the active vessel and the relays at a drawn link's end; the other probe is not.
        Assert.Contains(model.Nodes, n => n is { Id: "S", IsStation: true, IsHome: true });
        Assert.Contains(model.Nodes, n => n is { Id: "P", IsActive: true });
        Assert.Contains(model.Nodes, n => n.Id == "R");
        Assert.Contains(model.Nodes, n => n.Id == "R2");
        Assert.DoesNotContain(model.Nodes, n => n.Id == "Q");
    }

    [Fact]
    public void The_active_path_mode_draws_only_the_hops_of_the_one_path_home()
    {
        var solution = Network(out var probe);
        var model = NetworkOverlayModel.Build(solution, probe, NetworkOverlayMode.ActivePath);
        // P reaches S through R (0.855, over the direct 0.85 and the 0.738 through R2): exactly those two hops, every one on the path, none of the links that merely touch P.
        Assert.Equal(2, model.Links.Count);
        Assert.All(model.Links, l => Assert.True(l.OnActivePath && !l.Blocked));
        Assert.DoesNotContain(model.Links, l => l.A is "R2" || l.B is "R2" || l.A is "Q" || l.B is "Q");
        Assert.DoesNotContain(model.Links, l => (l.A, l.B) is ("S", "P") or ("P", "S"));
        Assert.Contains(model.Nodes, n => n is { Id: "S", IsStation: true });
        Assert.DoesNotContain(model.Nodes, n => n.Id is "R2" or "Q");
    }

    [Fact]
    public void The_all_mode_draws_every_link_and_flags_only_the_active_path()
    {
        var solution = Network(out var probe);
        var model = NetworkOverlayModel.Build(solution, probe, NetworkOverlayMode.All);
        Assert.Equal(solution.Links.Count, model.Links.Count(l => !l.Blocked));
        Assert.True(model.Links.Count > 2);
        Assert.Equal(2, model.Links.Count(l => l.OnActivePath));
        Assert.Contains(model.Nodes, n => n.Id == "Q");
        // The band follows the strength: P-R is 50 km of a 1 Mm link (strength 0.95).
        var pr = model.Links.Single(l => (l.A, l.B) is ("R", "P") or ("P", "R"));
        Assert.Equal(SignalBand.Strong, pr.Band);
        Assert.Equal(0.95, pr.Strength, 6);
    }

    [Fact]
    public void The_off_mode_draws_nothing_and_a_blocked_pair_is_drawn_dim_for_the_vessel_it_touches()
    {
        var solution = Network(out var probe);
        Assert.Same(NetworkOverlayModel.Empty, NetworkOverlayModel.Build(solution, probe, NetworkOverlayMode.Off));
        // A body between the home station and a probe: the pair is in range but blocked, and shows as a dim line in the active vessel's mode.
        var nodes = new[]
        {
            CommNode.Station("S", "Home", true, new Vec3(-700_000, 0, 0), 1e7),
            CommNode.Vessel("V", "Probe", new Vec3(700_000, 0, 0), 1e7, 0.0),
        };
        var blocked = CommNetwork.Solve(nodes, new[] { new CommOccluder(1, "Planet", Vec3.Zero, 600_000) }, Linear);
        var model = NetworkOverlayModel.Build(blocked, "V", NetworkOverlayMode.ActiveVessel);
        var link = Assert.Single(model.Links);
        Assert.True(link.Blocked);
        Assert.False(link.OnActivePath);
        Assert.Equal("no connection (blocked by Planet)", model.Summary);
        // The active path mode of the same unconnected vessel shows that blocked pair too, as the reason it is cut off.
        Assert.True(Assert.Single(NetworkOverlayModel.Build(blocked, "V", NetworkOverlayMode.ActivePath).Links).Blocked);
    }

    [Fact]
    public void A_station_carries_its_body_for_the_heads_far_side_test()
    {
        var solution = Network(out var probe);
        var bodies = new Dictionary<string, (int, Vec3)> { ["S"] = (7, new Vec3(0, -600_000, 0)) };
        var model = NetworkOverlayModel.Build(solution, probe, NetworkOverlayMode.ActiveVessel, bodies);
        var station = model.Nodes.Single(n => n.IsStation);
        Assert.Equal(7, station.BodyId);
        Assert.Equal(-600_000.0, station.BodyCentre.Y, 6);
    }

    // ---- the multipliers and the facility line ------------------------------------------------------------------------------------

    [Fact]
    public void Doubling_the_range_of_both_ends_doubles_a_vessel_to_vessel_link_and_the_dsn_multiplier_scales_a_station()
    {
        CommNetSolution At(double factor) => CommNetwork.Solve(new[]
        {
            CommNode.Vessel("a", "A", new Vec3(0, 0, 0), 1e6 * factor, 1e6 * factor),
            CommNode.Vessel("b", "B", new Vec3(400_000, 0, 0), 2e6 * factor, 2e6 * factor),
        }, Array.Empty<CommOccluder>(), Linear);
        var one = At(1.0).Links.Single();
        var two = At(2.0).Links.Single();
        Assert.Equal(System.Math.Sqrt(1e6 * 2e6), one.RangeMetres, 3);
        Assert.Equal(2.0 * one.RangeMetres, two.RangeMetres, 3);
        // Signal is 1 - d / range: the doubled range halves the distance's share.
        Assert.Equal(1.0 - 400_000.0 / one.RangeMetres, one.Strength, 9);
        Assert.Equal(1.0 - 400_000.0 / two.RangeMetres, two.Strength, 9);
        // A station's power is the level's figure times the DSN modifier; a level with no figure stays unrecorded whatever the modifier.
        Assert.Equal(5e5, DsnPowerRules.StationPower(1e6, 0.5)!.Value, 6);
        Assert.Equal(3e6, DsnPowerRules.StationPower(1e6, 3.0)!.Value, 6);
        Assert.Null(DsnPowerRules.StationPower(null, 3.0));
    }

    [Fact]
    public void The_tracking_stations_tooltip_shows_the_dsn_power_as_a_range_and_not_recorded_until_a_figure_exists()
    {
        var empty = FacilityLimits.None;
        Assert.Contains("DSN power: not recorded", empty.Lines(FacilityBuildings.TrackingStation));
        var recorded = FacilityLimitsTable.Parse("TrackingStation 2 dsnPower 2000000000\n", "[OBS] fixture", out var problems).For(FacilityBuildings.TrackingStation, 2);
        Assert.Empty(problems);
        Assert.Contains("DSN power: 2 Gm", recorded.Lines(FacilityBuildings.TrackingStation));
        Assert.Contains("DSN power: 250 Gm", FacilityLimitsTable.Default.For(FacilityBuildings.TrackingStation, 3).Lines(FacilityBuildings.TrackingStation)); // plan 444 [P]
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_indicators_words_are_the_installs_own()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var texts = CommNetTexts.Load(root);
        foreach (var key in CommNetTexts.AllKeys())
            Assert.NotEqual(key, texts.Get(key));
        Assert.Empty(texts.Missing);
        Assert.Equal("No Signal", texts.Line(false, 0.0, ControlState.Full));
        Assert.Equal("Partial Control", texts.Line(false, 0.0, ControlState.Partial));
        Assert.Equal("No Signal (no control)", texts.Line(false, 0.0, ControlState.None));
        Assert.Equal("62 %", texts.Line(true, 0.62, ControlState.Full));
        Assert.Equal("Signal Strength: 62 %", texts.SignalStrength(0.62));
        // Without a dictionary the keys show, so a wrong key is seen and not blank.
        Assert.Equal(CommNetTexts.NoSignalKey, new CommNetTexts(null).Line(false, 0.0, ControlState.Full));
    }

    // ---- the options ---------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Sandbox")]
    [InlineData("Career")]
    public void A_game_without_a_stored_difficulty_has_the_network_off(string mode) => Assert.False(DifficultyPresets.ForMode(mode).CommNet.Enabled);

    [Theory]
    [InlineData("Easy", false, 1.0, 0.9, 0.75)]
    [InlineData("Normal", true, 1.0, 0.9, 0.75)]
    [InlineData("Moderate", true, 0.8, 1.0, 0.85)]
    [InlineData("Hard", true, 0.65, 1.0, 1.0)]
    [InlineData("Custom", true, 1.0, 0.9, 0.75)] // a custom game starts from Normal
    public void The_presets_carry_the_wikis_network_block(string preset, bool enabled, double range, double vacuum, double atmosphere)
    {
        // Plan 444 [P] (https://wiki.kerbalspaceprogram.com/wiki/CommNet): off for Easy, on for the others; require signal and plasma blackout off, DSN modifier 1, extra stations on in all.
        var o = DifficultyPresets.Create(preset).CommNet;
        Assert.Equal(enabled, o.Enabled);
        Assert.Equal(range, o.RangeMultiplier, 9);
        Assert.Equal(vacuum, o.OcclusionVacuum, 9);
        Assert.Equal(atmosphere, o.OcclusionAtmosphere, 9);
        Assert.False(o.RequireSignalForControl);
        // Plan 661 (owner): plasma blackout is on from Hard upward, off for the easier presets.
        Assert.Equal(preset == "Hard", o.PlasmaBlackout);
        Assert.Equal(1.0, o.DsnMultiplier, 9);
        Assert.True(o.ExtraGroundStations);
    }

    [Fact]
    public void The_presets_are_told_apart_by_their_network_block_and_say_where_it_comes_from()
    {
        foreach (var name in new[] { "Easy", "Normal", "Moderate", "Hard" })
            Assert.Equal(name, DifficultyPresets.Create(name).DetectedPreset());
        Assert.All(DifficultyPresets.Rows, r => Assert.Contains(CommNetTuning.WikiCommNetUrl, r.Source));
    }

    [Fact]
    public void A_stored_difficulty_without_the_block_reads_as_off_and_the_block_round_trips()
    {
        var old = JsonConvert.DeserializeObject<GameDifficulty>("{\"preset\":\"Normal\",\"allowQuicksave\":false}")!;
        Assert.False(old.CommNet.Enabled);
        Assert.Equal(CommNetOptions.DefaultRangeMultiplier, old.CommNet.RangeMultiplier, 9);
        Assert.False(JsonConvert.DeserializeObject<GameDifficulty>("{\"commNet\":null}")!.CommNet.Enabled);

        var d = DifficultyPresets.ForMode("Career");
        d.CommNet.Enabled = true;
        d.CommNet.RequireSignalForControl = true;
        d.CommNet.RangeMultiplier = 2.5;
        d.CommNet.DsnMultiplier = 0.5;
        d.CommNet.ExtraGroundStations = false;
        var text = JsonConvert.SerializeObject(d);
        Assert.Contains("\"commNet\"", text);
        Assert.Contains("\"requireSignal\":true", text);
        var back = JsonConvert.DeserializeObject<GameDifficulty>(text)!;
        Assert.True(back.CommNet.Enabled);
        Assert.True(back.CommNet.RequireSignalForControl);
        Assert.Equal(2.5, back.CommNet.RangeMultiplier, 9);
        Assert.Equal(0.5, back.CommNet.DsnMultiplier, 9);
        Assert.False(back.CommNet.ExtraGroundStations);
    }

    [Fact]
    public void A_clone_has_its_own_network_options()
    {
        var a = DifficultyPresets.ForMode("Career");
        var b = a.Clone();
        b.CommNet.Enabled = true;
        b.CommNet.RangeMultiplier = 3.0;
        Assert.False(a.CommNet.Enabled);
        Assert.Equal(1.0, a.CommNet.RangeMultiplier, 9);
        Assert.False(a.SameValues(b));
    }

    [Fact]
    public void The_difficulty_page_lists_the_network_group_after_the_others_in_science_and_career_and_not_in_sandbox()
    {
        var ids = new[] { "commNetEnabled", "commNetRequireSignal", "commNetPlasmaBlackout", "commNetRangeModifier", "commNetDsnModifier", "commNetOcclusionVacuum", "commNetOcclusionAtmosphere", "commNetExtraStations" };
        foreach (var mode in new[] { "Science", "Career" })
        {
            var listed = DifficultyOptions.For(mode).Where(o => o.Group == DifficultyGroup.CommNet).Select(o => o.Id).ToArray();
            Assert.Equal(ids, listed);
            Assert.Equal(DifficultyGroup.CommNet, DifficultyOptions.For(mode).Last().Group);
        }
        Assert.Empty(DifficultyOptions.For("Sandbox"));
        Assert.All(ids, id => Assert.NotNull(DifficultyOptions.Find(id)));
        // Plan 661: plasma blackout takes effect (it reads the plasma level of plan 657).
        Assert.Equal(DifficultyEffect.Active, DifficultyOptions.Find("commNetPlasmaBlackout")!.Effect);
        Assert.Equal(DifficultyEffect.Active, DifficultyOptions.Find("commNetEnabled")!.Effect);
    }

    [Fact]
    public void The_option_rows_read_and_write_the_block_in_the_players_units()
    {
        var d = DifficultyPresets.ForMode("Career");
        var range = DifficultyOptions.Find("commNetRangeModifier")!;
        Assert.Equal(100.0, range.Shown(d), 9);
        range.SetShown(d, 250);
        Assert.Equal(2.5, d.CommNet.RangeMultiplier, 9);
        range.SetShown(d, 5000); // clamped to the row's range
        Assert.Equal(10.0, d.CommNet.RangeMultiplier, 9);
        var dsn = DifficultyOptions.Find("commNetDsnModifier")!;
        dsn.SetShown(d, 1);
        Assert.Equal(0.1, d.CommNet.DsnMultiplier, 9); // never below a tenth: a zero would switch every station off
        Assert.Equal(90.0, DifficultyOptions.Find("commNetOcclusionVacuum")!.Shown(d), 9);
        Assert.Equal(75.0, DifficultyOptions.Find("commNetOcclusionAtmosphere")!.Shown(d), 9);
        var on = DifficultyOptions.Find("commNetEnabled")!;
        Assert.Equal(0.0, on.Shown(d), 9);
        on.SetShown(d, 1);
        Assert.True(d.CommNet.Enabled);
        Assert.Equal(DifficultyPresets.CustomName, d.DetectedPreset());
    }
}
