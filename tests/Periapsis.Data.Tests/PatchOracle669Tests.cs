// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 669 (docs/40 §11): the patch database's plain rules. The comparison with the original patcher's cache (the oracle) needs the mods' own mod-list names
/// and so lives in the native host's test project (<c>modhost/Tests/PatchOracle669Tests.cs</c>, plan 2200).
/// </summary>
public sealed class PatchOracle669Tests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-669-" + Guid.NewGuid().ToString("N"));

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

    /// <summary>docs/40 §11.3: a <c>.cfg</c> file below a <c>PluginData</c> folder is not read (the cache holds the effect of neither <c>RemoveShrouds.cfg</c> nor <c>whitelist.cfg</c>).</summary>
    [Fact]
    public void Plugin_data_folders_are_not_read()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Mod", "PluginData"));
        Directory.CreateDirectory(Path.Combine(_root, "Mod", "PluginDataX"));
        File.WriteAllText(Path.Combine(_root, "Mod", "p.cfg"), "PART\n{\n name = a\n mass = 2\n cost = 1\n}\n");
        File.WriteAllText(Path.Combine(_root, "Mod", "PluginData", "q.cfg"), "@PART[a]\n{\n @mass = 9\n}\nDATA\n{\n x = 1\n}\n");
        File.WriteAllText(Path.Combine(_root, "Mod", "PluginDataX", "r.cfg"), "@PART[a]\n{\n @cost = 7\n}\n");
        var db = ConfigDatabase.Build(_root);
        var part = db.TopLevel("PART").Single().Node;
        Assert.Equal("2", part.GetValues("mass").Single());
        Assert.Equal("7", part.GetValues("cost").Single());
        Assert.DoesNotContain(db.Files, f => f.RelativePath.Contains("PluginData/"));
        Assert.Empty(db.TopLevel("DATA"));
        Assert.True(ConfigDatabase.InPluginDataFolder("A/pluGINdata/b.cfg"));
        Assert.False(ConfigDatabase.InPluginDataFolder("A/PluginData.cfg"));
    }
}
