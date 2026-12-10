// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1475: the eighth, optional field of <c>attachRules</c> (allowRoot).</summary>
public class AttachRulesAllowRootTests
{
    [Theory]
    [InlineData("1,1,1,1,1", true)]            // the 565 five-field stock parts
    [InlineData("1,1,1,1,1,0,0,0", false)]     // the six stock landing gears
    [InlineData("1, 1, 1, 1, 1, 1, 1, 0", false)]
    [InlineData("1,1,1,1,1,0,0", true)]        // seven fields: allowRoot absent, allowed
    [InlineData("1,1,1,1,1,0,0,False", false)]
    [InlineData(null, true)]
    public void ParseAllowRoot_reads_the_eighth_field(string? raw, bool expected) =>
        Assert.Equal(expected, PartDefinition.ParseAllowRoot(raw));

    [Fact]
    public void Definition_carries_allowRoot_and_keeps_the_first_five_rules()
    {
        var gear = PartDefinition.Parse("PART\n{\n name = gearA\n attachRules = 1,1,1,0,1,0,0,0\n}\n");
        var pod = PartDefinition.Parse("PART\n{\n name = podA\n attachRules = 1,1,1,1,0\n}\n");
        var bare = PartDefinition.Parse("PART\n{\n name = bareA\n}\n");
        Assert.False(gear.AllowRoot);
        Assert.Equal(new[] { true, true, true, false, true }, gear.AttachRules);
        Assert.True(pod.AllowRoot);
        Assert.True(bare.AllowRoot);
    }
}
