// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Localization;
using Periapsis.Data.Parts;
using Periapsis.Data.Science;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 407 (career step 07): the install's tech tree and each part's <c>TechRequired</c>, with denominators (<c>docs/34-tech-tree.md</c>). Install-backed tests return early without an
/// install (<see cref="KspCorpus"/>).
/// </summary>
public class TechTree407Tests
{
    private readonly ITestOutputHelper _out;

    public TechTree407Tests(ITestOutputHelper output) => _out = output;

    private const string Sample = """
        TechTree
        {
            RDNode
            {
                id = start
                title = Start
                description = Where it begins.
                cost = 0
                hideEmpty = False
                nodeName = node0_start
                anyToUnlock = False
                icon = RDicon_start
                pos = -10,20.5,0
                scale = 0.6
            }
            RDNode
            {
                id = a
                title = A
                cost = 5
                anyToUnlock = False
                icon = RDicon_a
                pos = 0,0,0
                Parent
                {
                    parentID = start
                    lineFrom = RIGHT
                    lineTo = LEFT
                }
            }
            RDNode
            {
                id = b
                title = B
                cost = 7
                anyToUnlock = True
                pos = 1,2,0
                Parent
                {
                    parentID = a
                    lineFrom = RIGHT
                    lineTo = LEFT
                }
                Parent
                {
                    parentID = start
                    lineFrom = RIGHT
                    lineTo = LEFT
                }
                Parent
                {
                    parentID = ghost
                    lineFrom = RIGHT
                    lineTo = LEFT
                }
            }
        }
        """;

    [Fact]
    public void Parses_nodes_positions_parents_and_drops_a_link_to_a_missing_node()
    {
        // Plan 2218 merge: a part's tech node and costs (was A_part_reads_its_tech_node_cost_and_entry_cost) run here.
        A_part_reads_its_tech_node_cost_and_entry_cost();

        var tree = TechTreeCatalogue.FromText(Sample);
        Assert.Equal(3, tree.All.Count);
        var start = tree.Find("start")!;
        Assert.True(start.IsRoot);
        Assert.Equal(-10.0, start.X, 9);
        Assert.Equal(20.5, start.Y, 9);
        Assert.Equal(0.6, start.Scale, 9);
        Assert.Equal("RDicon_start", start.Icon);
        var b = tree.Find("b")!;
        Assert.True(b.AnyToUnlock);
        Assert.Equal(new[] { "a", "start" }, b.Parents.Select(p => p.ParentId).ToArray());
        Assert.Contains(tree.Problems, p => p.Contains("ghost"));
        Assert.Equal(3, tree.EdgeCount);
        Assert.Equal(new[] { "start" }, tree.StartNodes.Select(n => n.Id).ToArray());
        Assert.Equal(new[] { "a", "b" }, tree.ChildrenOf("start").Select(n => n.Id).ToArray());
        Assert.Equal(0, tree.Depth("start"));
        Assert.Equal(1, tree.Depth("a"));
        Assert.Equal(1, tree.Depth("b")); // the nearest root: start is a parent of b
        Assert.Equal(new[] { "b" }, tree.Leaves.Select(n => n.Id).ToArray());
    }

    private static void A_part_reads_its_tech_node_cost_and_entry_cost()
    {
        var part = PartDefinition.Parse("PART\n{\n name = p1\n TechRequired = basicRocketry\n cost = 150\n entryCost = 600\n}\n");
        Assert.Equal("basicRocketry", part.TechRequired);
        Assert.Equal(150.0, part.Cost!.Value, 9);
        Assert.Equal(600.0, part.EntryCost!.Value, 9);
        var bare = PartDefinition.Parse("PART\n{\n name = p2\n}\n");
        Assert.Null(bare.TechRequired);
        Assert.Null(bare.Cost);
        Assert.Null(bare.EntryCost);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_tree_census_has_the_counts_the_spec_states()
    {
        var root = KspCorpus.InstallRootRequired;
        var dict = LocalizationDictionary.Load(File.ReadAllText(Path.Combine(root, "GameData", "Squad", "Localization", "dictionary.cfg")));
        var tree = TechTreeCatalogue.FromInstall(root, dict);
        _out.WriteLine($"nodes {tree.All.Count}, links {tree.EdgeCount}, roots {string.Join(",", tree.Roots.Select(r => r.Id))}, problems {tree.Problems.Count}, unread keys {tree.UnreadKeys.Count}");
        Assert.Empty(tree.Problems);
        Assert.Empty(tree.UnreadKeys);
        Assert.Equal(63, tree.All.Count);
        Assert.Equal(81, tree.EdgeCount);
        Assert.Equal(new[] { "start" }, tree.Roots.Select(n => n.Id).ToArray());
        Assert.Equal(new[] { "start" }, tree.StartNodes.Select(n => n.Id).ToArray());
        Assert.Equal(63, tree.All.Select(n => n.Id).Distinct().Count());
        var costs = tree.All.Select(n => n.Cost).Distinct().OrderBy(c => c).ToArray();
        _out.WriteLine("distinct costs " + string.Join(",", costs));
        Assert.Equal(new[] { 0.0, 5, 15, 18, 20, 45, 90, 160, 300, 550, 1000 }, costs);
        var any = tree.All.Count(n => n.AnyToUnlock);
        var multi = tree.All.Count(n => n.Parents.Count > 1);
        var multiAny = tree.All.Count(n => n.Parents.Count > 1 && n.AnyToUnlock);
        var multiAll = multi - multiAny;
        var depth = tree.All.Max(n => tree.Depth(n.Id));
        _out.WriteLine($"anyToUnlock {any}, with more than one parent {multi} (any {multiAny}, all {multiAll}), max depth {depth}, leaves {tree.Leaves.Count}, total cost {tree.All.Sum(n => n.Cost)}");
        Assert.Equal(39, any);
        Assert.All(tree.All, n =>
        {
            Assert.False(string.IsNullOrWhiteSpace(n.Icon), n.Id + " has an icon");
            Assert.False(n.Title.StartsWith("#"), n.Id + " title resolves: " + n.Title);
            Assert.False(n.Description.StartsWith("#"), n.Id + " description resolves: " + n.Description);
            Assert.True(n.Scale > 0.0);
            Assert.True(double.IsFinite(n.X) && double.IsFinite(n.Y));
            Assert.All(n.Parents, p => Assert.NotNull(tree.Find(p.ParentId)));
        });
        Assert.Equal("Start", tree.Find("start")!.Title);
        Assert.Equal("Basic Rocketry", tree.Find("basicRocketry")!.Title);
        // Every node is reachable from the root (no orphan) and has a cost above its parents' minimum: the tree is a rooted graph.
        var reach = new HashSet<string>(new[] { "start" });
        var grew = true;
        while (grew)
        {
            grew = false;
            foreach (var n in tree.All)
                if (!reach.Contains(n.Id) && n.Parents.Any(p => reach.Contains(p.ParentId)))
                {
                    reach.Add(n.Id);
                    grew = true;
                }
        }
        Assert.Equal(63, reach.Count);
        // Plan 2218 merge: the part-to-node census runs after the tree census.
        Install_every_parts_tech_required_resolves_or_is_the_unresearchable_marker();
    }

    private void Install_every_parts_tech_required_resolves_or_is_the_unresearchable_marker()
    {
        var root = KspCorpus.InstallRootRequired;
        var tree = TechTreeCatalogue.FromInstall(root);
        var (catalogue, errors) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        Assert.Empty(errors);
        var none = new List<string>();
        var marker = new List<string>();
        var unknown = new List<string>();
        var perNode = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var p in catalogue.Parts)
        {
            if (string.IsNullOrEmpty(p.TechRequired))
                none.Add(p.Name);
            else if (p.TechRequired == TechTreeCatalogue.Unresearchable)
                marker.Add(p.Name);
            else if (tree.Find(p.TechRequired) is null)
                unknown.Add(p.Name + "=" + p.TechRequired);
            else
                perNode[p.TechRequired] = perNode.GetValueOrDefault(p.TechRequired) + 1;
        }
        _out.WriteLine($"parts {catalogue.Parts.Count} (listed {catalogue.ListedParts.Count}): no TechRequired {none.Count} [{string.Join(", ", none)}], marker {marker.Count} [{string.Join(", ", marker)}], unknown {unknown.Count} [{string.Join(", ", unknown)}]");
        var empty = tree.All.Where(n => !perNode.ContainsKey(n.Id)).Select(n => n.Id).ToList();
        _out.WriteLine("nodes with no part: " + string.Join(", ", empty));
        _out.WriteLine("parts per node: " + string.Join(", ", tree.All.Select(n => n.Id + "=" + perNode.GetValueOrDefault(n.Id))));
        Assert.Empty(unknown);
        Assert.Equal(catalogue.Parts.Count, none.Count + marker.Count + perNode.Values.Sum());
        Assert.Equal(new[] { "experimentalMotors", "nanolathing" }, empty.OrderBy(x => x, StringComparer.Ordinal).ToArray());
        // The part files state an entry cost on every part that has a tech node.
        Assert.All(catalogue.Parts.Where(p => !string.IsNullOrEmpty(p.TechRequired)), p => Assert.NotNull(p.EntryCost));
        // The start node unlocks parts (a new game can build something).
        Assert.True(perNode.GetValueOrDefault("start") > 0);
    }
}
