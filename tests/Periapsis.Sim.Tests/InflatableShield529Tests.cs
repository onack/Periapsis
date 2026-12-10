// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 529: the inflatable shield is a one-shot in flight (disableAfterPlaying) but has the editor open / close row, and launches deflated.</summary>
[Trait("Tier", "Install")]
public class InflatableShield529Tests
{
    private static PartCatalogue? Catalogue()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        return root == null ? null : InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts")).Catalogue;
    }

    [InstallFact]
    public void The_shield_has_the_editor_row_and_defaults_to_deflated()
    {
        var cat = Catalogue();
        Assert.NotNull(cat);
        var def = cat.ByName["InflatableHeatShield"];
        Assert.True(AnimateGenericDeploy.IsOneShot(def));
        Assert.True(PartWindowModel.IsEditorDeployable(def));
        Assert.False(PartWindowModel.EditorStartsExtended(def, default));
        Assert.True(PartWindowModel.EditorStartsExtended(def, new PartLaunchSettings { Deploy = PartLaunchSettings.DeployChoice.Extended }));
        var draft = new EditorAssemblyDraft();
        var id = draft.PlaceRoot(def.Name);
        var model = PartWindowModel.BuildEditor(draft, id, def, "Shield");
        Assert.Equal("Closed at launch", model.Deploy!.Value.Label);

        // A craft with no saved animTime launches the shield deflated.
        var craft = CraftDocument.Parse("ship = S\nversion = t\ntype = VAB\nPART\n{\n    part = InflatableHeatShield_1\n    pos = 0,0,0\n    rot = 0,0,0,1\n}\n");
        var assembly = CraftAssembly.Build(craft, cat);
        var states = CraftDeployStates.ForLaunch(craft, assembly.Parts, cat.ByName);
        Assert.Equal(DeployPhase.Retracted, states[craft.Parts[0].PartValue].Phase);
    }
}
