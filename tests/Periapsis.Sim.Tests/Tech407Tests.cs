// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Data.Science;
using Periapsis.Data.Scene;
using Periapsis.Sim.Career;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.Science;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 407 (career step 07): the tech tree's rules on a made-up tree with hand-computed answers, the part filter and the launch refusal, the state's text, and the same through a real session on the
/// install (a new science game, research with too few and enough points, the save, the editor's filter, the launch block).
/// </summary>
public class Tech407Tests
{
    private readonly ITestOutputHelper _out;

    public Tech407Tests(ITestOutputHelper output) => _out = output;

    // start (0) -> a (5) -> b (10); c (8, any) needs a or b; d (20, all) needs a and b; e (3) needs d.
    private const string TreeText = """
        TechTree
        {
            RDNode { id = start
                title = Start
                cost = 0
                pos = 0,0,0 }
            RDNode { id = a
                title = Alpha
                cost = 5
                anyToUnlock = False
                pos = 1,0,0
                Parent { parentID = start } }
            RDNode { id = b
                title = Beta
                cost = 10
                anyToUnlock = False
                pos = 2,0,0
                Parent { parentID = a } }
            RDNode { id = c
                title = Gamma
                cost = 8
                anyToUnlock = True
                pos = 3,0,0
                Parent { parentID = a }
                Parent { parentID = b } }
            RDNode { id = d
                title = Delta
                cost = 20
                anyToUnlock = False
                pos = 4,0,0
                Parent { parentID = a }
                Parent { parentID = b } }
            RDNode { id = e
                title = Epsilon
                cost = 3
                anyToUnlock = True
                pos = 5,0,0
                Parent { parentID = d } }
        }
        """;

    private static TechTreeCatalogue Tree() => TechTreeCatalogue.FromText(TreeText);

    private static ScienceLedger Ledger(double points, bool enabled = true)
    {
        var l = new ScienceLedger { Enabled = enabled };
        l.Add(points);
        return l;
    }

    // ---- the rules, by hand --------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_new_game_starts_with_the_root_researched_and_nothing_else()
    {
        var state = TechState.NewGame(Tree());
        Assert.Equal(new[] { "start" }, state.Nodes.ToArray());
        Assert.Equal(TechNodeStatus.Researchable, TechRules.StatusOf(Tree().Find("a")!, state));
        Assert.Equal(TechNodeStatus.Locked, TechRules.StatusOf(Tree().Find("b")!, state));
        Assert.Equal(TechNodeStatus.Researched, TechRules.StatusOf(Tree().Find("start")!, state));
    }

    [Fact]
    public void Too_few_points_buy_nothing_and_enough_spend_exactly_the_cost()
    {
        var tree = Tree();
        var state = TechState.NewGame(tree);
        var ledger = Ledger(4.5);
        Assert.Equal(ResearchResult.NotEnoughScience, TechRules.TryResearch(tree, state, ledger, "a"));
        Assert.False(state.Has("a"));
        Assert.Equal(4.5, ledger.Balance, 9);

        ledger.Add(0.5);
        Assert.Equal(ResearchResult.Researched, TechRules.TryResearch(tree, state, ledger, "a"));
        Assert.True(state.Has("a"));
        Assert.Equal(0.0, ledger.Balance, 9);

        // Bought already: nothing is spent twice.
        ledger.Add(50);
        Assert.Equal(ResearchResult.AlreadyResearched, TechRules.TryResearch(tree, state, ledger, "a"));
        Assert.Equal(50.0, ledger.Balance, 9);
    }

    [Fact]
    public void A_node_needs_its_parents_first_one_with_any_to_unlock_every_one_without()
    {
        var tree = Tree();
        var state = TechState.NewGame(tree);
        var ledger = Ledger(1000);
        // b hangs from a, which is not researched yet.
        Assert.Equal(ResearchResult.ParentsNotResearched, TechRules.TryResearch(tree, state, ledger, "b"));
        Assert.Equal(1000.0, ledger.Balance, 9);
        Assert.Equal(ResearchResult.Researched, TechRules.TryResearch(tree, state, ledger, "a"));
        // c (any of a, b) is open with a alone; d (all of a, b) is not.
        Assert.Equal(TechNodeStatus.Researchable, TechRules.StatusOf(tree.Find("c")!, state));
        Assert.Equal(TechNodeStatus.Locked, TechRules.StatusOf(tree.Find("d")!, state));
        Assert.Equal(ResearchResult.ParentsNotResearched, TechRules.TryResearch(tree, state, ledger, "d"));
        Assert.Equal(ResearchResult.Researched, TechRules.TryResearch(tree, state, ledger, "c"));
        Assert.Equal(ResearchResult.Researched, TechRules.TryResearch(tree, state, ledger, "b"));
        Assert.Equal(TechNodeStatus.Researchable, TechRules.StatusOf(tree.Find("d")!, state));
        Assert.Equal(ResearchResult.Researched, TechRules.TryResearch(tree, state, ledger, "d"));
        // 1000 - (5 + 8 + 10 + 20)
        Assert.Equal(957.0, ledger.Balance, 9);
        Assert.Equal(ResearchResult.Researched, TechRules.TryResearch(tree, state, ledger, "e"));
        Assert.Equal(ResearchResult.UnknownNode, TechRules.TryResearch(tree, state, ledger, "nope"));
    }

    [Fact]
    public void Sandbox_has_nothing_to_research_and_a_cost_spent_after_the_launch_is_not_refunded_by_a_revert()
    {
        var tree = Tree();
        var state = TechState.NewGame(tree);
        var sandbox = Ledger(100, enabled: false);
        Assert.Equal(ResearchResult.NotInThisMode, TechRules.TryResearch(tree, state, sandbox, "a"));
        Assert.False(state.Has("a"));
        Assert.False(sandbox.TrySpend(1));

        var ledger = Ledger(10);
        ledger.MarkLaunch();
        Assert.True(ledger.TrySpend(4));
        Assert.Equal(6.0, ledger.Balance, 9);
        ledger.RestoreLaunch();
        Assert.Equal(6.0, ledger.Balance, 9);
        Assert.False(ledger.TrySpend(6.5));
        Assert.Equal(6.0, ledger.Balance, 9);
    }

    [Fact]
    public void The_state_round_trips_through_text_and_a_damaged_file_gives_a_new_game()
    {
        var tree = Tree();
        var state = TechState.NewGame(tree);
        state.Add("a");
        state.MarkPurchased("someTank");
        var text = state.ToFileText();
        var back = new TechState();
        back.LoadFromFileText(text, tree);
        Assert.Equal(new[] { "a", "start" }, back.Nodes.OrderBy(x => x).ToArray());
        Assert.True(back.IsPurchased("someTank"));
        var damaged = new TechState();
        damaged.LoadFromFileText("this { is not", tree);
        Assert.Equal(new[] { "start" }, damaged.Nodes.ToArray());
        damaged.LoadFromFileText(null, tree);
        Assert.Equal(new[] { "start" }, damaged.Nodes.ToArray());
        var blank = new TechState();
        blank.LoadFrom(new Periapsis.Data.Config.ConfigNode(TechState.NodeName, new Periapsis.Data.Config.ConfigElement[] { new Periapsis.Data.Config.ConfigPair("node", "  "), new Periapsis.Data.Config.ConfigPair("node", "b") }), tree);
        Assert.Equal(new[] { "b" }, blank.Nodes.ToArray());
    }

    // ---- the part filter and the launch refusal ------------------------------------------------------------------------------------

    private const string PartsText = """
        PART { name = p_start
            TechRequired = start
            title = Start Part }
        PART { name = p_a
            TechRequired = a
            title = Alpha Part
            entryCost = 100 }
        PART { name = p_b
            TechRequired = b
            title = Beta Part }
        PART { name = p_none
            title = Bare }
        PART { name = p_never
            TechRequired = Unresearcheable }
        PART { name = p_ghost
            TechRequired = ghost }
        PART { name = p_dot.v2
            TechRequired = b
            title = Dotted }
        """;

    [Fact]
    public void Availability_follows_the_mode_and_the_researched_nodes()
    {
        var tree = Tree();
        var state = TechState.NewGame(tree);
        var parts = PartCatalogue.FromText(PartsText);
        var enabled = true;
        var availability = new PartAvailability(() => tree, () => state, () => enabled);
        bool Av(string name) => availability.IsAvailable(parts.ByName[name]);
        Assert.True(Av("p_start"));
        Assert.True(Av("p_none"));
        Assert.False(Av("p_a"));
        Assert.False(Av("p_b"));
        Assert.False(Av("p_never"));
        Assert.False(Av("p_ghost"));
        state.Add("a");
        Assert.True(Av("p_a"));
        Assert.False(Av("p_b"));
        Assert.Equal("Research Beta to unlock.", availability.LockOf(parts.ByName["p_b"])!.Words);
        Assert.True(availability.LockOf(parts.ByName["p_never"])!.Unresearchable);
        // The career hook: researched, but the entry cost is unpaid.
        availability.EntryGate = p => p.Name != "p_a";
        Assert.False(Av("p_a"));
        Assert.True(availability.LockOf(parts.ByName["p_a"])!.NeedsEntryPurchase);
        availability.EntryGate = null;
        // Sandbox: everything, the unresearchable ones too.
        enabled = false;
        Assert.All(parts.Parts, p => Assert.True(availability.IsAvailable(p)));
        Assert.False(availability.Gated);
    }

    [Fact]
    public void The_launch_refusal_names_each_locked_part_once_with_its_node()
    {
        var tree = Tree();
        var state = TechState.NewGame(tree);
        var parts = PartCatalogue.FromText(PartsText);
        var availability = new PartAvailability(() => tree, () => state, () => true);
        // A craft names parts with an instance suffix and dots for underscores; a part the catalogue lacks is skipped; each locked part is listed once.
        var names = new[] { "p_start_1", "p_a_2", "p_dot.v2_3", "p_dot.v2_4", "unknown_5", "p_a_6" }.Select(CraftDocument.GetPartName).ToList();
        var locked = availability.LockedAmong(parts, names);
        Assert.Equal(new[] { "p_a", "p_dot.v2" }, locked.Select(p => p.Name).ToArray());
        var text = availability.LaunchRefusal(locked, p => p.Title ?? p.Name)!;
        _out.WriteLine(text);
        Assert.Equal("Cannot launch: 2 parts are not unlocked yet: Alpha Part (Alpha), Dotted (Beta).", text);
        Assert.Null(availability.LaunchRefusal(System.Array.Empty<PartDefinition>(), p => p.Name));
        state.Add("a");
        state.Add("b");
        Assert.Empty(availability.LockedAmong(parts, names));
    }

    // ---- the session, on the install -----------------------------------------------------------------------------------------------

    private static DemoFreePlaySession? Pad(string mode)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", "Science Jr.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true,
        });
        result.Session.GameMode = mode;
        return result.Session;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_research_with_too_few_and_with_enough_points_through_the_session()
    {
        var s = Pad("Career");
        if (s == null)
            return;
        var cost = s.TechTree!.Find("basicRocketry")!.Cost;
        Assert.Equal(5.0, cost, 9);
        Assert.Equal(ResearchResult.NotEnoughScience, s.ResearchNode("basicRocketry"));
        Assert.False(s.Tech.Has("basicRocketry"));
        s.AddSciencePoints(cost - 1);
        Assert.Equal(ResearchResult.NotEnoughScience, s.ResearchNode("basicRocketry"));
        Assert.Equal(cost - 1, s.ScienceBalance, 9);
        s.AddSciencePoints(1 + 2);
        Assert.Equal(ResearchResult.Researched, s.ResearchNode("basicRocketry"));
        Assert.Equal(2.0, s.ScienceBalance, 9);
        // The first node's parts are available now, the next node's are not.
        var unlocked = TechRules.PartsOf(s.TechParts!, "basicRocketry");
        Assert.NotEmpty(unlocked);
        Assert.All(unlocked, p => Assert.True(s.PartAvailability.IsAvailable(p)));
        var later = TechRules.PartsOf(s.TechParts!, "generalRocketry");
        Assert.NotEmpty(later);
        Assert.All(later, p => Assert.False(s.PartAvailability.IsAvailable(p)));
        // generalRocketry hangs from basicRocketry, so it is open now but costs more than 2.
        Assert.Equal(ResearchResult.NotEnoughScience, s.ResearchNode("generalRocketry"));
        // A node deeper in the tree is shut.
        Assert.Equal(ResearchResult.ParentsNotResearched, s.ResearchNode("heavyRocketry"));
        // The message log tells the player.
        Assert.Contains(s.Messages.NewestFirst(), m => m.Title.StartsWith("Technology researched"));

        // The model the screen draws.
        var model = s.BuildTechTree();
        Assert.True(model.Enabled);
        Assert.Equal(61, model.Nodes.Count); // 63 in the file, less the two hideEmpty nodes that unlock no part
        Assert.Null(model.Find("nanolathing"));
        Assert.Null(model.Find("experimentalMotors"));
        Assert.True(s.TechNodeHidden("nanolathing") && !s.TechNodeHidden("start"));
        Assert.Equal(79, model.Edges.Count);
        Assert.Equal(2, model.ResearchedCount);
        Assert.Equal(TechNodeStatus.Researched, model.Find("basicRocketry")!.Status);
        Assert.Equal(TechNodeStatus.Locked, model.Find("heavyRocketry")!.Status);
        var detail = s.BuildTechNodeDetail("generalRocketry")!;
        Assert.Equal(ResearchResult.NotEnoughScience, detail.Check);
        Assert.False(detail.CanResearch);
        Assert.NotEmpty(detail.Parts);
        Assert.Equal(model.Find("generalRocketry")!.PartCount, detail.Parts.Count);

        // A hidden node cannot be researched, whatever the balance.
        s.AddSciencePoints(5000);
        Assert.Equal(ResearchResult.UnknownNode, s.ResearchNode("nanolathing"));
        Assert.Null(s.BuildTechNodeDetail("nanolathing"));

        // Sandbox: nothing to research.
        // Sandbox: nothing to research, every part is available, the tree is off.
        var sandbox = Pad("Sandbox")!;
        Assert.Equal(ResearchResult.NotInThisMode, sandbox.ResearchNode("basicRocketry"));
        Assert.All(sandbox.TechParts!.ListedParts, p => Assert.True(sandbox.PartAvailability.IsAvailable(p)));
        Assert.False(sandbox.TechEnabled);
        Assert.False(sandbox.BuildTechTree().Enabled);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_a_craft_with_locked_parts_is_refused_with_the_parts_named_until_they_are_researched()
    {
        var s = Pad("Science");
        if (s == null)
            return;
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot!;
        var path = Path.Combine(root, "Ships", "VAB", "Kerbal X.craft");
        var refusal = s.LaunchRefusalForCraftFile(path, s.TechParts!);
        _out.WriteLine(refusal);
        Assert.NotNull(refusal);
        Assert.StartsWith("Cannot launch:", refusal);
        Assert.Contains("Mk1-3 Command Pod (Command Modules)", refusal);
        // Research every node: the same craft may launch.
        s.UnlockAllTech();
        Assert.Null(s.LaunchRefusalForCraftFile(path, s.TechParts!));
        // Sandbox never refuses.
        Assert.Null(Pad("Sandbox")!.LaunchRefusalForCraftFile(path, s.TechParts!));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_research_survives_a_save_and_a_resume_and_a_revert_does_not_undo_it()
    {
        var s = Pad("Science");
        if (s == null)
            return;
        // A new science game: the start node only, the start parts only (63 nodes in the file).
        Assert.Equal(63, s.TechTree!.All.Count);
        Assert.Equal(new[] { "start" }, s.Tech.Nodes.ToArray());
        var catalogue = s.TechParts!;
        var available = catalogue.ListedParts.Where(s.PartAvailability.IsAvailable).ToList();
        var expected = catalogue.ListedParts.Count(p => string.IsNullOrEmpty(p.TechRequired) || p.TechRequired == "start");
        _out.WriteLine($"available {available.Count} of {catalogue.ListedParts.Count} listed parts in a new science game (expected {expected})");
        Assert.Equal(expected, available.Count);
        Assert.True(available.Count > 0 && available.Count < catalogue.ListedParts.Count);

        s.AddSciencePoints(100);
        s.RecordLaunch("Science Jr.", "x.craft", "text", RevertRecord.VabFacility, SpawnSite.Pad, null);
        Assert.Equal(ResearchResult.Researched, s.ResearchNode("basicRocketry"));
        Assert.Equal(ResearchResult.Researched, s.ResearchNode("engineering101"));
        var text = s.World.ToFlightSaveText();
        Assert.Contains(TechState.NodeName, text);

        var t = Pad("Science")!;
        Assert.Equal(new[] { "start" }, t.Tech.Nodes.ToArray());
        FlightResume.Apply(t, text);
        Assert.Equal(new[] { "basicRocketry", "engineering101", "start" }, t.Tech.Nodes.OrderBy(x => x).ToArray());
        Assert.Equal(90.0, t.ScienceBalance, 9);

        // A revert puts the launch-time clock and ledger back; the research stays and so does its cost.
        t.RestoreLaunchClock(t.Revert!);
        Assert.True(t.Tech.Has("basicRocketry"));
        Assert.Equal(90.0, t.ScienceBalance, 9);
    }
}
