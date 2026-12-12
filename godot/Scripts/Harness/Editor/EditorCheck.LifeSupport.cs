// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Periapsis.Data.Parts;
using Periapsis.Sim.World;

namespace Periapsis.GodotHead;

public sealed partial class EditorCheck
{
    /// <summary>
    /// Plan 2313, <c>editor-part-mods -mods-tac</c> (native mod layer on; the mods named in <c>PERIAPSIS_MODHOST_NATIVE_MODS</c> include ThunderAerospace
    /// and its dependencies): the VAB's part list holds the TAC/LS parts (their source folder is <c>ThunderAerospace</c>), each of the four life-support
    /// resources (Food, Water, Oxygen, Waste) is carried by some listed TAC part, and the mod's editor filter (the part-list category the mod's
    /// <c>Editor Filter</c> setting turns on) lists exactly those parts. Writes <c>harness-editor-part-mods.json</c> (<c>lifeSupport</c>) and
    /// <c>editor-tac-*.png</c>.
    /// </summary>
    private void AddLifeSupportScript()
    {
        var report = new Dictionary<string, object?>();
        _report["lifeSupport"] = report;
        Wait(1.0);
        string[] lifeResources = { "Food", "Water", "Oxygen", "Waste" };
        var tacNames = new HashSet<string>(StringComparer.Ordinal);
        string? chosen = null;
        Do(() =>
        {
            var listed = Editor.PartCatalogue.ListedParts.ToList();
            var tac = listed.Where(p => p.SourceNode.SourceFile?.StartsWith("ThunderAerospace/", StringComparison.Ordinal) == true).ToList();
            foreach (var p in tac)
                tacNames.Add(p.Name);
            report["listedParts"] = listed.Count;
            report["tacParts"] = tac.Select(p => p.Name).ToArray();
            Check(tac.Count > 0, "the part list holds TAC/LS parts: " + tac.Count);
            var perResource = new Dictionary<string, object?>();
            foreach (var resource in lifeResources)
            {
                var carriers = tac.Where(p => p.SourceNode.Nodes.Any(n => n.Name == "RESOURCE" && n.GetValues("name").Contains(resource, StringComparer.Ordinal)))
                    .Select(p => p.Name).ToArray();
                perResource[resource] = carriers;
                Check(carriers.Length > 0, $"a listed TAC part carries {resource}: {carriers.Length}");
            }
            report["resourceCarriers"] = perResource;
            var made = ExternalModules.Provider?.PartFilters() ?? Array.Empty<ExternalPartFilter>();
            report["providerFilters"] = made.Select(f => $"{f.Group}/{f.Title}: {f.Parts.Count} parts").ToArray();
            // The TAC filter is the mod's part-list category whose accepted parts are TAC parts.
            var tacFilter = made.Select((f, i) => (Filter: f, Index: i))
                .Where(x => x.Filter.Parts.Any(tacNames.Contains))
                .OrderByDescending(x => x.Filter.Parts.Count(tacNames.Contains))
                .FirstOrDefault();
            report["tacFilterFound"] = tacFilter.Filter is not null;
            Check(tacFilter.Filter is not null, "the mod's editor filter is in the part list (the Editor Filter setting is on)");
            if (tacFilter.Filter is null)
                return;
            var categories = Editor.Catalogue.ModFilterCategories;
            Check(tacFilter.Index < categories.Count, "the part list has a button for the TAC filter");
            if (tacFilter.Index >= categories.Count)
                return;
            var button = Editor.Catalogue.ModFilterButton(categories[tacFilter.Index]);
            report["tacFilterTitle"] = tacFilter.Filter.Title;
            report["tacFilterTooltip"] = button?.TooltipText;
            Check(button is not null && button.TooltipText == tacFilter.Filter.Title, "the TAC button's tooltip is the filter's name: " + button?.TooltipText);
            var accepted = tacFilter.Filter.Parts.Where(tacNames.Contains).ToHashSet(StringComparer.Ordinal);
            report["tacFilterAccepted"] = accepted.Count;
            report["tacFilterTotalParts"] = tacFilter.Filter.Parts.Count;
            Check(accepted.SetEquals(tacNames), $"the filter accepts every listed TAC part: {accepted.Count} of {tacNames.Count}");
            chosen = categories[tacFilter.Index];
        });
        Do(() => Shot("editor-tac-parts.png"));
        Wait(0.3);
        Do(() =>
        {
            var button = chosen is null ? null : Editor.Catalogue.ModFilterButton(chosen);
            Check(button is not null || chosen is null, "the TAC filter's button exists");
            button?.EmitSignal(BaseButton.SignalName.Pressed);
        });
        Wait(0.8);
        Do(() =>
        {
            var panel = Editor.Catalogue;
            var names = panel.ListedPartNames.ToList();
            report["filteredCategory"] = panel.Category;
            report["filteredListed"] = names.ToArray();
            Check(names.Count > 0, "the TAC filter lists parts: " + names.Count);
            Check(names.All(tacNames.Contains), "every part the TAC filter lists is a TAC part");
        });
        Do(() => Shot("editor-tac-filter.png"));
    }
}
