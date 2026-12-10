// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text.RegularExpressions;
using Periapsis.Data.Mods;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 1808 pass B: the alarm clock is a bundled mod, so the core must not name it, the mod's own sources must document every member (the mod is the reference example
/// a mod author copies), and the mod's identity and text tables are what the saves and the other tables expect.
/// </summary>
public class ModBoundaryTests
{
    /// <summary>
    /// The word the core must not carry in code. The lookbehind skips "Scalar" (a module's interface name, which spells "alarm" by accident).
    /// </summary>
    private static readonly Regex AlarmWord = new(@"(?<![Ss][Cc])[Aa]larm", RegexOptions.Compiled);

    /// <summary>The one core file that may name the clock: the harness scenario that checks it (plan 1808 pass A kept it in the head).</summary>
    private const string HarnessScenario = "godot/Scripts/Harness/Hub/AlarmClockCheck.cs";

    /// <summary>
    /// Ratchet: the head files that still name the clock in code (the hub's warp, the tracking station's switch, the window handles and the harness dispatch). The list may
    /// only shrink. A file that stops naming the clock must leave it (the test below fails until it does), and a new file may not join it.
    /// </summary>
    private static readonly string[] OpenHeadFiles =
    {
        "godot/Scripts/Boot.Alarms.cs",
        "godot/Scripts/Boot/BootFlow.cs",
        "godot/Scripts/Hub/Boot.Hub.cs",
        "godot/Scripts/Hub/HubView.cs",
        "godot/Scripts/Hud.cs",
        "godot/Scripts/Tracking/Boot.Tracking.cs",
        "godot/Scripts/Tracking/TrackingStationController.cs",
        "godot/Scripts/Tracking/TrackingStationView.cs",
    };

    /// <summary>The repository root (the folder that holds the solution), or null when the tests run outside a checkout.</summary>
    private static string? RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Periapsis.sln")))
                return dir.FullName;
        return null;
    }

    /// <summary>True for a path inside a build output folder, which the scans skip.</summary>
    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
        path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);

    /// <summary>The source with its block comments, line comments and string literals removed: what is left is code (identifiers), which is what the core must not name.</summary>
    /// <param name="source">The C# source text.</param>
    private static string CodeOnly(string source)
    {
        // Step 1: a block comment goes whole (it may span lines), so it is replaced by a space first.
        var noBlock = Regex.Replace(source, @"/\*.*?\*/", " ", RegexOptions.Singleline);
        // Step 2: a string literal is emptied, so a word inside a message is not taken for an identifier; then a line comment is cut.
        return string.Join("\n", noBlock.Split('\n').Select(line =>
            Regex.Replace(line, @"""(?:\\.|[^""\\])*""", "\"\"").Split("//")[0]));
    }

    /// <summary>The core's source files (every .cs under sim, data, godot and godot-modapi), as paths relative to the repository, with forward slashes.</summary>
    private static IEnumerable<(string Relative, string Path)> CoreSources(string root)
    {
        foreach (var dir in new[] { "sim", "data", "godot", "godot-modapi" })
        {
            var folder = Path.Combine(root, dir);
            if (!Directory.Exists(folder))
                continue;
            foreach (var file in Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
                if (!IsBuildOutput(file))
                    yield return (Path.GetRelativePath(root, file).Replace('\\', '/'), file);
        }
    }

    /// <summary>
    /// The core names no alarm clock in code, except the harness scenario and the files on the ratchet list. Comments and strings do not count (the core may say what the
    /// clock is in prose). The ratchet is honest too: every file on the open list still names the clock (a file that no longer does must be taken off the list).
    /// </summary>
    [Fact]
    public void Core_code_names_no_alarm_identifier_outside_the_harness_and_the_open_head_wiring_and_every_open_head_file_still_names_the_clock()
    {
        var root = RepoRoot();
        if (root is null)
            return;
        var named = CoreSources(root)
            .Where(source => source.Relative != HarnessScenario && !OpenHeadFiles.Contains(source.Relative))
            .Where(source => AlarmWord.IsMatch(CodeOnly(File.ReadAllText(source.Path))))
            .Select(source => source.Relative)
            .ToList();
        Assert.Empty(named);

        // The ratchet is honest: every file on the open list still names the clock (a file that no longer does must be taken off the list).
        var stale = OpenHeadFiles
            .Where(relative => !File.Exists(Path.Combine(root, relative)) ||
                !AlarmWord.IsMatch(CodeOnly(File.ReadAllText(Path.Combine(root, relative)))))
            .ToList();
        Assert.Empty(stale);
    }

    /// <summary>True for a line that declares a type or a member (a line that starts with an access modifier or a member kind).</summary>
    /// <param name="line">The trimmed line.</param>
    private static bool IsDeclaration(string line) =>
        Regex.IsMatch(line, @"^(public|internal|private|protected)\s") ||
        Regex.IsMatch(line, @"^(static|override|sealed|abstract|readonly|const|enum|record|class|struct|interface)\s");

    /// <summary>
    /// Every type and every member in the mod's sources carries a doc comment (<c>///</c> lines or a <c>/** */</c> block) on the line above it, attributes aside. The mod
    /// is the reference example, so an undocumented member is a gap in the example.
    /// </summary>
    [Fact]
    public void Every_type_and_member_of_the_mod_has_a_doc_comment()
    {
        var root = RepoRoot();
        if (root is null)
            return;
        var missing = new List<string>();
        // Plan 2029: the flight readouts are documented the same way (their folder is the second reference example of a bundled mod). Plan 2030: so is the scan map.
        var sources = Directory.EnumerateFiles(Path.Combine(root, "mods", "AlarmClock"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "mods", "Readouts"), "*.cs", SearchOption.AllDirectories))
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "mods", "ScanMap"), "*.cs", SearchOption.AllDirectories));
        foreach (var file in sources)
        {
            if (IsBuildOutput(file))
                continue;
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            // The line above a declaration, skipping blank lines and attributes: the doc comment must be the nearest thing above it.
            var previous = "";
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i].Trim();
                if (line.Length == 0 || line.StartsWith('['))
                    continue;
                if (IsDeclaration(line) && !(previous.StartsWith("///", StringComparison.Ordinal) || previous.EndsWith("*/", StringComparison.Ordinal)))
                    missing.Add($"{relative}:{i + 1}: {line}");
                previous = line;
            }
        }
        Assert.Empty(missing);
    }

    /// <summary>The clock is found as a mod with the id and the name its saves expect, and it keeps exactly its one save file.</summary>
    [Fact]
    public void The_clock_is_the_mod_with_the_id_name_and_save_file_its_saves_expect()
    {
        var clock = Assert.Single(ModPlugins.Installed, mod => mod.Id == "AlarmClock");
        Assert.Equal("AlarmClock", clock.Id);
        Assert.Equal("Alarm clock", clock.Name);
        Assert.Equal("Alarm clock", clock.DisplayName);
        Assert.Equal(new[] { "alarms.cfg" }, clock.SaveFiles);
    }

    /// <summary>
    /// The mod's own text tables and the core's share no key: a key named in both would be read from whichever table loads first, so the two are kept apart. (The
    /// tables of every language are checked for the same key set by <c>OwnTextTests</c>.)
    /// </summary>
    [Fact]
    public void No_mod_string_table_names_a_key_the_core_or_another_mod_names()
    {
        var root = RepoRoot();
        if (root is null)
            return;
        var keyPattern = new Regex(@"^\s*(#PERI_[A-Za-z0-9_]+)\s*=", RegexOptions.Multiline);
        var tables = new List<string> { Path.Combine(root, "data", "Strings", "en-us.cfg") };
        var modsRoot = Path.Combine(root, "mods");
        if (Directory.Exists(modsRoot))
            tables.AddRange(Directory.EnumerateFiles(modsRoot, "en-us.cfg", SearchOption.AllDirectories)
                .Where(path => !IsBuildOutput(path) && path.Replace('\\', '/').Contains("/Strings/")));
        var keys = tables
            .SelectMany(table => keyPattern.Matches(File.ReadAllText(table)).Select(m => m.Groups[1].Value))
            .ToList();
        Assert.NotEmpty(keys);
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
    }
}
