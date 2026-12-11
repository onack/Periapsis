// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1441: the session's side of <c>SpawnVessel</c>: a craft file of the install becomes a vessel on the orbit or the ground the contract names, and goes again.</summary>
public class ConfigContractSessionVesselTests : IDisposable
{
    private const string PartsText = """
        PART
        {
            name = test.pod
            mass = 0.8
            cost = 1000
            title = Test Pod
            category = Pods
        }
        """;

    private const string CraftText = """
        ship = Marker
        version = periapsis-demo
        type = VAB

        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
        }
        """;

    /// <summary>Plan 2294: a craft that names a part the catalogue does not hold (a pack that was uninstalled); a contract's craft with it is not spawned.</summary>
    private const string GoneCraftText = """
        ship = Gone
        version = periapsis-demo
        type = VAB

        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
        }

        PART
        {
            part = zzGone_2
            pos = 0,1,0
            rot = 0,0,0,1
        }
        """;

    private readonly string _root = Path.Combine(TestTemp.Root, "periapsis-1441-" + Guid.NewGuid().ToString("N"));

    public ConfigContractSessionVesselTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Pack"));
        File.WriteAllText(Path.Combine(_root, "Pack", "Marker.craft"), CraftText);
        File.WriteAllText(Path.Combine(_root, "Pack", "Gone.craft"), GoneCraftText);
        File.WriteAllText(Path.Combine(_root, "Pack", "Empty.craft"), "ship = Empty\nversion = periapsis-demo\n");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
            // the temp folder is left for the system to clean
        }
    }

    private DemoFreePlaySession Session()
    {
        var s = TestCraftHelper.CreateSession(bodyId: 20, bodiesConfigText: ContractsSession421Tests.BodiesText);
        s.TechParts = PartCatalogue.FromText(PartsText);
        s.ContractCraftRoot = _root;
        s.ReferenceBodyOrder = new[] { "Star", "Home", "Moon" };
        return s;
    }

    private static ContractVesselSpec Spec(string url = "Pack/Marker.craft", string? body = null, ContractVesselOrbit? orbit = null, double? lat = null, double? lon = null, string type = "Unknown") =>
        new("Marker", url, type, false, body, orbit, lat, lon, null, 0.0);

    [Fact]
    public void A_craft_is_put_on_the_orbit_the_contract_gives_and_taken_away_again()
    {
        var s = Session();
        var before = s.World.Vessels.Count;
        // REF = the body's index in the reference order (the test's: 0 the star, 1 the home body)
        var key = s.SpawnContractVessel(Spec(orbit: new ContractVesselOrbit(900_000, 0.1, 12, 90, 100, 1.5, 0, 1)));
        Assert.NotNull(key);
        Assert.Equal(before + 1, s.World.Vessels.Count);
        var vessel = s.World.Vessels.Single(v => v.Pid == key);
        Assert.Equal("Marker", vessel.Vessel.Name);
        Assert.Equal("Unknown", vessel.TypeName);
        Assert.Single(vessel.PartNames!); // the craft's one part, installed
        var seen = s.BuildContractObservations().Single(o => o.Key == key);
        Assert.Equal(ContractSituation.Orbiting, seen.Situation);
        Assert.Equal("Home", seen.Body);
        Assert.InRange(seen.InclinationDegrees ?? -1, 11.9, 12.1);
        s.RemoveContractVessel(key!);
        Assert.Equal(before, s.World.Vessels.Count);
    }

    [Fact]
    public void A_targetBody_overrides_the_reference_and_a_craft_can_stand_on_the_ground()
    {
        var s = Session();
        var orbit = s.SpawnContractVessel(Spec(body: "Moon", orbit: new ContractVesselOrbit(400_000, 0.0, 0, 0, 0, 0, 0, 1)));
        Assert.Equal("Moon", s.BuildContractObservations().Single(o => o.Key == orbit).Body);
        var ground = s.SpawnContractVessel(Spec(body: "Moon", lat: 10, lon: 20, type: "Base"));
        Assert.NotNull(ground);
        var seen = s.BuildContractObservations().Single(o => o.Key == ground);
        Assert.Equal(ContractSituation.Landed, seen.Situation);
        Assert.Equal("Base", seen.VesselType);
    }

    [Fact]
    public void The_stock_reference_order_names_the_bodies_by_the_indices_the_saves_use()
    {
        // docs/09 section 1.2: 0 star, 1 home, 2 and 3 its moons, 6 rust world, 8 gas giant, 13 the veiled world's moon, 16 far world
        // (compared by the catalogue's body ids: star 1, home 5, its moons 6 and 7, rust world 8, gas giant 11, veiled world's moon 4, far world 17)
        var order = TestCraftHelper.CreateSession().ReferenceBodyOrder;
        var ids = Periapsis.Data.Scene.StockBodyConfigGenerator.BodyIdByName;
        Assert.Equal(17, order.Count);
        Assert.Equal(17, order.Distinct().Count());
        Assert.All(order, name => Assert.True(ids.ContainsKey(name)));
        Assert.Equal(new[] { 1, 5, 6, 7 }, order.Take(4).Select(n => ids[n]));
        Assert.Equal(new[] { 8, 11, 4, 17 }, new[] { 6, 8, 13, 16 }.Select(i => ids[order[i]]));
    }

    [Fact]
    public void A_craft_that_cannot_be_read_or_placed_gives_nothing()
    {
        var s = Session();
        var before = s.World.Vessels.Count;
        var orbit = new ContractVesselOrbit(900_000, 0.1, 0, 0, 0, 0, 0, 1);
        Assert.Null(s.SpawnContractVessel(Spec(url: "Pack/Missing.craft", orbit: orbit)));
        Assert.Null(s.SpawnContractVessel(Spec(url: "Pack/Empty.craft", orbit: orbit)));
        Assert.Null(s.SpawnContractVessel(Spec(url: "../Outside.craft", orbit: orbit)));
        Assert.Null(s.SpawnContractVessel(Spec(body: "Nowhere", orbit: orbit)));
        Assert.Null(s.SpawnContractVessel(Spec(orbit: orbit with { ReferenceIndex = 99 })));
        Assert.Null(s.SpawnContractVessel(Spec(orbit: orbit with { Eccentricity = 1.5 })));
        Assert.Null(s.SpawnContractVessel(Spec())); // neither an orbit nor a place
        Assert.Equal(before, s.World.Vessels.Count);
    }

    /// <summary>Plan 2294: a contract's craft with a part the install does not hold is not spawned (nothing is stripped) and the reason is posted to the log once.</summary>
    [Fact]
    public void A_contract_craft_with_a_part_that_is_not_installed_is_not_spawned_and_the_reason_is_logged_once()
    {
        var s = Session();
        var before = s.World.Vessels.Count;
        var logged = s.Messages.Count;
        var orbit = new ContractVesselOrbit(900_000, 0.1, 0, 0, 0, 0, 0, 1);

        Assert.Null(s.SpawnContractVessel(Spec(url: "Pack/Gone.craft", orbit: orbit)));

        Assert.Equal(before, s.World.Vessels.Count);
        Assert.Equal(logged + 1, s.Messages.Count);
        var reason = s.Messages.NewestFirst()[0];
        Assert.Contains("zzGone", reason.Body);
        Assert.Equal(Periapsis.Sim.Messages.MessageSeverity.Warning, reason.Severity);
        // The craft with every part installed still spawns from the same session.
        Assert.NotNull(s.SpawnContractVessel(Spec(orbit: orbit)));
    }
}
