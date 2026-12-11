// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 380, over the install's own craft: every craft loads into the editor draft, each variant a file saves is kept, and what hangs on a moved node still sits on it.</summary>
[Trait("Tier", "Install")]
public class VariantCraftLoad380Tests
{
    private readonly ITestOutputHelper _out;
    public VariantCraftLoad380Tests(ITestOutputHelper o) => _out = o;

    private static bool MovesNodes(PartDefinition def) => def.Variants is { } v && v.Variants.Any(x => x.NodePairs.Count > 0);

    [InstallFact]
    public void Stock_craft_load_with_the_variants_they_save_and_keep_their_nodes_joined()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(System.IO.Path.Combine(root, "GameData"));
        int craftCount = 0, loaded = 0, variantParts = 0, kept = 0, joints = 0, off = 0, nonDefault = 0, variantJoints = 0, variantOff = 0;
        var warnings = new List<string>();
        var offJoints = new List<string>();
        foreach (var file in Directory.EnumerateFiles(System.IO.Path.Combine(root, "Ships"), "*.craft", SearchOption.AllDirectories))
        {
            craftCount++;
            var doc = CraftDocument.Parse(File.ReadAllText(file));
            // Plan 663: a craft with parts this install lacks is left out as before.
            if (EditorAssemblyDraftCraftLoader.Load(doc, catalogue) is not EditorAssemblyDraftCraftLoader.LoadResult.Success ok)
                continue;
            loaded++;
            foreach (var w in ok.Warnings)
                warnings.Add(System.IO.Path.GetFileName(file) + ": " + w);
            var draft = ok.Draft;
            // The saved selection of every variant part is the draft's (the loader places parts in tree order, so the two lists are compared as sets).
            var entries = draft.Entries;
            Assert.Equal(doc.Parts.Count, entries.Count);
            var fromFile = new List<string>();
            for (var i = 0; i < doc.Parts.Count; i++)
            {
                if (!catalogue.TryGet(doc.Parts[i].GetPartName(), out var def) || def!.Variants is null)
                    continue;
                variantParts++;
                var saved = PartVariantsData.SavedSelection(doc.Parts[i]);
                fromFile.Add(def.Name + "=" + saved);
                if (saved is not null && def.Variants.Resolve(saved) != def.Variants.DefaultIndex)
                    nonDefault++;
            }
            var fromDraft = entries.Where(e => catalogue.TryGet(e.PartName, out var d) && d!.Variants is not null)
                .Select(e => e.PartName + "=" + e.LaunchSettings?.SelectedVariant).ToList();
            fromFile.Sort(StringComparer.Ordinal);
            fromDraft.Sort(StringComparer.Ordinal);
            if (fromFile.SequenceEqual(fromDraft))
                kept += fromFile.Count;
            else
                _out.WriteLine(System.IO.Path.GetFileName(file) + ": selections differ");
            // Every stack joint: the parent's node (its variant) and the child's node (its variant) coincide.
            foreach (var e in entries)
            {
                if (e.ParentEntryId is null || e.ParentNodeKey is null || e.ChildNodeKey is null || e.ParentNodeKey.StartsWith("node_attach"))
                    continue;
                if (!draft.TryGetEntry(e.ParentEntryId, out var p) || !catalogue.TryGet(p.PartName, out var pd) || !catalogue.TryGet(e.PartName, out var cd))
                    continue;
                var pn = pd!.WithVariant(p.LaunchSettings?.SelectedVariant).GetAttachmentNodes().FirstOrDefault(n => n.Key == e.ParentNodeKey);
                var cn = cd!.WithVariant(e.LaunchSettings?.SelectedVariant).GetAttachmentNodes().FirstOrDefault(n => n.Key == e.ChildNodeKey);
                if (pn.Key is null || cn.Key is null)
                    continue;
                joints++;
                var variantJoint = MovesNodes(pd) || MovesNodes(cd); // a part with a variant that moves a node (files may offset a part along a node, so other joints are not held to zero)
                if (variantJoint)
                    variantJoints++;
                var gap = (p.AssemblyPose.TransformPoint(Periapsis.Sim.Craft.EditorPlacement.Position(pn)) - e.AssemblyPose.TransformPoint(Periapsis.Sim.Craft.EditorPlacement.Position(cn))).Magnitude;
                if (gap > 0.05)
                {
                    off++;
                    if (variantJoint)
                        variantOff++;
                    offJoints.Add($"{System.IO.Path.GetFileName(file)} {p.PartName}.{e.ParentNodeKey} -> {e.PartName}.{e.ChildNodeKey} gap {gap:F3}");
                }
            }
        }
        _out.WriteLine($"craft {craftCount}, loaded {loaded}, variant parts {variantParts}, selection kept {kept}, saved non-default {nonDefault}, stack joints {joints}, joints off by over 5 cm {off}, of those with a node-moving variant part: {variantJoints} joints, {variantOff} off; warnings {warnings.Count}");
        foreach (var o in offJoints.Take(40)) _out.WriteLine("  off " + o);
        foreach (var w in warnings.Take(40)) _out.WriteLine("  warn " + w);
        Assert.Equal(variantParts, kept);
        // One joint (Ravenspear Mk3, a nose cone 6 cm off its fuselage) is a part the file offset along its node: the same nose cone sits 0.75 m and 0.84 m off in another craft.
        Assert.True(variantOff <= 1, $"{variantOff} joints on a node-moving variant part are off their nodes");
        Assert.True(nonDefault >= 40, "the install's craft save 44 non-default selections");
    }
}
