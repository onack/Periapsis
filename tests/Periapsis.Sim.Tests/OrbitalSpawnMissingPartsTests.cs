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
/// Plan 2296: the four orbital spawns (a single craft, a craft added in orbit, a craft across the track, a docking pair) refuse a craft with a part the install does not hold,
/// as the launch and the revert do (plan 2294): nothing changes, and the message names the part. Nothing is stripped. A whole craft still spawns.
/// </summary>
public class OrbitalSpawnMissingPartsTests
{
    private const string MissingBlock = "\nPART\n{\n\tpart = zzGone_9\n\tpos = 0,5,0\n\trot = 0,0,0,1\n}\n";

    private static (DemoFreePlaySession S, PartCatalogue Catalogue, System.Collections.Generic.IReadOnlyDictionary<string, double> Densities, string Whole, string Gone) Setup()
    {
        // An orbital session: the primary is on rails in orbit, so the spawns that add to it have a primary to work from.
        var s = TestCraftHelper.CreateSession(spawnOnPad: false, bodyId: 2);
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText);
        var densities = CraftResourceBuilder.DensityMap(Periapsis.Sim.Config.ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-2296-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var whole = Path.Combine(dir, "whole.craft");
        var gone = Path.Combine(dir, "gone.craft");
        File.WriteAllText(whole, TestCraftHelper.TestCraftText);
        File.WriteAllText(gone, TestCraftHelper.TestCraftText + MissingBlock);
        return (s, catalogue, densities, whole, gone);
    }

    /// <summary>The message the refusal posted: one new warning, naming the missing part.</summary>
    private static void AssertOneRefusalPosted(DemoFreePlaySession s, int messagesBefore)
    {
        Assert.Equal(messagesBefore + 1, s.Messages.Count);
        var message = s.Messages.NewestFirst()[0];
        Assert.Contains("zzGone", message.Body);
        Assert.Equal(MessageSeverity.Warning, message.Severity);
    }

    [Fact]
    public void A_single_orbital_spawn_of_a_craft_with_a_part_that_is_not_installed_is_refused_and_names_it()
    {
        var (s, catalogue, densities, whole, gone) = Setup();
        var pidsBefore = s.World.Vessels.Select(v => v.Pid).ToList();
        var messagesBefore = s.Messages.Count;

        Assert.False(s.TrySpawnSingleCraftOrbital(gone, catalogue, densities));

        Assert.Equal(pidsBefore, s.World.Vessels.Select(v => v.Pid).ToList());
        AssertOneRefusalPosted(s, messagesBefore);
        // The whole craft spawns, and posts nothing.
        var messagesWhole = s.Messages.Count;
        Assert.True(s.TrySpawnSingleCraftOrbital(whole, catalogue, densities));
        Assert.Equal(messagesWhole, s.Messages.Count);
    }

    [Fact]
    public void A_craft_added_in_orbit_with_a_part_that_is_not_installed_is_refused_and_names_it()
    {
        var (s, catalogue, densities, whole, gone) = Setup();
        var countBefore = s.World.Vessels.Count;
        var messagesBefore = s.Messages.Count;

        Assert.Equal(-1, s.TryAddOrbitalVessel(gone, catalogue, densities, 2, 200_000, 20));

        Assert.Equal(countBefore, s.World.Vessels.Count);
        AssertOneRefusalPosted(s, messagesBefore);
        messagesBefore = s.Messages.Count;
        Assert.True(s.TryAddOrbitalVessel(whole, catalogue, densities, 2, 200_000, 20) >= 0);
        Assert.Equal(messagesBefore, s.Messages.Count);
    }

    [Fact]
    public void A_craft_added_across_the_track_with_a_part_that_is_not_installed_is_refused_and_names_it()
    {
        var (s, catalogue, densities, whole, gone) = Setup();
        var countBefore = s.World.Vessels.Count;
        var messagesBefore = s.Messages.Count;

        Assert.Equal(-1, s.TryAddOrbitalVesselAcrossTrack(gone, catalogue, densities, 2, 150.0));

        Assert.Equal(countBefore, s.World.Vessels.Count);
        AssertOneRefusalPosted(s, messagesBefore);
        messagesBefore = s.Messages.Count;
        Assert.True(s.TryAddOrbitalVesselAcrossTrack(whole, catalogue, densities, 2, 150.0) >= 0);
        Assert.Equal(messagesBefore, s.Messages.Count);
    }

    [Fact]
    public void A_docking_pair_with_a_part_that_is_not_installed_is_refused_and_names_it()
    {
        var (s, catalogue, densities, whole, gone) = Setup();
        var pidsBefore = s.World.Vessels.Select(v => v.Pid).ToList();
        var messagesBefore = s.Messages.Count;

        Assert.False(s.TrySpawnOrbitalDockingPair(gone, catalogue, densities));

        Assert.Equal(pidsBefore, s.World.Vessels.Select(v => v.Pid).ToList());
        AssertOneRefusalPosted(s, messagesBefore);
        messagesBefore = s.Messages.Count;
        Assert.True(s.TrySpawnOrbitalDockingPair(whole, catalogue, densities));
        Assert.Equal(messagesBefore, s.Messages.Count);
    }
}
