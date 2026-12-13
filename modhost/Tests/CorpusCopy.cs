// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

using Periapsis.Testing;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1642: a throwaway install root holding copies of some corpus mod folders (and the stock resource definitions), for a provider whose mods write
/// beside themselves. The corpus is read-only: the toolbar wrapper, the flight engineer, the autopilot mod, the alarm clock and the alarm-clock disabler
/// all write settings or logs into their own GameData folder, and a provider pointed at the corpus wrote them there [C: files found after a run].
/// Plan 1659: every corpus test that starts a provider goes through <see cref="Provider"/>; the copy leaves out the files only the content side reads
/// (models, DDS and MBM textures, sounds), which the provider still reads from the corpus, so a copy of a large parts pack stays small.
/// <see cref="CorpusGuard"/> fails a test that changes the corpus.
/// </summary>
internal static class CorpusCopy
{
    /// <summary>Extensions the mods' code does not open by path in any test here [P: the content side reads them from the install root].</summary>
    private static readonly HashSet<string> ContentOnly = new(StringComparer.OrdinalIgnoreCase) { ".mu", ".dds", ".mbm", ".wav", ".ogg", ".tga" };

    /// <summary>Plan 1660: one folder per test process under the repository's test temp base (plan 1632's <c>TestTemp</c> rule: <c>C:\tmp\periapsis-tests</c>
    /// on Windows, <c>&lt;system temp&gt;/periapsis-tests</c> elsewhere, or <c>PERIAPSIS_TEST_TEMP</c>), named <c>run-&lt;pid&gt;-&lt;id&gt;</c>, deleted when the
    /// process exits; a run folder whose process is gone is deleted by the next run. Each copy is a fresh subfolder of it. (It was
    /// <c>%TEMP%/periapsis-modcopy</c> and never deleted.)</summary>
    internal static readonly string RunRoot = CreateRunRoot();

    private static string CreateRunRoot()
    {
        var env = Environment.GetEnvironmentVariable("PERIAPSIS_TEST_TEMP");
        var baseFolder = !string.IsNullOrWhiteSpace(env) ? env
            : OperatingSystem.IsWindows() ? @"C:\tmp\periapsis-tests" : Path.Combine(Path.GetTempPath(), "periapsis-tests");
        Directory.CreateDirectory(baseFolder);
        foreach (var dir in SafeDirs(baseFolder))
        {
            var bits = Path.GetFileName(dir).Split('-');
            if (bits.Length >= 3 && int.TryParse(bits[1], out var pid) && !IsAlive(pid))
                TryDelete(dir);
        }
        var run = Path.Combine(baseFolder, "run-" + Environment.ProcessId + "-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(run);
        AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDelete(run);
        return run;
    }

    private static string[] SafeDirs(string baseFolder)
    {
        try { return Directory.GetDirectories(baseFolder, "run-*"); }
        catch (IOException) { return []; }
        catch (UnauthorizedAccessException) { return []; }
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            return !p.HasExited;
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
        // 2273: a PID that now names a process this user cannot open (a system or another account's) throws Win32Exception from HasExited. That
        // process exists, so the folder stays. The throw used to escape this static initializer and crash the test host before any test ran.
        catch (System.ComponentModel.Win32Exception) { return true; }
    }

    /// <summary>Deletes a folder, read-only files included, ignoring anything that cannot be deleted (a locked file never fails a test).</summary>
    internal static void TryDelete(string path)
    {
        try
        {
            if (!Directory.Exists(path))
                return;
            foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(path, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>A provider over the corpus's content whose mods load from, and write into, a fresh copy of <paramref name="folders"/>.</summary>
    public static NativeModuleProvider Provider(IEnumerable<string> folders)
    {
        var list = folders.ToArray();
        return new NativeModuleProvider(ModTier.RootRequired(list), list, Of(list));
    }

    /// <summary>The corpus root that holds <paramref name="folders"/> (the content side: parts, models, configs). Plan 2335: the root is the
    /// one the test's <c>[ModFact]</c> found for the same folders, never a fixed copy.</summary>
    public static string Content(params string[] folders) => ModTier.RootRequired(folders);

    /// <summary>For a constructor call with an initializer: <paramref name="folders"/> as an array, and in <paramref name="pluginRoot"/> a fresh copy of
    /// them (<c>new NativeModuleProvider(CorpusCopy.Content(x), CorpusCopy.Folders(x, out var pluginRoot), pluginRoot) { Log = ... }</c>).</summary>
    public static string[] Folders(IEnumerable<string> folders, out string pluginRoot)
    {
        var list = folders.ToArray();
        pluginRoot = Of(list);
        return list;
    }

    /// <summary>A new root with <c>GameData/&lt;folder&gt;</c> copied for each of <paramref name="folders"/> (a folder or a top-level file), and
    /// <c>Physics.cfg</c>.</summary>
    public static string Of(params string[] folders)
    {
        var corpusRoot = ModTier.RootRequired(folders);
        var corpus = Path.Combine(corpusRoot, "GameData");
        var root = Path.Combine(RunRoot, Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(Path.Combine(root, "GameData"));
        foreach (var f in folders.Append(Path.Combine("Squad", "Resources")))
        {
            var src = Path.Combine(corpus, f);
            if (File.Exists(src))
                File.Copy(src, Path.Combine(root, "GameData", f));
            else
                CopyTree(src, Path.Combine(root, "GameData", f));
        }
        var physics = Path.Combine(corpusRoot, "Physics.cfg");
        if (File.Exists(physics))
            File.Copy(physics, Path.Combine(root, "Physics.cfg"));
        return root;
    }

    private static void CopyTree(string from, string to)
    {
        if (!Directory.Exists(from))
            return;
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
            if (!ContentOnly.Contains(Path.GetExtension(file)))
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from))
            CopyTree(dir, Path.Combine(to, Path.GetFileName(dir)));
    }
}
