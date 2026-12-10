// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 363: the window layout's anchors (hand-worked), its file text, its per-game file, and the pause menu's recover rule.</summary>
public sealed class MovableWindows363Tests
{
    [Fact]
    public void Anchor_is_the_fraction_of_the_room_the_window_can_move_in_and_is_clamped_into_the_range()
    {
        // 1000 x 600 screen, 200 x 100 window: room 800 x 500. At (400, 100) the anchor is 0.5, 0.2.
        var (x, y) = WindowLayout.AnchorOf(400, 100, 200, 100, 1000, 600);
        Assert.Equal(0.5, x, 9);
        Assert.Equal(0.2, y, 9);

        // An off-screen position is clamped into the anchor range.
        var (cx, cy) = WindowLayout.AnchorOf(-50, 5000, 200, 100, 1000, 600);
        Assert.Equal(0.0, cx, 9);
        Assert.Equal(1.0, cy, 9);
    }

    [Fact]
    public void A_resolved_anchor_on_a_smaller_screen_stays_on_it()
    {
        // The window flush with the right and bottom edges (anchor 1, 1) on 1000 x 600 resolves flush with the edges of an 800 x 400 screen: (600, 300).
        var (x, y) = WindowLayout.Resolve((1.0, 1.0), 200, 100, 800, 400);
        Assert.Equal(600.0, x, 9);
        Assert.Equal(300.0, y, 9);
        // A window larger than the screen sits at the corner, never at a negative place.
        var big = WindowLayout.Resolve((0.7, 0.7), 900, 500, 800, 400);
        Assert.Equal(0.0, big.X, 9);
        Assert.Equal(0.0, big.Y, 9);
    }

    [Fact]
    public void The_cfg_text_round_trips_and_bad_lines_are_skipped_and_the_oldest_entries_go_past_the_cap()
    {
        var layout = new WindowLayout();
        layout.Set("crew", 0.25, 0.75);
        layout.Set("part:p1", 1.5, -2);
        var back = WindowLayout.Parse(layout.ToCfg() + "junk\nbad = 1\nnan = x, y\n");
        Assert.Equal(2, back.Count);
        Assert.Equal((0.25, 0.75), back.Get("crew"));
        Assert.Equal((1.0, 0.0), back.Get("part:p1"));
        Assert.Null(back.Get("bad"));
        Assert.Empty(WindowLayout.Parse(null).Keys);

        var capped = new WindowLayout();
        for (var i = 0; i < WindowLayout.MaxEntries + 3; i++)
            capped.Set("w" + i, 0.5, 0.5);
        Assert.Equal(WindowLayout.MaxEntries, capped.Count);
        Assert.Null(capped.Get("w0"));
        Assert.NotNull(capped.Get("w" + (WindowLayout.MaxEntries + 2)));
        capped.Clear();
        Assert.Equal(0, capped.Count);
    }

    [Fact]
    public void A_game_keeps_its_own_layout_file()
    {
        var root = Path.Combine(TestTemp.Root, "periapsis-363-" + Path.GetRandomFileName());
        try
        {
            var folder = new GameFolder(root);
            var slug = folder.CreateGame("Layout test");
            var other = folder.CreateGame("Other game");
            var layout = new WindowLayout();
            layout.Set("crew", 0.1, 0.9);
            Assert.True(folder.WriteWindowLayout(slug, layout));
            Assert.Equal((0.1, 0.9), folder.ReadWindowLayout(slug).Get("crew"));
            Assert.Equal(0, folder.ReadWindowLayout(other).Count);
            Assert.False(folder.WriteWindowLayout("missing-game", layout));
            Assert.Equal(0, folder.ReadWindowLayout(null).Count);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    private static VesselListEntry Row(VesselSituation situation, int body = 2, VesselKind kind = VesselKind.Craft, string name = "Ship") =>
        new(0, name, kind, body, "Home", situation, null, true, false, false, null, false);

    [Theory]
    [InlineData(0.0, true)]
    [InlineData(0.5, true)]
    [InlineData(0.6, false)]
    public void Recover_in_flight_needs_the_vessel_nearly_stationary(double speed, bool offered)
    {
        var refusal = TrackingStationRules.RecoverInFlight(Row(VesselSituation.Landed), 2, speed);
        Assert.Equal(offered, refusal is null);
        if (!offered)
            Assert.Contains("moving", refusal);
    }

    [Fact]
    public void Recover_in_flight_keeps_the_tracking_stations_rule()
    {
        Assert.Contains("landed", TrackingStationRules.RecoverInFlight(Row(VesselSituation.Orbiting), 2, 0));
        Assert.Contains("home body", TrackingStationRules.RecoverInFlight(Row(VesselSituation.Landed, body: 3), 2, 0));
        Assert.Contains("debris", TrackingStationRules.RecoverInFlight(Row(VesselSituation.Landed, name: "Ship-debris"), 2, 0));
    }
}
