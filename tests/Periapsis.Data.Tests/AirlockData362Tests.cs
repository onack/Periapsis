// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Parts;

namespace Periapsis.Data.Tests;

/// <summary>Plan 362: the hatch of a crewed part, read from the install's models (docs/02 section 5.1: the Airlock tag). Each test returns early without an install.</summary>
[Trait("Tier", "Install")]
public sealed class AirlockData362Tests
{
    private static ModelExtract? Open(string relative)
    {
        var root = KspCorpus.InstallRoot;
        if (root == null)
            return null;
        return InstallCache.MuExtract(Path.Combine(root, "GameData", "Squad", "Parts", "Command", relative));
    }

    [InstallTheory]
    [InlineData("mk1pod_v2/Mk1Pod_v2.mu")]
    [InlineData("mk2CockpitStandard/model.mu")]
    public void The_pod_and_the_cockpits_have_a_hatch_whose_way_out_points_away_from_the_part_middle(string model)
    {
        var extract = Open(model);
        if (extract == null)
            return;
        var airlock = AirlockData.FromModel(extract, 1.0, "part");
        Assert.NotNull(airlock);
        var way = airlock!.Outward;
        Assert.Equal(1.0, System.Math.Sqrt(way.X * way.X + way.Y * way.Y + way.Z * way.Z), 1e-6);
        // The hatch sits on the hull side and its way out leads away from the middle: the dot with its own offset is positive on all three.
        var p = airlock.Position;
        Assert.True(way.X * p.X + way.Y * p.Y + way.Z * p.Z > 0, $"{model}: hatch at ({p.X:0.###}, {p.Y:0.###}, {p.Z:0.###}) way out ({way.X:0.###}, {way.Y:0.###}, {way.Z:0.###})");
    }

    [InstallFact]
    public void A_cockpit_hatch_is_on_the_side_and_the_object_named_airlock_wins_over_the_others()
    {
        var extract = Open("mk1Cockpits/CockpitInline.mu");
        if (extract == null)
            return;
        var airlock = AirlockData.FromModel(extract, 1.0, "part");
        Assert.NotNull(airlock);
        // The model has three tagged objects; the one named Airlock (the side hatch, 0.54 m off the axis) is the chosen one, not the roof ones.
        Assert.Equal("Airlock", airlock!.ObjectName);
        Assert.True(System.Math.Abs(airlock.Position.X) > 0.3, $"x {airlock.Position.X}");
    }

    [InstallFact]
    public void Most_command_models_have_a_hatch()
    {
        var root = KspCorpus.InstallRootRequired;
        var tagged = 0;
        var scanned = 0;
        foreach (var path in Directory.EnumerateFiles(Path.Combine(root, "GameData", "Squad", "Parts", "Command"), "*.mu", SearchOption.AllDirectories))
        {
            var extract = InstallCache.MuExtract(path);
            scanned++;
            if (AirlockData.FromModel(extract, 1.0, "part") is not null)
                tagged++;
        }
        // docs/02 section 5.1 counts 33 tagged objects in 12 models over the whole install; the command folder holds most of them.
        Assert.True(tagged >= 8, $"{tagged} of {scanned} command models have a hatch");
    }
}
