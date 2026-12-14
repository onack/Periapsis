// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text.RegularExpressions;
using Periapsis.Data.Craft;
using Periapsis.Data.Scene;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 350 (docs/31): which flag images exist and how a flag url becomes a file. The synthetic tests build a tiny GameData and user folder; the install-backed ones
/// count the corpus (27 flags in <c>Squad/Flags</c>; the urls the install's own crafts name).
/// </summary>
public class FlagCatalogue350Tests : IDisposable
{
    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-flagcat-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string Touch(string relative)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[] { 1 });
        return path;
    }

    [Fact]
    public void Lists_FlagsFoldersOnly_DefaultFirst_ThenUserImages()
    {
        Touch("GameData/Squad/Flags/rings.png");
        Touch("GameData/Squad/Flags/default.png");
        Touch("GameData/Squad/Flags/notes.txt");
        Touch("GameData/Squad/FlagsAgency/esa.png");
        Touch("GameData/Mod/Flags/alpha.jpg");
        Touch("GameData/Mod/Other/hidden.png");
        Touch("user/Zeta.png");
        Touch("user/alpha.png");
        var catalogue = FlagCatalogue.Scan(Path.Combine(_root, "GameData"), Path.Combine(_root, "user"));
        Assert.Equal(
            new[] { "Squad/Flags/default", "Mod/Flags/alpha", "Squad/Flags/rings", "User/alpha", "User/Zeta" },
            catalogue.Entries.Select(e => e.Url).ToArray());
        Assert.Equal(new[] { false, false, false, true, true }, catalogue.Entries.Select(e => e.IsUser).ToArray());
        Assert.Equal("alpha", catalogue.Entries[1].DisplayName);
    }

    [Fact]
    public void Resolve_FindsListedAndUnlistedFlags_AndRefusesUnsafeUrls()
    {
        var rings = Touch("GameData/Squad/Flags/rings.png");
        var agency = Touch("GameData/Squad/FlagsAgency/esa.png");
        var mine = Touch("user/mine.png");
        var catalogue = FlagCatalogue.Scan(Path.Combine(_root, "GameData"), Path.Combine(_root, "user"));
        Assert.Equal(rings, catalogue.Resolve("Squad/Flags/rings"));
        Assert.Equal(agency, catalogue.Resolve("Squad/FlagsAgency/esa"));
        Assert.Equal(mine, catalogue.Resolve("User/mine"));
        Assert.Null(catalogue.Resolve("User/missing"));
        Assert.Null(catalogue.Resolve("Squad/Flags/missing"));
        Assert.Null(catalogue.Resolve(""));
        Assert.Null(catalogue.Resolve(null));
        Assert.Null(catalogue.Resolve("../GameData/Squad/Flags/rings"));
        Assert.Null(catalogue.Resolve("Squad/../Squad/Flags/rings"));
        Assert.Null(catalogue.Resolve("User/../GameData/Squad/Flags/rings"));
        Assert.Equal("Squad/Flags/rings", catalogue.UrlOrDefault("Squad/Flags/rings"));
        Assert.Equal(FlagCatalogue.DefaultUrl, catalogue.UrlOrDefault("User/missing"));

        // Missing folders give an empty catalogue.
        var empty = FlagCatalogue.Scan(Path.Combine(_root, "nothing"), null);
        Assert.Empty(empty.Entries);
        Assert.Null(empty.Resolve(FlagCatalogue.DefaultUrl));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_ListsTheSquadFlags_AndResolvesEveryUrlItsCraftsName()
    {
        var install = KspCorpus.InstallRootRequired;
        var catalogue = FlagCatalogue.Scan(Path.Combine(install, "GameData"), null);
        var squad = catalogue.Entries.Where(e => e.Url.StartsWith("Squad/Flags/", StringComparison.Ordinal)).ToList();
        Assert.Equal(FlagCatalogue.DefaultUrl, catalogue.Entries[0].Url);
        Assert.Equal(27, squad.Count);
        Assert.All(catalogue.Entries, e => Assert.True(File.Exists(e.FilePath)));

        // The missionFlag urls the install's own crafts name: 198 of 220 crafts carry a non-empty one; 183 resolve, and the other 15 name images no folder of this install holds (an
        // expansion's agency folders that are not installed, and one flag the craft names under Flags but the install keeps under FlagsAgency). Those fall back to the default flag.
        var crafts = Directory.EnumerateFiles(install, "*.craft", SearchOption.AllDirectories).ToList();
        var named = 0;
        var unresolved = new List<string>();
        foreach (var file in crafts)
        {
            var flag = CraftDocument.Parse(File.ReadAllText(file)).MissionFlag;
            if (flag is null)
                continue;
            named++;
            if (catalogue.Resolve(flag) is null)
                unresolved.Add(flag);
        }
        // 198 named / 15 unresolved when first measured; the install's saves/ folder holds the owner's own crafts and grows
        // (plan 512: 207 named by 2026-10-22), so the counts are floors (the 15 first measured named only
        // Mk2Expansion/Agencies/IA, Mk3Expansion/Agencies/AI and Squad/Flags/esa_dark_blue; an owner craft may name another missing image).
        // 2026-12-11: the owner took the M2X craft out of the install's Ships (plan 2339 cause 3); 191 named since.
        Assert.True(named >= 191, $"{named} crafts name a flag");
        // 8 unresolved since the same change (the seven that went named the Mk2 expansion's agency flag).
        Assert.True(unresolved.Count >= 8, $"{unresolved.Count} unresolved");
        _ = unresolved.Distinct().OrderBy(u => u, StringComparer.Ordinal).ToArray();
        Assert.All(unresolved, u => Assert.Equal(FlagCatalogue.DefaultUrl, catalogue.UrlOrDefault(u)));

        // Every flag image is 512 x 256 (read from the PNG header).
        var wrong = new List<string>();
        var png = 0;
        foreach (var entry in catalogue.Entries.Where(e => e.FilePath.EndsWith(".png", StringComparison.OrdinalIgnoreCase)))
        {
            png++;
            using var stream = File.OpenRead(entry.FilePath);
            var header = new byte[24];
            if (stream.Read(header, 0, 24) < 24)
            {
                wrong.Add(entry.Url);
                continue;
            }
            var width = (header[16] << 24) | (header[17] << 16) | (header[18] << 8) | header[19];
            var height = (header[20] << 24) | (header[21] << 16) | (header[22] << 8) | header[23];
            if (width != 512 || height != 256)
                wrong.Add($"{entry.Url} {width}x{height}");
        }
        Assert.True(wrong.Count == 0, $"{wrong.Count} of {png} flag PNGs are not 512 x 256: {string.Join(", ", wrong)}");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_FlagDecalModules_AreOnTheCountedParts()
    {
        var install = KspCorpus.InstallRootRequired;
        var withModule = 0;
        foreach (var cfg in Directory.EnumerateFiles(Path.Combine(install, "GameData"), "*.cfg", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(cfg);
            if (Regex.IsMatch(text, @"name\s*=\s*FlagDecal\s*\r?\n"))
                withModule++;
        }
        Assert.Equal(36, withModule);
    }
}
