// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 485: shaping a fairing base's shell, its node choice, the bare ring, and the skin a variant gives. The install's fairing bases are the fixture (corpus-guarded).</summary>
public class Fairing485Tests
{
    private readonly ITestOutputHelper _out;
    public Fairing485Tests(ITestOutputHelper o) => _out = o;

    private static string? Install => Periapsis.Data.Tests.KspCorpus.InstallRoot;

    private static PartCatalogue? Catalogue() =>
        Install is null ? null : InstallCache.PartCatalogueFrom(Path.Combine(Install, "GameData")).Item1;

    private static readonly FairingBuildSpec Spec = new(1.25, 3.0, 0.375, 0.25, 0.015, 0.3, 3.0, 0.06, 6.0);

    [Fact]
    public void Place_keeps_the_height_in_range_the_radius_between_cap_and_widest_and_snaps()
    {
        var last = FairingBuild.FirstSection(Spec);
        // Too low: raised to the least rise. Too high: held to the most. Both from the last section.
        Assert.Equal(0.3, FairingBuild.Place(Spec, last, 0.1, 1.25, false).Height, 9);
        Assert.Equal(3.0, FairingBuild.Place(Spec, last, 9.0, 1.25, false).Height, 9);
        Assert.Equal(1.7, FairingBuild.Place(Spec, last, 1.7, 1.25, false).Height, 9);
        // Radius: wider than the widest is held, near the last radius snaps onto it, near the cap snaps onto the cap, in between is kept.
        Assert.Equal(3.0, FairingBuild.Place(Spec, last, 1, 9.0, false).Radius, 9);
        Assert.Equal(1.25, FairingBuild.Place(Spec, last, 1, 1.1, false).Radius, 9);
        Assert.Equal(0.375, FairingBuild.Place(Spec, last, 1, 0.5, false).Radius, 9);
        Assert.Equal(0.375, FairingBuild.Place(Spec, last, 1, 0.0, false).Radius, 9);
        Assert.Equal(0.8, FairingBuild.Place(Spec, last, 1, 0.8, false).Radius, 9);
        // Fine adjustment: the tighter snap and the fine height range.
        Assert.Equal(1.1, FairingBuild.Place(Spec, last, 1, 1.1, true).Radius, 9);
        Assert.Equal(0.06, FairingBuild.Place(Spec, last, 0.0, 1.25, true).Height, 9);
    }

    [Fact]
    public void Shell_exists_from_the_second_section_and_keeps_the_panel_count_of_the_one_it_replaces()
    {
        var sections = new List<FairingSection> { FairingBuild.FirstSection(Spec) };
        Assert.Null(FairingBuild.ShellOf(sections));
        sections.Add(new FairingSection(1.5, 1.25));
        var shell = FairingBuild.ShellOf(sections, new FairingShell(new[] { new FairingSection(0, 1), new FairingSection(1, 1) }, 5, 300));
        Assert.NotNull(shell);
        Assert.Equal(5, shell!.ArcCount);
        Assert.Equal(300.0, shell.EjectionForce, 9);
        Assert.Equal(FairingShell.DefaultArcCount, FairingBuild.ShellOf(sections)!.ArcCount);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_every_fairing_base_has_its_limits_and_only_those_parts_are_bases()
    {
        if (Catalogue() is not { } catalogue) { _out.WriteLine("no install"); return; }
        var bases = catalogue.ByName.Values.Where(FairingBuild.IsFairingBase).Select(p => p.Name).OrderBy(n => n).ToList();
        _out.WriteLine(string.Join(", ", bases));
        Assert.Equal(new[] { "fairingSize1", "fairingSize1p5", "fairingSize2", "fairingSize3", "fairingSize4" }, bases);
        var two = FairingBuildSpec.Read(catalogue.ByName["fairingSize2"])!;
        Assert.Equal(1.25, two.BaseRadius, 9);
        Assert.Equal(3.0, two.MaxRadius, 9);
        Assert.Equal(0.375, two.CapRadius, 9);
        Assert.Equal(0.25, two.SnapThreshold, 9);
        Assert.Equal(0.3, two.HeightMin, 9);
        foreach (var name in bases)
        {
            var spec = FairingBuildSpec.Read(catalogue.ByName[name])!;
            Assert.True(spec.CapRadius < spec.BaseRadius && spec.BaseRadius <= spec.MaxRadius, name);
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_a_base_mates_by_its_top_and_bottom_nodes_never_an_interstage_node()
    {
        if (Catalogue() is not { } catalogue) { _out.WriteLine("no install"); return; }
        foreach (var name in new[] { "fairingSize1", "fairingSize1p5", "fairingSize2", "fairingSize3", "fairingSize4" })
        {
            var part = catalogue.ByName[name];
            var nodes = part.GetAttachmentNodes();
            Assert.Contains(nodes, n => FairingBuild.IsInterstageNode(n.Key));
            var top = nodes.Single(n => n.Key == "node_stack_top");
            var bottom = nodes.Single(n => n.Key == "node_stack_bottom");
            // Something above the base offers a downward node: the base takes its bottom node.
            Assert.True(EditorPlacement.TryGetMatingNode(nodes, top with { Key = "node_stack_top", DirY = 1 }, out var below));
            Assert.Equal("node_stack_bottom", below.Key);
            Assert.True(EditorPlacement.TryGetMatingNode(nodes, bottom with { Key = "node_stack_bottom", DirY = -1 }, out var above));
            Assert.Equal("node_stack_top", above.Key);
            // An interstage node of a parent is no snap point.
            var interstage = nodes.First(n => FairingBuild.IsInterstageNode(n.Key));
            Assert.False(EditorPlacement.TryGetMatingNode(catalogue.ByName["fuelTank"].GetAttachmentNodes(), interstage, out _));
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_a_base_saves_and_loads_as_its_bare_ring_and_a_built_shell_and_variant_survive_save_and_load()
    {
        if (Catalogue() is not { } catalogue) { _out.WriteLine("no install"); return; }
        // A base with no shell saves as its bare ring.
        var bare = new EditorAssemblyDraft();
        bare.PlaceRoot("fairingSize2", massTonnes: 0.175);
        var bareText = EditorAssemblyDraftCraftWriter.Write(bare, catalogue, "Bare").ToConfigString();
        var bareDoc = CraftDocument.Parse(ConfigParser.Parse(bareText).File!);
        Assert.Null(FairingShell.FromCraftPart(Assert.Single(bareDoc.Parts)));
        Assert.Contains("ModuleProceduralFairing", bareText);
        Assert.DoesNotContain("XSECTION", bareText);
        var bareLoad = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(bareDoc, catalogue));
        Assert.Null(bareLoad.Draft.Entries[0].LaunchSettings?.Fairing);

        var draft = new EditorAssemblyDraft();
        var id = draft.PlaceRoot("fairingSize2", massTonnes: 0.175);
        var sections = new List<FairingSection> { FairingBuild.FirstSection(Spec), new(1.5, 1.25), new(3.0, 1.0), new(4.5, 0.5) };
        draft.UpdateLaunchSettings(id, s => s.WithFairing(FairingBuild.ShellOf(sections)).WithSelectedVariant("Orange"));
        var text = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Built").ToConfigString();
        var doc = CraftDocument.Parse(ConfigParser.Parse(text).File!);
        var load = Assert.IsType<EditorAssemblyDraftCraftLoader.LoadResult.Success>(EditorAssemblyDraftCraftLoader.Load(doc, catalogue));
        var settings = load.Draft.Entries[0].LaunchSettings;
        Assert.Equal(4, settings?.Fairing?.Profile.Count);
        Assert.Equal(4.5, settings!.Value.Fairing!.MaxHeight, 9);
        Assert.Equal("Orange", settings.Value.SelectedVariant);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_the_variant_names_the_shell_and_ring_pictures_and_the_default_is_the_configs()
    {
        if (Catalogue() is not { } catalogue) { _out.WriteLine("no install"); return; }
        var part = catalogue.ByName["fairingSize2"];
        var normal = FairingSkin.For(part, null)!;
        Assert.EndsWith("fairings_diff", normal.ShellTextureUrl);
        Assert.EndsWith("FairingBase", normal.BaseTextureUrl);
        var orange = FairingSkin.For(part, "Orange")!;
        Assert.EndsWith("fairings_diff_orange", orange.ShellTextureUrl);
        Assert.EndsWith("FairingBase_orange", orange.BaseTextureUrl);
        Assert.Equal("FairingBase", orange.BaseMaterialName);
        Assert.EndsWith("fairings_silverDiffuse", FairingSkin.For(part, "Silver")!.ShellTextureUrl);
        Assert.Null(FairingSkin.For(catalogue.ByName["fuelTank"], null));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_the_part_window_of_a_base_offers_Build_fairing_and_other_parts_do_not()
    {
        if (Catalogue() is not { } catalogue) { _out.WriteLine("no install"); return; }
        var draft = new EditorAssemblyDraft();
        var id = draft.PlaceRoot("fairingSize2", massTonnes: 0.175);
        var model = PartWindowModel.BuildEditor(draft, id, catalogue.ByName["fairingSize2"], "AE-FF2");
        Assert.Contains(model.Actions, a => a.Id == PartWindowModel.EditorActionFairingBuild && a.Label == "Build fairing");
        Assert.Null(PartWindowModel.ApplyEditor(draft, id, catalogue.ByName["fairingSize2"], PartWindowModel.EditorActionFairingBuild));
        var other = new EditorAssemblyDraft();
        var tank = other.PlaceRoot("fuelTank", massTonnes: 0.1);
        draft = other;
        Assert.DoesNotContain(PartWindowModel.BuildEditor(draft, tank, catalogue.ByName["fuelTank"], "tank").Actions, a => a.Id == PartWindowModel.EditorActionFairingBuild);
        Assert.NotNull(PartWindowModel.ApplyEditor(draft, tank, catalogue.ByName["fuelTank"], PartWindowModel.EditorActionFairingBuild));
    }
}
