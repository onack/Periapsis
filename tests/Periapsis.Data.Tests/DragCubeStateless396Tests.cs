// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 396: the install's own cubes settle three of the label families that no state selects. Over <c>PartDatabase.cfg</c>:
/// every <c>ACTIVE_A</c>/<c>ACTIVE_B</c>/<c>DEPLOY_*</c> cube of a part has the same total face area (so which one flies cannot
/// change drag); every variant part's <c>Clean</c> cube is its variant <c>0</c> cube; the <c>0</c>/<c>50</c>/<c>100</c> parts are
/// the robotics. Returns early without an install.
/// </summary>
[Trait("Tier", "Install")]
public class DragCubeStateless396Tests
{
    private readonly ITestOutputHelper _out;
    public DragCubeStateless396Tests(ITestOutputHelper o) => _out = o;

    private static double Area(DragCube c) => c.Faces.Sum(f => f.Area);

    private static DragCubeSet? Load()
    {
        var root = KspCorpus.InstallRoot;
        var path = root == null ? null : Path.Combine(root, "PartDatabase.cfg");
        return path != null && File.Exists(path) ? DragCubeSet.ParseFile(path) : null;
    }

    [InstallFact]
    public void Active_and_deploy_cubes_share_a_face_area_clean_is_variant_zero_and_the_seven_servos_are_the_0_50_100_parts()
    {
        if (Load() is not { } set) return;

        var activeParts = 0;
        foreach (var part in set.Parts)
        {
            var labels = part.Cubes.Where(c => c.Label.StartsWith("ACTIVE_") || c.Label.StartsWith("DEPLOY_")).ToList();
            if (labels.Count < 2) continue;
            activeParts++;
            var a0 = Area(labels[0]);
            foreach (var c in labels)
                Assert.True(Math.Abs(Area(c) - a0) <= 0.01 * a0, $"{part.Url} {c.Label} {Area(c)} vs {a0}");
        }
        _out.WriteLine($"parts with ACTIVE/DEPLOY cubes: {activeParts}");
        Assert.True(activeParts >= 9);

        var cleanParts = 0;
        foreach (var part in set.Parts)
        {
            var map = part.Cubes.ToDictionary(c => c.Label, StringComparer.Ordinal);
            if (!map.TryGetValue("Clean", out var clean) || !map.TryGetValue("0", out var zero) || !map.ContainsKey("Fairing"))
                continue;
            cleanParts++;
            Assert.True(Math.Abs(Area(clean) - Area(zero)) <= 1e-3 * Area(clean), part.Url);
        }
        _out.WriteLine($"variant + fairing parts: {cleanParts}");
        Assert.Equal(11, cleanParts);

        var urls = set.Parts.Where(p => p.Cubes.Any(c => c.Label == "50")).Select(p => p.Url).ToList();
        _out.WriteLine(string.Join("\n", urls));
        Assert.Equal(7, urls.Count);
        Assert.All(urls, u => Assert.Contains("Robotics", u));
    }
}
