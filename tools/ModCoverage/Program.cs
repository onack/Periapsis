// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
// Plan 2335 (slice 9): what the mod tests of one run covered on this machine. Usage: dotnet run --project tools/ModCoverage -- <results folder>
// Reads every .trx under the folder and the mod-set variables; writes <folder>/mod-coverage.md and prints its summary line. It never decides
// pass or fail. Names only: no paths, no user names (the GameData folder names of each set are listed, nothing else of the copy).
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Periapsis.ModCoverage;

public static class Program
{
    // Keep in step with tests/Shared/ModCorpora.cs (ModCorpora.Sets).
    private static readonly (string Name, string Variable)[] Sets =
    {
        ("modtest", "PERIAPSIS_MOD_CORPUS"),
        ("rss", "PERIAPSIS_RSS_CORPUS"),
    };

    private static readonly Regex SkipRx = new(@"mod-skip: missing (?<folders>.+?) in (?:every set|set )", RegexOptions.Compiled);

    public static int Main(string[] args)
    {
        if (args.Length != 1 || !Directory.Exists(args[0]))
        {
            Console.Error.WriteLine("usage: dotnet run --project tools/ModCoverage -- <results folder>");
            return 2;
        }
        var folder = Path.GetFullPath(args[0]);
        var results = ReadTrx(folder);
        var report = Render(Commit(), SetsPresent(), results);
        File.WriteAllText(Path.Combine(folder, "mod-coverage.md"), report.Markdown);
        Console.WriteLine(report.Summary);
        return 0;
    }

    /// <summary>One test result, reduced to its class, outcome and skip reason.</summary>
    internal sealed record Result(string Class, string Outcome, string? SkipReason);

    /// <summary>The report text and its one summary line.</summary>
    internal sealed record Report(string Markdown, string Summary);

    internal static List<Result> ReadTrx(string folder)
    {
        var found = new List<Result>();
        foreach (var file in Directory.EnumerateFiles(folder, "*.trx", SearchOption.AllDirectories))
            found.AddRange(ParseTrx(XDocument.Load(file)));
        return found;
    }

    /// <summary>Parses one .trx document. Each result takes its class from the test definition, and the skip reason from its message text.</summary>
    internal static IEnumerable<Result> ParseTrx(XDocument doc)
    {
        XNamespace ns = doc.Root?.Name.Namespace ?? XNamespace.None;
        var classOf = doc.Descendants(ns + "UnitTest")
            .Where(u => u.Attribute("id") is not null)
            .ToDictionary(u => u.Attribute("id")!.Value,
                u => Short(u.Element(ns + "TestMethod")?.Attribute("className")?.Value ?? "unknown"));
        foreach (var r in doc.Descendants(ns + "UnitTestResult"))
        {
            var testId = r.Attribute("testId")?.Value ?? "";
            var cls = classOf.TryGetValue(testId, out var c) ? c : Short(r.Attribute("testName")?.Value ?? "unknown");
            var outcome = r.Attribute("outcome")?.Value ?? "unknown";
            var text = string.Join("\n", r.Descendants(ns + "Message").Select(m => m.Value));
            string? reason = null;
            var m = SkipRx.Match(text);
            if (m.Success)
                reason = m.Groups["folders"].Value;
            yield return new Result(cls, outcome, reason);
        }
    }

    private static string Short(string full)
    {
        var dot = full.LastIndexOf('.');
        return dot < 0 ? full : full[(dot + 1)..];
    }

    /// <summary>A set is present when its variable names a folder with GameData; the list holds its GameData entry names only.</summary>
    internal static List<(string Name, bool Present, List<string> Folders)> SetsPresent()
    {
        var list = new List<(string, bool, List<string>)>();
        foreach (var (name, variable) in Sets)
        {
            var root = Environment.GetEnvironmentVariable(variable);
            var gameData = string.IsNullOrEmpty(root) ? null : Path.Combine(root, "GameData");
            var present = gameData is not null && Directory.Exists(gameData);
            var folders = present
                ? Directory.EnumerateFileSystemEntries(gameData!).Select(Path.GetFileName).Where(n => n is not null).Select(n => n!)
                    .OrderBy(n => n, StringComparer.Ordinal).ToList()
                : new List<string>();
            list.Add((name, present, folders));
        }
        return list;
    }

    internal static Report Render(string commit, List<(string Name, bool Present, List<string> Folders)> sets, List<Result> results)
    {
        var classes = results.GroupBy(r => r.Class, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
        {
            int passed = g.Count(r => r.Outcome == "Passed");
            int failed = g.Count(r => r.Outcome == "Failed");
            int skipped = g.Count(r => r.Outcome is "NotExecuted" or "Skipped" or "Inconclusive");
            var missing = g.Where(r => r.SkipReason is not null).SelectMany(r => r.SkipReason!.Split(',')).Select(f => f.Trim().Replace("GameData/", ""))
                .Where(f => f.Length > 0 && f != "GameData").Distinct(StringComparer.Ordinal).OrderBy(f => f, StringComparer.Ordinal).ToList();
            bool ran = passed + failed > 0;
            return (Class: g.Key, Ran: ran, Passed: passed, Failed: failed, Skipped: skipped, Missing: missing);
        }).ToList();

        int ranCount = classes.Count(c => c.Ran);
        var skippedClasses = classes.Where(c => !c.Ran).ToList();
        var missingAll = skippedClasses.SelectMany(c => c.Missing).Distinct(StringComparer.Ordinal).OrderBy(f => f, StringComparer.Ordinal).ToList();
        var summary = $"mod coverage: {ranCount} classes ran, {skippedClasses.Count} skipped" +
            (missingAll.Count > 0 ? $" (missing {string.Join(", ", missingAll)})" : "") + $" [{commit}]";

        var md = new System.Text.StringBuilder();
        md.AppendLine("# Mod coverage");
        md.AppendLine();
        md.AppendLine($"Commit: {commit}");
        md.AppendLine();
        md.AppendLine(summary);
        md.AppendLine();
        md.AppendLine("## Mod sets");
        md.AppendLine();
        foreach (var s in sets)
            md.AppendLine($"- {s.Name}: {(s.Present ? "present, GameData: " + (s.Folders.Count == 0 ? "(none)" : string.Join(", ", s.Folders)) : "unset")}");
        md.AppendLine();
        md.AppendLine("## Classes");
        md.AppendLine();
        md.AppendLine("| Class | Ran | Passed | Failed | Skipped | Missing folders |");
        md.AppendLine("|---|---|---|---|---|---|");
        foreach (var c in classes)
            md.AppendLine($"| {c.Class} | {(c.Ran ? "yes" : "no")} | {c.Passed} | {c.Failed} | {c.Skipped} | {string.Join(", ", c.Missing)} |");
        md.AppendLine();
        md.AppendLine("## Not covered here");
        md.AppendLine();
        var notCovered = skippedClasses.Where(c => c.Missing.Count > 0).ToList();
        foreach (var c in notCovered)
            md.AppendLine($"- {c.Class}: missing {string.Join(", ", c.Missing)}");
        if (notCovered.Count == 0)
            md.AppendLine("- (none)");
        return new Report(md.ToString(), summary);
    }

    private static string Commit()
    {
        try
        {
            using var git = Process.Start(new ProcessStartInfo("git", "rev-parse --short HEAD") { RedirectStandardOutput = true, UseShellExecute = false });
            var text = git?.StandardOutput.ReadToEnd().Trim();
            git?.WaitForExit();
            return string.IsNullOrEmpty(text) ? "unknown" : text;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return "unknown";
        }
    }
}
