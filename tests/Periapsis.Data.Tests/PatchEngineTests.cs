// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Patch;

namespace Periapsis.Data.Tests;

public class PatchEngineTests
{
    private const string BaseParts = """
        PART
        {
        	name = testPod
        	mass = 0.8
        	description = old
        }
        PART
        {
        	name = other
        	mass = 1
        }
        """;

    [Fact]
    public void Set_mass_on_named_part()
    {
        var baseTree = ConfigParser.Parse(BaseParts).File!;
        var patch = """
            @PATCH
            {
            	id = mass-up
            	EDIT
            	{
            		selectName = PART
            		whereKey = name
            		whereValue = testPod
            		op = set
            		key = mass
            		value = 1.25
            	}
            }
            """;

        var result = PatchEngine.Apply(baseTree, new[] { patch });
        Assert.Empty(result.Warnings);

        var pod = result.Tree.Nodes.First(n => n.GetValues("name").Contains("testPod"));
        Assert.Equal(new[] { "1.25" }, pod.GetValues("mass"));
        // other unchanged
        var other = result.Tree.Nodes.First(n => n.GetValues("name").Contains("other"));
        Assert.Equal("1", other.GetValues("mass")[0]);
    }

    [Fact]
    public void InsertPair_adds_category()
    {
        var baseTree = ConfigParser.Parse(BaseParts).File!;
        var patch = """
            @PATCH
            {
            	id = cat
            	EDIT
            	{
            		selectName = PART
            		whereKey = name
            		whereValue = testPod
            		op = insertPair
            		key = category
            		value = Pods
            	}
            }
            """;

        var result = PatchEngine.Apply(baseTree, new[] { patch });
        var pod = result.Tree.Nodes.First(n => n.GetValues("name").Contains("testPod"));
        Assert.Equal(new[] { "Pods" }, pod.GetValues("category"));
    }

    [Fact]
    public void DeletePair_removes_description()
    {
        var baseTree = ConfigParser.Parse(BaseParts).File!;
        var patch = """
            @PATCH
            {
            	id = nodesc
            	EDIT
            	{
            		selectName = PART
            		whereKey = name
            		whereValue = testPod
            		op = deletePair
            		key = description
            	}
            }
            """;

        var result = PatchEngine.Apply(baseTree, new[] { patch });
        var pod = result.Tree.Nodes.First(n => n.GetValues("name").Contains("testPod"));
        Assert.Empty(pod.GetValues("description"));
    }

    [Fact]
    public void DeleteNode_removes_part()
    {
        var baseTree = ConfigParser.Parse(BaseParts).File!;
        var patch = """
            @PATCH
            {
            	id = gone
            	EDIT
            	{
            		selectName = PART
            		whereKey = name
            		whereValue = other
            		op = deleteNode
            	}
            }
            """;

        var result = PatchEngine.Apply(baseTree, new[] { patch });
        Assert.Single(result.Tree.Nodes);
        Assert.Equal("testPod", result.Tree.Nodes.First().GetValues("name")[0]);
    }

    [Fact]
    public void Original_tree_unchanged_after_apply()
    {
        var baseTree = ConfigParser.Parse(BaseParts).File!;
        var before = ConfigWriter.WriteToString(baseTree);
        var patch = """
            @PATCH
            {
            	id = m
            	EDIT
            	{
            		selectName = PART
            		whereKey = name
            		whereValue = testPod
            		op = set
            		key = mass
            		value = 9
            	}
            }
            """;

        _ = PatchEngine.Apply(baseTree, new[] { patch });
        var after = ConfigWriter.WriteToString(baseTree);
        Assert.Equal(before, after);
        Assert.Equal("0.8", baseTree.Nodes.First().GetValues("mass")[0]);
    }

    [Fact]
    public void Zero_match_produces_warning()
    {
        var baseTree = ConfigParser.Parse(BaseParts).File!;
        var patch = """
            @PATCH
            {
            	id = miss
            	EDIT
            	{
            		selectName = PART
            		whereKey = name
            		whereValue = noSuchPart
            		op = set
            		key = mass
            		value = 1
            	}
            }
            """;

        var result = PatchEngine.Apply(baseTree, new[] { patch });
        Assert.NotEmpty(result.Warnings);
        Assert.Contains("zero matches", result.Warnings[0], StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, result.Tree.Nodes.Count());
    }

    [Fact]
    public void Two_patches_sequential()
    {
        var baseTree = ConfigParser.Parse(BaseParts).File!;
        var p1 = """
            @PATCH
            {
            	id = first
            	EDIT
            	{
            		selectName = PART
            		whereKey = name
            		whereValue = testPod
            		op = set
            		key = mass
            		value = 2
            	}
            }
            """;
        var p2 = """
            @PATCH
            {
            	id = second
            	EDIT
            	{
            		selectName = PART
            		whereKey = name
            		whereValue = testPod
            		op = set
            		key = mass
            		value = 3
            	}
            }
            """;

        var result = PatchEngine.Apply(baseTree, new[] { p1, p2 });
        var pod = result.Tree.Nodes.First(n => n.GetValues("name").Contains("testPod"));
        Assert.Equal("3", pod.GetValues("mass")[0]);
    }

    [Fact]
    public void NeedsMod_missing_skips_patch()
    {
        var baseTree = ConfigParser.Parse(BaseParts).File!;
        var patch = """
            @PATCH
            {
            	id = gated
            	needsMod = SomeMod
            	EDIT
            	{
            		selectName = PART
            		whereKey = name
            		whereValue = testPod
            		op = set
            		key = mass
            		value = 9
            	}
            }
            """;

        // Default presentMods empty → skip
        var result = PatchEngine.Apply(baseTree, new[] { patch });
        Assert.Single(result.SkippedPatches);
        Assert.Contains("SomeMod", result.SkippedPatches[0]);
        var pod = result.Tree.Nodes.First(n => n.GetValues("name").Contains("testPod"));
        Assert.Equal("0.8", pod.GetValues("mass")[0]);
    }

    [Fact]
    public void NeedsMod_comma_list_requires_all()
    {
        var baseTree = ConfigParser.Parse(BaseParts).File!;
        var patch = """
            @PATCH
            {
            	id = multi
            	needsMod = ModA, ModB
            	EDIT
            	{
            		selectName = PART
            		whereKey = name
            		whereValue = testPod
            		op = set
            		key = mass
            		value = 4
            	}
            }
            """;

        var onlyA = new HashSet<string>(StringComparer.Ordinal) { "ModA" };
        var skip = PatchEngine.Apply(baseTree, new[] { patch }, onlyA);
        Assert.NotEmpty(skip.SkippedPatches);
        Assert.Equal("0.8", skip.Tree.Nodes.First(n => n.GetValues("name").Contains("testPod")).GetValues("mass")[0]);

        var both = new HashSet<string>(StringComparer.Ordinal) { "ModA", "ModB" };
        var ok = PatchEngine.Apply(baseTree, new[] { patch }, both);
        Assert.Empty(ok.SkippedPatches);
        Assert.Equal("4", ok.Tree.Nodes.First(n => n.GetValues("name").Contains("testPod")).GetValues("mass")[0]);
    }

    [Fact]
    public void NeedsMod_and_ForbidsMod_fixture_files_load_and_gate_the_patch()
    {
        // Merged from NeedsMod_fixture_files_load and ForbidsMod_fixture_files_load: both fixtures share the base config.
        var basePath = FindFixture("needsmod-base.cfg");
        var baseTree = ConfigParser.Parse(File.ReadAllText(basePath)).File!;

        var needsText = File.ReadAllText(FindFixture("needsmod-patch.cfg"));
        var needs = PatchDocument.ParseAll(needsText);
        Assert.Single(needs);
        Assert.Equal("demo-gate", needs[0].Id);
        Assert.Equal(new[] { "DemoMod" }, needs[0].NeedsMods);
        var without = PatchEngine.Apply(baseTree, new[] { needsText });
        Assert.NotEmpty(without.SkippedPatches);
        Assert.Equal("1.0", without.Tree.Nodes.First().GetValues("mass")[0]);
        var with = PatchEngine.Apply(
            baseTree, new[] { needsText }, new HashSet<string>(StringComparer.Ordinal) { "DemoMod" });
        Assert.Empty(with.SkippedPatches);
        Assert.Equal("2.5", with.Tree.Nodes.First().GetValues("mass")[0]);

        var forbidsText = File.ReadAllText(FindFixture("forbidsmod-patch.cfg"));
        var forbids = PatchDocument.ParseAll(forbidsText);
        Assert.Single(forbids);
        Assert.Equal("demo-forbid", forbids[0].Id);
        Assert.Equal(new[] { "StockLikePack" }, forbids[0].ForbidsMods);
        var blocked = PatchEngine.Apply(
            baseTree, new[] { forbidsText }, new HashSet<string>(StringComparer.Ordinal) { "StockLikePack" });
        Assert.NotEmpty(blocked.SkippedPatches);
        Assert.Equal("1.0", blocked.Tree.Nodes.First().GetValues("mass")[0]);
        var allowed = PatchEngine.Apply(baseTree, new[] { forbidsText });
        Assert.Empty(allowed.SkippedPatches);
        Assert.Equal("9.9", allowed.Tree.Nodes.First().GetValues("mass")[0]);
    }

    [Fact]
    public void ForbidsMod_present_skips_patch()
    {
        var baseTree = ConfigParser.Parse(BaseParts).File!;
        var patch = """
            @PATCH
            {
            	id = forbid
            	forbidsMod = StockLikePack
            	EDIT
            	{
            		selectName = PART
            		whereKey = name
            		whereValue = testPod
            		op = set
            		key = mass
            		value = 7
            	}
            }
            """;

        var withForbidden = new HashSet<string>(StringComparer.Ordinal) { "StockLikePack" };
        var skipped = PatchEngine.Apply(baseTree, new[] { patch }, withForbidden);
        Assert.Single(skipped.SkippedPatches);
        Assert.Contains("forbidden mod", skipped.SkippedPatches[0]);
        Assert.Equal("0.8", skipped.Tree.Nodes.First(n => n.GetValues("name").Contains("testPod")).GetValues("mass")[0]);
    }

    [Fact]
    public void ForbidsMod_absent_applies_including_empty_presentMods()
    {
        var baseTree = ConfigParser.Parse(BaseParts).File!;
        var patch = """
            @PATCH
            {
            	id = forbid
            	forbidsMod = StockLikePack
            	EDIT
            	{
            		selectName = PART
            		whereKey = name
            		whereValue = testPod
            		op = set
            		key = mass
            		value = 7
            	}
            }
            """;

        // Empty presentMods: forbids alone does not skip
        var empty = PatchEngine.Apply(baseTree, new[] { patch });
        Assert.Empty(empty.SkippedPatches);
        Assert.Equal("7", empty.Tree.Nodes.First(n => n.GetValues("name").Contains("testPod")).GetValues("mass")[0]);

        var otherMods = new HashSet<string>(StringComparer.Ordinal) { "OtherMod" };
        var ok = PatchEngine.Apply(baseTree, new[] { patch }, otherMods);
        Assert.Empty(ok.SkippedPatches);
        Assert.Equal("7", ok.Tree.Nodes.First(n => n.GetValues("name").Contains("testPod")).GetValues("mass")[0]);
    }

    [Fact]
    public void NeedsMod_and_ForbidsMod_combined()
    {
        var baseTree = ConfigParser.Parse(BaseParts).File!;
        var patch = """
            @PATCH
            {
            	id = both
            	needsMod = GoodMod
            	forbidsMod = BadMod
            	EDIT
            	{
            		selectName = PART
            		whereKey = name
            		whereValue = testPod
            		op = set
            		key = mass
            		value = 3.3
            	}
            }
            """;

        // needs ok, forbid present → skip
        var bad = new HashSet<string>(StringComparer.Ordinal) { "GoodMod", "BadMod" };
        var s1 = PatchEngine.Apply(baseTree, new[] { patch }, bad);
        Assert.NotEmpty(s1.SkippedPatches);
        Assert.Contains("forbidden", s1.SkippedPatches[0]);

        // needs missing → skip
        var missing = new HashSet<string>(StringComparer.Ordinal) { "BadMod" };
        var s2 = PatchEngine.Apply(baseTree, new[] { patch }, missing);
        Assert.NotEmpty(s2.SkippedPatches);
        Assert.Contains("missing", s2.SkippedPatches[0]);

        // needs present, forbid absent → apply
        var good = new HashSet<string>(StringComparer.Ordinal) { "GoodMod" };
        var ok = PatchEngine.Apply(baseTree, new[] { patch }, good);
        Assert.Empty(ok.SkippedPatches);
        Assert.Equal("3.3", ok.Tree.Nodes.First(n => n.GetValues("name").Contains("testPod")).GetValues("mass")[0]);
    }

    private static string FindFixture(string fileName)
    {
        foreach (var c in new[]
                 {
                     Path.Combine(Directory.GetCurrentDirectory(), "content", "fixtures", fileName),
                     Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "content", "fixtures", fileName)),
                     Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "content", "fixtures", fileName)),
                 })
        {
            if (File.Exists(c))
                return c;
        }

        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir is not null)
        {
            var p = Path.Combine(dir.FullName, "content", "fixtures", fileName);
            if (File.Exists(p))
                return p;
            dir = dir.Parent;
        }

        throw new FileNotFoundException($"content/fixtures/{fileName} not found.");
    }
}

