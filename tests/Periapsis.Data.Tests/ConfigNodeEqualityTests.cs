// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Periapsis.Data.Config;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1944: a stand-in's saved field sets are compared as trees; the answer is the one the written text would give.</summary>
public class ConfigNodeEqualityTests
{
    private static ConfigNode Module(string name, params (string Key, string Value)[] pairs)
    {
        var node = new ConfigNode("MODULE");
        node.Add(new ConfigPair("name", name));
        foreach (var (key, value) in pairs)
            node.Add(new ConfigPair(key, value));
        return node;
    }

    [Fact]
    public void Equal_trees_are_the_same_and_the_text_agrees()
    {
        var a = new List<ConfigNode> { Module("A", ("x", "1")), Module("B", ("y", "2")) };
        var b = new List<ConfigNode> { Module("A", ("x", "1")), Module("B", ("y", "2")) };
        Assert.True(ConfigNodeEquality.SameNodes(a, b));
        Assert.Equal(ConfigWriter.WriteToString(new ConfigFile(a)), ConfigWriter.WriteToString(new ConfigFile(b)));
    }

    [Fact]
    public void A_changed_value_key_order_or_count_is_a_change_and_no_previous_set_is_one()
    {
        var before = new List<ConfigNode> { Module("A", ("x", "1")), Module("B", ("y", "2")) };
        Assert.False(ConfigNodeEquality.SameNodes(before, new List<ConfigNode> { Module("A", ("x", "9")), Module("B", ("y", "2")) }));
        Assert.False(ConfigNodeEquality.SameNodes(before, new List<ConfigNode> { Module("A", ("z", "1")), Module("B", ("y", "2")) }));
        Assert.False(ConfigNodeEquality.SameNodes(before, new List<ConfigNode> { Module("B", ("y", "2")), Module("A", ("x", "1")) }));

        var one = new List<ConfigNode> { Module("A", ("x", "1")) };
        Assert.False(ConfigNodeEquality.SameNodes(one, before));
        Assert.False(ConfigNodeEquality.SameNodes(one, null));
        Assert.True(ConfigNodeEquality.SameNodes(new List<ConfigNode>(), new List<ConfigNode>()));
    }

    [Fact]
    public void A_nested_node_is_compared_too()
    {
        var a = new ConfigNode("ROOT");
        a.Add(new ConfigNode("INNER", new ConfigElement[] { new ConfigPair("k", "1") }));
        var b = new ConfigNode("ROOT");
        b.Add(new ConfigNode("INNER", new ConfigElement[] { new ConfigPair("k", "2") }));
        Assert.False(ConfigNodeEquality.SameNode(a, b));
        Assert.True(ConfigNodeEquality.SameNode(a, a));
    }
}
