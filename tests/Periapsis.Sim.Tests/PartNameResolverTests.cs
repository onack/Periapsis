// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Localization;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

public class PartNameResolverTests
{
    private static readonly string DictionaryText = """
        Localization
        {
        	en-us
        	{
        		#autoLOC_500442 = Mk1-2 Pod
        		#autoLOC_999999 = Unknown Part
        	}
        }
        """;

    private static Periapsis.Data.Parts.PartDefinition Part(string name, string? title)
    {
        var titleLine = string.IsNullOrEmpty(title) ? "" : $"title = {title}\n";
        return Periapsis.Data.Parts.PartDefinition.Parse(
            $$"""
            PART
            {
            	name = {{name}}
            	{{titleLine}}mass = 1
            }
            """);
    }

    [Fact]
    public void Resolves_autoLOC_title_via_dictionary_and_falls_back_to_PartName_without_one()
    {
        var dict = LocalizationDictionary.Load(DictionaryText);
        var part = Part("mk1pod_v2", "#autoLOC_500442");

        Assert.Equal("Mk1-2 Pod", PartNameResolver.ResolveDisplayName(part, dict));
        Assert.Equal("mk1pod_v2", PartNameResolver.ResolveDisplayName(part, null));
    }

    [Fact]
    public void Falls_back_to_PartName_when_key_missing_from_dictionary_or_title_absent()
    {
        var dict = LocalizationDictionary.Load(DictionaryText);
        var part = Part("mysterypart", "#autoLOC_424242"); // not in the dictionary

        Assert.Equal("mysterypart", PartNameResolver.ResolveDisplayName(part, dict));
        Assert.Equal("fuelTank_long", PartNameResolver.ResolveDisplayName(Part("fuelTank_long", null), null));
    }

    [Fact]
    public void Returns_literal_title_unchanged_when_not_autoLOC()
    {
        var part = Part("custompart", "My Custom Part");

        // With and without a dictionary — a literal title is returned as-is.
        var dict = LocalizationDictionary.Load(DictionaryText);
        Assert.Equal("My Custom Part", PartNameResolver.ResolveDisplayName(part, null));
        Assert.Equal("My Custom Part", PartNameResolver.ResolveDisplayName(part, dict));
    }

    [Fact]
    public void Uses_requested_language_tag()
    {
        var multiLang = LocalizationDictionary.Load("""
            Localization
            {
            	en-us
            	{
            		#autoLOC_7 = English Name
            	}
            	fr-fr
            	{
            		#autoLOC_7 = Nom Français
            	}
            }
            """);
        var part = Part("pod", "#autoLOC_7");

        Assert.Equal("English Name", PartNameResolver.ResolveDisplayName(part, multiLang, "en-us"));
        Assert.Equal("Nom Français", PartNameResolver.ResolveDisplayName(part, multiLang, "fr-fr"));
    }
}