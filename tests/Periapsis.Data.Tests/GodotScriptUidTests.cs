// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Diagnostics;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 2173: the editor writes a <c>.uid</c> beside every script it imports, and a file the repository does not hold makes the tree "dirty" at the
/// export's compile, so the build is never offered an update. Every tracked <c>godot/**/*.cs</c> has a tracked <c>.cs.uid</c>.
/// </summary>
public class GodotScriptUidTests
{
    [Fact]
    public void EveryTrackedGodotScript_HasATrackedUid()
    {
        var root = FindRepoRoot();
        if (!Directory.Exists(Path.Combine(root, ".git")) && !File.Exists(Path.Combine(root, ".git"))) return; // a source archive
        var tracked = GitLines(root, "ls-files", "godot");
        if (tracked == null) return; // no git on the path
        var set = new HashSet<string>(tracked, StringComparer.Ordinal);
        var scripts = tracked.Where(f => f.EndsWith(".cs", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(scripts);
        var missing = scripts.Where(f => !set.Contains(f + ".uid")).ToList();
        Assert.True(missing.Count == 0,
            $"{missing.Count} of {scripts.Count} Godot scripts have no tracked .uid (the editor writes it; commit it, or the export build reads -dirty):\n"
            + string.Join("\n", missing.Take(50)));
    }

    private static List<string>? GitLines(string root, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = root };
            info.ArgumentList.Add("-C");
            info.ArgumentList.Add(root);
            foreach (var a in args) info.ArgumentList.Add(a);
            using var p = Process.Start(info);
            if (p == null) return null;
            var lines = new List<string>();
            string? line;
            while ((line = p.StandardOutput.ReadLine()) != null) lines.Add(line.Trim());
            p.WaitForExit();
            return p.ExitCode == 0 ? lines : null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Periapsis.sln")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Periapsis.sln not found above " + AppContext.BaseDirectory);
    }
}
