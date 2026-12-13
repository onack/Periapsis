// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1633: a ninth mod from its own DLL in a flight: B9PartSwitch's <c>ModuleB9PartSwitch</c> on a B9 fuselage extension (its fuel switch: structural,
/// liquid fuel, fuel and oxidiser, monopropellant). The module loads its subtypes from the part config, starts, reports its subtype, and a switch by name
/// (its public <c>SwitchSubtype</c>) changes the part's resources in the stand-in; no exception. Members are read by name from B9PartSwitch.dll's
/// metadata (modsigs).
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class B9PartSwitchFromDllTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "B9PartSwitch" };

    private readonly ITestOutputHelper _out;
    private static BootstrapData? _data;

    public B9PartSwitchFromDllTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    private const string Tank = "B9_Aero_HL_Extension_A";

    [ModFact("B9PartSwitch")]
    public void Fuel_switch_starts_and_switches_from_the_dll()
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "B9PartSwitch" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is not ("Exception" or "Error"))
                    return;
                var lines = t.Split('\n');
                exceptions.Add(k + ": " + lines[0].Trim() + " @" + string.Join(" < ", lines.Where(l => l.TrimStart().StartsWith("at ", StringComparison.Ordinal)).Take(3).Select(l => l.Trim().Split(" in ")[0])));
            },
        };
        ExternalModules.Provider = provider;
        var dir = Path.Combine(CorpusCopy.RunRoot, "periapsis-1633-b9ps-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craft = Path.Combine(dir, "b9.craft");
        File.WriteAllText(craft, "ship = B9 Switch Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + Tank + "_200\n\tattN = bottom," + Tank + "_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Tank + "_200\n\tpos = 0,-1.5,0\n\trot = 0,0,0,1\n\tattN = top,mk1pod.v2_100_0|0|0\n}\n\n");
        _data = InstallDataCache.For(root);
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, CraftPath = craft, Data = _data, SpawnOnPad = true }).Session!;
        for (var i = 0; i < 25; i++)
            s.Step(0.02);
        var world = provider.World!;
        // Plan 1795: the craft's part sits on its own stand-in vessel, not always the active one.
        var part = world.Vessels.SelectMany(v => v.parts).FirstOrDefault(p => p.Modules.Cast<PartModule>().Any(m => m.GetType().Name == "ModuleB9PartSwitch"));
        Assert.NotNull(part);
        var module = part!.Modules.Cast<PartModule>().First(m => m.GetType().Name == "ModuleB9PartSwitch");
        T Get<T>(string property) => (T)module.GetType().GetProperty(property)!.GetValue(module)!;
        string Resources() => string.Join(", ", part.Resources.Select(r => $"{r.resourceName} {r.amount:F0}/{r.maxAmount:F0}"));
        var count = Get<int>("SubtypesCount");
        var startName = Get<string>("CurrentSubtypeName");
        _out.WriteLine($"subtypes {count}; current '{startName}' (index {Get<int>("SubtypeIndex")}); stand-in resources: {Resources()}");

        module.GetType().GetMethod("SwitchSubtype")!.Invoke(module, new object[] { "MonoPropellant" });
        s.Step(0.02);
        var switchedName = Get<string>("CurrentSubtypeName");
        _out.WriteLine($"after SwitchSubtype(MonoPropellant): current '{switchedName}'; stand-in resources: {Resources()}");
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        Assert.True(count >= 4, "the fuel switch's subtypes are loaded from the part config");
        Assert.Equal("MonoPropellant", switchedName);
        Assert.Equal("MonoPropellant", Assert.Single(part.Resources).resourceName);
        // No exception escapes the mod's code. The mod logs one kind of error itself: two installed mods define the same three tank types (the corpus's
        // own files) [C]. Plan 1634: its tooltip prefab is built now (the layer's title-and-text prefab has the two labels it looks up).
        Assert.DoesNotContain(exceptions, e => e.StartsWith("Exception:", StringComparison.Ordinal));
        Assert.All(exceptions, e => Assert.True(e.Contains("already exists", StringComparison.Ordinal), e));
        // Plan 1711: each "already exists" is one tank-type name that two unconditional B9_TANK_TYPE files define (LiquidFuel and LFO: B9PartSwitch and
        // Mk2Expansion; Xenon: Mk2Expansion and Near Future Construction). The database hands each node once: a second pass of the loader would name
        // every type it holds (MonoPropellant, Battery, ...), not these three.
        var names = exceptions.Select(e => System.Text.RegularExpressions.Regex.Match(e, @"tank type (\S+) already exists").Groups[1].Value).OrderBy(n => n, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "LFO", "LiquidFuel", "Xenon" }, names);
    }

    /// <summary>
    /// Plan 1634: B9PartSwitch's subtype switch in the editor reaches the DLL. Its subtype index field (the mod's own selector control) shows in the editor
    /// part window as a stepped slider over the subtypes; setting it runs the mod's change handler, and the craft keeps what the module saves.
    /// </summary>
    [ModFact("B9PartSwitch")]
    public void Subtype_switch_in_the_editor_reaches_the_dll() => SubtypeSwitch(Tank);

    /// <summary>Plan 1635: the harness part of plan 1634 (several switcher modules), whose saved craft listed <c>currentSubtype</c> twice.</summary>
    [ModFact("B9PartSwitch")]
    public void Subtype_switch_on_a_part_with_several_switchers_saves_each_once() => SubtypeSwitch("B9_Aero_HL_Extension_A");

    /// <summary>The cryogenic tank pack's hydrogen tank: its fuel switch (hydrogen and oxidiser, hydrogen, methane, methalox, oxidiser) and its finish switch.</summary>
    [ModFact("B9PartSwitch")]
    public void Subtype_switch_on_the_cryogenic_hydrogen_tank_reaches_the_dll()
    {
        if (Directory.Exists(Path.Combine(ModTier.RootRequired(Needs), "GameData", "CryoTanks")))
            SubtypeSwitch("hydrogen-125-1");
    }

    private void SubtypeSwitch(string Tank)
    {
        var root = ModTier.RootRequired(Needs);
        var exceptions = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "B9PartSwitch" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) =>
            {
                if (k is "Exception")
                    exceptions.Add(t.Split('\n')[0]);
            },
        };
        ExternalModules.Provider = provider;
        _data = InstallDataCache.For(root);
        var catalogue = _data.Parts.Value!;
        var craftText = "ship = B9 Editor Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + Tank + "_200\n\tattN = bottom," + Tank + "_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + Tank + "_200\n\tpos = 0,-1.5,0\n\trot = 0,0,0,1\n\tattN = top,mk1pod.v2_100_0|0|0\n}\n\n";
        var draft = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(
            EditorAssemblyDraftCraftLoader.Load(Periapsis.Data.Craft.CraftDocument.Parse(craftText), catalogue)).Draft;
        var entry = draft.Entries.First(e => e.PartName == Tank).EntryId;
        var def = catalogue.ByName[Tank];
        // Plan 1978: the editor holds its ship (EditorLogic.RootPart) while a field is set, as it does in the head (the head supplies the craft on every change).
        // Without it the mod's change handler reads a null root and throws.
        provider.SupplyEditorCraft(ExternalEditorCraft.FromDraft(draft, n => catalogue.TryGet(n, out var d) ? d : null, "B9 Editor Test"));
        var window = PartWindowModel.BuildEditor(draft, entry, def, "tank");
        foreach (var s in window.Sliders)
            _out.WriteLine($"  editor slider {s.Id} '{s.Label}' {s.Value} [{s.Min}, {s.Max}]");
        // Plan 2111: the subtype index is an option chooser (one option per subtype), not a slider.
        var slider = window.Choices.First(s => s.Id.EndsWith(":currentSubtypeIndex", StringComparison.Ordinal));
        Assert.True(slider.Options.Count >= 4, "every subtype is an option");
        Assert.Null(PartWindowModel.ApplyEditor(draft, entry, def, slider.Id, 2));
        var after = PartWindowModel.BuildEditor(draft, entry, def, "tank").Choices.First(s => s.Id == slider.Id);
        _out.WriteLine($"  set the subtype to 2: the DLL holds {after.Index}");
        // Plan 1635: the saved switcher module carries currentSubtype once (plan 1634's harness craft listed it twice).
        var kept = draft.KeptModulesOf(entry) ?? Array.Empty<Periapsis.Data.Config.ConfigNode>();
        foreach (var n in kept)
            _out.WriteLine("  kept module " + string.Join("; ", n.Children.OfType<Periapsis.Data.Config.ConfigPair>().Select(p => p.Key + "=" + p.Value)));
        foreach (var n in kept.Where(n => n.GetValues("name") is { Count: > 0 } v && v[0] == "ModuleB9PartSwitch"))
            Assert.True(n.GetValues("currentSubtype").Count <= 1, "currentSubtype " + n.GetValues("currentSubtype").Count + " times");
        foreach (var e in exceptions.Distinct())
            _out.WriteLine("exception: " + e);
        Assert.Equal(2, after.Index);
        Assert.Empty(exceptions);
    }

    [ModFact("B9PartSwitch")]
    public void Subtypes_find_their_attach_nodes_on_every_editor_build() => SubtypeNodes("truss-octo-angled-01");

    [ModFact("B9PartSwitch")]
    public void Subtypes_find_their_attach_nodes_on_every_editor_build_crew() => SubtypeNodes("truss-octo-angled-crew-01");

    /// <summary>
    /// Plan 2172: attach nodes written as <c>NODE { name; transform }</c> blocks (a pod's <c>jet1</c>, a cluster mount's <c>Node_1</c>) are on the part B9
    /// initialises, under the name as written (the original stacks them as nodes of that id), so a subtype's <c>node = jet1</c> finds one.
    /// </summary>
    [ModFact("B9PartSwitch")]
    public void Subtypes_find_attach_nodes_written_as_node_blocks_pod() => NodeBlocks("command-mk4-1");

    [ModFact("B9PartSwitch")]
    public void Subtypes_find_attach_nodes_written_as_node_blocks_mount() => NodeBlocks("nflv-cluster-mount-lower-75-2");

    private void NodeBlocks(string partName)
    {
        var root = ModTier.RootRequired(Needs);
        var errors = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "B9PartSwitch" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => errors.Add(k + ": " + t.Split('\n')[0]),
        };
        ExternalModules.Provider = provider;
        _data = InstallDataCache.For(root);
        var def = _data.Parts.Value!.ByName[partName];
        Assert.NotNull(provider.DescribePart(def));
        Assert.NotEmpty(ExternalModules.EditorFields(def, null));
        foreach (var e in errors.Distinct())
            _out.WriteLine(e);
        Assert.DoesNotContain(errors, e => e.Contains("attach nodes", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(errors, e => e.Contains("Initialization errors", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Plan 2114: a part whose subtypes each name a stack node (<c>node = top02</c>) initialises without B9's "No attach nodes matching" error however
    /// often the editor builds it (the part list's search describes it, then each field read builds a throwaway part). The owner saw the warning dialog
    /// while searching the part list.
    /// </summary>
    private void SubtypeNodes(string partName)
    {
        var root = ModTier.RootRequired(Needs);
        var errors = new List<string>();
        var provider = new NativeModuleProvider(CorpusCopy.Content(Needs), CorpusCopy.Folders(new[] { "B9PartSwitch" }, out var pluginRoot), pluginRoot)
        {
            Log = (k, t) => errors.Add(k + ": " + t.Split('\n')[0]),
        };
        ExternalModules.Provider = provider;
        _data = InstallDataCache.For(root);
        var def = _data.Parts.Value!.ByName[partName];
        Assert.NotNull(provider.DescribePart(def)); // the part list's search
        Assert.NotEmpty(ExternalModules.EditorFields(def, null));
        Assert.NotEmpty(ExternalModules.EditorFields(def, null)); // a second one
        // Placed in the editor, then switched to each other subtype: the warning stays away and the part keeps the nodes the DLL leaves it.
        var catalogue = _data.Parts.Value!;
        var craftText = "ship = B9 Node Test\nversion = periapsis-test\ntype = VAB\n\n"
            + "PART\n{\n\tpart = mk1pod.v2_100\n\tpos = 0,0,0\n\trot = 0,0,0,1\n\tlink = " + partName + "_200\n\tattN = bottom," + partName + "_200_0|0|0\n}\n\n"
            + "PART\n{\n\tpart = " + partName + "_200\n\tpos = 0,-1.5,0\n\trot = 0,0,0,1\n\tattN = bottom,mk1pod.v2_100_0|0|0\n}\n\n";
        var draft = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(
            EditorAssemblyDraftCraftLoader.Load(Periapsis.Data.Craft.CraftDocument.Parse(craftText), catalogue)).Draft;
        var entry = draft.Entries.First(e => e.PartName == partName).EntryId;
        provider.SupplyEditorCraft(ExternalEditorCraft.FromDraft(draft, n => catalogue.TryGet(n, out var d) ? d : null, "B9 Node Test"));
        var chooser = PartWindowModel.BuildEditor(draft, entry, def, "truss").Choices.First(s => s.Id.EndsWith(":currentSubtypeIndex", StringComparison.Ordinal));
        Assert.Equal(3, chooser.Options.Count);
        foreach (var index in new[] { 1, 2, 0, 1 })
        {
            Assert.Null(PartWindowModel.ApplyEditor(draft, entry, def, chooser.Id, index));
            var kept = draft.KeptModulesOf(entry);
            var nodes = provider.PartScale(def, kept)?.AttachNodePositions;
            _out.WriteLine($"subtype {index}: nodes {string.Join(", ", nodes?.Keys ?? Array.Empty<string>())}");
            Assert.NotNull(nodes);
            Assert.Contains("top0" + (index + 1), nodes!.Keys);
            // The draft stacks on the data layer's definition bound to the chosen subtype: exactly that subtype's top node.
            var bound = def.WithSavedB9(kept).GetAttachmentNodes().Where(n => n.Key.StartsWith("node_stack_top0", StringComparison.Ordinal)).Select(n => n.Key).ToList();
            Assert.Equal(new[] { "node_stack_top0" + (index + 1) }, bound);
        }
        foreach (var e in errors.Distinct())
            _out.WriteLine(e);
        Assert.DoesNotContain(errors, e => e.Contains("attach nodes", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(errors, e => e.Contains("Initialization errors", StringComparison.OrdinalIgnoreCase));
    }
}