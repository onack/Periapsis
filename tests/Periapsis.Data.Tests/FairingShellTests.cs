// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 131: the payload fairing's shell profile, read from the craft part's <c>ModuleProceduralFairing</c>.</summary>
public class FairingShellTests
{
    private readonly ITestOutputHelper _out;
    public FairingShellTests(ITestOutputHelper o) => _out = o;

    private const string FairingCraft = """
        ship = Test
        PART
        {
        	part = fairingSize2_1
        	MODULE
        	{
        		name = ModuleProceduralFairing
        		nArcs = 2
        		XSECTION
        		{
        			h = 0
        			r = 1.25
        			ATTACHEDFLAG
        			{
        				panelIndex = 0
        			}
        		}
        		XSECTION
        		{
        			h = 3
        			r = 1.25
        		}
        		XSECTION
        		{
        			h = 5
        			r = 0.5
        		}
        	}
        }
        PART
        {
        	part = plain_2
        }
        """;

    [Fact]
    public void Profile_is_read_in_order_with_its_heights_and_radii()
    {
        var shell = FairingShell.FromCraftPart(CraftDocument.Parse(FairingCraft).Parts[0]);
        Assert.NotNull(shell);
        Assert.Equal(3, shell!.Profile.Count);
        Assert.Equal(0.0, shell.Profile[0].Height, 12);
        Assert.Equal(1.25, shell.Profile[0].Radius, 12);
        Assert.Equal(5.0, shell.MaxHeight, 12);
        Assert.Equal(1.25, shell.MaxRadius, 12);
        Assert.Equal(0.5, shell.TopRadius, 12);
    }

    [Fact]
    public void Radius_is_interpolated_and_null_outside_the_profile()
    {
        var shell = FairingShell.FromCraftPart(CraftDocument.Parse(FairingCraft).Parts[0])!;
        Assert.Equal(1.25, shell.RadiusAt(2.0)!.Value, 12);
        Assert.Equal(0.875, shell.RadiusAt(4.0)!.Value, 12);
        Assert.Equal(0.5, shell.RadiusAt(5.0)!.Value, 12);
        Assert.Null(shell.RadiusAt(-0.01));
        Assert.Null(shell.RadiusAt(5.01));
    }

    [Fact]
    public void Silhouette_and_surface_areas_follow_the_profile()
    {
        var shell = FairingShell.FromCraftPart(CraftDocument.Parse(FairingCraft).Parts[0])!;
        // Silhouette: 2 * integral r dh = (1.25+1.25)*3 + (1.25+0.5)*2 = 7.5 + 3.5.
        Assert.Equal(11.0, shell.SideProjectedArea(), 9);
        // Surface: cylinder 2 pi r h plus a frustum of slant sqrt(2^2 + 0.75^2).
        var slant = System.Math.Sqrt(4 + 0.5625);
        Assert.Equal(System.Math.PI * 2.5 * 3 + System.Math.PI * 1.75 * slant, shell.SurfaceArea(), 9);
    }

    [Fact]
    public void Part_without_the_module_and_malformed_or_short_profiles_give_no_shell()
    {
        Assert.Null(FairingShell.FromCraftPart(CraftDocument.Parse(FairingCraft).Parts[1]));

        var oneSection = ModuleNode(("h", "0"), ("r", "1"));
        Assert.Null(FairingShell.FromModule(oneSection));
        var decreasing = ModuleNode(("h", "3"), ("r", "1"), ("h", "1"), ("r", "1"));
        Assert.Null(FairingShell.FromModule(decreasing));
        var garbage = ModuleNode(("h", "0"), ("r", "x"), ("h", "1"), ("r", "1"));
        Assert.Null(FairingShell.FromModule(garbage));
    }

    private static ConfigNode ModuleNode(params (string Key, string Value)[] pairs)
    {
        var module = new ConfigNode("MODULE");
        ConfigNode? section = null;
        foreach (var (key, value) in pairs)
        {
            if (key == "h")
            {
                section = new ConfigNode("XSECTION");
                module.Add(section);
            }
            section!.Add(new ConfigPair(key, value));
        }
        return module;
    }

    /// <summary>Census over every craft file of the install: how many carry a fairing, and the shell profile ranges.</summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_census_of_fairing_craft()
    {
        var root = KspCorpus.InstallRootRequired;

        var files = CraftCorpus.EnumerateCraftFiles(Path.Combine(root, "Ships")).ToList();
        int parsed = 0, craftWithFairing = 0, fairingParts = 0, withModule = 0;
        double hMin = double.MaxValue, hMax = 0, rMin = double.MaxValue, rMax = 0, topMin = double.MaxValue, topMax = 0;
        int sectionsMin = int.MaxValue, sectionsMax = 0;
        foreach (var path in files)
        {
            var craft = CraftDocument.Parse(File.ReadAllText(path));
            parsed++;
            var any = false;
            foreach (var part in craft.Parts)
            {
                var hasModule = part.ChildNodes.Any(n => n.Name == "MODULE"
                    && n.GetValues("name") is { Count: > 0 } names && names[0].Trim() == FairingShell.ModuleName);
                if (hasModule)
                    withModule++;
                var shell = FairingShell.FromCraftPart(part);
                if (shell is null)
                {
                    Assert.False(hasModule, $"{Path.GetFileName(path)}: {part.PartValue} has the module but no readable profile");
                    continue;
                }
                any = true;
                fairingParts++;
                hMin = System.Math.Min(hMin, shell.MaxHeight);
                hMax = System.Math.Max(hMax, shell.MaxHeight);
                rMin = System.Math.Min(rMin, shell.MaxRadius);
                rMax = System.Math.Max(rMax, shell.MaxRadius);
                topMin = System.Math.Min(topMin, shell.TopRadius);
                topMax = System.Math.Max(topMax, shell.TopRadius);
                sectionsMin = System.Math.Min(sectionsMin, shell.Profile.Count);
                sectionsMax = System.Math.Max(sectionsMax, shell.Profile.Count);
                Assert.Equal(0.0, shell.Profile[0].Height, 9);
                _out.WriteLine($"  {Path.GetFileName(path)}: {part.PartValue} sections {shell.Profile.Count}, h 0..{shell.MaxHeight:F2}, " +
                               $"r max {shell.MaxRadius:F3}, r top {shell.TopRadius:F3}");
            }
            if (any)
                craftWithFairing++;
        }

        _out.WriteLine($"{craftWithFairing} of {parsed} craft files under Ships have a fairing ({fairingParts} fairing parts, " +
                       $"{withModule} with the module)");
        _out.WriteLine($"shell height {hMin:F2}..{hMax:F2} m, max radius {rMin:F3}..{rMax:F3} m, top radius {topMin:F3}..{topMax:F3} m, " +
                       $"sections {sectionsMin}..{sectionsMax}");
        Assert.True(parsed > 0);
        Assert.Equal(withModule, fairingParts);
        Assert.True(craftWithFairing > 0, "the stock Ships have fairing craft");
    }
}
