// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text.RegularExpressions;
using Periapsis.Data.Localization;

namespace Periapsis.Data.Tests;

/// <summary>Plan 1461: Periapsis's own string table: English is the source, every shipped language holds every key, every key used in code exists.</summary>
[Collection("LanguageState")]
public class OwnTextTests
{
    private static string? RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Periapsis.sln")))
                return dir.FullName;
        return null;
    }

    [Fact]
    public void English_is_the_source_and_not_empty()
    {
        Assert.True(OwnText.Dictionary.KeyCount("en-us") > 50);
        Assert.All(OwnText.Dictionary.Keys("en-us"), k => Assert.StartsWith(OwnText.Prefix, k));
    }

    [Theory]
    [InlineData("zh-cn")]
    [InlineData("es-es")]
    [InlineData("ru")]
    [InlineData("de-de")]
    [InlineData("fr-fr")]
    [InlineData("pt-br")]
    public void Every_language_holds_every_key(string code)
    {
        var english = OwnText.Dictionary.Keys("en-us").ToHashSet();
        var other = OwnText.Dictionary.Keys(code).ToHashSet();
        Assert.Empty(english.Except(other));
        Assert.Empty(other.Except(english));
        foreach (var key in english)
        {
            // the same <<n>> markers in both, so a translation cannot lose a value
            var a = Regex.Matches(OwnText.Dictionary.Lookup("en-us", key)!, @"<<\d+>>").Select(m => m.Value).OrderBy(s => s);
            var b = Regex.Matches(OwnText.Dictionary.Lookup(code, key)!, @"<<\d+>>").Select(m => m.Value).OrderBy(s => s);
            Assert.Equal(a, b);
        }
    }

    /// <summary>
    /// Plans 1546, 1557, 1595 and 1600: the action, servo, hub, map, updater, refusal, science, EVA, repair, inventory, navball, HUD, editor and
    /// flight-message texts are translated in zh-cn and ru (not left as English). Merged from four tests that made the same check on four prefix lists.
    /// </summary>
    [Theory]
    [InlineData("zh-cn")]
    [InlineData("ru")]
    public void Plan_1546_to_1600_texts_are_translated_not_copied(string code)
    {
        string[] prefixes =
        {
            "#PERI_act_", "#PERI_servo_", "#PERI_rotor_", "#PERI_kal_m_", "#PERI_hubc_", "#PERI_map_", "#PERI_upd_", "#PERI_cw_", "#PERI_ecw_", "#PERI_ctw_", "#PERI_me_",
            "#PERI_ref_", "#PERI_sci_", "#PERI_sd_", "#PERI_sit_", "#PERI_eva_", "#PERI_rep_", "#PERI_sas_", "#PERI_inv_", "#PERI_con_", "#PERI_nav_", "#PERI_hud_hold_current",
            "#PERI_hud_rcs_tip", "#PERI_ag_msg_", "#PERI_tm_", "#PERI_hudt_",
            "#PERI_et_", "#PERI_sym_", "#PERI_fl_", "#PERI_msg_", "#PERI_xf_", "#PERI_fac_", "#PERI_ctl_", "#PERI_man_", "#PERI_mc_", "#PERI_stg_staging", "#PERI_stg_hint", "#PERI_cat_key_",
        };
        // Acronyms stay as they are (#PERI_ag_rcs, #PERI_ag_sas); a number with the unit Mits and two values with a comma stay (#PERI_sd_data, #PERI_sci_note);
        // #PERI_sym_state is only a layout of its arguments.
        string[] same = { "#PERI_ag_rcs", "#PERI_ag_sas", "#PERI_sd_data", "#PERI_sci_note", "#PERI_sym_state" };
        var copied = OwnText.Dictionary.Keys("en-us")
            .Where(k => prefixes.Any(p => k.StartsWith(p, StringComparison.Ordinal)) && !same.Contains(k))
            .Where(k => OwnText.Dictionary.Lookup(code, k) == OwnText.Dictionary.Lookup("en-us", k))
            .ToList();
        Assert.Empty(copied);
    }

    [Fact]
    public void The_bundled_fallback_font_is_in_the_repository_with_its_licence()
    {
        var root = RepoRoot();
        if (root is null)
            return;
        Assert.True(File.Exists(Path.Combine(root, "godot", "Data", "Fonts", "DroidSansFallback.woff2")));
        Assert.True(File.Exists(Path.Combine(root, "godot", "Data", "Fonts", "LICENSE.DroidSans.txt")));
        Assert.Contains("DroidSansFallback", File.ReadAllText(Path.Combine(root, "NOTICE")));
    }

    [Fact]
    public void A_language_is_read_through_the_active_language_with_english_behind_it()
    {
        var before = LocalizationDictionary.ActiveLanguage;
        try
        {
            LocalizationDictionary.ActiveLanguage = "ja"; // no table: every key falls back to en-us
            Assert.Equal("Continue", OwnText.Get("#PERI_menu_continue"));
            LocalizationDictionary.ActiveLanguage = "ru";
            Assert.NotEqual("Continue", OwnText.Get("#PERI_menu_continue"));
            Assert.Equal("#PERI_nope", OwnText.Get("#PERI_nope"));
        }
        finally
        {
            LocalizationDictionary.ActiveLanguage = before;
        }
    }

    [Fact]
    public void Every_key_the_code_asks_for_is_in_the_table()
    {
        var root = RepoRoot();
        if (root is null)
            return;
        var wanted = new HashSet<string>();
        // Plan 1808: the mods (mods/) ask for keys too, so their folder is read with the core's; plan 1808 pass A moved the UI kit to godot-modapi/, which asks too.
        foreach (var dir in new[] { "godot/Scripts", "godot-modapi", "sim", "data", "mods" })
        {
            var path = Path.Combine(root, dir);
            if (!Directory.Exists(path))
                continue;
            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
                foreach (Match m in Regex.Matches(File.ReadAllText(file), "\"(#PERI_[A-Za-z0-9_]+)\""))
                    wanted.Add(m.Groups[1].Value);
        }

        Assert.NotEmpty(wanted);
        var have = OwnText.Dictionary.Keys("en-us").ToHashSet();
        Assert.Empty(wanted.Except(have));
        Assert.Empty(have.Except(wanted)); // a key nobody asks for is dead text
    }

    /// <summary>Plan 1654: no language file names a key twice. The later line silently won: the empty manoeuvre panel's title read the counter's raw "&lt;&lt;1&gt;&gt;/&lt;&lt;2&gt;&gt;".</summary>
    [Fact]
    public void No_language_file_names_a_key_twice()
    {
        var root = RepoRoot();
        if (root is null)
            return;
        var files = Directory.GetFiles(Path.Combine(root, "data", "Strings"), "*.cfg");
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var twice = File.ReadLines(file)
                .Select(line => Regex.Match(line, @"^\s*(#PERI_[A-Za-z0-9_]+)\s*="))
                .Where(m => m.Success)
                .GroupBy(m => m.Groups[1].Value)
                .Where(g => g.Count() > 1)
                .Select(g => Path.GetFileName(file) + " " + g.Key)
                .ToList();
            Assert.Empty(twice);
        }
    }

    /// <summary>Plan 1654: a key the code asks for with no values must not hold a &lt;&lt;n&gt;&gt; marker (it would show raw on screen).</summary>
    [Fact]
    public void A_key_asked_for_with_no_values_holds_no_marker()
    {
        var root = RepoRoot();
        if (root is null)
            return;
        var bare = new HashSet<string>();
        // Plan 1808: the mods (mods/) ask for keys too, so their folder is read with the core's.
        foreach (var dir in new[] { "godot/Scripts", "sim", "data", "mods" })
        {
            var path = Path.Combine(root, dir);
            if (!Directory.Exists(path))
                continue;
            foreach (var file in Directory.EnumerateFiles(path, "*.cs", SearchOption.AllDirectories))
                foreach (Match m in Regex.Matches(File.ReadAllText(file), @"(?:Txt|OwnText)\.Get\(""(#PERI_[A-Za-z0-9_]+)""\)"))
                    bare.Add(m.Groups[1].Value);
        }
        Assert.NotEmpty(bare);
        var marked = bare.Where(k => OwnText.Dictionary.Lookup("en-us", k) is { } v && Regex.IsMatch(v, @"<<\d+>>")).ToList();
        Assert.Empty(marked);
    }
}
