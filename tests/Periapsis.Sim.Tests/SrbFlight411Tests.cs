// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 411: a solid booster of the install (throttleLocked, allowShutdown = False) lights only when staged, ignores the throttle once lit, and cannot be shut down.</summary>
[Trait("Tier", "Install")]
public class SrbFlight411Tests
{
    private readonly ITestOutputHelper _out;
    public SrbFlight411Tests(ITestOutputHelper o) => _out = o;

    private const string Craft = """
        ship = srb only
        version = Periapsis 0.1
        type = VAB
        rot = 0,0,0,1
        PART
        {
        	part = mk1pod_v2_1
        	pos = 0,0,0
        	rot = 0,0,0,1
        	link = solidBooster_v2_2
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        PART
        {
        	part = solidBooster_v2_2
        	pos = 0,-2.0,0
        	rot = 0,0,0,1
        	attN = node_stack_top,mk1pod_v2_1
        	istg = 0
        	dstg = 0
        	sqor = 0
        }
        """;

    [InstallFact]
    public void A_booster_does_not_light_from_the_throttle_burns_at_full_thrust_without_it_and_cannot_be_shut_down()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var dir = Path.Combine(TestTemp.Root, "periapsis-srb411-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "srb.craft");
            File.WriteAllText(path, Craft);
            var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Periapsis.Sim.Tests.SharedElevation.Get(root), CraftPath = path, RequestRunway = false, SpawnOnPad = true }).Session;
            for (var i = 0; i < 50; i++)
                s.Step(0.02);
            var booster = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!.First(p => p.PartName.StartsWith("solidBooster")).PartInstanceId;

            // The throttle alone lights nothing.
            s.SetControls(s.CurrentControls with { Throttle = 1.0 });
            for (var i = 0; i < 100; i++)
                s.Step(0.02);
            Assert.Empty(s.BurningEnginePartIds);
            Assert.True(s.AppliedThrustNewtons < 1.0, $"thrust {s.AppliedThrustNewtons} without staging");

            // Staging lights it (the throttle is up); then the throttle goes to zero and the booster keeps its full thrust.
            s.SetControls(s.CurrentControls with { StageRequested = true });
            for (var i = 0; i < 50; i++)
                s.Step(0.02);
            var full = s.AppliedThrustNewtons;
            Assert.Contains(booster, s.BurningEnginePartIds);
            Assert.True(full > 1000.0, $"thrust {full} after staging");
            s.SetControls(s.CurrentControls with { Throttle = 0.0 });
            for (var i = 0; i < 100; i++)
                s.Step(0.02);
            var locked = s.AppliedThrustNewtons;
            _out.WriteLine($"thrust at throttle 1: {full:F0} N, at throttle 0: {locked:F0} N");
            Assert.InRange(locked / full, 0.9, 1.1);
            Assert.Contains(booster, s.BurningEnginePartIds);

            // No Shutdown once lit, in the part window or by the action; the thrust limiter is fixed in flight.
            var actions = s.GetAvailableActions(DemoFreePlaySession.PrimaryVesselIndex, booster);
            Assert.DoesNotContain(actions, a => a.ActionId == DemoFreePlaySession.ActionShutdownEngine);
            Assert.NotNull(s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, booster, DemoFreePlaySession.ActionShutdownEngine));
            Assert.Contains(booster, s.BurningEnginePartIds);
            var limit = actions.First(a => a.ActionId == DemoFreePlaySession.ActionThrustLimit);
            Assert.False(limit.Enabled);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
