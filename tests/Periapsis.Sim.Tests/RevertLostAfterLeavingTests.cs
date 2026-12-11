// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Config;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using Xunit;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2300 (owner observation of the original, 2026-12-11): once the flight switches to another vessel, goes on EVA or boards a different vessel, the revert options
/// (to launch, to the building) are greyed out for the rest of the flight. The lock is a flag on the flight, saved with it, and a new launch clears it.
/// Plan 1160's craft-to-craft case is the first switch of the same rule.
/// </summary>
public class RevertLostAfterLeavingTests
{
    private const string BodyText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21600
        }
        """;

    private const string PodPart = """

        PART
        {
            name = test.pod
            title = Test Pod
            category = Pods
            mass = 0.8
            CrewCapacity = 1
        }
        """;

    private const string PodCraftText = """
        ship = Test Pod
        version = periapsis-test
        type = VAB
        description = One-seat pod (not stock), for plan 2300.

        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
        }
        """;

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

    /// <summary>A crewed pod on the ground, launched from the building (a record), its one crew member still aboard.</summary>
    private static DemoFreePlaySession PodLaunched()
    {
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText + PodPart);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-2300-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "pod.craft");
        File.WriteAllText(craftPath, PodCraftText);
        var session = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: BodyText, spawnOnPad: false, elevationSampler: null,
            externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities, physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        var position = new Vec3(600_000.0 + 1.5, 0, 0);
        session.SetPrimaryPhysics(new Periapsis.Sim.Physics.PhysicsState(2, position, BodyFixedFrame.SurfaceVelocity(position, 21600.0),
            session.UniversalTime, session.PrimaryInventory?.TotalMassKg ?? 800));
        session.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));
        for (var i = 0; i < 150; i++)
            session.Step(0.02);
        session.RecordLaunch("Pod", craftPath, PodCraftText, "VAB", SpawnSite.Pad, null);
        return session;
    }

    [Fact]
    public void The_launch_is_revertible_until_the_player_leaves_it_and_a_refused_switch_keeps_the_revert()
    {
        var s = Launched();
        Assert.NotNull(s.Revert);
        s.Step(1.0);
        Assert.NotNull(s.Revert); // flying on keeps it
        Assert.False(s.RevertLocked);
        Assert.Null(s.ActiveRevertRefusal());
        Assert.NotNull(s.SwitchControlTo(99));
        Assert.False(s.RevertLocked); // a refused switch changes nothing
        Assert.Null(s.ActiveRevertRefusal());
    }

    [Fact]
    public void Switching_to_another_craft_greys_the_revert_out_and_going_back_does_not_release_it()
    {
        var s = Launched();
        var station = s.World.Vessels.ToList().FindIndex(v => v.Vessel.Name == "Station");
        Assert.True(station > 0);
        Assert.Null(s.SwitchControlTo(station));
        Assert.True(s.RevertLocked);
        Assert.NotNull(s.ActiveRevertRefusal());
        // The record stays, so the pause menu still lists the entries (greyed out) rather than hiding them.
        Assert.NotNull(s.Revert);
        var launched = s.World.Vessels.ToList().FindIndex(v => v.Vessel.Name != "Station");
        Assert.Null(s.SwitchControlTo(launched));
        Assert.True(s.RevertLocked);
        Assert.NotNull(s.ActiveRevertRefusal());
    }

    [Fact]
    public void Going_on_EVA_greys_the_revert_out()
    {
        var s = PodLaunched();
        Assert.False(s.RevertLocked);
        var name = s.PrimaryCrew.Values.Single().Single();
        Assert.Null(s.GoEva(name));
        Assert.Equal(VesselKind.Eva, s.PrimaryKind);
        Assert.True(s.RevertLocked);
        Assert.NotNull(s.ActiveRevertRefusal());
        Assert.NotNull(s.Revert);
    }

    [Fact]
    public void A_new_launch_is_a_new_flight_and_its_revert_is_open()
    {
        var s = PodLaunched();
        var name = s.PrimaryCrew.Values.Single().Single();
        Assert.Null(s.GoEva(name));
        Assert.True(s.RevertLocked);
        s.RecordLaunch("Pod", "pod.craft", PodCraftText, "VAB", SpawnSite.Pad, null);
        Assert.False(s.RevertLocked);
        Assert.Null(s.ActiveRevertRefusal());
    }

    [Fact]
    public void The_lock_is_saved_with_the_flight_so_a_quickload_after_the_switch_keeps_it_greyed()
    {
        var s = Launched();
        var station = s.World.Vessels.ToList().FindIndex(v => v.Vessel.Name == "Station");
        Assert.Null(s.SwitchControlTo(station));
        var loaded = SimWorld.FromFlightSave(s.World.ToFlightSaveText(), s.World.Bodies);
        Assert.True(loaded.RevertLocked);
        Assert.NotNull(loaded.Revert);
    }

    [Fact]
    public void A_save_taken_before_the_switch_loads_with_the_revert_open()
    {
        var s = Launched();
        var text = s.World.ToFlightSaveText();
        var before = SimWorld.FromFlightSave(text, s.World.Bodies);
        Assert.False(before.RevertLocked);
        Assert.NotNull(before.Revert);
        Assert.DoesNotContain("revertLocked", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Forgetting_the_revert_leaves_nothing_in_the_saved_world()
    {
        var s = Launched();
        s.ForgetRevert(); // what a load of a flight that was not locked does
        Assert.Null(s.Revert);
        Assert.DoesNotContain("REVERT", s.World.ToFlightSaveText(), StringComparison.OrdinalIgnoreCase);
        Assert.False(RevertRule.CanRevert(s.Revert));
    }

    /// <summary>
    /// Plan 2301 (owner, 2026-12-11): a dock counts as a switch of vessels, so docking the controlled vessel greys the revert out like going on EVA does.
    /// The docking is the same call the player's dock makes (<see cref="DemoFreePlaySession.TryDockWithTarget"/>) on a target 5 m away.
    /// </summary>
    [Fact]
    public void Docking_the_controlled_vessel_locks_the_revert_and_a_refused_dock_does_not()
    {
        var far = TestCraftHelper.CreateSession(bodyId: 2);
        Assert.True(far.SpawnDockingTarget(offsetMetres: 30));
        Assert.False(far.TryDockWithTarget());
        Assert.False(far.RevertLocked); // a refused dock changes nothing
        Assert.Null(far.ActiveRevertRefusal());

        var s = TestCraftHelper.CreateSession(bodyId: 2);
        Assert.True(s.SpawnDockingTarget(offsetMetres: 5));
        Assert.True(s.TryDockWithTarget(), s.LastDockFailureReason);
        Assert.Single(s.World.Vessels); // the two became one vessel, and it is the one the player controls
        Assert.True(s.RevertLocked);
        Assert.NotNull(s.ActiveRevertRefusal());
    }
}
