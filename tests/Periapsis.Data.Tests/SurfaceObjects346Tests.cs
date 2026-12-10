// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 346 (docs/17 §13): the placed surface objects of the install, read by <see cref="SurfaceObjectCatalogue"/> and opened by <see cref="SurfaceObjectSource"/>.
/// The denominators are the ones the spec states; every test returns early when no install is present.
/// </summary>
[Trait("Tier", "Install")]
public class SurfaceObjects346Tests
{
    private static IReadOnlyList<SurfaceObjectRecord>? Records() =>
        KspCorpus.InstallRoot is { } root ? SurfaceObjectCatalogue.ReadInstall(root) : null;

    // Plan 2218 merge: five checks that read the same loaded records run under one load.
    [InstallFact]
    public void Install_records_counts_transforms_angles_rock_arches_and_launch_sites()
    {
        if (Records() is not { } records)
            return;
        TheInstall_HoldsFiftyFive(records);
        ExactlyTheEight(records);
        StaticRecords(records);
        RockArchVectors(records);
        TheFourLaunchSites(records);
    }

    private static void TheInstall_HoldsFiftyFive(IReadOnlyList<SurfaceObjectRecord> records)
    {
        Assert.Equal(55, records.Count);
        Assert.Equal(45, records.Count(r => r.IsStaticObject));
        Assert.Equal(10, records.Count(r => !r.IsStaticObject));
        Assert.Equal(15, records.Select(r => r.BodyName).Distinct().Count());
        Assert.Equal(20, records.Count(r => r.BodyName == "Kerbin"));
        Assert.All(records, r => Assert.True(r.BodyId > 0, r.Name));
    }

    private static void ExactlyTheEight(IReadOnlyList<SurfaceObjectRecord> records)
    {
        var transformPlaced = records.Where(r => r.Placement == SurfaceObjectPlacement.Transform).ToList();
        Assert.Equal(8, transformPlaced.Count);
        Assert.All(transformPlaced, r => Assert.Equal("Mun", r.BodyName));
        foreach (var r in transformPlaced)
        {
            var p = r.LocalPosition;
            var length = Math.Sqrt(p.X * (double)p.X + p.Y * (double)p.Y + p.Z * (double)p.Z);
            Assert.InRange(length, 199_000.0, 210_000.0);
        }
        // Every other static record sits at (or very near) the origin transform.
        foreach (var r in records.Where(r => r.IsStaticObject && r.Placement == SurfaceObjectPlacement.DirectionVector))
        {
            var p = r.LocalPosition;
            Assert.True(Math.Abs(p.X) + Math.Abs(p.Y) + Math.Abs(p.Z) < 100.0, r.Name);
        }
    }

    private static void StaticRecords(IReadOnlyList<SurfaceObjectRecord> records)
    {
        Assert.All(records.Where(r => r.IsStaticObject), r => Assert.Equal((0f, 1f, 0f), r.InitialUp));
        Assert.Equal(-15f, records.First(r => r.Name == "KSC").FinalAngleDegrees);
        Assert.Equal(150f, records.First(r => r.Name == "IslandAirfield").FinalAngleDegrees);
        Assert.Equal(45f, records.First(r => r.Name == "Randolith").FinalAngleDegrees);
    }

    private static void RockArchVectors(IReadOnlyList<SurfaceObjectRecord> records)
    {
        foreach (var r in records.Where(r => r.Name.StartsWith("RockArch", StringComparison.Ordinal)))
        {
            var v = r.DirectionVector!.Value;
            var p = r.LocalPosition;
            Assert.InRange(p.X / v.X, 9.9, 10.3);
            Assert.InRange(p.Y / v.Y, 9.9, 10.3);
            Assert.InRange(p.Z / v.Z, 9.9, 10.3);
        }
    }

    private static void TheFourLaunchSites(IReadOnlyList<SurfaceObjectRecord> records)
    {
        var expected = new Dictionary<string, (double Lat, double Lon, double Alt)>
        {
            ["Crater_Launch_Site"] = (8.3862086, -179.6977726, 163.7173),
            ["MahiMahi_Launch_Site"] = (-49.8023621, -120.7655967, 820),
            ["Cove_Launch_Site"] = (3.7474767, -72.2130985, 8),
            ["GlacierLake_Launch_Site"] = (73.5615270, 84.2466198, 70),
        };
        foreach (var (name, want) in expected)
        {
            var g = records.Single(r => r.Name == name).Geodetic!.Value;
            Assert.InRange(g.Latitude, want.Lat - 1e-6, want.Lat + 1e-6);
            Assert.InRange(g.Longitude, want.Lon - 1e-6, want.Lon + 1e-6);
            Assert.InRange(g.Altitude, want.Alt - 0.01, want.Alt + 0.01);
        }
    }

    // Plan 2218 merge: three checks that open the same source run under one open.
    [InstallFact]
    public void Every_record_with_a_child_extracts_and_the_second_centre_and_island_deck_read()
    {
        if (KspCorpus.InstallRoot is not { } root || SurfaceObjectSource.Open(root) is not { } source)
            return;
        EveryRecordWithAChild_ExtractsWithoutError(source);
        TheSecondCentresMarker(source);
        TheIslandDeck(source);
    }

    private static void EveryRecordWithAChild_ExtractsWithoutError(SurfaceObjectSource source)
    {
        var drawable = source.Records.Where(r => r.ChildNames.Count > 0).ToList();
        Assert.Equal(54, drawable.Count); // every record but Mohole's
        var meshless = new List<string>();
        foreach (var record in drawable)
        {
            var result = source.Extract(record);
            Assert.NotNull(result.RootNode);
            if (result.MeshFilterCount == 0 || result.DistinctMeshNames.Count == 0)
                meshless.Add(record.BodyName + "/" + record.Name);
        }
        // The Duna Pyramid holds only an audio source, and the space centre's own record only a destruction collider (its buildings are the roster's).
        Assert.Equal(2, meshless.Count);
        Assert.Contains("Duna/Pyramid", meshless);
        Assert.Contains("Kerbin/KSC", meshless);
    }

    private static void TheSecondCentresMarker(SurfaceObjectSource source)
    {
        var record = source.Records.Single(r => r.Name == "KSC2");
        var tree = source.Extract(record).RootNode!;
        var marker = SurfaceObjectSource.FindMarker(tree, "ZZZZZZZship_spawn");
        Assert.NotNull(marker);
        var pad = tree.Children.Single(c => c.Name == "launchpad");
        Assert.InRange(Math.Abs(marker!.Position.X - pad.Position[0]), 0.0, 0.5);
        Assert.InRange(Math.Abs(marker.Position.Z - pad.Position[2]), 0.0, 0.5);
    }

    private static void TheIslandDeck(SurfaceObjectSource source)
    {
        var record = source.Records.Single(r => r.Name == "IslandAirfield");
        var tree = source.Extract(record).RootNode!;
        var marker = SurfaceObjectSource.FindMarker(tree, "SpawnPoint")!;
        Assert.InRange(marker.Position.X, -277.1, -276.9);
        Assert.InRange(marker.Position.Z, -66.3, -66.1);
        Assert.InRange(marker.Position.Y, 18.0, 18.2);
        // The spawn point's axes are perpendicular and its x axis is the strip's.
        Assert.InRange(marker.AxisX.X * marker.AxisZ.X + marker.AxisX.Y * marker.AxisZ.Y + marker.AxisX.Z * marker.AxisZ.Z, -1e-6, 1e-6);

        // The ground mesh's flat top: all vertices above 14 m at one height (docs/17 §13.5).
        var heights = new List<double>();
        void Walk(ObjectNode n, double ox, double oy, double oz, bool isRoot)
        {
            // Translation-only composition is exact here: every node on the way to the ground mesh has identity rotation and unit scale.
            var (x, y, z) = isRoot ? (0.0, 0.0, 0.0) : (ox + n.Position[0], oy + n.Position[1], oz + n.Position[2]);
            if (n.Name.EndsWith("_ground", StringComparison.Ordinal))
            {
                foreach (var m in n.Meshes)
                {
                    for (var i = 1; i < m.Positions.Length; i += 3)
                    {
                        var h = y + m.Positions[i];
                        if (h > 14.0)
                            heights.Add(h);
                    }
                }
            }
            foreach (var child in n.Children)
                Walk(child, x, y, z, false);
        }
        Walk(tree, 0, 0, 0, true);
        Assert.InRange(heights.Count, 2000, 2500);
        Assert.InRange(heights.Max() - heights.Min(), 0.0, 0.05);
        Assert.InRange(heights.Average(), 17.8, 17.95);
    }
}
