// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Tests;

namespace Periapsis.Testing;

/// <summary>
/// Plan 2335: the named mod sets a test can read. Each set is a copy of an install (a folder holding <c>GameData</c>) named by an environment
/// variable. The machines differ in which sets they hold, so a test names the folders it needs and runs on the first present set holding them
/// (<see cref="ModTier.Root"/>), or on the set it pins (<see cref="ModTier.RootIn"/>). Linked into the Data, Sim and ModHost test projects, so all
/// three read the same declaration.
/// </summary>
public static class ModCorpora
{
    /// <summary>The mod sets in the order a test without a pinned set searches them. A new set is one line here.</summary>
    public static IReadOnlyList<(string Name, string Variable)> Sets { get; } = new[]
    {
        ("modtest", "PERIAPSIS_MOD_CORPUS"),
        ("rss", "PERIAPSIS_RSS_CORPUS"),
    };

    /// <summary>The sets whose variable names a folder with <c>GameData</c>, in <see cref="Sets"/> order, with their roots.</summary>
    public static IReadOnlyList<(string Name, string Root)> Present() => PresentIn(Environment.GetEnvironmentVariable);

    internal static List<(string Name, string Root)> PresentIn(Func<string, string?> env)
    {
        var present = new List<(string Name, string Root)>();
        foreach (var (name, variable) in Sets)
        {
            var root = env(variable);
            if (!string.IsNullOrEmpty(root) && Directory.Exists(Path.Combine(root, "GameData")))
                present.Add((name, root));
        }
        return present;
    }
}

/// <summary>
/// Plan 2091 / 2335: a test that reads one or more mods' own files (their <c>GameData</c> folders). Reports as skipped, naming the folders, when no
/// mod root holds them; a missing mod is not a failure and not a silent pass. <see cref="Set"/> pins one set (<see cref="ModCorpora.Sets"/> names);
/// otherwise the first present set holding every folder runs, then the reference install. Use it with <c>[Trait("Tier", "Install")]</c> on the
/// class, and read the files from <see cref="ModTier.RootRequired"/> with the same folders, so the test reads the root the attribute found.
/// </summary>
public sealed class ModFactAttribute : FactAttribute
{
    private readonly string[] _folders;

    /// <summary>The folders this attribute names (plan 2335: <c>ModGateShapeTests</c> checks them against the class's <c>Needs</c>).</summary>
    public string[] Folders => _folders;
    private string? _set;

    public ModFactAttribute(params string[] folders)
    {
        _folders = folders;
        Decide();
    }

    /// <summary>The set this test pins (a name from <see cref="ModCorpora.Sets"/>); null means the first set holding every folder.</summary>
    public string? Set
    {
        get => _set;
        set
        {
            _set = value;
            Decide();
        }
    }

    private void Decide() => Skip = ModTier.Skip(_set, _folders);
}

/// <summary>The <c>[Theory]</c> counterpart of <see cref="ModFactAttribute"/>.</summary>
public sealed class ModTheoryAttribute : TheoryAttribute
{
    private readonly string[] _folders;

    /// <summary>The folders this attribute names (plan 2335: <c>ModGateShapeTests</c> checks them against the class's <c>Needs</c>).</summary>
    public string[] Folders => _folders;
    private string? _set;

    public ModTheoryAttribute(params string[] folders)
    {
        _folders = folders;
        Decide();
    }

    /// <summary>The set this test pins (a name from <see cref="ModCorpora.Sets"/>); null means the first set holding every folder.</summary>
    public string? Set
    {
        get => _set;
        set
        {
            _set = value;
            Decide();
        }
    }

    private void Decide() => Skip = ModTier.Skip(_set, _folders);
}

/// <summary>
/// Plan 2091 / 2335: where a mod test reads its mods. Unpinned: the first present set (<see cref="ModCorpora.Sets"/> order) holding every folder
/// asked for, else the reference install (<see cref="KspCorpus.RealInstallRoot"/>) when it holds them; null when none does. Pinned
/// (<see cref="RootIn"/>): only that set. With no folders named, only a present set counts (a test of "whatever mods are there"), and it must
/// hold a <c>GameData</c> folder. A folder entry counts when it is a directory or a file in <c>GameData</c>.
/// </summary>
public static class ModTier
{
    /// <summary>The modtest variable (kept for readers; the full list is <see cref="ModCorpora.Sets"/>).</summary>
    public const string CorpusVariable = "PERIAPSIS_MOD_CORPUS";

    /// <summary>The root of the first present set holding every folder, else the reference install's; null when none does.</summary>
    public static string? Root(params string[] folders) =>
        Find(Environment.GetEnvironmentVariable, null, folders, () => KspCorpus.RealInstallRoot);

    /// <summary>The root of the pinned set holding every folder; null when that set is unset or lacks one of them.</summary>
    public static string? RootIn(string set, params string[] folders) =>
        Find(Environment.GetEnvironmentVariable, set, folders, () => null);

    /// <summary>The root <see cref="Root"/> finds; throws when there is none (the test then lacks <see cref="ModFactAttribute"/>).</summary>
    public static string RootRequired(params string[] folders) =>
        Root(folders) ?? throw new InvalidOperationException("no mod root holds " + Describe(folders) + ": this test needs [ModFact] or [ModTheory] naming them");

    /// <summary>The root <see cref="RootIn"/> finds; throws when there is none.</summary>
    public static string RootRequiredIn(string set, params string[] folders) =>
        RootIn(set, folders) ?? throw new InvalidOperationException("set " + set + " holds no " + Describe(folders) + ": this test needs [ModFact(Set = \"" + set + "\")]");

    /// <summary>The skip reason for a test that found no root (the fixed <c>mod-skip:</c> format the coverage report reads).</summary>
    public static string SkipText(string? set, string[] folders) => SkipTextIn(Environment.GetEnvironmentVariable, set, folders);

    /// <summary>The skip for an attribute: null when the test has a root.</summary>
    internal static string? Skip(string? set, string[] folders) =>
        (set is null ? Root(folders) : RootIn(set, folders)) is null ? SkipText(set, folders) : null;

    internal static string? Find(Func<string, string?> env, string? set, string[] folders, Func<string?> install)
    {
        if (set is not null)
        {
            var root = env(VariableOf(set));
            return !string.IsNullOrEmpty(root) && Holds(root, folders) ? root : null;
        }
        foreach (var (_, root) in ModCorpora.PresentIn(env))
            if (Holds(root, folders))
                return root;
        if (folders.Length > 0 && install() is { } inst && Holds(inst, folders))
            return inst;
        return null;
    }

    internal static string SkipTextIn(Func<string, string?> env, string? set, string[] folders)
    {
        if (set is not null)
        {
            var root = env(VariableOf(set));
            return "mod-skip: missing " + Missing(root, folders) + " in set " + set + " (" + set + ": " + Status(root) + ")";
        }
        // The set lacking the fewest folders names what is missing: the one a machine most likely meant to hold.
        var best = (Name: "", Root: (string?)null, Missing: (IReadOnlyList<string>?)null);
        foreach (var (name, variable) in ModCorpora.Sets)
        {
            var root = env(variable);
            var missing = MissingList(root, folders);
            if (best.Missing is null || missing.Count < best.Missing.Count)
                best = (name, root, missing);
        }
        var statuses = string.Join(", ", ModCorpora.Sets.Select(s => s.Name + ": " + Status(env(s.Variable))));
        return "mod-skip: missing " + (folders.Length == 0 ? "GameData" : Join(best.Missing!)) + " in every set (" + statuses + ")";
    }

    internal static bool Holds(string root, string[] folders)
    {
        var gameData = Path.Combine(root, "GameData");
        if (!Directory.Exists(gameData))
            return false;
        foreach (var f in folders)
            if (!Directory.Exists(Path.Combine(gameData, f)) && !File.Exists(Path.Combine(gameData, f)))
                return false;
        return true;
    }

    private static string VariableOf(string set)
    {
        foreach (var (name, variable) in ModCorpora.Sets)
            if (name == set)
                return variable;
        throw new ArgumentException("no mod set named " + set + " (see ModCorpora.Sets)", nameof(set));
    }

    private static string Status(string? root) =>
        !string.IsNullOrEmpty(root) && Directory.Exists(Path.Combine(root, "GameData")) ? "present" : "unset";

    /// <summary>The folders a root lacks (all of them when the root is unset or holds no <c>GameData</c>).</summary>
    private static IReadOnlyList<string> MissingList(string? root, string[] folders)
    {
        var gameData = string.IsNullOrEmpty(root) ? null : Path.Combine(root, "GameData");
        var missing = new List<string>();
        foreach (var f in folders)
            if (gameData is null || !Directory.Exists(gameData) || (!Directory.Exists(Path.Combine(gameData, f)) && !File.Exists(Path.Combine(gameData, f))))
                missing.Add(f);
        return missing;
    }

    private static string Missing(string? root, string[] folders) =>
        folders.Length == 0 ? "GameData" : Join(MissingList(root, folders));

    private static string Join(IReadOnlyList<string> folders) => "GameData/" + string.Join(", GameData/", folders);

    private static string Describe(string[] folders) =>
        folders.Length == 0 ? "a GameData folder" : "GameData/" + string.Join(", GameData/", folders);
}
