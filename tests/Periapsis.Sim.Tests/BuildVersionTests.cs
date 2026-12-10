// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Diagnostics;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 641: the calendar version string and its fallback; the bug report's address, body and path scrubbing.</summary>
public sealed class BuildVersionTests
{
    [Fact]
    public void Format_is_the_calendar_version_with_the_short_hash()
    {
        Assert.Equal("2026.10.25.3 (a1b2c3d)", BuildVersion.Format("2026-10-25", 3, "a1b2c3d", false));
    }

    [Fact]
    public void Format_marks_uncommitted_changes_after_the_hash()
    {
        Assert.Equal("2026.10.25.3 (a1b2c3d-dirty)", BuildVersion.Format("2026-10-25", 3, "a1b2c3d", true));
        Assert.Equal("2026.10.25.3 (dirty)", BuildVersion.Format("2026-10-25", 3, "", true));
    }

    [Fact]
    public void Format_pads_month_and_day_and_never_counts_below_one()
    {
        Assert.Equal("2026.01.05.1 (abc1234)", BuildVersion.Format("2026-01-05", 0, "abc1234", false));
        Assert.Equal("2026.01.05.12", BuildVersion.Format("2026-01-05", 12, null, false));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("fatal: not a git repository")]
    [InlineData("2026-13-01")]
    [InlineData("26-10-25")]
    public void Format_without_a_usable_date_is_dev(string? date)
    {
        Assert.Equal("dev", BuildVersion.Format(date, 5, "a1b2c3d", true));
    }

    [Fact]
    public void The_generated_build_info_is_dev_or_a_calendar_version()
    {
        var display = BuildInfo.Display;
        Assert.True(display == "dev" || System.Text.RegularExpressions.Regex.IsMatch(display, @"^\d{4}\.\d{2}\.\d{2}\.\d+( \([0-9a-f]+(-dirty)?\))?$"), display);
        Assert.DoesNotContain("Kerbal", display, System.StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("https://github.com/onack/Periapsis", "https://github.com/onack/Periapsis/issues/new")]
    [InlineData("https://onack@github.com/onack/Periapsis.git", "https://github.com/onack/Periapsis/issues/new")]
    [InlineData("https://github.com/onack/Periapsis/", "https://github.com/onack/Periapsis/issues/new")]
    public void NewIssueBase_takes_a_github_repository_address_and_drops_the_user_part(string repository, string expected)
    {
        Assert.Equal(expected, BugReport.NewIssueBase(repository));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a url")]
    [InlineData("https://example.com/onack/Periapsis")]
    [InlineData("https://github.com/onack")]
    public void NewIssueBase_is_null_for_anything_else(string? repository)
    {
        Assert.Null(BugReport.NewIssueBase(repository));
        Assert.Null(BugReport.BuildUrl(repository, "t", "b", new[] { "x" }));
    }

    [Fact]
    public void BuildUrl_encodes_the_title_and_the_body()
    {
        var url = BugReport.BuildUrl(BugReport.DefaultRepositoryUrl, "[Bug] flight: a & b", "line one\nline two", new[] { "log \"A\" & B=1" })!;
        Assert.StartsWith("https://github.com/KSP-Periapsis/Periapsis/issues/new?title=%5BBug%5D%20flight%3A%20a%20%26%20b&body=", url);
        Assert.DoesNotContain(" ", url);
        Assert.DoesNotContain("\n", url);
        var body = System.Uri.UnescapeDataString(url.Substring(url.IndexOf("&body=", System.StringComparison.Ordinal) + 6));
        Assert.StartsWith("line one\nline two", body);
        Assert.Contains("log \"A\" & B=1", body);
    }

    [Fact]
    public void BuildUrl_keeps_the_newest_log_lines_and_stays_under_the_cap()
    {
        var lines = Enumerable.Range(0, 400).Select(i => $"[Periapsis.Godot] line {i:000} " + new string('x', 90)).ToList();
        var info = new BugReportInfo("2026.10.25.3 (a1b2c3d)", "flight", "Windows 11", "GPU", "High");
        var url = BugReport.BuildUrl(BugReport.DefaultRepositoryUrl, "[Bug] flight: ", BugReport.BuildBodyHead(info), lines)!;
        Assert.True(url.Length <= BugReport.MaxUrlLength, $"{url.Length} characters");
        var body = System.Uri.UnescapeDataString(url.Substring(url.IndexOf("&body=", System.StringComparison.Ordinal) + 6));
        Assert.Contains("**Version:** 2026.10.25.3 (a1b2c3d)", body);
        Assert.Contains("### What happened", body);
        Assert.Contains("### Steps to reproduce", body);
        Assert.Contains("line 399", body);
        Assert.DoesNotContain("line 000", body);
        // Whole lines only, newest last.
        Assert.True(body.LastIndexOf("line 399", System.StringComparison.Ordinal) > body.IndexOf("line 39", System.StringComparison.Ordinal));
    }

    [Fact]
    public void BuildUrl_with_a_tiny_cap_drops_the_log_and_then_cuts_the_head()
    {
        var head = new string('h', 500);
        var noLog = BugReport.BuildUrl(BugReport.DefaultRepositoryUrl, "t", head, new[] { "a line" }, 600)!;
        Assert.True(noLog.Length <= 600);
        Assert.Contains("hhhhhhhhhh", System.Uri.UnescapeDataString(noLog));
        Assert.DoesNotContain("Log tail", System.Uri.UnescapeDataString(noLog));
        var cut = BugReport.BuildUrl(BugReport.DefaultRepositoryUrl, "t", head, new[] { "a line" }, 150)!;
        Assert.True(cut.Length <= 150, $"{cut.Length}");
    }

    [Fact]
    public void BuildUrl_cuts_a_long_line_and_encodes_multibyte_text_within_the_cap()
    {
        var line = new string('é', 400);
        var url = BugReport.BuildUrl(BugReport.DefaultRepositoryUrl, "t", "head\n", new[] { line, line, line }, 3000)!;
        Assert.True(url.Length <= 3000, $"{url.Length}");
        var body = System.Uri.UnescapeDataString(url.Substring(url.IndexOf("&body=", System.StringComparison.Ordinal) + 6));
        Assert.DoesNotContain(new string('é', BugReport.MaxLineLength + 1), body);
    }

    [Theory]
    [InlineData(@"loaded C:\Users\marius\AppData\Local\Periapsis\Saves\x.sfs", "loaded <home>\\AppData\\Local\\Periapsis\\Saves\\x.sfs")]
    [InlineData(@"{""path"":""C:\\Users\\marius\\x""}", @"{""path"":""<home>\\x""}")]
    [InlineData("opened /Users/marius/Library/Application Support/Periapsis", "opened <home>/Library/Application Support/Periapsis")]
    [InlineData("opened /home/marius/.local/share/Periapsis", "opened <home>/.local/share/Periapsis")]
    public void ScrubPaths_replaces_the_user_folder(string text, string expected)
    {
        Assert.Equal(expected, BugReport.ScrubPaths(text));
    }

    [Fact]
    public void ScrubPaths_keeps_paths_that_are_not_a_users()
    {
        const string text = "install C:/Program Files (x86)/Steam/steamapps/common/Game and /usr/share/x and user://logs";
        Assert.Equal(text, BugReport.ScrubPaths(text));
    }

    [Fact]
    public void ScrubPaths_removes_the_given_personal_strings()
    {
        var scrubbed = BugReport.ScrubPaths(@"D:\work\jdoe_home\a and user jdoe on PC-JDOE", new[] { @"D:\work\jdoe_home", "jdoe", "PC-JDOE", "ab" });
        Assert.DoesNotContain("jdoe", scrubbed, System.StringComparison.OrdinalIgnoreCase);
        Assert.Contains("<home>", scrubbed);
        Assert.Contains("<user>", scrubbed);
        // A two-character string is too short to be told from other text and is left.
        Assert.Equal("a ab b", BugReport.ScrubPaths("a ab b", new[] { "ab" }));
    }

    [Fact]
    public void ScrubbedTail_takes_the_newest_lines_scrubbed()
    {
        var tail = BugReport.ScrubbedTail(new[] { "one", @"two C:\Users\marius\x", "three" }, 2);
        Assert.Equal(new[] { "two <home>\\x", "three" }, tail);
        Assert.Empty(BugReport.ScrubbedTail(System.Array.Empty<string>(), 5));
    }
}
