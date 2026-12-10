// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Xunit;

namespace Periapsis.Data.Tests;

public sealed class ModelBlockPositionTests
{
    private static PartDefinition Part(string text)
    {
        return PartCatalogue.FromText(text).Parts.Single();
    }

    [Fact]
    public void SingleModelBlockWithPositionIsRead_and_NoPositionLineIsZero()
    {
        var def = Part("PART { name = p\n MODEL { model = a/b\n position = 0.0, 0.2, 0.0 } }");
        Assert.Equal((0.0, 0.2, 0.0), PartModelBlockPosition.Read(def));
        var bare = Part("PART { name = p\n MODEL { model = a/b } }");
        Assert.Equal((0.0, 0.0, 0.0), PartModelBlockPosition.Read(bare));
    }

    [Fact]
    public void SeveralModelBlocksKeepTheirOwnPlacement()
    {
        var def = Part("PART { name = p\n MODEL { model = a/b\n position = 0,1,0 }\n MODEL { model = a/c\n position = 0,2,0 } }");
        Assert.Equal((0.0, 0.0, 0.0), PartModelBlockPosition.Read(def));
    }

    /// <summary>Plan 890: the mesh box and the hull points of a KV capsule carry the position line, so the lowest point is the bottom node (1 cm).</summary>
    [InstallFact]
    public void CapsuleMeshBoxAndHullPointsIncludeTheModelOffset()
    {
        var root = KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "SquadExpansion", "MakingHistory", "Parts", "Pods"));
        foreach (var name in new[] { "kv1Pod", "kv2Pod", "kv3Pod" })
        {
            var def = catalogue.ByName[name];
            var model = InstallCache.MuExtract(PartModelPathResolver.Resolve(def, Path.Combine(root, "GameData"))!.Value.Path);
            var bottom = def.GetAttachmentNodes().First(n => n.Key == "node_stack_bottom").PosY;
            var box = PartMeshBounds.FromModel(model, def)!;
            Assert.True(Math.Abs(box.Centre.Y - box.Extent.Y * 0.5 - bottom) < 0.01, $"{name}: box bottom {box.Centre.Y - box.Extent.Y * 0.5:F3} vs node {bottom:F3}");
            var points = PartHullPoints.FromModel(model, def)!;
            Assert.True(Math.Abs(points.Min(p => p.Y) - bottom) < 0.01, $"{name}: lowest hull point {points.Min(p => p.Y):F3} vs node {bottom:F3}");
            var cube = ComputedDragCube.FromModel(model, def)!;
            Assert.True(Math.Abs(cube.Centre.Y - cube.Extent.Y * 0.5 - bottom) < 0.01, $"{name}: cube bottom vs node {bottom:F3}");

            // The drawn model's lowest vertex, lifted by the MODEL block's position, is the bottom stack node (1 cm): the part below sits
            // against the integrated decoupler's underside, not inside it. Without the offset the node was 0.2 (KV) or 0.25 (Mk2) m above the mesh bottom.
            var offset = PartModelBlockPosition.Read(def);
            Assert.True(offset.Y > 0.1, $"{name}: position line not read");
            var lowest = double.PositiveInfinity;
            PartMeshBounds.ForEachVertex(model, null, (_, y, _) => lowest = Math.Min(lowest, y));
            Assert.True(Math.Abs(lowest + offset.Y - bottom) < 0.01, $"{name}: mesh bottom {lowest:F3} + offset {offset.Y:F3} vs node {bottom:F3}");
        }
    }
}
