// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2294: a revert to the launch (and a launch that reaches the session) of a craft with a part the install does not hold is refused before anything changes: the flight
/// stays as it is and the message names the part. The craft as launched is installed; the same craft with one more part is not.
/// </summary>
public class RevertMissingPartsTests
{
    private const string MissingBlock = "\nPART\n{\n\tpart = zzGone_9\n\tpos = 0,5,0\n\trot = 0,0,0,1\n}\n";

    private static (DemoFreePlaySession S, PartCatalogue Catalogue, System.Collections.Generic.IReadOnlyDictionary<string, double> Densities, string Installed, string Gone) Setup(bool onPad = true)
    {
        var s = TestCraftHelper.CreateSession(spawnOnPad: onPad, bodyId: 2);
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText);
        var densities = CraftResourceBuilder.DensityMap(Periapsis.Sim.Config.ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-2294-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var installed = Path.Combine(dir, "installed.craft");
        var gone = Path.Combine(dir, "gone.craft");
        File.WriteAllText(installed, TestCraftHelper.TestCraftText);
        File.WriteAllText(gone, TestCraftHelper.TestCraftText + MissingBlock);
        return (s, catalogue, densities, installed, gone);
    }

    /// <summary>A revert to the pad (the session's own launch load) with a missing part is refused: nothing is removed, nothing is added, and the message is posted once.</summary>
    [Fact]
    public void A_revert_to_the_pad_of_a_craft_with_a_part_that_is_not_installed_is_refused_and_the_flight_stays()
    {
        var (s, catalogue, densities, installed, gone) = Setup();
        Assert.True(s.TrySpawnCraftOnPad(installed, catalogue, densities)); // the flight, as launched
        var pidsBefore = s.World.Vessels.Select(v => v.Pid).ToList();
        var partsBefore = s.World.Vessels[0].PartNames!.ToList();
        var messagesBefore = s.Messages.Count;

        Assert.False(s.TrySpawnCraftOnPad(gone, catalogue, densities));

        Assert.Equal(pidsBefore, s.World.Vessels.Select(v => v.Pid).ToList());
        Assert.Equal(partsBefore, s.World.Vessels[0].PartNames);
        Assert.Equal(messagesBefore + 1, s.Messages.Count);
        var message = s.Messages.NewestFirst()[0];
        Assert.Contains("zzGone", message.Body);
        Assert.Equal(MessageSeverity.Warning, message.Severity);
    }

    /// <summary>The hub's launch reaches the same refusal: a launch at the site (the pad) changes nothing and says why.</summary>
    [Fact]
    public void A_launch_at_a_site_of_a_craft_with_a_part_that_is_not_installed_is_refused_and_the_flight_stays()
    {
        // Nothing stands on the pad (an orbital session), so the site is clear and the launch reaches the craft check.
        var (s, catalogue, densities, _, gone) = Setup(onPad: false);
        var pidsBefore = s.World.Vessels.Select(v => v.Pid).ToList();
        var messagesBefore = s.Messages.Count;

        var result = s.TrySpawnCraftAtSite(gone, catalogue, densities, SpawnSite.Pad);

        Assert.False(result.Spawned);
        Assert.Equal(pidsBefore, s.World.Vessels.Select(v => v.Pid).ToList());
        Assert.Equal(messagesBefore + 1, s.Messages.Count);
        Assert.Contains("zzGone", s.Messages.NewestFirst()[0].Body);
    }

    /// <summary>The refusal is for a missing part only: the same craft with every part installed is launched and posts nothing.</summary>
    [Fact]
    public void A_craft_with_every_part_installed_is_launched_and_no_refusal_is_posted()
    {
        var (s, catalogue, densities, installed, _) = Setup();
        var messagesBefore = s.Messages.Count;

        Assert.True(s.TrySpawnCraftOnPad(installed, catalogue, densities));

        Assert.Equal(messagesBefore, s.Messages.Count);
    }
}
