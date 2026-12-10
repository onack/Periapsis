// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;

namespace Periapsis.Data.Tests;

public class ConfigParserTests
{
    [Fact]
    public void Parses_simple_node_and_pairs()
    {
        var text = "PART\r\n{\r\n\tname = foo\r\n\tmass = 0.075\r\n}\r\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        var file = result.File!;
        Assert.Single(file.Elements);
        var part = Assert.IsType<ConfigNode>(file.Elements[0]);
        Assert.Equal("PART", part.Name);
        Assert.Equal(2, part.Children.Count);
        Assert.Equal("foo", Assert.IsType<ConfigPair>(part.Children[0]).Value);
        Assert.Equal("0.075", Assert.IsType<ConfigPair>(part.Children[1]).Value);
    }

    /// <summary>Plan 1757: a '=' inside a trailing comment does not make the header line a pair (TweakScale's <c>@PART[x]:NEEDS[A,B] // KSP &gt;= 1.5</c>).</summary>
    [Fact]
    public void A_header_with_a_trailing_comment_holding_an_equals_sign_is_a_node()
    {
        var text = "@PART[fuelTank]:NEEDS[Squad,TweakScale] // FL-T400 Fuel Tank KSP >= 1.5\n{\n\t%MODULE[TweakScale]\n\t{\n\t\ttype = stack\n\t}\n}\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        var node = Assert.IsType<ConfigNode>(Assert.Single(result.File!.Elements));
        Assert.Equal("@PART[fuelTank]:NEEDS[Squad,TweakScale]", node.Name.Trim());
        Assert.Single(node.Nodes);
    }

    [Fact]
    public void Strips_bom_in_text_and_in_utf8_bytes()
    {
        var text = "\uFEFFkey = value\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success);
        Assert.Equal("value", Assert.IsType<ConfigPair>(result.File!.Elements[0]).Value);

        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }
            .Concat(System.Text.Encoding.UTF8.GetBytes("a = b\n"))
            .ToArray();
        var fromBytes = ConfigParser.Parse(bytes);
        Assert.True(fromBytes.Success);
        Assert.Equal("b", Assert.IsType<ConfigPair>(fromBytes.File!.Elements[0]).Value);
    }

    [Fact]
    public void Comment_stripping_precedes_kv_split()
    {
        var text = "title = #autoLOC_500442 //#autoLOC_500442 = LV-T45 \"Swivel\"\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success);
        var pair = Assert.IsType<ConfigPair>(result.File!.Elements[0]);
        Assert.Equal("title", pair.Key);
        Assert.Equal("#autoLOC_500442", pair.Value);
    }

    [Fact]
    public void Empty_values_are_present_empty_strings()
    {
        var text = "landedAt = \nflag = \n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success);
        Assert.Equal(2, result.File!.Elements.Count);
        Assert.Equal("", Assert.IsType<ConfigPair>(result.File.Elements[0]).Value);
        Assert.Equal("", Assert.IsType<ConfigPair>(result.File.Elements[1]).Value);
    }

    [Fact]
    public void Duplicate_keys_preserve_order()
    {
        var text = "curve\n{\n\tkey = 0 320\n\tkey = 1 250\n\tkey = 6 0.001\n}\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success);
        var node = Assert.IsType<ConfigNode>(result.File!.Elements[0]);
        var values = node.GetValues("key");
        Assert.Equal(new[] { "0 320", "1 250", "6 0.001" }, values);
    }

    [Fact]
    public void File_scope_pairs_allowed()
    {
        var text = "ship = My Ship\nversion = 1.12\nPART\n{\n\tpart = foo_1\n}\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        Assert.Equal(3, result.File!.Elements.Count);
        Assert.IsType<ConfigPair>(result.File.Elements[0]);
        Assert.IsType<ConfigPair>(result.File.Elements[1]);
        Assert.IsType<ConfigNode>(result.File.Elements[2]);
    }

    [Fact]
    public void Braces_as_tokens_same_line_as_name()
    {
        var text = "\tMODEL {\n\t\tmodel = Squad/Parts/x\n\t}\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        var model = Assert.IsType<ConfigNode>(result.File!.Elements[0]);
        Assert.Equal("MODEL", model.Name);
        Assert.Single(model.Children);
    }

    [Fact]
    public void Multiple_closing_braces_on_same_line()
    {
        // Two nested nodes closed on one line: } }
        var text = "A\n{\n\tB\n\t{\n\t\tx = 1\n\t} }\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        var a = Assert.IsType<ConfigNode>(result.File!.Elements[0]);
        Assert.Equal("A", a.Name);
        var b = Assert.IsType<ConfigNode>(a.Children[0]);
        Assert.Equal("B", b.Name);
        Assert.Equal("1", Assert.IsType<ConfigPair>(b.Children[0]).Value);
    }

    /// <summary>Plan 1779: a file that ends inside its last top-level block keeps every earlier node and drops that block with one warning naming it and its line.</summary>
    [Fact]
    public void Block_left_open_at_end_of_file_is_dropped_and_earlier_nodes_kept()
    {
        var text = "GOOD_ONE\n{\n\tx = 1\n}\nGOOD_TWO\n{\n\ty = 2\n}\nLAST\n{\n\tname = never\n\tMODULE\n\t{\n\t\tname = inner\n\t}\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        Assert.Equal(new[] { "GOOD_ONE", "GOOD_TWO" }, result.File!.Elements.OfType<ConfigNode>().Select(n => n.Name));
        var dropped = Assert.Single(result.DroppedBlocks);
        Assert.Equal("LAST", dropped.Header);
        Assert.Equal(9, dropped.Line);
        var warning = Assert.Single(result.Diagnostics, d => d.Severity == ConfigDiagnosticSeverity.Warning);
        Assert.Equal(9, warning.Line);
        Assert.Contains("'LAST'", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == ConfigDiagnosticSeverity.Error);
    }

    /// <summary>Plan 1779: a block open at end of file inside another open block drops only the outermost one; its nested blocks go with it, one warning.</summary>
    [Fact]
    public void Only_the_outermost_open_block_is_dropped_when_blocks_nest_at_end_of_file()
    {
        var text = "KEEP\n{\n\tk = v\n}\nOUTER\n{\n\tINNER\n\t{\n\t\tz = 1\n\t}\n\tDEEP\n\t{\n\t\tq = 2\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        Assert.Equal(new[] { "KEEP" }, result.File!.Elements.OfType<ConfigNode>().Select(n => n.Name));
        var dropped = Assert.Single(result.DroppedBlocks);
        Assert.Equal("OUTER", dropped.Header);
        Assert.Equal(5, dropped.Line);
        Assert.Single(result.Diagnostics, d => d.Severity == ConfigDiagnosticSeverity.Warning);
    }

    /// <summary>Plan 1779 (the TweakScale shape): a closing brace hidden by a comment at the last block's end drops that block only.</summary>
    [Fact]
    public void Commented_out_closing_brace_at_end_of_file_drops_the_last_block()
    {
        var text = "@A:NEEDS[X]\n{\n\t@B = 1\n}\n@TWEAK:NEEDS[Y]\n{\n\t@C = 2\n//}\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        Assert.Equal(new[] { "@A:NEEDS[X]" }, result.File!.Elements.OfType<ConfigNode>().Select(n => n.Name));
        Assert.Equal("@TWEAK:NEEDS[Y]", Assert.Single(result.DroppedBlocks).Header);
    }

    /// <summary>
    /// Plan 2108 (owner decision, 2026-11-30; replaces plan 1779's refusal): a nameless block mid-file is skipped, the nodes before and after it
    /// are kept, one warning names its line. Braces nested inside the nameless block go with it; what follows is read normally.
    /// </summary>
    [Fact]
    public void Orphan_opening_brace_mid_file_skips_only_that_block_with_its_nested_braces()
    {
        var result = ConfigParser.Parse("A\n{\n\ta = 1\n}\n{\n\tk = 1\n\tINNER\n\t{\n\t\tq = 2\n\t}\n\t{\n\t\tdeep\n\t}\n}\nB\n{\n\tb = 2\n}\n");
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        Assert.Equal(new[] { "A", "B" }, result.File!.Elements.OfType<ConfigNode>().Select(n => n.Name));
        Assert.Empty(result.DroppedBlocks);
        var skipped = Assert.Single(result.SkippedNamelessBlocks);
        Assert.Equal(5, skipped.Line);
        Assert.Single(result.Diagnostics, d => d.Severity == ConfigDiagnosticSeverity.Warning && d.Line == 5);
        Assert.Equal("2", result.File.Elements.OfType<ConfigNode>().Last().Pairs.Single().Value);
    }

    /// <summary>Plan 2108: a nameless block that never closes cannot be skipped (its end is unknown), so the file is still refused.</summary>
    [Fact]
    public void Unclosed_orphan_block_still_refuses_the_file()
    {
        var result = ConfigParser.Parse("GOOD\n{\n\tx = 1\n}\n{\n\ty = 2\n");
        Assert.False(result.Success);
        Assert.Null(result.File);
    }

    /// <summary>
    /// Plan 1779: a stray closing brace mid-file stays a surplus-brace warning; the file loads as before, nothing is dropped.
    /// A surplus closing brace at the end of the file is a warning too, not an error.
    /// </summary>
    [Fact]
    public void Stray_closing_brace_mid_file_and_at_end_are_only_warnings()
    {
        var result = ConfigParser.Parse("GOOD\n{\n\tx = 1\n}\n}\nAFTER\n{\n\tz = 3\n}\n");
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        Assert.Equal(new[] { "GOOD", "AFTER" }, result.File!.Elements.OfType<ConfigNode>().Select(n => n.Name));
        Assert.Empty(result.DroppedBlocks);
        Assert.Contains(result.Diagnostics, d => d.Message.Contains("Surplus", StringComparison.Ordinal));

        var atEnd = ConfigParser.Parse("GAME\n{\n\tversion = 1\n}\n}\n");
        Assert.True(atEnd.Success, string.Join("; ", atEnd.Diagnostics));
        Assert.True(atEnd.HasWarnings);
        Assert.Contains(atEnd.Diagnostics, d => d.Severity == ConfigDiagnosticSeverity.Warning && d.Message.Contains("Surplus"));
        Assert.Single(atEnd.File!.Elements);
    }

    [Fact]
    public void Nested_depth_nine_supported()
    {
        // Build N0 { N1 { ... N8 { k = v } } }
        var open = string.Concat(Enumerable.Range(0, 9).Select(i => $"N{i}\n{{\n"));
        var close = string.Concat(Enumerable.Repeat("}\n", 9));
        var text = open + "k = v\n" + close;
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));

        ConfigElement el = result.File!.Elements[0];
        for (var i = 0; i < 9; i++)
        {
            var node = Assert.IsType<ConfigNode>(el);
            Assert.Equal($"N{i}", node.Name);
            el = node.Children[0];
        }
        Assert.Equal("v", Assert.IsType<ConfigPair>(el).Value);
    }

    [Fact]
    public void Hash_keys_and_hyphen_node_names()
    {
        var text = "Localization\n{\n\ten-us\n\t{\n\t\t#autoLOC_1 = Hello\n\t}\n}\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        var loc = Assert.IsType<ConfigNode>(result.File!.Elements[0]);
        var en = Assert.IsType<ConfigNode>(loc.Children[0]);
        Assert.Equal("en-us", en.Name);
        var pair = Assert.IsType<ConfigPair>(en.Children[0]);
        Assert.Equal("#autoLOC_1", pair.Key);
        Assert.Equal("Hello", pair.Value);
    }

    [Fact]
    public void Preserves_internal_tabs_in_values()
    {
        var text = "proxy = 0, 0, 0,\t0.06, 0.01, 0.06\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success);
        var v = Assert.IsType<ConfigPair>(result.File!.Elements[0]).Value;
        Assert.Contains('\t', v);
    }

    [Fact]
    public void Indentation_is_not_structural()
    {
        // Child at column zero while parent is open
        var text = "PARENT\n{\nCHILD\n{\nx = 1\n}\n}\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        var parent = Assert.IsType<ConfigNode>(result.File!.Elements[0]);
        var child = Assert.IsType<ConfigNode>(parent.Children[0]);
        Assert.Equal("CHILD", child.Name);
    }

    [Fact]
    public void Empty_key_line_is_tolerated_with_warning()
    {
        // Stock RotorEngine_02 ships a lone `==` line.
        var text = "RESOURCE\n{\nname = LiquidFuel\n==\n}\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        Assert.True(result.HasWarnings);
        var node = Assert.IsType<ConfigNode>(result.File!.Elements[0]);
        Assert.Contains(node.Pairs, p => p.Key == "" && p.Value == "=");
    }

    [Fact]
    public void Bare_token_without_brace_is_tolerated_with_warning()
    {
        // Stock liquidEngineMainsail_v2 has orphaned `fxOriginalOffset`.
        var text = "MODULE\n{\nname = ModuleEngines\nfxOriginalOffset\nmaxThrust = 1500\n}\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        Assert.True(result.HasWarnings);
        var node = Assert.IsType<ConfigNode>(result.File!.Elements[0]);
        Assert.Equal(2, node.Pairs.Count());
        Assert.Equal("1500", node.GetValues("maxThrust").Single());
    }

    [Fact]
    public void Trailing_comma_after_node_is_tolerated()
    {
        // Stock CometDefs uses `},` between sibling nodes.
        var text = "ROOT\n{\nA\n{\nx = 1\n},\nB\n{\ny = 2\n}\n}\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        var root = Assert.IsType<ConfigNode>(result.File!.Elements[0]);
        Assert.Equal(2, root.Nodes.Count());
        Assert.Equal("A", root.Nodes.First().Name);
        Assert.Equal("B", root.Nodes.Skip(1).First().Name);
    }

    /// <summary>Plan 1757: a key with '//' inside a word (a URL) before the '=' is still a pair.</summary>
    [Fact]
    public void Keys_may_contain_double_slash_url_substrings()
    {
        // Modded saves use full assembly identity strings as LoaderInfo keys.
        var text =
            "System.Buffers v4.0.3.0 @SrcCode: https://github.com/dotnet/corefx = True\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        var pair = Assert.IsType<ConfigPair>(result.File!.Elements[0]);
        Assert.Contains("https://", pair.Key, StringComparison.Ordinal);
        Assert.Equal("True", pair.Value);

        var url = ConfigParser.Parse("https://example.com/key = value\n");
        Assert.True(url.Success);
        var urlPair = Assert.IsType<ConfigPair>(Assert.Single(url.File!.Elements));
        Assert.Equal("https://example.com/key", urlPair.Key);
    }

    [Fact]
    public void Node_name_with_trailing_line_comment()
    {
        var text = "ionTailColors// Colors list\n{\n\tchanceWeight = 25\n}\n";
        var result = ConfigParser.Parse(text);
        Assert.True(result.Success, string.Join("; ", result.Diagnostics));
        Assert.Equal("ionTailColors", Assert.IsType<ConfigNode>(result.File!.Elements[0]).Name);
    }
}
