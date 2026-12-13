// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1638: the mods of the 16-folder editor run together, every one of their parts given to the layer's editor ship on its own (as the editor does when a
/// part is picked), with the exceptions grouped by type and the mod's own frame. The layer-side twin of <c>editor-part-mods</c> with those folders.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class ModSetEditorTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones (the sixteen of <see cref="Folders"/>).</summary>
    internal static readonly string[] Needs =
    {
        "000_Harmony", "B9AnimationModules", "B9PartSwitch", "B9_Aerospace", "ReStock", "ReStockPlus", "NearFutureProps", "CommunityResourcePack", "JSI",
        "ContractConfigurator", "SCANsat", "Firespitter", "DMagicOrbitalScience", "SmokeScreen", "DynamicBatteryStorage", "SystemHeat",
    };

    private readonly ITestOutputHelper _out;

    public ModSetEditorTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    internal static readonly string[] Folders =
    {
        "000_Harmony", "B9AnimationModules", "B9PartSwitch", "B9_Aerospace", "ReStock", "ReStockPlus", "NearFutureProps", "CommunityResourcePack", "JSI",
        "ContractConfigurator", "SCANsat", "Firespitter", "DMagicOrbitalScience", "SmokeScreen", "DynamicBatteryStorage", "SystemHeat",
    };

    [ModFact("000_Harmony", "B9AnimationModules", "B9PartSwitch", "B9_Aerospace", "ReStock", "ReStockPlus", "NearFutureProps", "CommunityResourcePack", "JSI", "ContractConfigurator", "SCANsat", "Firespitter", "DMagicOrbitalScience", "SmokeScreen", "DynamicBatteryStorage", "SystemHeat")]
    public void Every_part_of_the_sixteen_mods_goes_through_the_editor_ship()
    {
        var root = ModTier.RootRequired(Needs);
        var p = CorpusCopy.Provider(Folders);
        IExternalModuleProvider provider = p;
        p.SupplySceneBodies(new[]
        {
            new ExternalBody("Star", null, 2.616e8, 1.1723328e18, 432000, false, 0, 0, 0, 0, 0, 0, 0, 0, (0, 0, 0)),
            new ExternalBody("Homeworld", "Star", 600000, 3.5316e12, 21549.425, true, 70000, 13599840256, 0, 0, 0, 0, 3.14, 0, (13599840256, 0, 0)) { Home = true },
        });
        var misses = new Dictionary<string, int>();
        PeriapsisMiss.Listener = m => misses[m] = misses.GetValueOrDefault(m) + 1;
        p.EnterScene(ExternalScene.Editor);
        var catalogue = BootstrapData.Fresh(root, parallel: false).Parts.OrThrow().Value!;
        var parts = catalogue.Parts.Where(d => d.SourceNode.SourceFile is { } s && Folders.Any(f => s.StartsWith(f + "/", StringComparison.OrdinalIgnoreCase))).ToList();
        // A part whose model lives in a mod folder this corpus lacks (DMagic's storage-system parts need the storage mod): plan 1640, the layer itself leaves it
        // out with a logged reason (its modules would look for the model's animations and find none); it is given to the editor ship like any other part.
        var gameData = Path.Combine(root, "GameData");
        var absent = parts.Where(d => NativeModuleProvider.AbsentModelFolder(d, gameData) is not null).ToList();
        _out.WriteLine($"absent-model parts (the layer leaves them out): {string.Join(", ", absent.Select(d => d.Name))}");
        var infos = new List<string>();
        p.Log = (kind, text) => { if (kind == "Info" && text.Contains("left out of the mod layer", StringComparison.Ordinal)) infos.Add(text); };
        var pod = catalogue.TryGet("mk1pod_v2", out var podDef) ? podDef : null;
        foreach (var d in parts)
        {
            provider.SupplyEditorCraft(new ExternalEditorCraft("One", false, new[] { new ExternalEditorCraftPart("e0", d, -1, null) }));
            // and once under a pod, as a part attached to a craft
            if (pod is not null)
                provider.SupplyEditorCraft(new ExternalEditorCraft("Two", false, new[] { new ExternalEditorCraftPart("e0", pod, -1, null), new ExternalEditorCraftPart("e1", d, 0, null) }));
            for (var i = 0; i < 3; i++)
                provider.SceneStep(0.02);
        }
        provider.SupplyEditorCraft(null);
        _out.WriteLine($"{parts.Count} parts; {p.Digest.Total} exception lines in {p.Digest.Groups.Count} groups; {p.ErrorLines} error lines the mods logged themselves");
        foreach (var g in p.Digest.Groups)
            _out.WriteLine($"{g.Count}\t{g.Type}\t{g.ModFrame}\t{g.Site}");
        PeriapsisMiss.Listener = null;
        foreach (var (m, n) in misses.OrderByDescending(x => x.Value))
            _out.WriteLine($"miss {n}\t{m}");
        foreach (var g in p.Digest.Groups.Take(8))
            _out.WriteLine("---\n" + string.Join("\n", g.FirstText.Split('\n').Take(12)));
        Assert.True(parts.Count > 300);
        Assert.Equal(absent.Count, infos.Count); // one reason line per left-out part
        Assert.True(absent.Count >= 13, "DMagic's storage-system parts are in the corpus: " + absent.Count);
        Assert.True(p.Digest.Total <= Residual, $"{p.Digest.Total} exception lines");
    }

    /// <summary>
    /// Plan 1653: with the mods in a copy of their own (a plugin root without the stock folders), ReStock's asset blacklist finds its stock urls through
    /// the install's GameData, so it logs no "No files found matching url" lines (184 a run before).
    /// </summary>
    [ModFact("000_Harmony", "B9AnimationModules", "B9PartSwitch", "B9_Aerospace", "ReStock", "ReStockPlus", "NearFutureProps", "CommunityResourcePack", "JSI", "ContractConfigurator", "SCANsat", "Firespitter", "DMagicOrbitalScience", "SmokeScreen", "DynamicBatteryStorage", "SystemHeat")]
    public void The_stock_folders_are_in_the_database_root_for_a_separate_plugin_root()
    {
        var root = ModTier.RootRequired(Needs);
        var folders = new[] { "000_Harmony", "ReStock" };
        var p = CorpusCopy.Provider(folders);
        var lines = new List<string>();
        p.Log = (kind, text) => { if (text.Contains("No files found matching url", StringComparison.Ordinal)) lines.Add(text.Split('\n')[0]); };
        p.EnterScene(ExternalScene.Editor);
        for (var i = 0; i < 10; i++)
            p.SceneStep(0.02);
        var rootDir = GameDatabase.Instance.root;
        _out.WriteLine($"database root folders: {string.Join(", ", rootDir.children.Select(c => c.name))}");
        _out.WriteLine($"ReStock 'No files found' lines: {lines.Count}");
        foreach (var l in lines.Take(5))
            _out.WriteLine(l);
        Assert.Contains(rootDir.children, c => c.name == "Squad");
        // Alone, 4 lines are left; they name folders this install does not have (zDeprecated/.../liquidEngineLV-1/, liquidEngineLV-1R/, ServiceBay/,
        // rcsBlockRV-105/: its folders carry a _v1 suffix), so the original logs them too. After other classes in one run (the database root then also
        // holds ReStockPlus's lists) 18. Held: no line names a file or folder that exists in the install.
        var stock = Path.Combine(root, "GameData");
        foreach (var l in lines)
        {
            var url = l[(l.IndexOf("url ", StringComparison.Ordinal) + 4)..].Trim();
            if (url.Contains('*'))
                continue;
            var at = Path.Combine(stock, url.TrimEnd('/').Replace('/', Path.DirectorySeparatorChar));
            Assert.False(File.Exists(at) || Directory.Exists(at), "reported missing but present: " + url);
        }
    }

    /// <summary>The explained residual (see plan 1638's Outcome).</summary>
    private const int Residual = 0;
}
