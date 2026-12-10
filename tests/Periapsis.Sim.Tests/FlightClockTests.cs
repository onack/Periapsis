// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Scene;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>
/// The world clock must follow the primary vessel's physics clock. The probe-fallback vessel (no craft path, so no
/// resource inventory) took an early branch of the powered step that never advanced the world, so its world UT stood
/// still while its physics UT ran (known-bugs 2026-10-15, plan 259). Install-backed: returns early without the install.
/// Expected values come from stepping 1/60 s a fixed number of times, not from the session's own bookkeeping.
/// </summary>
[Trait("Tier", "Install")]
public class FlightClockTests
{
    private const double Dt = 1.0 / 60.0;
    private const int KerbinBodyId = 5;

    private static readonly Lazy<BodyElevationCatalog?> SharedElevation =
        new(() => BodyElevationCatalog.Load(Periapsis.Data.Tests.KspCorpus.InstallRoot!));

    private static FlightSessionBootstrapResult? Build(Action<FlightSessionRequest> configure)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null) return null;
        var request = new FlightSessionRequest { InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = SharedElevation.Value };
        configure(request);
        return FlightSessionBootstrap.Create(request);
    }

    private static string? KerbalXPath()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null) return null;
        var craft = Path.Combine(root, "Ships", "VAB", "Kerbal X.craft");
        return File.Exists(craft) ? craft : null;
    }

    private static void AssertWorldTracksPhysics(DemoFreePlaySession session, int steps)
    {
        var utStart = session.UniversalTime;
        for (var i = 0; i < steps; i++)
            session.Step(Dt);

        var elapsed = session.UniversalTime - utStart;
        // Independent of the physics clock: 120 steps of 1/60 s is 2 s of world time.
        Assert.InRange(elapsed, steps * Dt - Dt, steps * Dt + Dt);

        // An orbital probe stays on rails (no physics state); the elapsed check above is then the whole test.
        if (session.PrimaryPhysics is { } phys)
            Assert.InRange(session.UniversalTime - phys.UniversalTime, -Dt, Dt);
    }

    [InstallFact]
    public void Probe_fallback_on_the_pad_world_clock_tracks_physics_clock()
    {
        var result = Build(r => { r.BodyId = KerbinBodyId; r.SpawnOnPad = true; });
        Assert.NotNull(result);
        AssertWorldTracksPhysics(result.Session, 120);
    }

    [InstallFact]
    public void Probe_fallback_in_orbit_world_clock_tracks_physics_clock()
    {
        var result = Build(r => { r.BodyId = KerbinBodyId; r.SpawnOnPad = false; r.AltitudeMetres = 100_000; });
        Assert.NotNull(result);
        result.Session.SetControls(result.Session.CurrentControls with { Throttle = 1.0 });
        AssertWorldTracksPhysics(result.Session, 120);
    }

    [InstallFact]
    public void Probe_fallback_flying_world_clock_tracks_physics_clock()
    {
        var result = Build(r => { r.BodyId = KerbinBodyId; r.SpawnOnPad = true; });
        Assert.NotNull(result);
        result.Session.SetControls(result.Session.CurrentControls with { Throttle = 1.0 });
        AssertWorldTracksPhysics(result.Session, 240);
    }

    [InstallFact]
    public void Stock_craft_on_the_pad_world_clock_tracks_physics_clock()
    {
        var craft = KerbalXPath();
        Assert.NotNull(craft);
        var result = Build(r => { r.CraftPath = craft; r.BodyId = KerbinBodyId; r.SpawnOnPad = true; });
        Assert.NotNull(result);
        AssertWorldTracksPhysics(result.Session, 120);
    }
}
