// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
namespace Periapsis.Data.Tests;

/// <summary>
/// Locates the read-only reference install for corpus-backed tests.
/// </summary>
/// <remarks>
/// Per <c>CLAUDE.md</c> the install path is never hardcoded. It is taken from the
/// <c>PERIAPSIS_KSP_INSTALL</c> environment variable when set, otherwise found by walking up from the
/// test binary looking for a directory containing <c>KSP_x64_Data/sharedassets9.assets</c> (the
/// reference install normally sits alongside this repository). When neither locates an install,
/// <see cref="KspDataDirectory"/> is <c>null</c> and the corpus-backed tests (<c>[InstallFact]</c>/<c>[InstallTheory]</c>) are reported as skipped; a missing file inside a present install fails the test
/// (plan 759). A one-line note on stderr (see <c>Note</c>) says so — the corpus is a machine-local prerequisite, not a repository artefact.
/// </remarks>
public static class KspCorpus
{
    /// <summary>Environment variable naming the install root, if the caller wants to override discovery.</summary>
    public const string InstallEnvironmentVariable = "PERIAPSIS_KSP_INSTALL";

    private static readonly Lazy<string?> Located = new(Locate);

    private static int _skippedLookups;

    /// <summary>
    /// Plan 759: whether an install is present, asked without the "no install" note (the install-tier attributes use it
    /// at discovery, where a note per test would be noise).
    /// </summary>
    public static bool Present => Located.Value != null;

    /// <summary>The install's <c>KSP_x64_Data</c> directory, or <c>null</c> when no install is present.</summary>
    public static string? KspDataDirectory => Note(Located.Value);

    /// <summary>
    /// Plan 759 slice 10: <see cref="KspDataDirectory"/> for a test that already is an <c>[InstallFact]</c>/<c>[InstallTheory]</c> (skipped when there is no install), so no
    /// "no install, return" branch is needed. It throws when asked without an install, which is a test written without the install attribute.
    /// </summary>
    public static string KspDataDirectoryRequired =>
        Located.Value ?? throw new InvalidOperationException(RequiredMessage);

    /// <summary>Plan 759 slice 10: <see cref="InstallRoot"/> for an install-tier test; throws without an install (see <see cref="KspDataDirectoryRequired"/>).</summary>
    public static string InstallRootRequired => InstallRoot ?? throw new InvalidOperationException(RequiredMessage);

    /// <summary>Plan 759 slice 10: <see cref="RealInstallRoot"/> for an install-tier test; throws without an install (see <see cref="KspDataDirectoryRequired"/>).</summary>
    public static string RealInstallRootRequired => RealInstallRoot ?? throw new InvalidOperationException(RequiredMessage);

    private const string RequiredMessage = "no reference install found: this test needs [InstallFact] or [InstallTheory] (which skip without an install)";

    /// <summary>
    /// Plan 292: a lookup that finds no install is a silently skipped install-backed test, which once let
    /// worktree runs outside the KSP folder report green without running them. Say so once, up front, and
    /// again with the count when the test process exits.
    /// </summary>
    private static string? Note(string? found)
    {
        if (found != null)
            return found;
        if (Interlocked.Increment(ref _skippedLookups) == 1)
        {
            Console.Error.WriteLine(
                $"[Periapsis] NOTE: no reference install found - install-backed tests are SKIPPED (install-tier tests report skipped). Set {InstallEnvironmentVariable} to the install root to run them.");
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
                Console.Error.WriteLine(
                    $"[Periapsis] NOTE: {Volatile.Read(ref _skippedLookups)} install-backed lookup(s) found no install; those tests did not exercise the corpus.");
        }
        return null;
    }

    /// <summary>
    /// The install root — the directory holding <c>GameData</c>, <c>Physics.cfg</c> and friends — or
    /// <c>null</c> when no install is present.
    /// </summary>
    /// <remarks>
    /// <see cref="Qualify"/> accepts either an install root containing <c>KSP_x64_Data</c> or a
    /// <c>KSP_x64_Data</c> directory given directly, so this steps up one level only in the first
    /// case rather than assuming a fixed shape.
    /// </remarks>
    public static string? InstallRoot
    {
        get
        {
            var data = Note(Located.Value);
            if (data == null)
                return null;

            return RootOf(data);
        }
    }

    /// <summary>The install root of a located data folder (any edition's layout, plan 1637), or the path itself when it is a root.</summary>
    private static string RootOf(string data) => Periapsis.Data.Content.InstallLayout.InstallRootOfDataDirectory(data) ?? data;

    /// <summary>
    /// The install the machine really has (mods and all), or <c>null</c>. <see cref="InstallRoot"/> is its stock-only view
    /// when the install's <c>GameData</c> holds mod folders (plan 624), and the same folder otherwise.
    /// </summary>
    public static string? RealInstallRoot
    {
        get
        {
            var data = Note(RealLocated.Value);
            if (data == null)
                return null;
            return RootOf(data);
        }
    }

    private static readonly Lazy<string?> RealLocated = new(LocateReal);

    /// <summary>
    /// Plan 624: an install-backed test asserts stock counts and stock-only results, so a mod folder in <c>GameData</c> must not change them.
    /// When the install has any folder besides <c>Squad</c> and <c>SquadExpansion</c>, tests are pointed at a temporary view of it whose
    /// <c>GameData</c> links only those two (everything else at the root is linked or copied), so every existing <c>InstallRoot</c> user is
    /// stock-only without a change of its own. Mod corpus tests read <see cref="RealInstallRoot"/>.
    /// </summary>
    private static string? Locate()
    {
        var real = LocateReal();
        if (real == null)
            return null;
        var root = RootOf(real);
        var gameData = Path.Combine(root, "GameData");
        if (!Periapsis.Data.Content.ModFolderReport.HasModFolders(gameData))
            return real;
        try
        {
            var view = StockView.Build(root);
            return Periapsis.Data.Content.InstallLayout.ResolveDataDirectory(view) ?? view;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[Periapsis] NOTE: could not build a stock-only view of the install ({ex.GetType().Name}: {ex.Message}); tests see the mods.");
            return real;
        }
    }

    private static string? LocateReal()
    {
        var fromEnv = Environment.GetEnvironmentVariable(InstallEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            var candidate = Qualify(fromEnv!);
            if (candidate != null)
                return candidate;
        }

        // Plan 1672: a linked git worktree (C:\tmp\wNNNN) looks for the install from its main checkout, not from where it sits.
        // Walking up from the worktree scanned the siblings of C:\tmp and took another agent's modded install copy (no
        // PartDatabase.cfg), so ChuteWobble329Tests failed 6 of 6 in every C:\tmp worktree.
        return Walk(MainCheckoutOf(AppContext.BaseDirectory) ?? AppContext.BaseDirectory);
    }

    /// <summary>The main checkout of the linked git worktree holding <paramref name="start"/> (its <c>.git</c> is a file naming <c>&lt;main&gt;/.git/worktrees/&lt;name&gt;</c>), or null.</summary>
    internal static string? MainCheckoutOf(string start)
    {
        var dir = start;
        while (!string.IsNullOrEmpty(dir))
        {
            var dotGit = Path.Combine(dir, ".git");
            if (Directory.Exists(dotGit))
                return null;
            if (File.Exists(dotGit))
            {
                string text;
                try { text = File.ReadAllText(dotGit).Trim(); }
                catch (IOException) { return null; }
                if (!text.StartsWith("gitdir:", StringComparison.Ordinal))
                    return null;
                var gitDir = Path.GetFullPath(text.Substring("gitdir:".Length).Trim());
                // <main>/.git/worktrees/<name> -> <main>
                var worktrees = Path.GetDirectoryName(gitDir);
                var commonGit = worktrees == null ? null : Path.GetDirectoryName(worktrees);
                if (commonGit == null || !string.Equals(Path.GetFileName(worktrees), "worktrees", StringComparison.OrdinalIgnoreCase))
                    return null;
                return Path.GetDirectoryName(commonGit);
            }
            dir = Path.GetDirectoryName(dir);
        }
        return null;
    }

    private static string? Walk(string start)
    {
        var dir = start;
        while (!string.IsNullOrEmpty(dir))
        {
            var direct = Qualify(dir);
            if (direct != null)
                return direct;

            // Plan 2255: the reference install's folder is tried before its siblings. Enumeration order put another,
            // modded install folder ahead of it, and the landed-hold Kerbal 1 craft split on that install.
            var reference = Qualify(Path.Combine(dir, "Kerbal Space Program"));
            if (reference != null)
                return reference;

            foreach (var sub in SafeEnumerateDirectories(dir))
            {
                var candidate = Qualify(sub);
                if (candidate != null)
                    return candidate;
            }

            dir = Path.GetDirectoryName(dir);
        }

        return null;
    }

    private static string? Qualify(string installRoot)
    {
        var data = Periapsis.Data.Content.InstallLayout.ResolveDataDirectory(installRoot);
        if (data != null && File.Exists(Path.Combine(data, "sharedassets9.assets")))
            return data;
        if (File.Exists(Path.Combine(installRoot, "sharedassets9.assets")))
            return installRoot;
        return null;
    }

    /// <summary>Builds (or reuses) the stock-only view of an install under the temp folder (plan 624). Directories are linked, small config files copied.</summary>
    internal static class StockView
    {
        internal static string Build(string installRoot)
        {
            var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("v4|" + installRoot.ToLowerInvariant()))).Substring(0, 12);
            var view = Path.Combine(TestTemp.Root, "periapsis-stock-view", key);
            using var gate = new Mutex(false, "Periapsis.StockView." + key);
            gate.WaitOne();
            try
            {
                var marker = Path.Combine(view, ".complete");
                if (File.Exists(marker))
                    return view;
                if (Directory.Exists(view))
                    Directory.Delete(view, true);
                Directory.CreateDirectory(view);
                foreach (var dir in Directory.EnumerateDirectories(installRoot))
                {
                    var name = Path.GetFileName(dir);
                    if (string.Equals(name, "GameData", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (string.Equals(name, "Ships", StringComparison.OrdinalIgnoreCase) && ModShipFiles(installRoot) is { Count: > 0 } modShips)
                        CopyTree(dir, Path.Combine(view, name), "Ships", modShips);
                    else
                        LinkDirectory(Path.Combine(view, name), dir);
                }
                foreach (var file in Directory.EnumerateFiles(installRoot))
                {
                    // The engine binary and player library are read by tests too, so every top-level file is copied (one time, then reused).
                    File.Copy(file, Path.Combine(view, Path.GetFileName(file)), true);
                }
                var gameData = Path.Combine(view, "GameData");
                Directory.CreateDirectory(gameData);
                foreach (var stock in Periapsis.Data.Content.ModFolderReport.StockFolders)
                {
                    var source = Path.Combine(installRoot, "GameData", stock);
                    if (Directory.Exists(source))
                        LinkDirectory(Path.Combine(gameData, stock), source);
                }
                File.WriteAllText(marker, installRoot);
                return view;
            }
            finally
            {
                gate.ReleaseMutex();
            }
        }

        /// <summary>The <c>Ships/...</c> files the install's package manager (CKAN) recorded as installed by a mod: craft that a mod ships are not stock craft.</summary>
        private static HashSet<string> ModShipFiles(string installRoot)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var registry = Path.Combine(installRoot, "CKAN", "registry.json");
            if (!File.Exists(registry))
                return set;
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(registry), "\"(Ships/[^\"]+)\""))
                set.Add(m.Groups[1].Value);
            // A craft the owner already had before the package manager touched the install (moved to preexisting-ships/ and reinstalled by a mod) is part of the baseline.
            var preexisting = Path.Combine(installRoot, "preexisting-ships");
            if (Directory.Exists(preexisting))
            {
                foreach (var file in Directory.EnumerateFiles(preexisting, "*", SearchOption.AllDirectories))
                    set.RemoveWhere(s => string.Equals(Path.GetFileName(s), Path.GetFileName(file), StringComparison.OrdinalIgnoreCase));
            }
            return set;
        }

        private static void CopyTree(string source, string target, string relative, HashSet<string> skip)
        {
            Directory.CreateDirectory(target);
            foreach (var file in Directory.EnumerateFiles(source))
            {
                if (!skip.Contains(relative + "/" + Path.GetFileName(file)))
                    File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
            }
            foreach (var dir in Directory.EnumerateDirectories(source))
                CopyTree(dir, Path.Combine(target, Path.GetFileName(dir)), relative + "/" + Path.GetFileName(dir), skip);
        }

        private static void LinkDirectory(string link, string target)
        {
            if (Directory.Exists(link))
                return;
            try
            {
                Directory.CreateSymbolicLink(link, target);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!OperatingSystem.IsWindows())
                    throw;
            }
            // Windows without the symlink privilege: a junction needs none.
            var info = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true };
            info.ArgumentList.Add("/c");
            info.ArgumentList.Add("mklink");
            info.ArgumentList.Add("/J");
            info.ArgumentList.Add(link);
            info.ArgumentList.Add(target);
            using var process = System.Diagnostics.Process.Start(info)!;
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new IOException($"mklink /J {link} failed with {process.ExitCode}");
        }
    }

    private static IEnumerable<string> SafeEnumerateDirectories(string dir)
    {
        try
        {
            return Directory.EnumerateDirectories(dir);
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
        catch (UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }
}
