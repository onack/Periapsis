// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Data.Patch.Dialect;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 659: the patch dialect reader (docs/40), one fixture per construct, and the corpus census.</summary>
public sealed class PatchDialect659Tests
{
    private readonly ITestOutputHelper _output;

    public PatchDialect659Tests(ITestOutputHelper output) => _output = output;

    private static DialectFile Read(string text)
    {
        var parsed = ConfigParser.Parse(text);
        Assert.True(parsed.Success, string.Join("; ", parsed.Diagnostics.Select(d => d.ToString())));
        return DialectParser.ParseFile(parsed.File!, "Test/x.cfg");
    }

    private static DialectNode One(string text) => Assert.Single(Read(text).Statements);

    private static DialectValue Value(string body)
    {
        var node = One("@PART[a]\n{\n" + body + "\n}\n");
        return Assert.IsType<DialectValue>(Assert.Single(node.Children));
    }

    [Theory]
    [InlineData("@PART[a]", DialectOp.Edit)]
    [InlineData("+PART[a]", DialectOp.CopyPlus)]
    [InlineData("$PART[a]", DialectOp.CopyDollar)]
    [InlineData("-PART[a]", DialectOp.DeleteMinus)]
    [InlineData("!PART[a]", DialectOp.DeleteBang)]
    [InlineData("%PART[a]", DialectOp.EditOrCreate)]
    [InlineData("&PART[a]", DialectOp.CreateIfAbsent)]
    public void Node_operators(string header, DialectOp op)
    {
        var node = One(header + "\n{\n}\n");
        Assert.Equal(op, node.Op);
        Assert.Equal("PART", node.Target.Type);
        Assert.Equal("a", Assert.Single(node.Target.Name!.Alternatives));
    }

    [Theory]
    [InlineData("@k = 1", DialectOp.Edit)]
    [InlineData("+k = 1", DialectOp.CopyPlus)]
    [InlineData("$k = 1", DialectOp.CopyDollar)]
    [InlineData("-k = 1", DialectOp.DeleteMinus)]
    [InlineData("!k = 1", DialectOp.DeleteBang)]
    [InlineData("%k = 1", DialectOp.EditOrCreate)]
    [InlineData("&k = 1", DialectOp.CreateIfAbsent)]
    [InlineData("k = 1", DialectOp.Add)]
    public void Value_operators(string line, DialectOp op)
    {
        var v = Value(line);
        Assert.Equal(op, v.Op);
        Assert.Equal("k", v.Name);
        Assert.Equal(DialectAssign.Set, v.Assign);
        Assert.Equal("1", v.Value);
    }

    [Fact]
    public void Plain_node_in_a_body_is_an_add_and_a_plain_top_level_node_is_not_a_statement()
    {
        var file = Read("PART\n{\n name = a\n}\n@PART[a]\n{\n MODULE\n {\n  name = M\n }\n}\n");
        Assert.Equal(1, file.PlainTopLevelNodes);
        var node = Assert.Single(file.Statements);
        var child = Assert.IsType<DialectNode>(Assert.Single(node.Children));
        Assert.Equal(DialectOp.Add, child.Op);
        Assert.Equal("MODULE", child.Target.Type);
        // Merged from Gated_plain_top_level_node_is_a_statement: a gated plain top-level node is a statement.
        var gated = One("PART:NEEDS[Mod]\n{\n name = a\n}\n");
        Assert.Equal(DialectOp.Add, gated.Op);
        Assert.NotNull(gated.Needs);
    }

    [Fact]
    public void Name_patterns_exact_wildcard_alternatives()
    {
        var exact = One("@PART[abc]\n{\n}\n").Target.Name!;
        Assert.False(exact.HasWildcard);
        var wild = One("@PART[ab*]\n{\n}\n").Target.Name!;
        Assert.True(wild.HasWildcard);
        var q = One("@PART[a?c]\n{\n}\n").Target.Name!;
        Assert.True(q.HasWildcard);
        var alt = One("@PART[a|b*|c]\n{\n}\n").Target.Name!;
        Assert.Equal(new[] { "a", "b*", "c" }, alt.Alternatives.ToArray());
        Assert.True(alt.HasWildcard);
        Assert.Null(One("@PART:HAS[#x]\n{\n}\n").Target.Name);
    }

    [Fact]
    public void Node_index_and_all()
    {
        var node = One("@MODULE[X],1\n{\n}\n");
        Assert.Equal(1, node.Target.Index);
        Assert.Equal(-1, One("@MODULE[X],-1\n{\n}\n").Target.Index);
        var all = One("@MODULE[X],*\n{\n}\n");
        Assert.True(all.Target.IndexAll);
        Assert.Contains(DialectConstruct.NodeIndexAll, all.Constructs);
    }

    [Fact]
    public void Negated_name_is_unsupported()
    {
        var node = One("@PART[!a]\n{\n}\n");
        Assert.True(node.Target.Name!.Negated);
        Assert.Contains(DialectConstruct.NameNegated, node.Constructs);
        Assert.False(DialectConstructInfo.IsSupported(DialectConstruct.NameNegated));
    }

    [Fact]
    public void Path_across_levels_is_parsed_and_supported()
    {
        var node = One("@PART[a]/MODULE[M]\n{\n @k = 1\n}\n");
        Assert.Equal(2, node.Path.Count);
        Assert.Equal("MODULE", node.Target.Type);
        Assert.Contains(DialectConstruct.NodePath, node.Constructs);
        Assert.Empty(node.Issues);
    }

    [Fact]
    public void Has_clauses_all_kinds_and_separators()
    {
        var node = One("@PART[a]:HAS[@MODULE[M],!MODULE[N]&#k[v],~j[w]]\n{\n}\n");
        var has = node.Target.Has!;
        var clauses = Assert.Single(has.Alternatives);
        Assert.Equal(
            new[] { DialectHasKind.Node, DialectHasKind.NoNode, DialectHasKind.Value, DialectHasKind.NoValue },
            clauses.Select(c => c.Kind).ToArray());
        Assert.Equal("M", clauses[0].Bracket);
        Assert.Equal("v", clauses[2].Bracket);
        Assert.Equal(DialectHasCompare.Equal, clauses[2].Compare);
        Assert.Contains(DialectConstruct.HasNode, node.Constructs);
        Assert.Contains(DialectConstruct.HasNoNode, node.Constructs);
        Assert.Contains(DialectConstruct.HasValue, node.Constructs);
        Assert.Contains(DialectConstruct.HasNoValue, node.Constructs);
    }

    [Fact]
    public void Has_exists_wildcard_or_nested_and_compare()
    {
        var node = One("@PART:HAS[#a,#b[x*],@RESOURCE[R]:HAS[#maxAmount[>0]]|#c]\n{\n}\n");
        var has = node.Target.Has!;
        Assert.Equal(2, has.Alternatives.Count);
        var first = has.Alternatives[0];
        Assert.Equal(DialectHasCompare.Exists, first[0].Compare);
        Assert.Equal(DialectHasCompare.Wildcard, first[1].Compare);
        var nested = first[2].Nested!;
        Assert.Equal(DialectHasCompare.Greater, Assert.Single(Assert.Single(nested.Alternatives)).Compare);
        // Merged from Has_less_compare: the '<' compare.
        var less = One("@PART:HAS[#a[<5]]\n{\n}\n");
        Assert.Equal(DialectHasCompare.Less, Assert.Single(Assert.Single(less.Target.Has!.Alternatives)).Compare);
        Assert.Contains(DialectConstruct.HasOr, node.Constructs);
        Assert.Contains(DialectConstruct.HasNested, node.Constructs);
        Assert.Contains(DialectConstruct.HasValueWildcard, node.Constructs);
        Assert.Contains(DialectConstruct.HasCompare, node.Constructs);
        Assert.Empty(node.Issues);
    }

    [Fact]
    public void Needs_and_or_not()
    {
        var node = One("@PART[a]:NEEDS[A,B&!C|D/Sub]\n{\n}\n");
        var needs = node.Needs!;
        // Plan 2164: ',' and '&' separate groups that must all hold; '|' joins the terms of one group.
        Assert.Equal(3, needs.Alternatives.Count);
        Assert.Equal(new[] { "A" }, needs.Alternatives[0].Select(t => t.Name).ToArray());
        Assert.Equal(new[] { "B" }, needs.Alternatives[1].Select(t => t.Name).ToArray());
        Assert.Equal(new[] { "C", "D/Sub" }, needs.Alternatives[2].Select(t => t.Name).ToArray());
        Assert.True(needs.Alternatives[2][0].Negated);
        Assert.Contains(DialectConstruct.Needs, node.Constructs);
        Assert.Contains(DialectConstruct.NeedsNegated, node.Constructs);
        Assert.Contains(DialectConstruct.NeedsOr, node.Constructs);
        Assert.Contains(DialectConstruct.NeedsPath, node.Constructs);
    }

    [Fact]
    public void Needs_on_a_value_key()
    {
        var v = Value("name:NEEDS[Mod] = X");
        Assert.Equal("name", v.Name);
        Assert.Equal("Mod", Assert.Single(Assert.Single(v.Needs!.Alternatives)).Name);
        Assert.Contains(DialectConstruct.NeedsOnValue, v.Constructs);
        var edit = Value("@TechRequired:NEEDS[!Mod] = start");
        Assert.Equal("TechRequired", edit.Name);
        Assert.True(Assert.Single(Assert.Single(edit.Needs!.Alternatives)).Negated);
    }

    [Theory]
    [InlineData("@PART[a]", DialectPass.Default, DialectConstruct.PassDefault)]
    [InlineData("@PART[a]:FIRST", DialectPass.First, DialectConstruct.PassFirst)]
    [InlineData("@PART[a]:BEFORE[M]", DialectPass.Before, DialectConstruct.PassBefore)]
    [InlineData("@PART[a]:FOR[M]", DialectPass.For, DialectConstruct.PassFor)]
    [InlineData("@PART[a]:AFTER[M]", DialectPass.After, DialectConstruct.PassAfter)]
    [InlineData("@PART[a]:LAST[M]", DialectPass.Last, DialectConstruct.PassLast)]
    [InlineData("@PART[a]:FINAL", DialectPass.Final, DialectConstruct.PassFinal)]
    [InlineData("@PART[a]:NEEDS[X]:after[M]", DialectPass.After, DialectConstruct.PassAfter)]
    public void Passes(string header, DialectPass pass, DialectConstruct construct)
    {
        var node = One(header + "\n{\n}\n");
        Assert.Equal(pass, node.Pass);
        Assert.Contains(construct, node.Constructs);
        if (pass is DialectPass.Before or DialectPass.For or DialectPass.After or DialectPass.Last)
            Assert.Equal("M", Assert.Single(node.PassMods));
    }

    [Fact]
    public void Directive_order_does_not_matter()
    {
        var a = One("@PART[a]:HAS[#x]:NEEDS[M]:FOR[N]\n{\n}\n");
        var b = One("@PART[a]:FOR[N]:NEEDS[M]:HAS[#x]\n{\n}\n");
        Assert.Equal(a.Pass, b.Pass);
        Assert.NotNull(a.Target.Has);
        Assert.NotNull(b.Target.Has);
        Assert.NotNull(a.Needs);
        Assert.NotNull(b.Needs);
    }

    [Fact]
    public void Unknown_directive_is_unsupported()
    {
        var node = One("@PART[a]:WIBBLE[x]\n{\n}\n");
        Assert.Contains(DialectConstruct.UnknownDirective, node.Constructs);
        Assert.False(DialectConstructInfo.IsSupported(DialectConstruct.UnknownDirective));
        var noArg = One("@PART[a]:FOR\n{\n}\n");
        Assert.Contains(DialectConstruct.UnknownDirective, noArg.Constructs);
    }

    [Theory]
    [InlineData("@k *= 2", DialectAssign.Multiply)]
    [InlineData("@k /= 2", DialectAssign.Divide)]
    [InlineData("@k += 2", DialectAssign.Add)]
    [InlineData("@k -= 2", DialectAssign.Subtract)]
    public void Arithmetic(string line, DialectAssign assign)
    {
        var v = Value(line);
        Assert.Equal(assign, v.Assign);
        Assert.Equal("k", v.Name);
        Assert.Equal(line[0] == '%' ? DialectOp.EditOrCreate : DialectOp.Edit, v.Op);
    }

    [Fact]
    public void Regex_replace_splits_pattern_and_replacement()
    {
        var v = Value("@k ^= :foo(.*):bar$1:");
        Assert.Equal(DialectAssign.RegexReplace, v.Assign);
        Assert.Equal("foo(.*)", v.RegexPattern);
        Assert.Equal("bar$1", v.RegexReplacement);
        Assert.Contains(DialectConstruct.RegexReplace, v.Constructs);
        var bad = Value("@k ^= x");
        Assert.Contains(DialectConstruct.Malformed, bad.Constructs);
    }

    [Fact]
    public void Power_is_supported_rename_and_hash_node_are_recognised()
    {
        // Plan 2332 slice I: '!=' is a power, pinned by the realism set's cache (heat shield mass and ablator).
        var v = Value("@k != 2");
        Assert.Equal(DialectAssign.Power, v.Assign);
        Assert.True(DialectConstructInfo.IsSupported(DialectConstruct.ArithPower));
        Assert.Empty(v.Issues);
        var r = Value("|_ = New");
        Assert.Equal(DialectOp.Rename, r.Op);
        Assert.Contains(DialectConstruct.Rename, r.Constructs);
        var node = One("@PART[a]\n{\n #@X[y]/MODULE[z] { }\n}\n");
        var hash = Assert.IsType<DialectNode>(Assert.Single(node.Children));
        Assert.Contains(DialectConstruct.HashNode, hash.Constructs);
        Assert.True(DialectConstructInfo.IsSupported(DialectConstruct.HashNode));
        Assert.True(hash.IsHashCopy && hash.HashAbsolute);
        Assert.Empty(hash.Issues);
    }

    [Fact]
    public void Value_index_and_array_index()
    {
        var a = Value("@k,1 = x");
        Assert.Equal("k", a.Name);
        Assert.Equal(1, a.Index);
        var all = Value("@k,* = x");
        Assert.True(all.IndexAll);
        var arr = Value("@k[2] = x");
        Assert.Equal("2", arr.ArrayIndex);
        Assert.Equal("k", arr.Name);
        var both = Value("@k,1[0,;] = x");
        Assert.Equal(1, both.Index);
        Assert.Equal("0,;", both.ArrayIndex);
        Assert.Contains(DialectConstruct.ValueArrayIndex, both.Constructs);
        Assert.Contains(DialectConstruct.ValueIndex, both.Constructs);
    }

    [Fact]
    public void Variable_references_are_found_and_supported_since_plan_660()
    {
        var v = Value("@k += #$../RESOURCE[Oxidizer]/maxAmount$");
        var r = Assert.Single(v.References);
        Assert.Equal("../RESOURCE[Oxidizer]/maxAmount", r.Raw);
        Assert.Equal(new[] { "..", "RESOURCE[Oxidizer]", "maxAmount" }, r.Path.ToArray());
        Assert.Contains(DialectConstruct.VariableReference, v.Constructs);
        Assert.True(DialectConstructInfo.IsSupported(DialectConstruct.VariableReference));
        Assert.Empty(v.Issues);
        var two = Value("k = a#$x$b#$y$");
        Assert.Equal(2, two.References.Count);
    }

    [Fact]
    public void Nested_statements_keep_order_and_lines()
    {
        var node = One("@PART[a]\n{\n @mass = 2\n @MODULE[M]\n {\n  @k = 1\n }\n -MODULE[N]\n {\n }\n}\n");
        Assert.Equal(3, node.Children.Count);
        Assert.IsType<DialectValue>(node.Children[0]);
        Assert.Equal(DialectOp.Edit, node.Children[1].Op);
        Assert.Equal(DialectOp.DeleteMinus, node.Children[2].Op);
        Assert.Equal(1, node.Line);
        Assert.Equal(3, node.Children[0].Line);
        Assert.Equal(4, node.Children[1].Line);
    }

    [Fact]
    public void Malformed_header_does_not_throw()
    {
        foreach (var header in new[] { "@", "@PART[a", "@PART[a]x", "@PART[a],x", "@/PART", "@PART:HAS[MODULE[M]]" })
        {
            var node = One(header + "\n{\n}\n");
            Assert.Contains(DialectConstruct.Malformed, node.Constructs);
        }
    }

    [Fact]
    public void Census_counts_synthetic_database()
    {
        var root = Path.Combine(TestTemp.Root, "periapsis-659-" + Guid.NewGuid().ToString("N"));
        try
        {
            var gameData = Path.Combine(root, "GameData");
            Directory.CreateDirectory(Path.Combine(gameData, "Mod"));
            Directory.CreateDirectory(Path.Combine(gameData, "Squad"));
            File.WriteAllText(Path.Combine(gameData, "Squad", "s.cfg"), "@PART[a]\n{\n @mass = 1\n}\n");
            File.WriteAllText(Path.Combine(gameData, "Mod", "a.cfg"), "PART\n{\n name = p\n}\n@PART[p]:NEEDS[X]:FINAL\n{\n @mass *= 2\n @MODULE[M]\n {\n  @k = #$a$\n }\n}\n@PART[q]\n{\n %k = 1\n}\n");
            File.WriteAllText(Path.Combine(gameData, "Mod", "b.cfg"), "RESOURCE_DEFINITION\n{\n name = R\n}\n");
            var db = ConfigDatabase.Build(gameData, applyPatches: false);
            var census = DialectCensus.Run(db, f => !f.RelativePath.StartsWith("Squad/", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(2, census.CfgFiles);
            Assert.Equal(1, census.PatchFiles);
            Assert.Equal(1, census.PatchFilesParsed);
            Assert.Equal(2, census.TopLevelStatements);
            Assert.Equal(3, census.NodeStatements);
            Assert.Equal(3, census.ValueStatements);
            Assert.Equal(2, census.StatementsFullySupported);
            Assert.Equal(1, census.Uses[DialectConstruct.VariableReference]);
            Assert.Equal(2, census.PlainTopLevelNodes);
            Assert.Contains("VariableReference", census.ToReport());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    /// <summary>
    /// The corpus acceptance: every non-stock cfg of the modded copy (<c>PERIAPSIS_MOD_CORPUS</c>) reads, every patch
    /// statement is classified. Prints the census. Skipped without a modded copy.
    /// </summary>
    [Trait("Tier", "Install")]
    [ModFact]
    public void Corpus_every_patch_file_parses()
    {
        var root = ModTier.RootRequired();
        // The census reads the files as written: applying the patches (plan 660) would turn the 6 gated plain nodes into plain nodes.
        var db = ConfigDatabase.Build(Path.Combine(root, "GameData"), applyPatches: false);
        var census = DialectCensus.Run(db, f => !ModFolderReport.IsStockFolder(f.RelativePath.Split('/')[0]) && f.RelativePath.Contains('/'));
        _output.WriteLine(census.ToReport());
        // No file is refused. TweakScale's patches/Squad/Science.cfg has a block with no name (a `{ ... }` after a complete
        // `#@TWEAKSCALEBEHAVIOR[Science]/MODULE[TweakScale] { }` line, Magnetometer): the reader skips that block and keeps the rest of the file
        // (plan 2108, ConfigParserTests.Orphan_opening_brace_mid_file_skips_only_that_block).
        var refused = db.Files.Where(f => !ModFolderReport.IsStockFolder(f.RelativePath.Split('/')[0]) && f.RelativePath.Contains('/') && !f.Parsed)
            .Select(f => f.RelativePath).Order(StringComparer.Ordinal).ToList();
        Assert.Empty(refused);
        Assert.Equal(0, census.CfgFilesFailed);
        var science = db.Files.Single(f => f.RelativePath == "TweakScale/patches/Squad/Science.cfg");
        Assert.True(science.Parsed);
        Assert.NotEmpty(science.SkippedNamelessBlocks);
        Assert.True(census.PatchFiles > 0);
        Assert.Equal(census.PatchFiles, census.PatchFilesParsed);
        Assert.Equal(0, census.Uses.GetValueOrDefault(DialectConstruct.Malformed));
    }
}
