// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Sim.Diagnostics;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 2019: the mod list and the grouped warnings and errors of a "Report bug": formatting, scrubbing, grouping and the budgets that keep the address short.</summary>
public sealed class BugReportModsTests
{
    private static BugReportModFacts Facts(bool hostOn = true, params BugReportMod[] loaded) =>
        new(hostOn, @"C:\Users\alice\KSP\GameData", loaded, new[] { new BugReportSkip("RemoteBridge", "RemoteBridge.dll: not loaded: it needs RemoteTech, which is not installed") });

    [Fact]
    public void Header_names_the_host_the_mods_in_load_order_and_the_skipped_ones()
    {
        var facts = Facts(true,
            new BugReportMod("000_Harmony", "Harmony", "2.0.5"),
            new BugReportMod("TweakScale", "TweakScale", "-"));
        var lines = BugReportMods.HeaderLines(facts);
        Assert.Equal("Native mod host: on", lines[0]);
        Assert.Equal(@"GameData: <home>\KSP\GameData", lines[1]);
        Assert.Equal("Mods in load order (2):", lines[2]);
        Assert.Equal("  000_Harmony (Harmony) 2.0.5", lines[3]);
        Assert.Equal("  TweakScale", lines[4]);
        Assert.Equal("Mods skipped (1):", lines[5]);
        Assert.Equal("  RemoteBridge: RemoteBridge.dll: not loaded: it needs RemoteTech, which is not installed", lines[6]);

        // Merged from Header_says_when_the_host_is_off_and_lists_none_when_there_is_nothing.
        var off = BugReportMods.HeaderLines(new BugReportModFacts(false, "", Array.Empty<BugReportMod>(), Array.Empty<BugReportSkip>()));
        Assert.Equal("Native mod host: off (the mod DLLs did not run)", off[0]);
        Assert.Contains("  none", off);
    }

    [Fact]
    public void A_name_equal_to_its_folder_is_not_repeated_and_a_name_with_a_user_folder_is_scrubbed()
    {
        var facts = new BugReportModFacts(true, "", new[] { new BugReportMod("Kopernicus", "Kopernicus", "1.0"), new BugReportMod("Tools", @"C:\Users\alice\Tools", "1") }, Array.Empty<BugReportSkip>());
        var lines = BugReportMods.HeaderLines(facts, new[] { "alice" });
        Assert.Contains("  Kopernicus 1.0", lines);
        Assert.Contains(@"  Tools (C:\Users\<user>\Tools) 1", lines);
        Assert.DoesNotContain(lines, l => l.Contains("alice", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Body_section_states_the_host_and_both_lists()
    {
        var section = BugReportMods.BodySection(Facts(true, new BugReportMod("000_Harmony", "Harmony", "2.0.5")));
        Assert.StartsWith("### Mods\n", section, StringComparison.Ordinal);
        Assert.Contains("Native mod host: on.", section);
        Assert.Contains("Loaded in order: 1. Skipped: 1.", section);
        Assert.Contains("- 000_Harmony (Harmony) 2.0.5\n", section);
        Assert.Contains("Skipped:\n- RemoteBridge: RemoteBridge.dll: not loaded", section);
        Assert.EndsWith("\n\n", section, StringComparison.Ordinal);
    }

    [Fact]
    public void Fit_keeps_every_row_that_fits_and_counts_the_rest()
    {
        var rows = Enumerable.Range(0, 50).Select(i => "- mod_" + i + " 1.0").ToList();
        Assert.Equal(rows, BugReportMods.Fit(rows, 100_000));

        var fitted = BugReportMods.Fit(rows, 200);
        var more = fitted[^1];
        var kept = fitted.Count - 1;
        Assert.Equal("+" + (50 - kept) + " more (all in log.txt)", more);
        Assert.True(kept > 0 && kept < 50);
        Assert.True(BugReport.EncodedLength(string.Join("\n", fitted) + "\n") <= 200);

        // Merged from Fit_with_a_budget_too_small_for_one_row_keeps_only_the_count_line.
        var tooSmall = BugReportMods.Fit(new[] { "- a very long mod row that cannot fit in a budget of ten" }, 10);
        Assert.Equal(new[] { "+1 more (all in log.txt)" }, tooSmall);
    }

    [Fact]
    public void Body_mods_section_stays_within_its_budget_with_sixty_mods()
    {
        var loaded = Enumerable.Range(0, 60).Select(i => new BugReportMod("Mod_Folder_" + i, "Mod Name Number " + i + " (Long)", "10.4.1.2")).ToList();
        var section = BugReportMods.BodySection(new BugReportModFacts(true, "", loaded, Array.Empty<BugReportSkip>()));
        Assert.True(BugReport.EncodedLength(section) <= BugReportMods.BodyModsBudget + 200, "section is " + BugReport.EncodedLength(section));
        Assert.Matches(@"\+\d+ more \(all in log\.txt\)", section);
    }

    [Fact]
    public void Group_merges_scrubbed_texts_counts_them_and_sorts_most_frequent_first()
    {
        var tally = new (string Text, int Count)[]
        {
            ("ERROR: a thing", 2),
            ("ERROR: a thing", 3),
            ("WARNING: b", 7),
            (@"WARNING: C:\Users\alice\x failed", 1),
            (@"WARNING: C:\Users\bob\x failed", 1),
            ("WARNING: zero", 0),
            ("", 4),
        };
        var groups = BugReportMods.Group(tally, new[] { "alice", "bob" });
        // The personal name goes first (as "<user>"), so two users' copies of one message are one group.
        Assert.Equal(new[] { ("WARNING: b", 7), ("ERROR: a thing", 5), (@"WARNING: C:\Users\<user>\x failed", 2) }, groups.Select(g => (g.Text, g.Count)));

        // Merged from Group_keeps_each_text_to_one_capped_line: a long multi-line text is one capped line.
        var capped = BugReportMods.Group(new[] { ("ERROR: " + new string('x', 500) + "\nsecond line", 1) });
        Assert.Single(capped);
        Assert.Equal(BugReportMods.MaxRowLength, capped[0].Text.Length);
        Assert.EndsWith("…", capped[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Problem_header_says_the_total_and_lists_each_kind_or_none_and_the_body_section_is_none_or_counted_and_fits_its_budget()
    {
        var none = BugReportMods.ProblemHeaderLines(0, Array.Empty<BugReportProblem>());
        Assert.Equal("Warnings and errors since the start: 0 (0 kinds, most frequent first):", none[0]);
        Assert.Equal("  none", none[1]);

        var some = BugReportMods.ProblemHeaderLines(12, new[] { new BugReportProblem("ERROR: x", 9), new BugReportProblem("WARNING: y", 2) });
        Assert.Equal("  9 x ERROR: x", some[1]);
        Assert.Equal("  2 x WARNING: y", some[2]);
        Assert.Equal("  + 1 lines of kinds the log did not keep (counted only)", some[3]);

        // Merged from Problem_body_section_is_none_or_counted_and_fits_its_budget.
        Assert.Contains("None since the start.", BugReportMods.ProblemsBodySection(0, Array.Empty<BugReportProblem>()));

        var groups = Enumerable.Range(0, 200).Select(i => new BugReportProblem("WARNING: message number " + i + " in a long line of text", 200 - i)).ToList();
        var section = BugReportMods.ProblemsBodySection(groups.Sum(g => g.Count), groups);
        Assert.StartsWith("### Warnings and errors (whole log)\n", section, StringComparison.Ordinal);
        Assert.Contains("- 200 x WARNING: message number 0 in a long line of text\n", section);
        Assert.True(BugReport.EncodedLength(section) <= BugReportMods.BodyProblemsBudget + 200);
        Assert.Matches(@"\+\d+ more \(all in log\.txt\)", section);
    }

    [Fact]
    public void Body_with_mods_and_problems_still_fits_the_address_and_keeps_both_sections()
    {
        var loaded = Enumerable.Range(0, 60).Select(i => new BugReportMod("Mod_Folder_" + i, "Mod Name " + i, "1.0.0")).ToList();
        var facts = new BugReportModFacts(true, "", loaded, Array.Empty<BugReportSkip>());
        var groups = Enumerable.Range(0, 300).Select(i => new BugReportProblem("WARNING: repeated message kind " + i, 300 - i)).ToList();
        var sections = BugReportMods.BodySection(facts) + BugReportMods.ProblemsBodySection(groups.Sum(g => g.Count), groups);
        var info = new BugReportInfo("2026.11.24.1 (abc1234)", "flight", "Windows 11", "GPU", "High");
        var log = Enumerable.Range(0, 200).Select(i => "log line " + i + " with some text").ToList();

        var url = BugReport.BuildUrl("https://github.com/owner/name", "[Bug] flight: ", BugReport.BuildBodyHead(info, sections), log);

        Assert.NotNull(url);
        Assert.True(url!.Length <= BugReport.MaxUrlLength);
        var body = Uri.UnescapeDataString(url.Substring(url.IndexOf("&body=", StringComparison.Ordinal) + 6));
        Assert.Contains("### Mods", body);
        Assert.Contains("### Warnings and errors (whole log)", body);
        Assert.Contains("### What happened", body);
    }
}
