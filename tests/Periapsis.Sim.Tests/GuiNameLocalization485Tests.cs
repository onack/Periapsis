// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Localization;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 485: a label read straight from a part config (<c>startEventGUIName</c>, <c>endEventGUIName</c>, <c>actionGUIName</c>) is a localization key in the install
/// (<c>#autoLOC_502050</c>); it is resolved through the install's dictionary where it is read, and no raw key reaches the interface.
/// </summary>
[Collection(SerialCollection.Name)] // sets the ambient localization
public class GuiNameLocalization485Tests
{
    private static PartDefinition Part(params (string Key, string Value)[] names)
    {
        var elements = new System.Collections.Generic.List<ConfigElement> { new ConfigPair("name", "ModuleAnimateGeneric") };
        foreach (var (key, value) in names)
            elements.Add(new ConfigPair(key, value));
        return new PartDefinition("test.part", 1.0, "test.part", "Parts", null,
            new ConfigNode("PART", new ConfigElement[] { new ConfigPair("name", "test.part"), new ConfigNode("MODULE", elements.ToArray()) }));
    }

    [Fact]
    public void A_localization_key_resolves_through_the_dictionary_and_an_unknown_key_falls_back()
    {
        var before = LocalizationDictionary.Ambient;
        try
        {
            LocalizationDictionary.Ambient = LocalizationDictionary.Load("Localization\n{\n\ten-us\n\t{\n\t\t#autoLOC_502050 = Deploy\n\t\t#autoLOC_502051 = Retract\n\t}\n}\n");
            var goo = Part(("startEventGUIName", "#autoLOC_502050"), ("endEventGUIName", "#autoLOC_502051"), ("actionGUIName", "#autoLOC_000000"));
            Assert.Equal("Deploy", AnimateGenericDeploy.ButtonLabel(goo, atFullTime: false));
            Assert.Equal("Retract", AnimateGenericDeploy.ButtonLabel(goo, atFullTime: true));
            Assert.Equal("Toggle", AnimateGenericDeploy.ActionLabel(goo, "Toggle")); // a key the dictionary lacks is never shown
            Assert.Equal("Open", AnimateGenericDeploy.ButtonLabel(Part(("startEventGUIName", "#autoLOC_000000")), atFullTime: false));
        }
        finally
        {
            LocalizationDictionary.Ambient = before;
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_no_displayed_label_of_any_install_part_module_is_a_localization_key()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var dictionaryPath = Path.Combine(root, "GameData", "Squad", "Localization", "dictionary.cfg");
        if (!File.Exists(dictionaryPath))
            return;
        var before = LocalizationDictionary.Ambient;
        try
        {
            LocalizationDictionary.Ambient = LocalizationDictionary.Load(File.ReadAllText(dictionaryPath));
            var parts = new System.Collections.Generic.List<PartDefinition>();
            foreach (var directory in new[] { Path.Combine(root, "GameData", "Squad", "Parts"), Path.Combine(root, "GameData", "SquadExpansion", "MakingHistory", "Parts"), Path.Combine(root, "GameData", "SquadExpansion", "Serenity", "Parts") })
            {
                if (Directory.Exists(directory))
                    parts.AddRange(InstallCache.PartCatalogueFrom(directory).Item1.Parts);
            }
            Assert.NotEmpty(parts);
            var labels = 0;
            var bad = new System.Collections.Generic.List<string>();
            foreach (var part in parts)
            {
                var shown = new System.Collections.Generic.List<string>
                {
                    AnimateGenericDeploy.ButtonLabel(part, true),
                    AnimateGenericDeploy.ButtonLabel(part, false),
                    AnimateGenericDeploy.ActionLabel(part, "Toggle"),
                };
                foreach (var action in ActionCatalogue.For(part))
                    shown.Add(action.Label);
                foreach (var label in shown)
                {
                    labels++;
                    if (label.Contains("autoLOC", StringComparison.OrdinalIgnoreCase))
                        bad.Add(part.Name + ": " + label);
                }
            }
            Assert.True(bad.Count == 0, $"{bad.Count} of {labels} labels over {parts.Count} parts are raw keys: " + string.Join("; ", bad.Take(10)));
        }
        finally
        {
            LocalizationDictionary.Ambient = before;
        }
    }
}
