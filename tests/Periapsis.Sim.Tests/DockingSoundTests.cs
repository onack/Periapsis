// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Settings;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1459: the clips of a docking port's latch and undock sounds, and that the session raises the events.</summary>
public sealed class DockingSoundTests
{
    [Fact]
    public void PickCouple_is_within_one_to_eight_and_reaches_every_clip_with_a_seed()
    {
        var random = new System.Random(1459);
        var seen = new System.Collections.Generic.HashSet<string>();
        for (var i = 0; i < 400; i++)
        {
            var clip = DockingSoundRules.PickCouple(random);
            Assert.Matches("^couple[1-8]$", clip);
            seen.Add(clip);
        }
        Assert.Equal(8, seen.Count);

        // Repeatable for a seed.
        var a = new System.Random(7);
        var b = new System.Random(7);
        for (var i = 0; i < 20; i++)
            Assert.Equal(DockingSoundRules.PickCouple(a), DockingSoundRules.PickCouple(b));
    }

    [Fact]
    public void Director_shot_is_a_couple_clip_on_latch_and_the_release_clip_on_undock_and_silent_at_effects_zero()
    {
        var director = new FlightSoundDirector();
        var latch = director.DockingShot(DockingSoundKind.Latch, "dock:p1", new System.Random(3));
        Assert.NotNull(latch);
        Assert.Matches("^couple[1-8]$", latch!.Clip);
        Assert.Equal(SoundCategory.Effects, latch.Category);
        Assert.Equal("dock:p1", latch.PartKey);
        var undock = director.DockingShot(DockingSoundKind.Undock);
        Assert.Equal(DockingSoundRules.UndockClip, undock!.Clip);

        var mix = SoundSettings.CreateDefault();
        mix.Effects = 0.0;
        var silent = new FlightSoundDirector { Mix = mix };
        Assert.Null(silent.DockingShot(DockingSoundKind.Latch));
    }

    [Fact]
    public void Session_raises_a_latch_event_when_ports_dock_and_an_undock_event_when_they_part()
    {
        var s = DockNames094Tests.NewSessionFixture(out var craftPath);
        var catalogue = PartCatalogue.FromText(DockNames094Tests.SessionParts);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        Assert.True(s.TrySpawnOrbitalDockingPair(craftPath, catalogue, densities));
        Assert.Equal(0, s.DockLatchCount);
        Assert.Empty(s.TakeDockingSounds());

        for (var i = 0; i < 3000 && s.World.Vessels.Count > 1; i++)
        {
            s.Step(0.02);
            if (s.World.Vessels.Count > 1 && s.BuildFlightHudSnapshot() is { CanDock: true })
                Assert.True(s.TryDockWithTarget(), s.LastDockFailureReason);
        }
        Assert.Single(s.World.Vessels);
        Assert.Equal(1, s.DockLatchCount);
        var heard = s.TakeDockingSounds();
        Assert.Single(heard);
        Assert.Equal(DockingSoundKind.Latch, heard[0].Kind);
        Assert.NotNull(heard[0].PortPartId);
        Assert.Empty(s.TakeDockingSounds());

        var parts = s.World.Vessels[0].AssemblyParts!;
        var joined = parts.First(p => DockingMagnet.IsDockingPort(p.PartName)
            && p.ParentInstanceId is { } par && parts.Any(q => q.PartInstanceId == par && DockingMagnet.IsDockingPort(q.PartName)));
        Assert.Null(s.ExecuteAction(0, joined.PartInstanceId, DemoFreePlaySession.ActionUndockHere));
        Assert.Equal(1, s.UndockCount);
        var parted = s.TakeDockingSounds();
        Assert.Single(parted);
        Assert.Equal(DockingSoundKind.Undock, parted[0].Kind);
    }
}
