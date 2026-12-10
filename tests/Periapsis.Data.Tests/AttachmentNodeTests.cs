// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

public class AttachmentNodeTests
{
    [Fact]
    public void Seven_field_node_stack_top()
    {
        // Plan 093: positions are now metres (config x scale x rescaleFactor, absent rescaleFactor = 1.25), so this
        // raw-parse fixture states rescaleFactor = 1; without it PosY reads 1.25 instead of 1 (old 1 -> new 1.25).
        var part = PartDefinition.Parse("""
            PART
            {
            	name = testPod
            	mass = 1
            	rescaleFactor = 1
            	node_stack_top = 0, 1, 0, 0, 1, 0, 1
            }
            """);

        var nodes = part.GetAttachmentNodes();
        Assert.Single(nodes);
        var n = nodes[0];
        Assert.Equal("node_stack_top", n.Key);
        Assert.Equal(0, n.PosX, precision: 12);
        Assert.Equal(1, n.PosY, precision: 12);
        Assert.Equal(0, n.PosZ, precision: 12);
        Assert.Equal(0, n.DirX, precision: 12);
        Assert.Equal(1, n.DirY, precision: 12);
        Assert.Equal(0, n.DirZ, precision: 12);
        Assert.Equal(1, n.SizeClass);
    }

    [Fact]
    public void Stack_vs_surface_key_classification()
    {
        Assert.True(AttachmentNode.IsStackKey("node_stack_top"));
        Assert.False(AttachmentNode.IsSurfaceKey("node_stack_top"));
        Assert.True(AttachmentNode.IsSurfaceKey("node_attach"));
        Assert.False(AttachmentNode.IsStackKey("node_attach"));
        Assert.True(AttachmentNode.IsAttachmentKey("node_attach"));
        Assert.False(AttachmentNode.IsAttachmentKey("node_stack"));
    }

    [Fact]
    public void Six_field_form_without_size_and_whitespace_after_commas_tolerated()
    {
        Assert.True(AttachmentNode.TryParse(
            "node_attach",
            " -0.5, 0, 0, -1, 0, 0 ",
            out var n));
        Assert.Equal(-0.5, n.PosX, precision: 12);
        Assert.Equal(-1, n.DirX, precision: 12);
        Assert.Null(n.SizeClass);

        Assert.True(AttachmentNode.TryParse(
            "node_stack_bottom",
            "0,  -0.0275,  0,  0,  -1,  0,  0",
            out var b));
        Assert.Equal(-0.0275, b.PosY, precision: 12);
        Assert.Equal(-1, b.DirY, precision: 12);
        Assert.Equal(0, b.SizeClass);
    }

    [Fact]
    public void Non_node_keys_ignored()
    {
        var part = PartDefinition.Parse("""
            PART
            {
            	name = x
            	mass = 1
            	attachRules = 1,1,1,1,1
            	node_stack_top = 0,1,0,0,1,0,1
            	cost = 100
            }
            """);

        var nodes = part.GetAttachmentNodes();
        Assert.Single(nodes);
        Assert.Equal("node_stack_top", nodes[0].Key);
    }
}
