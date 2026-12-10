// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Localization;
using Periapsis.Data.Parts;
using Periapsis.Data.Scene;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1517: the part's description reaches the hover card, localised like the title; the root part's framing distance follows its bounds.</summary>
public class PartDescriptionTests
{
    private const string DictionaryText = """
        Localization
        {
        	en-us
        	{
        		#autoLOC_100 = A small pod for one crew member.
        	}
        }
        """;

    private static PartDefinition Part(string descriptionLine) => PartDefinition.Parse($$"""
        PART
        {
        	name = podx
        	title = Pod X
        	mass = 1
        	{{descriptionLine}}
        }
        """);

    [Fact]
    public void Description_resolves_through_the_dictionary_like_the_title_and_literal_or_missing_keys_behave()
    {
        var dict = LocalizationDictionary.Load(DictionaryText);
        Assert.Equal("A small pod for one crew member.", PartNameResolver.ResolveDescription(Part("description = #autoLOC_100"), dict));
        Assert.Equal("Plain words.", PartNameResolver.ResolveDescription(Part("description = Plain words."), null));
        Assert.Null(PartNameResolver.ResolveDescription(Part("description = #autoLOC_404"), dict));
        Assert.Null(PartNameResolver.ResolveDescription(Part(""), dict));
    }

    [Fact]
    public void Card_text_includes_the_description_under_the_title()
    {
        var part = Part("description = Plain words.");
        var card = PartInfoLines.Card(part, "Pod X", null, "Plain words.");
        Assert.Equal("Plain words.", card.Description);
        Assert.Null(PartInfoLines.Card(part, "Pod X").Description);
    }

    [Fact]
    public void Root_framing_distance_follows_the_bounds_and_the_field_of_view()
    {
        var small = EditorRootFraming.Distance(0.5, 50);
        var large = EditorRootFraming.Distance(2.0, 50);
        Assert.True(System.Math.Abs(large / small - 4.0) < 1e-9);
        // The bounding sphere then fills Fill of the view's height.
        var fill = 0.5 / (small * System.Math.Tan(25.0 * System.Math.PI / 180.0));
        Assert.True(System.Math.Abs(fill - EditorRootFraming.Fill) < 1e-9);
        Assert.True(EditorRootFraming.Distance(0.5, 30) > small);
    }
}
