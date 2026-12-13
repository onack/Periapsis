// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 2332 (slice A): the order config files are read in. A folder's own files come before the files of its subfolders (the original's
/// <c>ModuleManager.ConfigCache</c> lists <c>RealSolarSystem/CometDefs.cfg</c> before <c>RealSolarSystem/Compatibility/...</c>); whole-path text
/// order put <c>/</c> before the letters, which read the realism set's settings file after its per-body files.
/// </summary>
public sealed class ConfigFileOrderTests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-order-" + Guid.NewGuid().ToString("N"));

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

    private void Write(string relative)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "DATA\n{\n}\n");
    }

    private List<string> OrderOf(params string[] files)
    {
        foreach (var f in files)
            Write(f);
        return ConfigDatabase.Build(_root).Files.Select(f => f.RelativePath).ToList();
    }

    [Fact]
    public void A_folder_file_comes_before_a_file_of_a_subfolder()
    {
        Assert.Equal(new[] { "a/z.cfg", "a/b/c.cfg" }, OrderOf("a/z.cfg", "a/b/c.cfg"));
    }

    [Fact]
    public void A_file_comes_before_a_subfolder_whatever_the_names()
    {
        // "A" sorts before "b" as a folder; the file "b.cfg" of the parent still comes first.
        Assert.Equal(new[] { "a/b.cfg", "a/A/x.cfg" }, OrderOf("a/A/x.cfg", "a/b.cfg"));
    }

    [Fact]
    public void Two_files_of_one_folder_compare_by_name_ignoring_case()
    {
        Assert.Equal(new[] { "a/B.cfg", "a/c.cfg" }, OrderOf("a/c.cfg", "a/B.cfg"));
    }

    [Fact]
    public void Two_subfolders_compare_by_name_ignoring_case()
    {
        Assert.Equal(new[] { "a/alpha/y.cfg", "a/Beta/x.cfg" }, OrderOf("a/Beta/x.cfg", "a/alpha/y.cfg"));
    }

    [Fact]
    public void Three_levels_go_files_first_at_every_level()
    {
        Assert.Equal(
            new[] { "a/z.cfg", "a/b/x.cfg", "a/b/c/y.cfg" },
            OrderOf("a/b/c/y.cfg", "a/b/x.cfg", "a/z.cfg"));
    }

    [Fact]
    public void A_top_level_file_comes_before_every_folder()
    {
        Assert.Equal(new[] { "Root.cfg", "Folder/x.cfg" }, OrderOf("Folder/x.cfg", "Root.cfg"));
    }
}
