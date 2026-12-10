// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text;
using Periapsis.Data.Config;

namespace Periapsis.Data.Tests;

/// <summary>
/// Round-trip acceptance tests W2–W7 from docs/01 §12.7 (synthetic trees; no install required).
/// </summary>
public class ConfigWriterRoundTripTests
{
    [Fact]
    public void W2_write_and_reparse_tree_equality()
    {
        var original = BuildSampleTree();
        var written = ConfigWriter.WriteToString(original);
        var reparsed = ConfigParser.Parse(written);
        Assert.True(reparsed.Success, string.Join("; ", reparsed.Diagnostics));
        Assert.True(ConfigTreeEquality.Equals(original, reparsed.File),
            "Structural tree equality failed after write → parse.");
        // The writer emits balanced braces only.
        Assert.Equal(written.Count(c => c == '{'), written.Count(c => c == '}'));
        Assert.True(written.Count(c => c == '{') > 0);
    }

    [Fact]
    public void W2_uses_crlf_utf8_no_bom_and_space_equals_space()
    {
        var file = new ConfigFile(new ConfigElement[]
        {
            new ConfigPair("version", "1.12.0"),
            new ConfigNode("GAME", new ConfigElement[]
            {
                new ConfigPair("Title", "Test"),
            }),
        });
        var text = ConfigWriter.WriteToString(file);
        Assert.Contains("\r\n", text);
        Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
        Assert.Contains("version = 1.12.0", text);
        Assert.Contains("Title = Test", text);

        var bytes = Encoding.UTF8.GetBytes(text);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);

        // Booleans are written in title case, as the install's files are.
        Assert.Equal("True", ConfigWriter.FormatBool(true));
        Assert.Equal("False", ConfigWriter.FormatBool(false));
    }

    [Fact]
    public void W3_orbit_fields_survive_round_trip()
    {
        var orbit = new ConfigNode("ORBIT", new ConfigElement[]
        {
            new ConfigPair("SMA", "700000"),
            new ConfigPair("ECC", "0.01"),
            new ConfigPair("INC", "5.5"),
            new ConfigPair("LPE", "90"),
            new ConfigPair("LAN", "45"),
            new ConfigPair("MNA", "1.5707963267948966"), // π/2 radians
            new ConfigPair("EPH", "0"),
            new ConfigPair("REF", "1"),
        });
        var file = new ConfigFile(new ConfigElement[] { orbit });
        var written = ConfigWriter.WriteToString(file);
        var reparsed = ConfigParser.Parse(written);
        Assert.True(reparsed.Success);
        var node = Assert.IsType<ConfigNode>(reparsed.File!.Elements[0]);
        Assert.Equal("ORBIT", node.Name);
        var keys = node.Pairs.Select(p => p.Key).ToArray();
        Assert.Equal(new[] { "SMA", "ECC", "INC", "LPE", "LAN", "MNA", "EPH", "REF" }, keys);
        Assert.True(ConfigTreeEquality.EqualsWithNumericTolerance(file, reparsed.File!));
    }

    [Fact]
    public void W4_empty_values_survive()
    {
        var file = new ConfigFile(new ConfigElement[]
        {
            new ConfigNode("VESSEL", new ConfigElement[]
            {
                new ConfigPair("landedAt", ""),
                new ConfigPair("flag", ""),
                new ConfigPair("name", "Probe"),
            }),
        });
        var written = ConfigWriter.WriteToString(file);
        Assert.Contains("landedAt = ", written);
        var reparsed = ConfigParser.Parse(written);
        Assert.True(reparsed.Success);
        var vessel = Assert.IsType<ConfigNode>(reparsed.File!.Elements[0]);
        Assert.Equal("", vessel.GetValues("landedAt").Single());
        Assert.Equal("", vessel.GetValues("flag").Single());
        Assert.True(ConfigTreeEquality.Equals(file, reparsed.File));
    }

    [Fact]
    public void W5_duplicate_keys_survive_in_order()
    {
        var links = Enumerable.Range(0, 5)
            .Select(i => (ConfigElement)new ConfigPair("link", $"part_{i}"))
            .ToList();
        links.Add(new ConfigPair("attN", "top,0"));
        links.Add(new ConfigPair("attN", "bottom,1"));
        links.Add(new ConfigPair("key", "0 1"));
        links.Add(new ConfigPair("key", "1 0"));

        var file = new ConfigFile(new ConfigElement[]
        {
            new ConfigNode("PART", links),
        });
        var written = ConfigWriter.WriteToString(file);
        var reparsed = ConfigParser.Parse(written);
        Assert.True(reparsed.Success);
        var part = Assert.IsType<ConfigNode>(reparsed.File!.Elements[0]);
        Assert.Equal(5, part.GetValues("link").Count);
        Assert.Equal(new[] { "part_0", "part_1", "part_2", "part_3", "part_4" }, part.GetValues("link"));
        Assert.Equal(new[] { "top,0", "bottom,1" }, part.GetValues("attN"));
        Assert.Equal(new[] { "0 1", "1 0" }, part.GetValues("key"));
        Assert.True(ConfigTreeEquality.Equals(file, reparsed.File));
    }

    [Fact]
    public void W6_depth_at_least_nine()
    {
        ConfigElement inner = new ConfigPair("leaf", "ok");
        for (var i = 8; i >= 0; i--)
            inner = new ConfigNode($"N{i}", new[] { inner });

        var file = new ConfigFile(new[] { inner });
        var written = ConfigWriter.WriteToString(file);
        // 9 levels of tabs before leaf
        Assert.Contains(new string('\t', 9) + "leaf = ok", written);

        var reparsed = ConfigParser.Parse(written);
        Assert.True(reparsed.Success, string.Join("; ", reparsed.Diagnostics));
        Assert.True(ConfigTreeEquality.Equals(file, reparsed.File));
    }

    private static ConfigFile BuildSampleTree()
    {
        return new ConfigFile(new ConfigElement[]
        {
            new ConfigPair("ship", "Round Trip"),
            new ConfigPair("version", "1.12.0"),
            new ConfigNode("PART", new ConfigElement[]
            {
                new ConfigPair("part", "fuelTank_0"),
                new ConfigPair("link", "engine_1"),
                new ConfigPair("link", "nose_2"),
                new ConfigNode("MODULE", new ConfigElement[]
                {
                    new ConfigPair("name", "ModuleEngines"),
                    new ConfigPair("isEnabled", ConfigWriter.FormatBool(true)),
                    new ConfigNode("atmosphereCurve", new ConfigElement[]
                    {
                        new ConfigPair("key", "0 320"),
                        new ConfigPair("key", "1 250"),
                    }),
                }),
            }),
        });
    }
}
