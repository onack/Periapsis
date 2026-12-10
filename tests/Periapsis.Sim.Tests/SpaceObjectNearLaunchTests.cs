// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Presentation;
using Periapsis.Sim.SpaceObjects;
using Periapsis.Sim.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 806: no space object (asteroid or comet) is ever near the launch site or on the home body's side of the star's frame; every spawned orbit is finite.</summary>
[Trait("Tier", "Install")]
public class SpaceObjectNearLaunchTests
{
    private readonly ITestOutputHelper _out;

    public SpaceObjectNearLaunchTests(ITestOutputHelper output) => _out = output;

    [Fact]
    public void Every_generated_asteroid_and_comet_has_a_safe_star_orbit()
    {
        const double homeSma = 1.3599840256e10;
        for (var i = 0; i < 5000; i++)
        {
            Assert.True(SpaceObjectScenario.IsSafeToSpawn(Periapsis.Sim.SpaceObjects.AsteroidGenerator.Generate(77, i, 0.0, 0, homeSma), 0, homeSma), "asteroid " + i);
            Assert.True(SpaceObjectScenario.IsSafeToSpawn(Periapsis.Sim.SpaceObjects.CometGenerator.Generate(77, i, 0.0, 0, homeSma), 0, homeSma), "comet " + i + " " + Periapsis.Sim.SpaceObjects.CometGenerator.Generate(77, i, 0.0, 0, homeSma).Orbit);
        }
        Assert.False(SpaceObjectScenario.IsSafeToSpawn(Periapsis.Sim.SpaceObjects.AsteroidGenerator.Generate(77, 1, 0.0, 0, homeSma), 5, homeSma)); // an orbit about the wrong body
    }

    [InstallFact]
    public void Owner_sequence_runway_flight_revert_to_editor_runway_again_leaves_nothing_but_the_craft_at_the_site()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return;
        var craft = Path.Combine(root, "Ships", "SPH", "Aeris 4A.craft");
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = craft, RequestRunway = true,
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true, SpawnSpaceObjects = true,
        }).Session;
        s.SetResourceSeed(20261031);
        s.Step(0.02);
        var record = s.RecordLaunch("Aeris", craft, File.ReadAllText(craft), "SPH", SpawnSite.Runway, null);
        for (var i = 0; i < 300; i++)
            s.Step(0.1);
        s.World.SetUniversalTime(s.World.UniversalTime + 20_000.0); // the hub, time passing, spawn passes
        s.Step(0.02);
        s.DiscardFlightForEditor(record);
        var result = s.TrySpawnCraftAtSite(craft, null, null, SpawnSite.Runway);
        _out.WriteLine("spawned " + result.Spawned + " obstructed " + (result.Obstructed?.Count ?? 0));
        for (var i = 0; i < 100; i++)
            s.Step(0.05);
        for (var i = 0; i < s.World.Vessels.Count; i++)
        {
            var v = s.World.Vessels[i];
            s.TryVesselInertialPosition(i, out var p);
            s.TryVesselInertialPosition(DemoFreePlaySession.PrimaryVesselIndex, out var me);
            _out.WriteLine($"{i}: {v.Vessel.Name} kind {v.Kind} body {v.Vessel.DominantBodyId} landedFixed {v.LandedBodyFixed is not null} parts {string.Join(",", v.PartNames ?? Array.Empty<string>())} dist {(p - me).Magnitude:F0} m");
            if (v.Kind == VesselKind.SpaceObject)
            {
                Assert.NotEqual(s.PadBodyId, v.Vessel.DominantBodyId); // a rock never takes the flown craft's state about the home body
                Assert.StartsWith("Ast. ", v.Vessel.Name);
            }
        }
    }

    [InstallFact]
    public void A_revert_to_launch_puts_every_space_object_back_on_its_orbit_far_from_the_launch_site()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return;
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", "Kerbal X.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true, SpawnSpaceObjects = true,
        }).Session;
        s.SetResourceSeed(20261031);
        s.Step(0.02);
        s.RecordLaunch("Craft", "x.craft", "", "VAB", SpawnSite.Runway, null);
        var launchUt = s.World.UniversalTime;
        for (var i = 0; i < 600; i++)
            s.Step(0.05);
        var rocks = s.World.Vessels.Count(v => v.Kind == VesselKind.SpaceObject);
        s.RestoreLaunchClock(s.World.Revert!);
        Assert.Equal(rocks > 0, s.World.Vessels.Any(v => v.Kind == VesselKind.SpaceObject));
        var home = s.World.Bodies.First(b => b.Id == s.PadBodyId);
        for (var i = 0; i < s.World.Vessels.Count; i++)
        {
            Assert.True(s.TryVesselInertialPosition(i, out var p));
            var centre = s.World.BodyPositions[home.Id];
            var d = (p - centre).Magnitude;
            _out.WriteLine($"{s.World.Vessels[i].Vessel.Name}: {s.World.Vessels[i].Kind} {d / 1000.0:F0} km from the home body at UT {s.World.UniversalTime:F0} (launch {launchUt:F0})");
            Assert.True(d > 100_000_000.0);
        }
    }

    [InstallTheory]
    [InlineData(20261031)]
    public void Spawned_objects_stay_far_from_the_pad_over_a_long_game(int seed)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return;
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", "Kerbal X.craft"),
            Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true, SpawnSpaceObjects = true,
        }).Session;
        s.SetResourceSeed(seed);
        s.Step(0.02);
        var ut = s.World.UniversalTime;
        var nearest = double.MaxValue;
        string nearestName = "";
        var comets = 0;
        var seen = new HashSet<string>();
        for (var step = 0; step < 3000; step++)
        {
            ut += 3_000.0;
            s.World.SetUniversalTime(ut);
            s.Step(0.02);
            for (var i = 0; i < s.World.Vessels.Count; i++)
            {
                if (s.SpaceObjectAt(i) is not { } rock)
                    continue;
                if (seen.Add(rock.Pid) && rock.IsComet)
                    comets++;
                var o = rock.Orbit;
                Assert.True(double.IsFinite(o.SemiMajorAxis) && double.IsFinite(o.Eccentricity) && double.IsFinite(o.MeanAnomaly), rock.Name + " has a non-finite orbit");
                Assert.True(s.TryVesselInertialPosition(i, out var p) && double.IsFinite(p.X) && double.IsFinite(p.Y) && double.IsFinite(p.Z), rock.Name + " has no finite position");
                Assert.True(s.TryVesselInertialPosition(DemoFreePlaySession.PrimaryVesselIndex, out var me));
                var d = (p - me).Magnitude;
                if (d < nearest)
                {
                    nearest = d;
                    nearestName = rock.Name + (rock.IsComet ? " (comet)" : "");
                }
                Assert.Equal(s.World.Bodies.First(b => b.Id == s.PadBodyId).ParentId, s.World.Vessels[i].Vessel.DominantBodyId);
            }
        }
        _out.WriteLine($"seed {seed}: {seen.Count} objects ({comets} comets); nearest approach to the launch site {nearest / 1000.0:F0} km ({nearestName})");
        Assert.True(nearest > 100_000.0, $"{nearestName} came within {nearest / 1000.0:F0} km of the launch site");
    }
}
