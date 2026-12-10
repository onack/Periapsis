// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1449: per-game mod lists: the set, the diff against what is installed and loaded, and a config database read with some folders left off.</summary>
public sealed class ModSetTests
{
    private static string Temp(params (string Path, string Text)[] files)
    {
        var root = Path.Combine(TestTemp.Root, "periapsis-1449-" + Guid.NewGuid().ToString("N"));
        foreach (var (path, text) in files)
        {
            var full = Path.Combine(root, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }
        return root;
    }

    [Fact]
    public void Select_all_and_select_none_are_the_installed_mods_and_no_mod()
    {
        // Plan 1731: the mods page's buttons build these sets; stock folders in the listing never become mods.
        var installed = new[] { "Squad", "ModB", "ModA", "SquadExpansion" };
        var all = ModSet.AllOf(installed);
        Assert.Equal(new[] { "ModA", "ModB" }, all.Folders);
        Assert.True(all.Equals(ModSet.AllOf(new[] { "ModA", "modb" })));
        Assert.Empty(ModSet.NoneOf.Folders);
        Assert.True(ModSet.NoneOf.Equals(new ModSet(Array.Empty<string>())));
        Assert.False(ModSet.NoneOf.Equals(all));
        Assert.True(ModSet.NoneOf.Includes("Squad"));
    }

    [Fact]
    public void A_set_drops_stock_folders_and_ignores_case()
    {
        var set = new ModSet(new[] { "Squad", "SquadExpansion", "ModA", "moda", " ModB ", "" });
        Assert.Equal(new[] { "ModA", "ModB" }, set.Folders);
        Assert.True(set.Includes("Squad"));
        Assert.True(set.Includes("SQUADEXPANSION"));
        Assert.True(set.Includes("modb"));
        Assert.False(set.Includes("ModC"));
        Assert.True(set.IncludesPath("ModuleManager.dll"));
        Assert.True(set.IncludesPath("ModA/Parts/x.cfg"));
        Assert.False(set.IncludesPath("ModC/Parts/x.cfg"));
        Assert.Equal(new ModSet(new[] { "MODB", "moda" }), set);
    }

    [Fact]
    public void The_list_round_trips_through_text_argument_and_file()
    {
        var set = new ModSet(new[] { "ModB", "ModA" });
        Assert.Equal(set, ModSet.Parse("# a comment\nModA\n\nModB\n"));
        Assert.Equal(set, ModSet.ParseArgument(set.ToArgument()));
        Assert.Equal("ModA,ModB", set.ToArgument());
        Assert.Empty(ModSet.ParseArgument("").Folders);
        var dir = Temp();
        try
        {
            Assert.Null(ModSet.Read(dir));
            set.Write(dir);
            Assert.Equal(set, ModSet.Read(dir));
            new ModSet(Array.Empty<string>()).Write(dir);
            Assert.Empty(ModSet.Read(dir)!.Folders);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_diff_names_missing_disabled_and_extra_mods()
    {
        var installed = new[] { "ModA", "ModB", "ModC" };
        var loaded = new ModSet(new[] { "ModA", "ModB" });
        // The save wants ModA (loaded), ModC (installed, not loaded), ModGone (not installed); ModB is loaded but not in the save.
        var diff = ModSetDiff.Compare(new ModSet(new[] { "ModA", "ModC", "ModGone" }), installed, loaded);
        Assert.Equal(new[] { "ModGone" }, diff.Missing);
        Assert.Equal(new[] { "ModC" }, diff.Disabled);
        Assert.Equal(new[] { "ModB" }, diff.NotInSave);
        Assert.True(diff.HasMissing);
        Assert.True(diff.NeedsRestart);
        Assert.False(diff.IsEmpty);

        // An equal set, and a game with no list, differ in nothing.
        var twoInstalled = new[] { "ModA", "ModB" };
        var oneLoaded = new ModSet(new[] { "ModA" });
        Assert.True(ModSetDiff.Compare(new ModSet(new[] { "moda" }), twoInstalled, oneLoaded).IsEmpty);
        Assert.True(ModSetDiff.Compare(null, twoInstalled, oneLoaded).IsEmpty);
    }

    [Fact]
    public void A_save_that_wants_fewer_mods_needs_a_restart_without_missing_ones()
    {
        var diff = ModSetDiff.Compare(new ModSet(Array.Empty<string>()), new[] { "ModA" }, ModSet.AllOf(new[] { "ModA" }));
        Assert.False(diff.HasMissing);
        Assert.True(diff.NeedsRestart);
        Assert.Equal(new[] { "ModA" }, diff.NotInSave);
    }

    [Fact]
    public void A_restart_line_replaces_the_old_mod_and_game_arguments()
    {
        var mods = new ModSet(new[] { "ModA", "ModB" });
        var line = ModRelaunch.Arguments(new[] { "--path", "x", "--", "-saves", "s", "-mods", "Old", "-open-game", "old", "-open-point", "p" }, mods, "new-game", "persistent");
        Assert.Equal(new[] { "--path", "x", "--", "-saves", "s", "-mods", "ModA,ModB", "-open-game", "new-game", "-open-point", "persistent" }, line);
        // No separator yet: it is added; no game: only the mods; an empty set is an empty value.
        // Plan 1452: a scripted or background run's relaunch keeps every engine and user argument that keeps it hidden, silent, capped and on its temporary folders.
        var scripted = new[] { "--path", "p", "--audio-driver", "Dummy", "--max-fps", "30", "--", "-harness", "modlist", "-background", "-saves", "s", "-content-settings", "c", "-game-settings", "g", "-out", "o", "-mods", "Old", "-open-game", "old" };
        var kept = ModRelaunch.Arguments(scripted, mods, "new-game", null).ToList();
        foreach (var a in new[] { "--path", "--audio-driver", "Dummy", "--max-fps", "30", "-harness", "modlist", "-background", "-saves", "s", "-content-settings", "c", "-game-settings", "g", "-out", "o" })
            Assert.Contains(a, kept);
        Assert.Equal(1, kept.Count(a => a == "--"));
        Assert.Equal(1, kept.Count(a => a == "-mods"));
        Assert.DoesNotContain("Old", kept);
        var bare = ModRelaunch.Arguments(new[] { "--path", "x" }, new ModSet(Array.Empty<string>()), null, null);
        Assert.Equal(new[] { "--path", "x", "--", "-mods", "" }, bare);
    }

    [Fact]
    public void The_switchable_entries_are_the_mod_folders_only()
    {
        var scan = new[]
        {
            new ModFolderInfo("Squad", true, 1, 1, 0, 0), new ModFolderInfo("ModA", false, 1, 4, 0, 0),
            new ModFolderInfo("Patcher.dll", false, 0, 0, 0, 1),
        };
        Assert.Equal(new[] { "ModA" }, ModFolderReport.ModsOf(scan).Select(i => i.Folder).ToArray());
    }

    [Fact]
    public void Installed_folders_are_the_directories_that_are_not_stock()
    {
        var root = Temp(("Squad/a.cfg", ""), ("SquadExpansion/a.cfg", ""), ("ModA/a.cfg", ""), ("ModB/a.cfg", ""), ("Manager.dll", ""));
        try
        {
            Assert.Equal(new[] { "ModA", "ModB" }, ModSet.InstalledFolders(root));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void A_database_without_a_mod_leaves_out_its_parts_and_the_patches_that_need_it()
    {
        var root = Temp(
            ("Squad/Parts/a.cfg", "PART { name = stockA\n x = 1 }"),
            ("ModA/Parts/b.cfg", "PART { name = modB\n x = 1 }"),
            ("ModA/Patch.cfg", "@PART[stockA]:NEEDS[ModA] { @x = 2 }"),
            ("ModC/Patch.cfg", "@PART[stockA]:NEEDS[ModC] { %y = 3 }"),
            ("ModC/Parts/c.cfg", "PART { name = modC\n x = 1 }"));
        try
        {
            var all = ConfigDatabase.Build(root);
            var allParts = all.TopLevel("PART").ToDictionary(n => n.Node.GetValues("name")[0], n => n.Node);
            Assert.Equal(new[] { "modB", "modC", "stockA" }, allParts.Keys.OrderBy(k => k).ToArray());
            Assert.Equal("2", allParts["stockA"].GetValues("x")[0]);
            Assert.Equal("3", allParts["stockA"].GetValues("y")[0]);

            var onlyA = ConfigDatabase.Build(root, mods: new ModSet(new[] { "ModA" }));
            var partsA = onlyA.TopLevel("PART").ToDictionary(n => n.Node.GetValues("name")[0], n => n.Node);
            Assert.Equal(new[] { "modB", "stockA" }, partsA.Keys.OrderBy(k => k).ToArray());
            Assert.Equal("2", partsA["stockA"].GetValues("x")[0]);
            Assert.Empty(partsA["stockA"].GetValues("y"));

            var none = ConfigDatabase.Build(root, mods: new ModSet(Array.Empty<string>()));
            var partsNone = none.TopLevel("PART").ToDictionary(n => n.Node.GetValues("name")[0], n => n.Node);
            Assert.Equal(new[] { "stockA" }, partsNone.Keys.ToArray());
            Assert.Equal("1", partsNone["stockA"].GetValues("x")[0]);
            Assert.DoesNotContain(none.Files, f => f.RelativePath.StartsWith("ModA/", StringComparison.Ordinal));
            Assert.Single(PartCatalogue.FromDatabase(none).Catalogue.Parts);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void The_shared_install_database_follows_the_loaded_set()
    {
        var root = Temp(
            ("GameData/Squad/Parts/a.cfg", "PART { name = stockA\n x = 1 }"),
            ("GameData/ModA/Parts/b.cfg", "PART { name = modB\n x = 1 }"));
        try
        {
            // (The process-wide ModSelection.Loaded is left alone: other tests share it. A null override reads it, and it is null in a test run.)
            Assert.Equal(2, ConfigDatabase.ForInstall(root).TopLevel("PART").Count());
            Assert.Single(ConfigDatabase.ForInstall(root, new ModSet(Array.Empty<string>())).TopLevel("PART"));
            Assert.Equal(2, ConfigDatabase.ForInstall(root, new ModSet(new[] { "ModA" })).TopLevel("PART").Count());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
