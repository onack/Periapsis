// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 541: the flight's ground contact rests on the drawn skin of a part, not on the corners of its drag-cube box (a box corner at 45 degrees round a 0.625 m fuselage stands 0.26 m beyond the skin).
/// Install-backed (corpus-guarded).
/// </summary>
[Trait("Tier", "Install")]
public class SurfaceExtent541Tests
{
    private readonly ITestOutputHelper _out;
    public SurfaceExtent541Tests(ITestOutputHelper output) { _out = output; }

    private static readonly (double X, double Y, double Z)[] Dirs = PartHullPoints.Directions.ToArray();

    [InstallFact]
    public void The_hull_points_of_every_part_stay_within_5_percent_of_the_drawn_mesh_and_the_old_box_corners_did_not()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var cat = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts")).Catalogue;
        var cubes = Periapsis.Sim.Aero.VesselAeroSampler.ResolveByPartName(DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        var hulls = PartHullPoints.Build(cat.Parts, root);
        int compared = 0, boxOutliers = 0, hullOutliers = 0;
        var boxList = new System.Collections.Generic.List<string>();
        foreach (var def in cat.Parts)
        {
            if (!cubes.TryGetValue(def.JoinKey, out var set) || !hulls.TryGetValue(def.JoinKey, out var points)) continue;
            if (PartMeshBounds.ModelPath(def, root) is not { } path) continue;
            Periapsis.Data.Model.ModelExtract? ex;
            try { ex = Periapsis.Data.Model.ModelExtractCache.ExtractFile(path); } catch { continue; }
            if (ex?.RootObject is null) continue;
            var cb = set.Cubes[0];
            var sup = Enumerable.Repeat(double.MinValue, Dirs.Length).ToArray();
            PartMeshBounds.ForEachVertex(ex, null, (x, y, z) =>
            {
                for (var i = 0; i < Dirs.Length; i++)
                {
                    var d = x * def.ModelScale * Dirs[i].X + y * def.ModelScale * Dirs[i].Y + z * def.ModelScale * Dirs[i].Z;
                    if (d > sup[i]) sup[i] = d;
                }
            });
            if (sup[0] == double.MinValue) continue;
            compared++;
            var size = System.Math.Max(cb.Extent.X, System.Math.Max(cb.Extent.Y, cb.Extent.Z));
            double worstBox = 0, worstHull = 0;
            for (var i = 0; i < Dirs.Length; i++)
            {
                var box = double.MinValue;
                for (var sx = -1; sx <= 1; sx += 2) for (var sy = -1; sy <= 1; sy += 2) for (var sz = -1; sz <= 1; sz += 2)
                    box = System.Math.Max(box, (cb.Centre.X + sx * cb.Extent.X / 2) * Dirs[i].X + (cb.Centre.Y + sy * cb.Extent.Y / 2) * Dirs[i].Y + (cb.Centre.Z + sz * cb.Extent.Z / 2) * Dirs[i].Z);
                var hull = points.Max(p => p.X * Dirs[i].X + p.Y * Dirs[i].Y + p.Z * Dirs[i].Z);
                worstBox = System.Math.Max(worstBox, (box - sup[i]) / size);
                worstHull = System.Math.Max(worstHull, (hull - sup[i]) / size);
            }
            if (worstBox > 0.05) { boxOutliers++; if (boxList.Count < 12 || def.Name == "MK1Fuselage") boxList.Add($"{def.Name} box beyond skin by {worstBox:P0}"); }
            if (worstHull > 0.05) { hullOutliers++; _out.WriteLine($"HULL OUTLIER {def.Name}: {worstHull:P0}"); }
        }
        _out.WriteLine($"compared {compared} parts: box corners beyond the mesh by more than 5 %: {boxOutliers}; hull points: {hullOutliers}");
        foreach (var l in boxList) _out.WriteLine("  " + l);
        Assert.True(compared > 300);
        Assert.Equal(0, hullOutliers);
        Assert.True(boxOutliers > 100, "the census must still show the box corners were beyond the skin (else this test measures nothing)");
    }

    [InstallFact]
    public void The_Mk1_fuselage_hull_has_no_point_beyond_its_round_skin()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var cat = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts")).Catalogue;
        var hulls = PartHullPoints.Build(new[] { cat.ByName["MK1Fuselage"] }, root);
        var points = hulls["MK1Fuselage"];
        // The part is 0.625 m in radius about its Y axis (the line between its stack nodes), 1.938 m long.
        var farthest = points.Max(p => System.Math.Sqrt(p.X * p.X + p.Z * p.Z));
        _out.WriteLine($"{points.Length} points, largest distance from the axis {farthest:F3} m (skin 0.625 m; the box corner is 0.884 m)");
        Assert.InRange(farthest, 0.60, 0.64);
    }

    private static DemoFreePlaySession? Runway(string craftName)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null) return null;
        var craft = Path.Combine(root, "Ships", "SPH", craftName + ".craft");
        if (!File.Exists(craft)) return null;
        var r = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craft, RequestRunway = true, SpawnOnPad = true,
        });
        var s = r.Session;
        for (var i = 0; i < 60 * 10; i++) s.Step(1.0 / 60);
        return s;
    }

    [InstallTheory]
    [InlineData("Aeris 4A")]
    [InlineData("Mallard")]
    [InlineData("Osprey")]
    [InlineData("Albatross 3")]
    public void A_stock_plane_with_the_Mk1_fuselage_rests_on_its_wheels_not_on_its_hull(string craftName)
    {
        var s = Runway(craftName);
        Assert.NotNull(s);
        var loaded = s.ContactReadouts.Count(c => c.LoadNewtons > 500);
        _out.WriteLine($"{craftName}: {loaded} of {s.ContactReadouts.Count} wheels carry load, hull points in contact {s.HullPointsInContact}");
        Assert.Equal(0, s.HullPointsInContact);
        Assert.True(loaded >= 2);
    }
}
