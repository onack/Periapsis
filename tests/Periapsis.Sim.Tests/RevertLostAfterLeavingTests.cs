// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.Vessel;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1160: the revert options are lost once the player leaves the launched craft for another one, as in the original; a revert still works until then.</summary>
public class RevertLostAfterLeavingTests
{
    private static DemoFreePlaySession Launched()
    {
        var s = TestCraftHelper.CreateSession(spawnOnPad: true, bodyId: 2);
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText);
        var densities = CraftResourceBuilder.DensityMap(Periapsis.Sim.Config.ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-1160-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "launch.craft");
        File.WriteAllText(path, TestCraftHelper.TestCraftText);
        s.World.AddVessel(new RailsVessel(2, new OrbitalElements(3_000_000, 0, 0, 0, 0, 0, 0, 2), s.UniversalTime, "Station"), partNames: new[] { "demo.probeCore" });
        Assert.True(s.TrySpawnCraftOnPad(path, catalogue, densities));
        s.RecordLaunch("Craft", path, TestCraftHelper.TestCraftText, "VAB", SpawnSite.Pad, null);
        return s;
    }

    [Fact]
    public void The_launch_is_revertible_until_the_player_leaves_it_and_a_refused_switch_keeps_the_revert()
    {
        var s = Launched();
        Assert.NotNull(s.Revert);
        s.Step(1.0);
        Assert.NotNull(s.Revert); // flying on keeps it
        Assert.NotNull(s.SwitchControlTo(99));
        Assert.NotNull(s.Revert);
    }

    [Fact]
    public void Switching_to_another_craft_loses_the_revert_and_going_back_does_not_restore_it()
    {
        var s = Launched();
        var station = s.World.Vessels.ToList().FindIndex(v => v.Vessel.Name == "Station");
        Assert.True(station > 0);
        Assert.Null(s.SwitchControlTo(station));
        Assert.Null(s.Revert);
        var launched = s.World.Vessels.ToList().FindIndex(v => v.Vessel.Name != "Station");
        Assert.Null(s.SwitchControlTo(launched));
        Assert.Null(s.Revert);
    }

    [Fact]
    public void Forgetting_the_revert_leaves_nothing_in_the_saved_world()
    {
        var s = Launched();
        s.ForgetRevert(); // what leaving for the space centre and loading a save do
        Assert.Null(s.Revert);
        Assert.DoesNotContain("REVERT", s.World.ToFlightSaveText(), StringComparison.OrdinalIgnoreCase);
        Assert.False(RevertRule.CanRevert(s.Revert));
    }
}
