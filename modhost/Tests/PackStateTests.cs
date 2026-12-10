// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Linq;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2244: a vessel that goes on rails while it stays loaded is reported to its parts as packed, and back as unpacked, once per change. The provider
/// sends the messages; this test checks which vessels change and when, with the state record the session gives each loaded vessel.
/// </summary>
public sealed class PackStateTests
{
    private static ExternalVesselState StateOf(string key, bool onRails) =>
        new("Kerbin", true, 70000.0, VesselSituation.Flying, false, 1000.0, 0.0, 0.0, "", "")
        {
            VesselKey = key,
            OnRails = onRails,
        };

    [Fact]
    public void A_vessel_going_on_rails_is_reported_packed_once()
    {
        var packed = new HashSet<string>();
        Assert.Empty(NativeModuleProvider.ApplyPackStates(new[] { StateOf("craft-a", false) }, packed));
        Assert.Empty(packed);

        var changes = NativeModuleProvider.ApplyPackStates(new[] { StateOf("craft-a", true) }, packed);
        Assert.Equal(new[] { ("craft-a", true) }, changes.Select(c => (c.VesselKey, c.Packed)).ToArray());
        Assert.Contains("craft-a", packed);

        // The same state on the next step is no change: the message is sent once per transition, not every step.
        Assert.Empty(NativeModuleProvider.ApplyPackStates(new[] { StateOf("craft-a", true) }, packed));
    }

    [Fact]
    public void A_change_with_no_parts_to_send_to_is_reported_again_next_step()
    {
        // Plan 2245: a vessel listed before its parts are made (its parts come a step later) is packed for them then, not never.
        var packed = new HashSet<string>();
        var first = NativeModuleProvider.ApplyPackStates(new[] { StateOf("craft-a", true) }, packed);
        Assert.Single(first);
        NativeModuleProvider.ReportAgain(packed, "craft-a", true);

        var next = NativeModuleProvider.ApplyPackStates(new[] { StateOf("craft-a", true) }, packed);
        Assert.Equal(new[] { ("craft-a", true) }, next.Select(c => (c.VesselKey, c.Packed)).ToArray());
        Assert.Contains("craft-a", packed);
    }

    [Fact]
    public void A_vessel_coming_back_off_rails_is_reported_unpacked()
    {
        var packed = new HashSet<string> { "craft-a" };
        var changes = NativeModuleProvider.ApplyPackStates(new[] { StateOf("craft-a", false) }, packed);
        Assert.Equal(new[] { ("craft-a", false) }, changes.Select(c => (c.VesselKey, c.Packed)).ToArray());
        Assert.DoesNotContain("craft-a", packed);
    }

    [Fact]
    public void Each_vessel_changes_on_its_own()
    {
        var packed = new HashSet<string>();
        var changes = NativeModuleProvider.ApplyPackStates(new[] { StateOf("craft-a", true), StateOf("craft-b", false), StateOf("craft-c", true) }, packed);
        Assert.Equal(new[] { ("craft-a", true), ("craft-c", true) }, changes.Select(c => (c.VesselKey, c.Packed)).ToArray());
        Assert.Equal(new[] { "craft-a", "craft-c" }, packed.OrderBy(k => k).ToArray());
    }

    [Fact]
    public void A_vessel_the_step_no_longer_lists_leaves_the_set()
    {
        var packed = new HashSet<string> { "craft-a", "craft-gone" };
        var changes = NativeModuleProvider.ApplyPackStates(new[] { StateOf("craft-a", true) }, packed);
        Assert.Empty(changes);
        Assert.Equal(new[] { "craft-a" }, packed.ToArray());
    }

    [Fact]
    public void A_state_without_a_key_is_ignored()
    {
        var packed = new HashSet<string>();
        Assert.Empty(NativeModuleProvider.ApplyPackStates(new[] { StateOf("", true) }, packed));
        Assert.Empty(packed);
    }
}
