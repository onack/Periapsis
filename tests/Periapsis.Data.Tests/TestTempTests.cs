// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1632: tests keep their temporary files under one root and leave nothing behind.</summary>
public class TestTempTests
{
    [Fact]
    public void Root_is_a_run_folder_under_the_base()
    {
        // Plan 2218 merge: the missing-path delete (was TryDelete_ignores_missing_paths) runs here.
        TryDelete_ignores_missing_paths();

        string root = TestTemp.Root;
        Assert.True(Directory.Exists(root));
        string parent = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar))!;
        Assert.Equal(Path.GetFullPath(TestTemp.BaseFolder).TrimEnd(Path.DirectorySeparatorChar),
            Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar));
        Assert.StartsWith("run-" + Environment.ProcessId + "-", Path.GetFileName(root.TrimEnd(Path.DirectorySeparatorChar)));
    }

    private static void TryDelete_ignores_missing_paths()
    {
        TestTemp.TryDelete(Path.Combine(TestTemp.Root, "never-made-" + Guid.NewGuid().ToString("N")));
        TestTemp.TryDelete(null);
    }

    [Fact]
    public void No_test_source_uses_the_system_temp_folder()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "Periapsis.sln"))) dir = dir.Parent;
        Assert.NotNull(dir);
        string tests = Path.Combine(dir!.FullName, "tests");
        string[] offenders = Directory.EnumerateFiles(tests, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                        && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                        && Path.GetFileName(f) != "TestTemp.cs")
            .Where(f =>
            {
                string text = File.ReadAllText(f);
                return text.Contains("GetTemp" + "Path(") || text.Contains("GetTemp" + "FileName(") || text.Contains("CreateTemp" + "Subdirectory(");
            })
            .Select(f => Path.GetRelativePath(tests, f))
            .ToArray();
        Assert.Empty(offenders);
    }
}
