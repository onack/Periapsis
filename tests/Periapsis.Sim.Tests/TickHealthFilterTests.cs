// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

public sealed class TickHealthFilterTests
{
    [Theory]
    [InlineData(false, false, TickHealthState.Normal)]
    [InlineData(true, false, TickHealthState.Stretched)]
    [InlineData(false, true, TickHealthState.Slowed)]
    public void Raw_state_ranks_slowed_over_stretched(bool stretched, bool slowed, TickHealthState expected) =>
        Assert.Equal(expected, TickHealthFilter.Raw(stretched, slowed));

    [Fact]
    public void A_worse_state_shows_at_once()
    {
        var f = new TickHealthFilter();
        f.Update(0, TickHealthState.Normal);
        Assert.Equal(TickHealthState.Stretched, f.Update(0.02, TickHealthState.Stretched));
        Assert.Equal(TickHealthState.Slowed, f.Update(0.04, TickHealthState.Slowed));
    }

    [Fact]
    public void A_better_state_waits_for_the_hold()
    {
        var f = new TickHealthFilter();
        f.Update(0, TickHealthState.Slowed);
        Assert.Equal(TickHealthState.Slowed, f.Update(0.3, TickHealthState.Normal));
        Assert.Equal(TickHealthState.Slowed, f.Update(0.49, TickHealthState.Normal));
        Assert.Equal(TickHealthState.Normal, f.Update(0.51, TickHealthState.Normal));
    }

    [Fact]
    public void A_relapse_inside_the_hold_restarts_it()
    {
        var f = new TickHealthFilter();
        f.Update(0, TickHealthState.Slowed);
        f.Update(0.3, TickHealthState.Normal);
        f.Update(0.4, TickHealthState.Slowed);
        Assert.Equal(TickHealthState.Slowed, f.Update(0.8, TickHealthState.Normal));
        Assert.Equal(TickHealthState.Normal, f.Update(0.95, TickHealthState.Normal));
    }

    [Fact]
    public void Flicker_every_few_frames_shows_one_steady_state()
    {
        var f = new TickHealthFilter();
        var changes = 0;
        var last = TickHealthState.Normal;
        for (var i = 0; i < 300; i++)
        {
            var s = f.Update(i * 0.02, i % 5 == 0 ? TickHealthState.Slowed : TickHealthState.Normal);
            if (s != last)
                changes++;
            last = s;
        }
        Assert.Equal(1, changes);
    }

    [Fact]
    public void Slowed_steps_down_through_stretched_then_normal()
    {
        var f = new TickHealthFilter();
        f.Update(0, TickHealthState.Slowed);
        Assert.Equal(TickHealthState.Stretched, f.Update(0.6, TickHealthState.Stretched));
        Assert.Equal(TickHealthState.Stretched, f.Update(1.0, TickHealthState.Normal));
        Assert.Equal(TickHealthState.Normal, f.Update(1.2, TickHealthState.Normal));
    }

    [Fact]
    public void Starts_normal_and_stays_normal_and_reset_returns_to_normal()
    {
        var fresh = new TickHealthFilter();
        for (var t = 0.0; t < 3; t += 0.02)
            Assert.Equal(TickHealthState.Normal, fresh.Update(t, TickHealthState.Normal));

        var f = new TickHealthFilter();
        f.Update(0, TickHealthState.Slowed);
        f.Reset();
        Assert.Equal(TickHealthState.Normal, f.State);
        Assert.Equal(TickHealthState.Normal, f.Update(100, TickHealthState.Normal));
    }
}
