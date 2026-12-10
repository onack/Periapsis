// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1432: the micronode (attach rules 1,0,1,0,0) accepts surface mounts by owner design choice; no other part's rules change.</summary>
public class MicronodeSurfaceAttachTests
{
    private static PartDefinition Part(string name, bool[] rules) =>
        new(name, 1.0, name, "Parts", rules, new ConfigNode("PART", new ConfigElement[] { new ConfigPair("name", name) }));

    [Fact]
    public void The_micronode_accepts_surface_mounts_though_its_rule_says_no() =>
        Assert.True(EditorSurfaceAttach.AcceptsSurfaceMounts(Part("structuralMiniNode", new[] { true, false, true, false, false })));

    [Fact]
    public void Another_part_with_the_same_rules_still_refuses_and_a_part_whose_rules_accept_still_accepts()
    {
        Assert.False(EditorSurfaceAttach.AcceptsSurfaceMounts(Part("someOtherPart", new[] { true, false, true, false, false })));
        Assert.True(EditorSurfaceAttach.AcceptsSurfaceMounts(Part("someTank", new[] { true, false, true, true, false })));
    }
}
