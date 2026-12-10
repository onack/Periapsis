// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Scene;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Messages;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 374: the debug window's placements (orbit, land) leave the roster, the crew aboard and the vessel count as they were, and post no loss message.</summary>
public class DebugTeleportLoss374Tests
{
    private readonly ITestOutputHelper _output;
    public DebugTeleportLoss374Tests(ITestOutputHelper output) => _output = output;

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private static (int Vessels, string Roster, int Aboard) Snapshot(DemoFreePlaySession s) =>
        (s.VesselCount, string.Join(";", s.Roster.Members.Select(m => m.Name + "=" + m.Status)), s.PrimaryCrew.Values.Sum(n => n.Count));

    private void AssertClean(DemoFreePlaySession s, (int Vessels, string Roster, int Aboard) before, string what)
    {
        var titles = string.Join(" | ", s.Messages.NewestFirst().Select(m => m.Title));
        _output.WriteLine(what + ": " + titles + " | crashed=" + s.IsCrashed + " src=" + s.LastCrashSource + " overheat=" + s.LastOverheat?.Message + " impact=" + s.LastImpact?.FormattedMessage + " vessels=" + s.VesselCount);
        Assert.Equal(before, Snapshot(s));
        Assert.DoesNotContain(s.Messages.NewestFirst(), m => m.Category == MessageCategory.Crew || m.Title.StartsWith("Lost") || m.Title.StartsWith("Crashed"));
        Assert.False(s.IsCrashed, what);
    }

    [Fact]
    public void Orbit_from_the_ground_loses_nobody()
    {
        var s = EvaSessionTests.CreatePodOnTheGround();
        var before = Snapshot(s);
        Assert.True(s.DebugSetCircularOrbit(2, 250_000, out var m), m);
        Run(s, 3);
        AssertClean(s, before, "orbit from ground");
    }

    [Fact]
    public void Orbit_then_land_then_orbit_loses_nobody()
    {
        var s = EvaSessionTests.CreatePodOnTheGround();
        var before = Snapshot(s);
        Assert.True(s.DebugSetCircularOrbit(2, 250_000, out var m), m);
        Run(s, 2);
        Assert.True(s.DebugLandOnSurface(2, 10, 20, out m), m);
        Run(s, 5);
        AssertClean(s, before, "land from orbit");
        Assert.True(s.DebugSetCircularOrbit(2, 100_000, out m), m);
        Run(s, 3);
        AssertClean(s, before, "orbit again");
    }

    private static DemoFreePlaySession? PadSession(string craftFile)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", craftFile), Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), SpawnOnPad = true,
        });
        return result.Session;
    }

    [Trait("Tier", "Install")]
    [InstallTheory]
    [InlineData("Kerbal X.craft")]
    [InlineData("Kerbal 1.craft")]
    public void A_real_craft_on_the_pad_moved_by_every_placement_loses_nobody(string craft)
    {
        var s = PadSession(craft);
        if (s == null)
            return;
        Run(s, 2);
        var before = Snapshot(s);
        Assert.NotEqual(0, before.Aboard);
        Assert.True(s.DebugSetCircularOrbit(s.DebugBodies().First(b => b.Name is "Earth" or "Kerbin").Id, 100_000, out var m), m);
        Run(s, 20);
        AssertClean(s, before, "pad -> orbit");
        var moon = s.DebugBodies().First(b => b.ParentId != 0 && b.ParentId == s.DebugBodies().First(h => h.Name is "Earth" or "Kerbin").Id);
        Assert.True(s.DebugLandOnSurface(moon.Id, 5, 5, out m), m);
        Run(s, 20);
        AssertClean(s, before, "orbit -> moon surface");
        Assert.True(s.DebugSetCircularOrbit(moon.Id, 50_000, out m), m);
        Run(s, 20);
        AssertClean(s, before, "moon -> orbit");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Allow_unsafe_places_an_orbit_inside_the_atmosphere_and_refusal_mentions_the_checkbox()
    {
        var s = PadSession("Kerbal X.craft");
        if (s == null)
            return;
        var home = s.DebugBodies().First(b => b.Name is "Earth" or "Kerbin").Id;
        Assert.False(s.DebugSetCircularOrbit(home, 20_000, out var refused));
        Assert.Contains("Allow dangerous", refused);
        Assert.True(s.DebugSetCircularOrbit(home, 20_000, out var m, allowUnsafe: true), m);
        Assert.Equal(1, s.Messages.NewestFirst().Count(x => x.Title == "Debug: moved"));
    }

    [Trait("Tier", "Install")]
    [InstallTheory]
    [InlineData(69_000)]
    [InlineData(80_000)]
    public void A_real_craft_put_into_a_low_orbit_loses_nobody(double altitude)
    {
        var s = PadSession("Kerbal X.craft");
        if (s == null)
            return;
        Run(s, 2);
        var before = Snapshot(s);
        var ok = s.DebugSetCircularOrbit(s.DebugBodies().First(b => b.Name is "Earth" or "Kerbin").Id, altitude, out var m);
        // Inside the atmosphere the placement is refused (plan 374: it burned the craft and crew up); above it the move is clean.
        Assert.Equal(altitude > 70_000, ok);
        Run(s, 10);
        AssertClean(s, before, "orbit at " + altitude);
        Assert.Equal(ok ? 1 : 0, s.Messages.NewestFirst().Count(x => x.Title == "Debug: moved"));
    }

    [Trait("Tier", "Install")]
    [InstallTheory]
    [InlineData(110)] // plan 2218: the 30 s row flew the first part of the same flight
    public void A_real_craft_flying_under_thrust_put_into_orbit_loses_nobody(int seconds)
    {
        var s = PadSession("Kerbal X.craft");
        if (s == null)
            return;
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = true });
        Run(s, 0.1);
        s.SetControls(s.CurrentControls with { Throttle = 1.0, StageRequested = false });
        Run(s, seconds);
        _output.WriteLine("flying: landed=" + s.IsLanded + " crashed=" + s.IsCrashed + " vessels=" + s.VesselCount + " t=" + seconds);
        var before = Snapshot(s);
        Assert.NotEqual(0, before.Aboard);
        Assert.True(s.DebugSetCircularOrbit(s.DebugBodies().First(b => b.Name is "Earth" or "Kerbin").Id, 100_000, out var m), m);
        Run(s, 20);
        AssertClean(s, before, "flying -> orbit");
    }
}
