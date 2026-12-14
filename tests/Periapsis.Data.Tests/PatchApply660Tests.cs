// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Data.Patch.Dialect;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 660: the patch dialect applied to a config database (docs/40 §10): one fixture per operator, selector, pass and gate, then the corpus.</summary>
public sealed class PatchApply660Tests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-660-" + Guid.NewGuid().ToString("N"));

    public PatchApply660Tests(ITestOutputHelper output) => _output = output;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    private ConfigDatabase Db(params (string Path, string Text)[] files)
    {
        foreach (var (path, text) in files)
        {
            var full = Path.Combine(_root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }
        return ConfigDatabase.Build(_root);
    }

    private static ConfigNode Part(ConfigDatabase db, string name) =>
        db.TopLevel("PART").Select(n => n.Node).Single(n => n.Pairs.Any(p => p.Key == "name" && p.Value == name));

    private static string? Val(ConfigNode n, string key) => n.Pairs.FirstOrDefault(p => p.Key == key)?.Value;

    private static string[] Vals(ConfigNode n, string key) => n.GetValues(key).ToArray();

    private const string BaseParts =
        "PART\n{\n name = a\n mass = 2\n cost = 100\n tags = x, y, z\n k = 1\n k = 2\n k = 3\n MODULE\n {\n  name = M1\n  v = 5\n }\n MODULE\n {\n  name = M2\n  v = 6\n }\n RESOURCE\n {\n  name = R1\n  amount = 10\n }\n}\n" +
        "PART\n{\n name = b\n mass = 4\n}\n";

    [Fact]
    public void Edit_value_and_arithmetic()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg", "@PART[a]\n{\n @mass = 3\n @cost *= 1.5\n @cost += 10\n @cost -= 1\n @cost /= 2\n}\n"));
        var a = Part(db, "a");
        Assert.Equal("3", Val(a, "mass"));
        Assert.Equal("79.5", Val(a, "cost"));
        Assert.Equal("4", Val(Part(db, "b"), "mass"));
        Assert.Equal(0, db.PatchReport.UnexplainedSkips);
    }

    [Fact]
    public void Value_index_and_array_index()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg", "@PART[a]\n{\n @k,1 = 20\n @k,-1 = 30\n @tags[1] = Q\n @tags[2] *= 1\n}\n"));
        var a = Part(db, "a");
        Assert.Equal(new[] { "1", "20", "30" }, Vals(a, "k"));
        // Plan 2201: the replaced element takes its white space with it, as the original patcher's cache writes it (docs/40 §10).
        Assert.Equal("x,Q, z", Val(a, "tags"));
        Assert.Contains(db.PatchReport.Skips, s => s.Reason == "NotApplied:NonNumericArithmetic");
        Assert.Equal(0, db.PatchReport.UnexplainedSkips);
    }

    [Fact]
    public void Regex_replace()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg", "@PART[a]\n{\n @tags ^= :(\\w), :$1;:\n}\n"));
        Assert.Equal("x;y;z", Val(Part(db, "a"), "tags"));
    }

    [Fact]
    public void Value_create_delete_and_unindexed_delete_removes_all()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg", "@PART[a]\n{\n %mass = 9\n %new = 1\n &new = 2\n &other = 3\n !k = x\n !cost,0 = x\n added = 7\n}\n"));
        var a = Part(db, "a");
        Assert.Equal("9", Val(a, "mass"));
        Assert.Equal(new[] { "1" }, Vals(a, "new"));
        Assert.Equal("3", Val(a, "other"));
        Assert.Empty(Vals(a, "k"));
        Assert.Null(Val(a, "cost"));
        Assert.Equal("7", Val(a, "added"));
    }

    [Fact]
    public void Node_edit_delete_copy_insert()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg",
            "@PART[a]\n{\n @MODULE[M1]\n {\n  @v = 50\n }\n !MODULE[M2] {}\n +RESOURCE[R1]\n {\n  @name = R2\n  @amount = 4\n }\n MODULE\n {\n  name = M3\n }\n}\n"));
        var a = Part(db, "a");
        var modules = a.Nodes.Where(n => n.Name == "MODULE").Select(n => Val(n, "name")).ToArray();
        Assert.Equal(new[] { "M1", "M3" }, modules);
        Assert.Equal("50", Val(a.Nodes.First(n => Val(n, "name") == "M1"), "v"));
        var resources = a.Nodes.Where(n => n.Name == "RESOURCE").ToList();
        Assert.Equal(2, resources.Count);
        Assert.Equal("R2", Val(resources[1], "name"));
        Assert.Equal("4", Val(resources[1], "amount"));
        Assert.Equal("10", Val(resources[0], "amount"));
    }

    [Fact]
    public void Node_edit_or_create_and_create_if_absent()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg",
            "@PART[a]\n{\n %MODULE[M1]\n {\n  @v = 7\n }\n %MODULE[M9]\n {\n  v = 1\n }\n &RESOURCE[R1]\n {\n  amount = 99\n }\n &RESOURCE[R5]\n {\n  amount = 5\n }\n}\n"));
        var a = Part(db, "a");
        var names = a.Nodes.Where(n => n.Name == "MODULE").Select(n => Val(n, "name")).ToArray();
        Assert.Equal(new[] { "M1", "M2", "M9" }, names);
        Assert.Equal("7", Val(a.Nodes.First(n => Val(n, "name") == "M1"), "v"));
        var r = a.Nodes.Where(n => n.Name == "RESOURCE").ToList();
        Assert.Equal(2, r.Count);
        Assert.Equal("10", Val(r[0], "amount"));
        Assert.Equal("R5", Val(r[1], "name"));
    }

    [Fact]
    public void Top_level_copy_delete_create()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg",
            "+PART[a]\n{\n @name = c\n @mass = 11\n}\n-PART[b] {}\n%PART[d]\n{\n mass = 1\n}\n&PART[a]\n{\n mass = 77\n}\n"));
        var names = db.TopLevel("PART").Select(n => Val(n.Node, "name")).ToArray();
        Assert.Equal(new[] { "a", "c", "d" }, names);
        Assert.Equal("11", Val(Part(db, "c"), "mass"));
        Assert.Equal("2", Val(Part(db, "a"), "mass"));
        Assert.Equal("1", Val(Part(db, "d"), "mass"));
        Assert.Equal("c", Val(Part(db, "c"), "name"));
    }

    [Fact]
    public void Names_wildcard_alternatives_index()
    {
        var db = Db(("Mod/p.cfg", "PART\n{\n name = tank1\n}\nPART\n{\n name = tank2\n}\nPART\n{\n name = pod\n}\nPART\n{\n name = other\n}\n"),
            ("Mod/q.cfg", "@PART[tank*]\n{\n w = 1\n}\n@PART[pod|other]\n{\n alt = 1\n}\n@PART[t?nk2]\n{\n q = 1\n}\n@PART[*],3\n{\n last = 1\n}\n@PART[tank*],0\n{\n first = 1\n}\n"));
        Assert.Equal("1", Val(Part(db, "tank1"), "w"));
        Assert.Equal("1", Val(Part(db, "tank2"), "w"));
        Assert.Null(Val(Part(db, "pod"), "w"));
        Assert.Equal("1", Val(Part(db, "pod"), "alt"));
        Assert.Equal("1", Val(Part(db, "other"), "alt"));
        Assert.Equal("1", Val(Part(db, "tank2"), "q"));
        Assert.Null(Val(Part(db, "tank1"), "q"));
        Assert.Equal("1", Val(Part(db, "other"), "last"));
        Assert.Equal("1", Val(Part(db, "tank1"), "first"));
        Assert.Null(Val(Part(db, "tank2"), "first"));
    }

    [Fact]
    public void Has_clauses()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg",
            "@PART[*]:HAS[@MODULE[M1]]\n{\n h1 = 1\n}\n@PART[*]:HAS[!MODULE[M1]]\n{\n h2 = 1\n}\n@PART[*]:HAS[#mass[4]]\n{\n h3 = 1\n}\n@PART[*]:HAS[~mass[4]]\n{\n h4 = 1\n}\n" +
            "@PART[*]:HAS[@MODULE[M*]:HAS[#v[5]]]\n{\n h5 = 1\n}\n@PART[*]:HAS[#mass[4]|#cost]\n{\n h6 = 1\n}\n@PART[*]:HAS[#mass,#cost]\n{\n h7 = 1\n}\n@PART[*]:HAS[#name[t*]]\n{\n h8 = 1\n}\n"));
        var a = Part(db, "a");
        var b = Part(db, "b");
        Assert.Equal("1", Val(a, "h1"));
        Assert.Null(Val(b, "h1"));
        Assert.Equal("1", Val(b, "h2"));
        Assert.Null(Val(a, "h2"));
        Assert.Equal("1", Val(b, "h3"));
        Assert.Equal("1", Val(a, "h4"));
        Assert.Equal("1", Val(a, "h5"));
        Assert.Null(Val(b, "h5"));
        Assert.Equal("1", Val(a, "h6"));
        Assert.Equal("1", Val(b, "h6"));
        Assert.Equal("1", Val(a, "h7"));
        Assert.Null(Val(b, "h7"));
        Assert.Null(Val(a, "h8"));
    }

    [Fact]
    public void Needs_folders_dlls_negation_or_and_for_names()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Mod B"));
        File.WriteAllBytes(Path.Combine(_root, "Patcher.4.2.3.dll"), new byte[] { 0 });
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg",
            "@PART[a]:NEEDS[ModB]\n{\n n1 = 1\n}\n@PART[a]:NEEDS[Absent]\n{\n n2 = 1\n}\n@PART[a]:NEEDS[!Absent]\n{\n n3 = 1\n}\n@PART[a]:NEEDS[Absent|Patcher]\n{\n n4 = 1\n}\n" +
            "@PART[a]:NEEDS[ModB&Absent]\n{\n n5 = 1\n}\n@PART[a]:NEEDS[ModB,Patcher]\n{\n n6 = 1\n}\n@PART[a]:NEEDS[Tag]\n{\n n7 = 1\n}\n@PART[a]:FOR[Tag]\n{\n f1 = 1\n}\n" +
            "@PART[a]\n{\n @mass:NEEDS[Absent] = 100\n %m2:NEEDS[ModB] = 8\n MODULE:NEEDS[Absent]\n {\n  name = G\n }\n}\n"));
        var a = Part(db, "a");
        Assert.Equal("1", Val(a, "n1"));
        Assert.Null(Val(a, "n2"));
        Assert.Equal("1", Val(a, "n3"));
        Assert.Equal("1", Val(a, "n4"));
        Assert.Null(Val(a, "n5"));
        Assert.Equal("1", Val(a, "n6"));
        Assert.Equal("1", Val(a, "n7"));
        Assert.Equal("2", Val(a, "mass"));
        Assert.Equal("8", Val(a, "m2"));
        Assert.DoesNotContain(a.Nodes, n => Val(n, "name") == "G");
        Assert.True(db.PatchReport.GateClosed >= 2);
    }

    [Fact]
    public void Needs_inside_plain_nodes()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Here"));
        var db = Db(("Mod/p.cfg", "PART\n{\n name = a\n mass:NEEDS[Here] = 1\n cost:NEEDS[Gone] = 2\n MODULE:NEEDS[Here]\n {\n  name = Kept\n }\n MODULE:NEEDS[Gone]\n {\n  name = Dropped\n }\n}\nPART:NEEDS[Gone]\n{\n name = z\n}\nPART:NEEDS[Here]\n{\n name = y\n}\n"));
        var a = Part(db, "a");
        Assert.Equal("1", Val(a, "mass"));
        Assert.Null(Val(a, "cost"));
        Assert.Equal(new[] { "Kept" }, a.Nodes.Select(n => Val(n, "name")).ToArray());
        Assert.Equal(new[] { "a", "y" }, db.TopLevel("PART").Select(n => Val(n.Node, "name")).ToArray());
    }

    [Fact]
    public void Passes_run_in_documented_order()
    {
        // Each patch appends its tag to 'order'; the files are in an order that would give the wrong result if the file order alone decided.
        var db = Db(("Mod/p.cfg", "PART\n{\n name = a\n}\n"), ("Mod/z.cfg",
            "@PART[a]:FINAL\n{\n order = final\n}\n@PART[a]:AFTER[Beta]\n{\n order = afterBeta\n}\n@PART[a]:FOR[Beta]\n{\n order = forBeta\n}\n@PART[a]:BEFORE[Beta]\n{\n order = beforeBeta\n}\n" +
            "@PART[a]:FOR[Alpha]\n{\n order = forAlpha\n}\n@PART[a]:LAST[Alpha]\n{\n order = lastAlpha\n}\n@PART[a]\n{\n order = default\n}\n@PART[a]:FIRST\n{\n order = first\n}\n"));
        var a = Part(db, "a");
        Assert.Equal(new[] { "first", "default", "forAlpha", "beforeBeta", "forBeta", "afterBeta", "lastAlpha", "final" }, Vals(a, "order"));
    }

    [Fact]
    public void Later_patches_see_earlier_results_and_files_run_in_path_order()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/a.cfg", "@PART[a]\n{\n @mass *= 10\n}\n"), ("Mod/b.cfg", "@PART[a]\n{\n @mass += 1\n}\n"));
        Assert.Equal("21", Val(Part(db, "a"), "mass"));
    }

    [Fact]
    public void Unsupported_constructs_are_skipped_and_reported_with_file_and_line()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg",
            "@PART[a]\n{\n @mass = 5\n @cost != 3\n}\n@PART[a]/MODULE[M1]\n{\n @v = 1\n}\n@PART[a]:HAS[#mass[>1]]\n{\n x = 1\n}\n@PART[!a]\n{\n y = 1\n}\n" +
            "@PART[b]\n{\n @MODULE[Nope]:NEEDS[Absent]\n {\n  @v = 1\n  @w = #$@PART[a]/mass$\n }\n @mass = 9\n}\n"));
        var a = Part(db, "a");
        Assert.Equal("5", Val(a, "mass"));
        // Plan 2332 slice I: '!=' is a power (BaseParts' cost 100, cubed).
        Assert.Equal("1000000", Val(a, "cost"));
        // Plan 1442: the path (line 6) and the numeric :HAS (line 10) are applied now.
        Assert.Equal("1", Val(a, "x"));
        Assert.Equal("1", Val(a.Nodes.First(n => Val(n, "name") == "M1"), "v"));
        Assert.Null(Val(Part(db, "b"), "y"));
        Assert.Equal("9", Val(Part(db, "b"), "mass"));
        var skips = db.PatchReport.Skips;
        Assert.Contains(skips, s => s.Reason == "Unsupported:NameNegated" && s.Line == 14);
        Assert.Single(skips);
        Assert.Equal(0, db.PatchReport.UnexplainedSkips);
        Assert.Equal(1, db.PatchReport.StatementsSkipped);
    }

    [Fact]
    public void Power_squares_a_diameter_as_the_heat_shield_patches_do()
    {
        // Plan 2332 slice I: the realism set's cache holds 0.625^2 x 0.0125 for the 0.625 m shield's mass.
        var db = Db(("Mod/p.cfg", "PART\n{\n name = a\n d = 0.625\n k = 0.0125\n}\n"),
            ("Mod/q.cfg", "@PART[a]\n{\n %mass = #$d$\n @mass != 2\n @mass *= #$k$\n}\n"));
        Assert.Equal("0.0048828125", Val(Part(db, "a"), "mass"));
    }

    [Fact]
    public void A_hash_text_template_substitutes_its_references_and_drops_the_hash()
    {
        // Plan 2332 slice I: '@title = #Lunar-rated Heat Shield ($heatShieldDiameter$m)' is 'Lunar-rated Heat Shield (0.625m)' in the realism set's cache.
        var db = Db(("Mod/p.cfg", "PART\n{\n name = a\n d = 0.625\n title = x\n}\n"),
            ("Mod/q.cfg", "@PART[a]\n{\n @title = #Shield ($d$m) $/name$\n}\n"));
        Assert.Equal("Shield (0.625m) a", Val(Part(db, "a"), "title"));
    }

    [Fact]
    public void A_regex_edit_reads_a_whole_localisation_key_as_its_text()
    {
        // Plan 2332 slice I: '%description = #key' then '^= :$: more:' gives the text with 'more' appended, as the cache has it; an unknown key stays.
        var db = Db(("Loc/en-us.cfg", "Localization\n{\n en-us\n {\n  #k1 = Some text.\n }\n}\n"),
            ("Mod/p.cfg", "PART\n{\n name = a\n description = #k1\n title = #k2\n tag = #k1\n}\n"),
            ("Mod/q.cfg", "@PART[a]\n{\n @description ^= :$: More.:\n @title ^= :$: More.:\n}\n"));
        var a = Part(db, "a");
        Assert.Equal("Some text. More.", Val(a, "description"));
        Assert.Equal("#k2 More.", Val(a, "title"));
        Assert.Equal("#k1", Val(a, "tag"));
    }

    [Fact]
    public void Rename_a_nested_node_and_refuse_a_top_level_one()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg", "@PART[a]\n{\n @MODULE[M1]\n {\n  |_ = Renamed\n }\n}\n@PART[b]\n{\n |_ = Nope\n}\n"));
        Assert.Equal(new[] { "Renamed", "MODULE", "RESOURCE" }, Part(db, "a").Nodes.Select(n => n.Name).ToArray());
        Assert.Equal("M1", Val(Part(db, "a").Nodes.First(), "name"));
        Assert.Contains(db.PatchReport.Skips, s => s.Reason == "NotApplied:RenameTopLevel");
    }

    [Fact]
    public void Value_copy_appends_the_edited_value_and_keeps_the_original()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg", "@PART[a]\n{\n +mass *= 2\n $k,1 += 10\n}\n"));
        Assert.Equal(new[] { "2", "4" }, Vals(Part(db, "a"), "mass"));
        Assert.Equal(new[] { "1", "2", "3", "12" }, Vals(Part(db, "a"), "k"));
    }

    [Fact]
    public void Hash_node_copy_relative_and_absolute()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg",
            "@PART[a]\n{\n #/MODULE[M2]\n {\n  @v = 60\n }\n}\n@PART[b]\n{\n #@PART[a]/MODULE[M1] { }\n #@PART[zzz]/MODULE[M1] { }\n}\n"));
        var mods = Part(db, "a").Nodes.Where(n => n.Name == "MODULE").ToList();
        Assert.Equal(3, mods.Count);
        Assert.Equal("M2", Val(mods[2], "name"));
        Assert.Equal("60", Val(mods[2], "v"));
        Assert.Equal("6", Val(mods[1], "v"));
        var b = Part(db, "b").Nodes.Single(n => n.Name == "MODULE");
        Assert.Equal("M1", Val(b, "name"));
        Assert.Contains(db.PatchReport.Skips, s => s.Reason == "NotApplied:HashSourceMissing");
    }

    [Fact]
    public void Path_headers_edit_delete_and_create_in_the_node_the_path_reaches()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg",
            "@PART[a]/MODULE[M2]\n{\n @v = 60\n}\n!PART[a]/RESOURCE[R1] { }\n@PART[b]/MODULE[Nothing] { @v = 1 }\n@PART[a]\n{\n @MODULE[M1]/SUB[x]\n {\n  @q = 1\n }\n}\n"));
        var a = Part(db, "a");
        Assert.Equal("60", Val(a.Nodes.First(n => Val(n, "name") == "M2"), "v"));
        Assert.DoesNotContain(a.Nodes, n => n.Name == "RESOURCE");
        Assert.Empty(db.PatchReport.Skips);
    }

    [Fact]
    public void Numeric_has_compares_and_comma_lists()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg",
            "@PART[*]:HAS[#mass[>3]]\n{\n gt = 1\n}\n@PART[*]:HAS[#mass[<3]]\n{\n lt = 1\n}\n@PART[*]:HAS[~mass[>3]]\n{\n notgt = 1\n}\n@PART[*]:HAS[#mass[>1],#cost[100]]\n{\n both = 1\n}\n@PART[*]:HAS[#mass[>abc]]\n{\n bad = 1\n}\n"));
        Assert.Null(Val(Part(db, "a"), "gt"));
        Assert.Equal("1", Val(Part(db, "b"), "gt"));
        Assert.Equal("1", Val(Part(db, "a"), "lt"));
        Assert.Null(Val(Part(db, "b"), "lt"));
        Assert.Equal("1", Val(Part(db, "a"), "notgt"));
        Assert.Null(Val(Part(db, "b"), "notgt"));
        Assert.Equal("1", Val(Part(db, "a"), "both"));
        Assert.Null(Val(Part(db, "b"), "both"));
        Assert.Null(Val(Part(db, "a"), "bad"));
    }

    [Fact]
    public void Insert_with_an_index_goes_in_front_of_that_element()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg", "@PART[a]\n{\n MODULE,0\n {\n  name = M0\n }\n k,1 = ins\n}\n"));
        var a = Part(db, "a");
        Assert.Equal("M0", Val(a.Nodes.First(), "name"));
        Assert.Equal(new[] { "1", "ins", "2", "3" }, Vals(a, "k"));
    }

    [Fact]
    public void Variable_references_read_the_tree_as_it_is_now()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg",
            "@PART[a]\n{\n %total = #$RESOURCE[R1]/amount$\n @total += #$mass$\n TMP\n {\n  v = #$../cost$\n }\n MODULE\n {\n  name = M7\n  w = #$../TMP/v$\n  z = #$@PART[b]/mass$\n  bad = #$../nothing$\n }\n" +
            " @mass = #$@PART[b]/mass$\n label = x#$mass$y\n @k,1 = #$k,2$\n}\n"));
        var a = Part(db, "a");
        Assert.Equal("12", Val(a, "total"));
        Assert.Equal("100", Val(a.Nodes.First(n => n.Name == "TMP"), "v"));
        var m7 = a.Nodes.First(n => Val(n, "name") == "M7");
        Assert.Equal("100", Val(m7, "w"));
        Assert.Equal("4", Val(m7, "z"));
        Assert.Null(Val(m7, "bad"));
        Assert.Equal("4", Val(a, "mass"));
        Assert.Equal("x4y", Val(a, "label"));
        Assert.Equal(new[] { "1", "3", "3" }, Vals(a, "k"));
        var skip = Assert.Single(db.PatchReport.Skips);
        Assert.Equal("NotApplied:ReferenceUnresolved", skip.Reason);
        Assert.Equal(0, db.PatchReport.UnexplainedSkips);
    }

    /// <summary>Plan 2164: every reference form the fuel-switch patches use, from inside a temporary node a statement creates (the node is not yet in the part).</summary>
    [Fact]
    public void References_from_a_temporary_node_read_the_part_the_node_and_its_siblings()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg",
            "@PART[a]\n{\n TMP\n {\n  %LF = #$../RESOURCE[R1]/amount$\n  %cap = #$../RESOURCE[R1]/amount$\n  @cap += #$../RESOURCE[R1]/amount$\n  %mass1 = #$LF$\n  @mass1 *= 0.5\n" +
            "  %mass2 = #$mass1$\n  @mass2 += #$mass1$\n }\n MODULE\n {\n  name = M7\n  amounts = #$../TMP/LF$,$../TMP/cap$;$../TMP/mass2$\n  base = #$../mass$\n }\n !TMP {}\n}\n"));
        var a = Part(db, "a");
        var m7 = a.Nodes.First(n => Val(n, "name") == "M7");
        Assert.Equal("10,20;10", Val(m7, "amounts"));
        Assert.Equal("2", Val(m7, "base"));
        Assert.DoesNotContain(a.Nodes, n => n.Name == "TMP");
        Assert.Empty(db.PatchReport.Skips);
    }

    /// <summary>Plan 2164: <c>NEEDS[A|B&amp;!C]</c> is (A or B) and not C: '|' binds tighter than '&amp;', so a negated term that fails closes the gate whatever A and B say.</summary>
    [Fact]
    public void Needs_or_binds_tighter_than_and()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg",
            "@PART[a]:NEEDS[Mod|Absent&!Mod]\n{\n g1 = 1\n}\n@PART[a]:NEEDS[Mod|Absent&!Absent]\n{\n g2 = 1\n}\n@PART[a]:NEEDS[Absent|Other&!Absent]\n{\n g3 = 1\n}\n" +
            "@PART[a]:NEEDS[!Absent,Mod|Absent]\n{\n g4 = 1\n}\n"));
        var a = Part(db, "a");
        Assert.Null(Val(a, "g1"));
        Assert.Equal("1", Val(a, "g2"));
        Assert.Null(Val(a, "g3"));
        Assert.Equal("1", Val(a, "g4"));
    }

    [Fact]
    public void A_leading_slash_in_a_reference_starts_at_the_part()
    {
        // Plan 2106: B9 Aerospace's `#$/MODULE[x]/key$` and `#$/mass$` read from the top-level node, from inside a nested node or a module.
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg",
            "@PART[a]\n{\n MODULE\n {\n  name = M8\n  area = 6\n }\n RESOURCE\n {\n  name = R9\n  ratio = #$/MODULE[M8]/area$\n }\n @MODULE[M8]\n {\n  heat = #$/mass$\n }\n}\n"));
        var a = Part(db, "a");
        Assert.Equal("6", Val(a.Nodes.First(n => Val(n, "name") == "R9"), "ratio"));
        Assert.Equal("2", Val(a.Nodes.First(n => Val(n, "name") == "M8"), "heat"));
        Assert.Empty(db.PatchReport.Skips);
    }

    [Fact]
    public void Zero_match_statements_are_listed()
    {
        var db = Db(("Mod/p.cfg", BaseParts), ("Mod/q.cfg", "@PART[nothing]\n{\n @mass = 1\n}\n"));
        Assert.Equal(1, db.PatchReport.ZeroMatch);
        Assert.Contains("Mod/q.cfg:1", db.PatchReport.ZeroMatchList[0]);
    }

    [Fact]
    public void No_patches_leaves_the_database_alone()
    {
        var db = Db(("Mod/p.cfg", BaseParts));
        Assert.Equal(0, db.PatchReport.Statements);
        Assert.Empty(db.PatchReport.Skips);
        Assert.Equal("2", Val(Part(db, "a"), "mass"));
        var unpatched = ConfigDatabase.Build(_root, applyPatches: false);
        Assert.Same(PatchReport.Empty, unpatched.PatchReport);
    }

    // The oracle comparison against the original patcher's cache moved to PatchOracle669Tests (plan 669, docs/40 §11).

    /// <summary>
    /// The patch step at boot (plan 660) leaves the stock database untouched. Plan 2218: the cost measurement this test also printed (three timed builds
    /// of the stock install and of the modded copy, about 110 s) is gone; measure it with the harness.
    /// </summary>
    [Fact]
    public void Mm_patch_loop_repeats_the_body_while_the_has_holds()
    {
        // Plan 2332 slice M: @v += 1 runs once per round, so v = 0 gives five rounds (v = 1 .. 5); the :HAS then fails and the loop node is gone.
        var db = Db(("Mod/p.cfg", "PART\n{\n name = a\n v = 0\n}\n"),
            ("Mod/q.cfg", "@PART[a]:HAS[#v[<5]]\n{\n @v += 1\n MM_PATCH_LOOP\n {\n }\n}\n"));
        var a = Part(db, "a");
        Assert.Equal("5", Val(a, "v"));
        Assert.DoesNotContain(a.Nodes, n => n.Name == "MM_PATCH_LOOP");
        Assert.Equal(5, db.PatchReport.LoopRounds);
        Assert.Empty(db.PatchReport.LoopCapped);
        Assert.Equal(0, db.PatchReport.UnexplainedSkips);
    }

    [Fact]
    public void Mm_patch_loop_without_has_runs_to_the_round_cap_and_reports_it()
    {
        // Plan 2332 slice M: with no :HAS the name keeps matching, so the loop never stops by itself. Running to the cap is OUR limit (a patch that would run
        // forever must end); the rule of docs/40 §10 does not say what Module Manager does here. The test pins that the cap ends it, that it is reported,
        // and that no exception escapes.
        var db = Db(("Mod/p.cfg", "PART\n{\n name = a\n v = 0\n}\n"), ("Mod/q.cfg", "@PART[a]\n{\n @v += 1\n MM_PATCH_LOOP\n {\n }\n}\n"));
        var a = Part(db, "a");
        Assert.Equal("10000", Val(a, "v"));
        Assert.DoesNotContain(a.Nodes, n => n.Name == "MM_PATCH_LOOP");
        Assert.Equal(10_000, db.PatchReport.LoopRounds);
        Assert.Single(db.PatchReport.LoopCapped);
        Assert.Equal(0, db.PatchReport.UnexplainedSkips);
    }

    [Fact]
    public void Mm_patch_loop_runs_a_reaction_wheel_style_solver_to_its_limit()
    {
        // Plan 2332 slice M: a small copy of the overhaul's reaction-wheel solver. The statement's :HAS tests a nested node's precision; the body steps it down
        // and the loop stops when the precision reaches -16 (the limit the solver is written for). Without the loop it stops after one step (-1).
        var db = Db(("Mod/p.cfg", "PART\n{\n name = a\n LOG_SOLVER\n {\n  currentPrecision = 0\n }\n}\n"),
            ("Mod/q.cfg", "@PART[a]:HAS[@LOG_SOLVER:HAS[#currentPrecision[>-16]]]\n{\n @LOG_SOLVER\n {\n  @currentPrecision -= 1\n }\n MM_PATCH_LOOP\n {\n }\n}\n"));
        var a = Part(db, "a");
        Assert.Equal("-16", Val(a.Nodes.Single(n => n.Name == "LOG_SOLVER"), "currentPrecision"));
        Assert.DoesNotContain(a.Nodes, n => n.Name == "MM_PATCH_LOOP");
        Assert.Equal(16, db.PatchReport.LoopRounds);
        Assert.Empty(db.PatchReport.LoopCapped);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_patch_step_leaves_the_stock_install_untouched()
    {
        var stock = KspCorpus.InstallRoot;
        if (stock == null || !Directory.Exists(Path.Combine(stock, "GameData")))
            return;
        var gameData = Path.Combine(stock, "GameData");
        if (ModFolderReport.HasModFolders(gameData))
            return;
        var plain = ConfigDatabase.Build(gameData, applyPatches: false);
        var patched = ConfigDatabase.Build(gameData);
        _output.WriteLine($"stock: patch step {patched.PatchReport.ElapsedMs:0.0} ms, {patched.PatchReport.Statements} statements");
        Assert.Equal(0, patched.PatchReport.Statements);
        Assert.Equal(plain.Files.Count, patched.Files.Count);
        for (var i = 0; i < plain.Files.Count; i++)
            Assert.True(ConfigTreeEquality.Equals(plain.Files[i].File, patched.Files[i].File), plain.Files[i].RelativePath);
    }

    /// <summary>
    /// The corpus acceptance (plan 623 phase 5): the modded copy (<c>PERIAPSIS_MOD_CORPUS</c>) is patched with no unexplained skip.
    /// Prints the report. Skipped without a modded copy.
    /// </summary>
    [Trait("Tier", "Install")]
    [ModFact]
    public void Corpus_is_patched_with_no_unexplained_skip()
    {
        var root = ModTier.RootRequired();
        var db = ConfigDatabase.Build(Path.Combine(root, "GameData"));
        var report = db.PatchReport;
        _output.WriteLine(report.ToText(25));
        _output.WriteLine("zero-match statements: " + report.ZeroMatch);
        foreach (var z in report.ZeroMatchList.Take(80))
            _output.WriteLine("  zero " + z);
        Assert.True(report.Statements > 0);
        Assert.Equal(0, report.UnexplainedSkips);
        // Plan 2164: no skip at all. FuelTanksPlus' Firespitter fuel-switch statement (FuelSwitch_FS.cfg:247, NEEDS[Firespitter|InterstellarFuelSwitch&!...&!FTP_B9PS])
        // used to apply to the radial tanks the B9 patch had already taken the resources from, because '|' was read weaker than '&'; with '|' binding tighter
        // (as Module Manager does) the FTP_B9PS pass name closes the gate and nothing is read from a missing node.
        Assert.Empty(report.Skips);
        Assert.Empty(db.FailedFiles);

        // Evidence the references and the temporary-node idiom resolved: the B9 switch modules the fuel patches add have a numeric volume, no temp node is left.
        var parts = db.TopLevel("PART").Select(n => n.Node).ToList();
        var switched = parts.Where(p => p.Nodes.Any(n => n.Name == "MODULE" && Val(n, "name") == "ModuleB9PartSwitch")).ToList();
        var volumes = switched.SelectMany(p => p.Nodes.Where(n => n.Name == "MODULE" && Val(n, "name") == "ModuleB9PartSwitch" && Val(n, "baseVolume") is not null)).ToList();
        _output.WriteLine($"parts {parts.Count}; with a B9 switch module {switched.Count}; switch modules with baseVolume {volumes.Count}");
        Assert.DoesNotContain(parts, p => p.Nodes.Any(n => n.Name.StartsWith("__TMP", StringComparison.Ordinal)));
        Assert.All(volumes, m => Assert.True(double.TryParse(Val(m, "baseVolume"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var vol) && vol > 0, Val(m, "baseVolume")));
    }
}
