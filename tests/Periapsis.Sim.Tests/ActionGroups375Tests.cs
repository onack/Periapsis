// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Craft;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 375: the action-group model, its text forms, the craft codec and the corpus numbers.</summary>
public class ActionGroups375Tests
{
    private readonly ITestOutputHelper _out;

    public ActionGroups375Tests(ITestOutputHelper output) => _out = output;

    private static IEnumerable<string> CraftFiles(string root) => Directory.EnumerateFiles(root, "*.craft", SearchOption.AllDirectories);

    [Fact]
    public void Flags_parse_in_any_order_print_in_enum_order_and_drop_unknown_tokens()
    {
        Assert.True(ActionGroups.TryParse("Custom04, Brakes, Abort", out var f, out var unknown));
        Assert.Equal(0, unknown);
        Assert.Equal("Brakes, Abort, Custom04", ActionGroups.Format(f));
        Assert.Equal("None", ActionGroups.Format(ActionGroupFlags.None));
        Assert.Equal(ActionGroupFlags.None, ActionGroups.Parse("None"));
        Assert.False(ActionGroups.TryParse("Light, Banana", out var g, out unknown));
        Assert.Equal(1, unknown);
        Assert.Equal(ActionGroupFlags.Light, g);
        Assert.Equal(17, ActionGroups.All.Length);
        Assert.Equal(ActionGroupFlags.Custom10, ActionGroups.Custom(10));
        Assert.DoesNotContain(ActionGroupFlags.Stage, ActionGroups.Listed);
        Assert.Equal("Custom 03", ActionGroups.Label(ActionGroupFlags.Custom03));
    }

    [Fact]
    public void Assignments_text_round_trips_and_drops_defaults()
    {
        var key = new ActionKey("ModuleEnginesFX", 1, "ShutdownAction");
        var a = ActionAssignments.Empty.With(key, ActionGroupFlags.Abort | ActionGroupFlags.Custom01, ActionGroupFlags.None)
            .With(new ActionKey("ModuleLight", 0, "ToggleLightAction"), ActionGroupFlags.None, ActionGroupFlags.Light);
        var parsed = ActionAssignments.Parse(a.Format());
        Assert.NotNull(parsed);
        Assert.Equal(a, parsed);
        Assert.Equal(ActionGroupFlags.Abort | ActionGroupFlags.Custom01, parsed!.GetOr(key, ActionGroupFlags.None));
        // Putting the default back removes the override.
        Assert.True(a.With(key, ActionGroupFlags.None, ActionGroupFlags.None).Overrides.Count == 1);
        Assert.Null(ActionAssignments.Parse(""));
    }

    [Fact]
    public void States_node_round_trips()
    {
        var s = ActionGroupStates.AllOff.With(ActionGroupFlags.SAS, true, 12.5).With(ActionGroupFlags.Custom03, true, 99);
        var node = s.ToNode();
        Assert.Equal(17, node.Pairs.Count());
        Assert.Equal("True, 12.5", node.GetValues("SAS")[0]);
        var back = ActionGroupStates.FromNode(node);
        Assert.Equal(s, back);
        Assert.True(back!.IsOn(ActionGroupFlags.Custom03));
        Assert.False(back.IsOn(ActionGroupFlags.Gear));
        Assert.Null(ActionGroupStates.FromNode(new ConfigNode("ACTIONGROUPS")));
    }

    [Fact]
    public void Defaults_of_the_four_module_kinds_and_the_config_key()
    {
        var cat = PartCatalogue.FromText(@"
PART { name = lampA
 MODULE { name = ModuleLight }
}
PART { name = brake1
 MODULE { name = ModuleAeroSurface
  defaultActionGroup = Brakes }
}
PART { name = brake2
 MODULE { name = ModuleWheelBrakes }
}
PART { name = engA
 MODULE { name = ModuleEnginesFX }
}");
        Assert.Equal(ActionGroupFlags.Light, ActionCatalogue.For(cat.ByName["lampA"]).Single().Default);
        Assert.Equal(ActionGroupFlags.Brakes, ActionCatalogue.For(cat.ByName["brake1"]).Single().Default);
        Assert.Equal(ActionGroupFlags.Brakes, ActionCatalogue.For(cat.ByName["brake2"]).Single().Default);
        var eng = ActionCatalogue.For(cat.ByName["engA"]);
        Assert.Equal(new[] { "ActivateAction", "ShutdownAction", "OnAction" }, eng.Select(a => a.Key.Action).ToArray());
        Assert.All(eng, a => Assert.Equal(ActionGroupFlags.None, a.Default));
    }

    [Fact]
    public void Unknown_actions_survive_read_and_write_verbatim()
    {
        var cat = PartCatalogue.FromText("PART { name = fin\n MODULE { name = ModuleControlSurface }\n}");
        var craft = CraftDocument.Parse(@"ship = T
version = 1.12.5
type = SPH
PART
{
 part = fin_4294000000
 pos = 0,0,0
 rot = 0,0,0,1
 istg = -1
 MODULE
 {
  name = ModuleControlSurface
  ACTIONS
  {
   ActionExtend
   {
    actionGroup = Custom02, Custom03
    active = False
   }
   ActionRetract
   {
    actionGroup = None
   }
  }
 }
}
");
        var unknown = 0;
        var a = CraftActionGroups.ReadPart(craft.Parts[0], cat.ByName["fin"], ref unknown);
        Assert.Equal(0, unknown);
        Assert.Single(a.Overrides);
        Assert.Equal(ActionGroupFlags.Custom02 | ActionGroupFlags.Custom03, a.Overrides[new ActionKey("ModuleControlSurface", 0, "ActionExtend")]);
        var nodes = new List<ConfigNode>();
        var elements = new List<ConfigElement>();
        CraftActionGroups.Append(cat.ByName["fin"], a, nodes, elements);
        var written = new CraftPart("fin_1", Array.Empty<ConfigPair>(), nodes, elements);
        var again = CraftActionGroups.ReadPart(written, cat.ByName["fin"], ref unknown);
        Assert.Equal(a, again);
        Assert.Equal("Custom02, Custom03", nodes[0].Nodes.Single().Nodes.Single().GetValues("actionGroup")[0]);
    }

    /// <summary>
    /// Plan 2091: a module the writer keeps verbatim (one the engine does not support) already holds its ACTIONS. Writing the part's assignments merges
    /// into that node instead of appending a second one: an unchanged assignment leaves the text as it was, a changed one edits the action's value only.
    /// </summary>
    [Fact]
    public void A_kept_module_s_actions_are_merged_not_appended_a_second_time()
    {
        var cat = PartCatalogue.FromText("PART { name = wing\n MODULE { name = SomeModSurface }\n}");
        var craft = CraftDocument.Parse("ship = T\nversion = 1.12.5\ntype = SPH\nPART\n{\n part = wing_1\n MODULE\n {\n  name = SomeModSurface\n  ACTIONS\n  {\n"
            + "   ActivateSpoiler\n   {\n    actionGroup = Brakes\n   }\n   IncreaseDeflect\n   {\n    actionGroup = None\n   }\n  }\n }\n}\n");
        var kept = craft.Parts[0].ChildNodes.ToList();
        var unknown = 0;
        var a = CraftActionGroups.ReadPart(craft.Parts[0], cat.ByName["wing"], ref unknown);
        Assert.Equal(ActionGroupFlags.Brakes, a.Overrides[new ActionKey("SomeModSurface", 0, "ActivateSpoiler")]);

        string ActionsText(ActionAssignments assignments)
        {
            var nodes = kept.Select(n => new ConfigNode(n.Name, n.Children)).ToList();
            var elements = nodes.Cast<ConfigElement>().ToList();
            CraftActionGroups.Append(cat.ByName["wing"], assignments, nodes, elements);
            var actions = nodes.Single().Nodes.Where(n => n.Name == CraftActionGroups.ActionsNode).ToList();
            Assert.Single(actions);
            return string.Join(";", actions[0].Nodes.Select(n => n.Name + "=" + n.GetValues("actionGroup")[0]));
        }

        Assert.Equal("ActivateSpoiler=Brakes;IncreaseDeflect=None", ActionsText(a));
        var changed = a.With(new ActionKey("SomeModSurface", 0, "IncreaseDeflect"), ActionGroupFlags.Custom01, ActionGroupFlags.None);
        Assert.Equal("ActivateSpoiler=Brakes;IncreaseDeflect=Custom01", ActionsText(changed));
        // The craft's own nodes are not edited.
        Assert.Equal("None", kept.Single().Nodes.Single().Nodes.Last().GetValues("actionGroup")[0]);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_flag_strings_round_trip_and_assigned_nodes_are_counted()
    {
        var root = KspCorpus.InstallRootRequired;
        var distinct = new HashSet<string>(StringComparer.Ordinal);
        int crafts = 0, assigned = 0, actionNodes = 0, withAny = 0;
        foreach (var file in CraftFiles(root))
        {
            var doc = CraftDocument.Parse(File.ReadAllText(file));
            crafts++;
            var any = false;
            foreach (var part in doc.Parts)
                foreach (var module in part.ChildNodes.Where(n => n.Name == "MODULE"))
                    foreach (var actions in module.Nodes.Where(n => n.Name == "ACTIONS"))
                        foreach (var action in actions.Nodes)
                        {
                            if (action.GetValues("actionGroup") is not { Count: > 0 } v)
                                continue;
                            actionNodes++;
                            distinct.Add(v[0]);
                            if (v[0] != "None")
                            {
                                assigned++;
                                any = true;
                            }
                        }
            if (any)
                withAny++;
        }
        foreach (var text in distinct)
        {
            Assert.True(ActionGroups.TryParse(text, out var flags, out var unknown), text);
            Assert.Equal(0, unknown);
            Assert.Equal(text, ActionGroups.Format(flags));
        }
        _out.WriteLine($"crafts {crafts}; action nodes {actionNodes}; assigned {assigned}; crafts with any assignment {withAny}; distinct values {distinct.Count} (all parse and print back identically)");
        // 220 crafts and 1,407 assignments when first measured; the install's saves/ folder holds the owner's own crafts and
        // grows (plan 512: 230 by 2026-10-22), so the census is a floor.
        // Plan 2339: the floor fell on 2026-12-11, when the owner took the Mk2 Expansion mod's M2X craft out of the install's Ships/SPH: 211 crafts, 1,302 assigned.
        Assert.True(crafts >= 211, $"{crafts} crafts");
        Assert.True(assigned >= 1302, $"{assigned} assigned");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_read_write_read_gives_equal_assignments_on_every_craft()
    {
        var root = KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        int crafts = 0, equalCrafts = 0, parts = 0, partsWithOverrides = 0, unknownTotal = 0, pairs = 0, pairsAgree = 0;
        foreach (var file in CraftFiles(root))
        {
            var doc = CraftDocument.Parse(File.ReadAllText(file));
            crafts++;
            var ok = true;
            var overrides = new List<ActionAssignments>();
            foreach (var part in doc.Parts)
            {
                parts++;
                catalogue.ByName.TryGetValue(part.GetPartName(), out var def);
                var unknown = 0;
                var a = CraftActionGroups.ReadPart(part, def, ref unknown);
                unknownTotal += unknown;
                overrides.Add(a);
                if (!a.IsEmpty)
                    partsWithOverrides++;
                var nodes = new List<ConfigNode>();
                var elements = new List<ConfigElement>();
                CraftActionGroups.Append(def, a, nodes, elements);
                var again = CraftActionGroups.ReadPart(new CraftPart(part.PartValue, Array.Empty<ConfigPair>(), nodes, elements), def, ref unknown);
                if (!a.Equals(again))
                {
                    ok = false;
                    _out.WriteLine($"MISMATCH {file} {part.PartValue}: {a.Format()} vs {again.Format()}");
                }
            }
            var indexOf = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < doc.Parts.Count; i++)
                indexOf[doc.Parts[i].PartValue] = i;
            for (var i = 0; i < doc.Parts.Count; i++)
                foreach (var sym in doc.Parts[i].GetValues("sym"))
                    if (indexOf.TryGetValue(sym.Trim(), out var j))
                    {
                        pairs++;
                        if (overrides[i].Equals(overrides[j]))
                            pairsAgree++;
                    }
            if (ok)
                equalCrafts++;
        }
        _out.WriteLine($"crafts {equalCrafts} of {crafts} read-write-read equal; parts {parts}, with overrides {partsWithOverrides}; unknown tokens {unknownTotal}; symmetric pairs agreeing {pairsAgree} of {pairs}");
        Assert.Equal(crafts, equalCrafts);
        Assert.Equal(0, unknownTotal);
        Assert.True(pairs > 7000);
        Assert.Equal(pairs, pairsAgree);
    }
}
