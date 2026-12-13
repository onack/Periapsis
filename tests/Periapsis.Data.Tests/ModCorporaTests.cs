// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 2335 (slice 1): the mod-set lookup (<see cref="ModTier"/>, <see cref="ModCorpora"/>) on scratch <c>GameData</c> trees under
/// <see cref="TestTemp"/>. The lookup takes its environment as a function, so these tests set no process variable and need no restore.
/// </summary>
public sealed class ModCorporaTests
{
    private const string Modtest = "PERIAPSIS_MOD_CORPUS";
    private const string Rss = "PERIAPSIS_RSS_CORPUS";

    /// <summary>A scratch install-shaped root with a <c>GameData</c> folder holding the entries: a name ending in <c>.dll</c> is a file, any other a folder.</summary>
    private static string Tree(params string[] entries)
    {
        var root = Path.Combine(TestTemp.Root, "modcorpora-" + Guid.NewGuid().ToString("N")[..8]);
        var gameData = Path.Combine(root, "GameData");
        Directory.CreateDirectory(gameData);
        foreach (var e in entries)
        {
            if (e.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                File.WriteAllText(Path.Combine(gameData, e), "x");
            else
                Directory.CreateDirectory(Path.Combine(gameData, e));
        }
        return root;
    }

    /// <summary>A scratch folder with no <c>GameData</c>: a variable naming it is set but not present.</summary>
    private static string NoGameData()
    {
        var root = Path.Combine(TestTemp.Root, "modcorpora-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        return root;
    }

    private static Func<string, string?> Env(params (string Variable, string? Value)[] vars)
    {
        var map = vars.ToDictionary(v => v.Variable, v => v.Value);
        return name => map.TryGetValue(name, out var value) ? value : null;
    }

    [Fact]
    public void A_set_whose_gamedata_holds_the_folder_is_the_root()
    {
        var modtest = Tree("KAS");
        Assert.Equal(modtest, ModTier.Find(Env((Modtest, modtest)), null, new[] { "KAS" }, () => null));
    }

    [Fact]
    public void A_file_entry_in_gamedata_counts_as_a_folder()
    {
        var modtest = Tree("ModuleManager.4.2.3.dll");
        Assert.Equal(modtest, ModTier.Find(Env((Modtest, modtest)), null, new[] { "ModuleManager.4.2.3.dll" }, () => null));
    }

    [Fact]
    public void A_missing_folder_gives_no_root()
    {
        var modtest = Tree("KAS");
        Assert.Null(ModTier.Find(Env((Modtest, modtest)), null, new[] { "KAS", "ProceduralFairings" }, () => null));
    }

    [Fact]
    public void The_first_set_in_list_order_holding_every_folder_wins()
    {
        var modtest = Tree("KAS");
        var rss = Tree("KAS", "RealSolarSystem");
        var env = Env((Modtest, modtest), (Rss, rss));
        Assert.Equal(modtest, ModTier.Find(env, null, new[] { "KAS" }, () => null));
        // The modtest set lacks RealSolarSystem, so the search falls through to the realism set.
        Assert.Equal(rss, ModTier.Find(env, null, new[] { "RealSolarSystem" }, () => null));
    }

    [Fact]
    public void A_pinned_set_ignores_the_other_set()
    {
        var modtest = Tree("KAS");
        var rss = Tree("RealSolarSystem");
        var env = Env((Modtest, modtest), (Rss, rss));
        Assert.Null(ModTier.Find(env, "rss", new[] { "KAS" }, () => null));
        Assert.Equal(modtest, ModTier.Find(env, "modtest", new[] { "KAS" }, () => null));
        Assert.Equal(rss, ModTier.Find(env, "rss", new[] { "RealSolarSystem" }, () => null));
    }

    [Fact]
    public void The_reference_install_is_the_fallback_only_when_folders_are_named()
    {
        var install = Tree("KAS");
        var env = Env();
        Assert.Equal(install, ModTier.Find(env, null, new[] { "KAS" }, () => install));
        Assert.Null(ModTier.Find(env, null, Array.Empty<string>(), () => install));
    }

    [Fact]
    public void Only_variables_naming_a_gamedata_folder_are_present()
    {
        var modtest = Tree("KAS");
        var rss = NoGameData();
        var present = ModCorpora.PresentIn(Env((Modtest, modtest), (Rss, rss)));
        Assert.Equal(new[] { "modtest" }, present.Select(p => p.Name));
        Assert.Equal(new[] { "modtest" }, ModCorpora.PresentIn(Env((Modtest, modtest), (Rss, null))).Select(p => p.Name));
    }

    [Fact]
    public void The_unpinned_skip_names_the_folders_missing_from_the_set_that_lacks_fewest()
    {
        var modtest = Tree("KAS");
        var text = ModTier.SkipTextIn(Env((Modtest, modtest)), null, new[] { "KAS", "ProceduralFairings" });
        Assert.Equal("mod-skip: missing GameData/ProceduralFairings in every set (modtest: present, rss: unset)", text);
    }

    [Fact]
    public void The_pinned_skip_names_the_pinned_set_and_its_missing_folder()
    {
        var modtest = Tree("KAS");
        var text = ModTier.SkipTextIn(Env((Modtest, modtest)), "rss", new[] { "RealSolarSystem" });
        Assert.Equal("mod-skip: missing GameData/RealSolarSystem in set rss (rss: unset)", text);
    }

    [Fact]
    public void A_skip_with_no_folder_named_says_gamedata()
    {
        Assert.Equal("mod-skip: missing GameData in every set (modtest: unset, rss: unset)", ModTier.SkipTextIn(Env(), null, Array.Empty<string>()));
    }

    [Fact]
    public void An_unknown_set_name_is_refused()
    {
        Assert.Throws<ArgumentException>(() => ModTier.Find(Env(), "nope", new[] { "KAS" }, () => null));
    }
}
