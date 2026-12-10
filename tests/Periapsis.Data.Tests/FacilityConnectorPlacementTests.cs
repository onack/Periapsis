// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 223: the eight paved connectors share a pool of four prefabs whose own roots are fixed authoring
/// positions, so the placement is each connector node's own transform (composed with its <c>Grounds</c> parent).
/// </summary>
public class FacilityConnectorPlacementTests
{
    private readonly ITestOutputHelper _out;
    public FacilityConnectorPlacementTests(ITestOutputHelper output) { _out = output; }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void ConnectorNodes_HaveDistinctSitePositions_AtThePlateau_and_the_pool_roots_are_shared_with_the_placed_piece_the_model_variant()
    {
        var dataDir = KspCorpus.KspDataDirectory;
        if (KspCorpus.InstallRoot == null || dataDir == null) return;
        var path = Path.Combine(dataDir, "sharedassets9.assets");
        Assert.True(File.Exists(path), "missing in the install: " + path);

        var catalogue = FacilityCatalogue.Build(SerializedFile.Parse(File.ReadAllBytes(path)));
        var positions = new List<(float, float, float)>();
        foreach (var n in catalogue.Nodes)
        {
            if (n.ConnectorRefs == null) continue;
            _out.WriteLine($"{n.Name} -> site ({n.SitePosition.X:F2}, {n.SitePosition.Y:F2}, {n.SitePosition.Z:F2}) "
                           + $"local ({n.LocalPosition.X:F2}, {n.LocalPosition.Y:F2}, {n.LocalPosition.Z:F2}) "
                           + $"rot ({n.SiteRotation.X:F3}, {n.SiteRotation.Y:F3}, {n.SiteRotation.Z:F3}, {n.SiteRotation.W:F3}) placed={n.PlacedConnectorRef?.PathId}");
            positions.Add(n.SitePosition);
            Assert.NotNull(n.PlacedConnectorRef);
            // The connector hangs under Grounds (0, 24.8, 0), turned 90 degrees about y: site y = 24.8 - 2.5 (the child's +2.5 puts the mesh on the plateau).
            Assert.InRange(n.SitePosition.Y, 22.2f, 22.35f);
        }
        // Grounds is turned 90 degrees about y, so node (x, z) lands at (z, -x): VAB_MC's local (-146.12, -122.49)
        // is (-122.49, 146.12) in the site frame, between the assembly building (-200, 0) and mission control (-150, 230).
        var mc = catalogue.Nodes.First(n => n.Name == "VAB_MC").SitePosition;
        Assert.Equal(-122.49f, mc.X, 0.05f);
        Assert.Equal(146.12f, mc.Z, 0.05f);
        Assert.Equal(8, positions.Count);
        Assert.Equal(8, positions.Distinct().Count());

        // The eight connectors share four root prefabs (3-sided and 4-sided, two variants each); the placed piece is the model variant.
        var sf = SerializedFile.Open(path);
        var poolCatalogue = FacilityCatalogue.Build(sf);
        var ex = new FacilityModelExtractor(dataDir, path, sf, new AssetWorkspace(dataDir));
        var rootPositions = new HashSet<(float, float, float)>();
        foreach (var n in poolCatalogue.Nodes)
        {
            if (n.ConnectorRefs == null) continue;
            var first = ex.Extract(n.ConnectorRefs[0].PathId).RootNode!;
            var placed = ex.Extract(n.PlacedConnectorRef!.Value.PathId).RootNode!;
            Assert.Equal(n.ConnectorRefs[1].PathId, n.PlacedConnectorRef!.Value.PathId);
            Assert.StartsWith("filler_apollo", first.Children[0].Name);
            Assert.StartsWith("model_filler", placed.Children[0].Name);
            rootPositions.Add((first.Position[0], first.Position[1], first.Position[2]));
            rootPositions.Add((placed.Position[0], placed.Position[1], placed.Position[2]));
        }
        Assert.Equal(4, rootPositions.Count);
    }

    [Fact]
    public void TransformCompose_AppliesParentPositionRotationScale()
    {
        // Parent at (0, 24.8, 0) turned 90 degrees about y, scale 2: a child at (1, -2.5, 0) lands at (0, 19.8, -2).
        var s = (float)Math.Sqrt(0.5);
        var (pos, rot) = TransformCompose.Apply((0f, 24.8f, 0f), new SceneQuaternion(0, s, 0, s), (2f, 2f, 2f),
            (1f, -2.5f, 0f), SceneQuaternion.Identity);
        Assert.Equal(0f, pos.X, 1e-4f);
        Assert.Equal(19.8f, pos.Y, 1e-4f);
        Assert.Equal(-2f, pos.Z, 1e-4f);
        Assert.Equal(s, rot.Y, 1e-5f);
        Assert.Equal(s, rot.W, 1e-5f);
    }
}
