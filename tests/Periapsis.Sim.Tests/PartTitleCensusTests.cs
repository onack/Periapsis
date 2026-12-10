// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Content;
using Periapsis.Data.Localization;
using Periapsis.Data.Parts;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1471: how many listed parts show their internal name for a title (the census on a modded copy, <c>PERIAPSIS_MOD_CORPUS</c>), and the key forms a mod's title may take.</summary>
public class PartTitleCensusTests
{
    private readonly ITestOutputHelper _output;

    public PartTitleCensusTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void Mod_title_keys_with_a_hyphen_or_a_dot_colon_and_other_marks_resolve_and_a_missing_key_shows_the_name()
    {
        var dict = LocalizationDictionary.Load("Localization\n{\n\ten-us\n\t{\n\t\t#LOC_ReStock_engine-125-pug_title = Pug Engine\n\t}\n}");
        var part = PartDefinition.Parse("PART\n{\n\tname = restock-engine-125-pug\n\ttitle = #LOC_ReStock_engine-125-pug_title\n\tmass = 1\n}");
        Assert.Equal("Pug Engine", PartNameResolver.ResolveDisplayName(part, dict));

        var oddDict = LocalizationDictionary.Load("Localization\n{\n\ten-us\n\t{\n\t\t#LOC_x.y:z_title = Odd Key\n\t}\n}");
        var odd = PartDefinition.Parse("PART\n{\n\tname = odd\n\ttitle = #LOC_x.y:z_title\n\tmass = 1\n}");
        Assert.Equal("Odd Key", PartNameResolver.ResolveDisplayName(odd, oddDict));

        // A title key missing from the dictionary never shows the key or the name when a title remains.
        var missing = PartDefinition.Parse("PART\n{\n\tname = x-part\n\ttitle = #LOC_missing_title\n\tmass = 1\n}");
        Assert.Equal("x-part", PartNameResolver.ResolveDisplayName(missing, null));
    }
}
