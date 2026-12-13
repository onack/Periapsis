// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Data.Content;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2311 slice C: the mods' settings pages. With the fixture mod (<c>TestSettingsParams</c>): its editable fields are listed with their kinds, limits and
/// defaults (the hidden field is not), an edit is refused when it is out of range, and the values save to text and load back into a fresh provider; a
/// text that does not parse keeps the defaults. With the corpus: the mod's three pages (<c>Tac.TAC_SettingsParms</c>, <c>_Sec2</c>, <c>_Sec3</c>) are
/// listed, and their rate defaults equal the mod's <c>TACLSGlobalSettings</c>.
/// </summary>
[Collection("NativeWorld")]
public sealed class ModSettingsTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "ModuleManager.4.2.3.dll", "CommunityResourcePack", "ThunderAerospace", "REPOSoftTech" };

    private const string FixturePage = "Periapsis.ModHost.TestMod.TestSettingsParams";
    private readonly ITestOutputHelper _out;
    private NativeModuleProvider? _provider;

    public ModSettingsTests(ITestOutputHelper o) => _out = o;

    public void Dispose()
    {
        // The settings nodes are the game's own instances (process-wide): put every default back.
        _provider?.ResetSettings();
        ExternalModules.Provider = null;
    }

    private static string InstallWithTestMod()
    {
        var root = Path.Combine(CorpusCopy.RunRoot, "periapsis-2311c-" + Guid.NewGuid().ToString("N"));
        var plugins = Path.Combine(root, "GameData", "TestMod", "Plugins");
        Directory.CreateDirectory(plugins);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Periapsis.ModHost.TestMod.dll"), Path.Combine(plugins, "Periapsis.ModHost.TestMod.dll"));
        return root;
    }

    private NativeModuleProvider Fixture()
    {
        _provider = new NativeModuleProvider(InstallWithTestMod(), new[] { "TestMod" });
        return _provider;
    }

    private static ExternalSettingsPage Page(IReadOnlyList<ExternalSettingsPage> pages, string id) => Assert.Single(pages, p => p.Id == id);

    private static ExternalSettingField Field(ExternalSettingsPage page, string id) => Assert.Single(page.Fields, f => f.Id == id);

    [Fact]
    public void The_fixture_page_lists_its_editable_fields_with_their_kinds_limits_and_defaults()
    {
        var p = Fixture();
        var page = Page(p.SettingsPages(), FixturePage);
        Assert.Equal("Fixture settings", page.Title);
        Assert.Equal("Fixture", page.Section);
        Assert.Equal(3, page.SectionOrder);
        Assert.Equal(0, page.GameModes);
        Assert.Equal(4, page.Fields.Count); // the field without a UI attribute is the mod's own state

        var sw = Field(page, "enabledFlag");
        Assert.Equal(ExternalSettingKind.Bool, sw.Kind);
        Assert.Equal("Fixture switch", sw.Label);
        Assert.Equal("A switch for the fixture.", sw.ToolTip);
        Assert.Equal("True", sw.Default);

        var count = Field(page, "count");
        Assert.Equal(ExternalSettingKind.Int, count.Kind);
        Assert.Equal(1.0, count.Min);
        Assert.Equal(9.0, count.Max);
        Assert.Equal(2.0, count.Step);
        Assert.Equal("3", count.Default);

        var rate = Field(page, "rate");
        Assert.Equal(ExternalSettingKind.Float, rate.Kind);
        Assert.Equal(0.5, rate.Min);
        Assert.Equal(2.0, rate.Max);
        Assert.True(Math.Abs(rate.Step - 0.5) < 1e-9, "four steps over 0.5 to 2 are 0.5 apart");
        Assert.Equal("1", rate.Default);

        var note = Field(page, "note");
        Assert.Equal(ExternalSettingKind.String, note.Kind);
        Assert.Equal(2, note.Lines);
        Assert.Equal("hello", note.Default);
    }

    [Fact]
    public void Edits_save_to_text_reset_and_load_back_into_a_fresh_provider()
    {
        var p = Fixture();
        Assert.True(p.SetSettingValue(FixturePage, "count", "7"));
        Assert.True(p.SetSettingValue(FixturePage, "rate", "1.5"));
        Assert.True(p.SetSettingValue(FixturePage, "enabledFlag", "False"));
        Assert.True(p.SetSettingValue(FixturePage, "note", "kept words"));
        var text = p.SaveSettings();
        Assert.NotNull(text);
        Assert.Contains(FixturePage, text);
        Assert.DoesNotContain("hidden", text);
        _out.WriteLine(text);

        p.ResetSettings();
        var reset = Page(p.SettingsPages(), FixturePage);
        Assert.Equal("3", Field(reset, "count").Value);

        var fresh = new NativeModuleProvider(InstallWithTestMod(), new[] { "TestMod" });
        fresh.LoadSettings(text);
        var loaded = Page(fresh.SettingsPages(), FixturePage);
        Assert.Equal("7", Field(loaded, "count").Value);
        Assert.Equal("1.5", Field(loaded, "rate").Value);
        Assert.Equal("False", Field(loaded, "enabledFlag").Value);
        Assert.Equal("kept words", Field(loaded, "note").Value);
    }

    [Fact]
    public void An_edit_out_of_range_or_unparsable_is_refused_and_a_bad_text_leaves_the_defaults()
    {
        var p = Fixture();
        Assert.True(p.SetSettingValue(FixturePage, "count", "5"));
        Assert.False(p.SetSettingValue(FixturePage, "count", "99"));
        Assert.False(p.SetSettingValue(FixturePage, "rate", "fast"));
        Assert.False(p.SetSettingValue(FixturePage, "enabledFlag", "maybe"));
        Assert.False(p.SetSettingValue(FixturePage, "nope", "1"));
        Assert.Equal("5", Field(Page(p.SettingsPages(), FixturePage), "count").Value);

        // Bad values keep their defaults; the valid text still applies.
        p.LoadSettings("SETTINGS\n{\ntype = " + FixturePage + "\ncount = 99\nrate = fast\nnote = ok\nenabledFlag = maybe\n}\n");
        var page = Page(p.SettingsPages(), FixturePage);
        Assert.Equal("3", Field(page, "count").Value);
        Assert.Equal("1", Field(page, "rate").Value);
        Assert.Equal("True", Field(page, "enabledFlag").Value);
        Assert.Equal("ok", Field(page, "note").Value);

        // Text that is not a config at all leaves every default and does not throw.
        p.LoadSettings("not a config {{{");
        Assert.Equal("hello", Field(Page(p.SettingsPages(), FixturePage), "note").Value);
    }

    [ModFact("ModuleManager.4.2.3.dll", "CommunityResourcePack", "ThunderAerospace", "REPOSoftTech")]
    public void The_life_support_mods_three_settings_pages_are_listed_with_their_defaults()
    {
        using var mods = ModSelectionScope.Set(ModSet.ParseArgument("ModuleManager.4.2.3.dll,CommunityResourcePack,ThunderAerospace,REPOSoftTech"));
        var p = CorpusCopy.Provider(new[] { "ModuleManager.4.2.3.dll", "CommunityResourcePack", "ThunderAerospace", "REPOSoftTech" });
        _provider = p;
        var pages = p.SettingsPages();
        foreach (var page in pages)
        {
            _out.WriteLine($"{page.Id} | {page.Section} | {page.Title} | order {page.SectionOrder} | modes {page.GameModes}");
            foreach (var f in page.Fields)
                _out.WriteLine($"  {f.Id} | {f.Kind} | {f.Label} | min {f.Min} max {f.Max} step {f.Step} | default {f.Default}");
        }
        Assert.Contains(pages, pg => pg.Id == "Tac.TAC_SettingsParms");
        Assert.Contains(pages, pg => pg.Id == "Tac.TAC_SettingsParms_Sec2");
        Assert.Contains(pages, pg => pg.Id == "Tac.TAC_SettingsParms_Sec3");

        // The page's "display" rates are the global per-second rates in the mod's own units: per 6 h (x 21600) for most, per minute (x 60) for the
        // EVA ones. They are floats, so they agree with 21600 or 60 times the global value to about 0.1 % (the CO2 default is 0.03 % off the
        // global value the mod itself holds, which is the mod's own rounding), not to 1e-9.
        var cfgPath = Path.Combine(ModTier.RootRequired(Needs), "GameData", "ThunderAerospace", "TacLifeSupport", "LifeSupport.cfg");
        var global = Periapsis.Data.Config.ConfigParser.Parse(File.ReadAllText(cfgPath)).File!.Nodes.First(n => n.Name == "TACLSGlobalSettings");
        var sec2 = Page(pages, "Tac.TAC_SettingsParms_Sec2");
        var ratios = new List<(string Id, double Ratio)>();
        foreach (var f in sec2.Fields.Where(f => f.Kind == ExternalSettingKind.Float && f.Id.StartsWith("display", StringComparison.Ordinal)))
        {
            var key = f.Id["display".Length..];
            if (global.GetValues(key) is not { Count: > 0 } values)
                continue;
            var expected = double.Parse(values[0], CultureInfo.InvariantCulture);
            var actual = double.Parse(f.Default, CultureInfo.InvariantCulture);
            ratios.Add((f.Id, actual / expected));
            _out.WriteLine($"{f.Id}: display {actual} / global {key} {expected} = {actual / expected}");
        }
        Assert.NotEmpty(ratios);
        foreach (var (id, ratio) in ratios)
        {
            var unit = id.Contains("EvaElectricity", StringComparison.Ordinal) || id.Contains("EvaLamp", StringComparison.Ordinal) ? 60.0 : 21600.0;
            Assert.True(Math.Abs(ratio / unit - 1) <= 1e-3, $"{id}: ratio {ratio} vs the unit factor {unit}");
        }
        Assert.DoesNotContain(sec2.Fields, f => f.Id == "CBstring");
    }
}
