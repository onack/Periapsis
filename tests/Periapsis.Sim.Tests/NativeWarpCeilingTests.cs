// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2081: a loaded native mod's warp ceiling (its stand-in <c>TimeWarp.SetRate</c>, e.g. the Kerbal Alarm Clock stepping the warp down as an alarm nears)
/// reaches the session's rate clamp, so the rate the head grants is the one the mod asked for, and a mod that stops asking lets the warp go back.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public sealed class NativeWarpCeilingTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null;

    private static DemoFreePlaySession Session() =>
        TestCraftHelper.CreateSession(bodyId: 2, altitudeAboveSurface: 200_000, bodiesConfigText: TestCraftHelper.TestBodiesText, spawnOnPad: false);

    [Fact]
    public void A_mods_warp_ceiling_cuts_the_rate_the_session_grants_and_lapses_when_the_mod_stops_asking()
    {
        var session = Session();
        var free = session.ClampWarpRate(100_000.0);
        Assert.True(free > 1_000.0, "the fixture must allow rails warp above 1000x for the test to mean anything");

        var provider = new CeilingProvider { Ceiling = 1_000.0 };
        ExternalModules.Provider = provider;
        Assert.True(session.ClampWarpRate(100_000.0) <= 1_000.0 + 1e-9, "the mod's ceiling holds the granted rate");

        provider.Ceiling = 1.0;
        Assert.Equal(1.0, session.ClampWarpRate(100_000.0), 1e-9); // a stop: 1x, whatever the player asked for

        provider.Ceiling = null; // the mod no longer asks
        Assert.Equal(free, session.ClampWarpRate(100_000.0), 1e-9);

        // Without a provider the clamp is unchanged.
        ExternalModules.Provider = null;
        Assert.Equal(free, session.ClampWarpRate(100_000.0), 1e-9);
    }

    /// <summary>A provider whose only mod hook is a warp ceiling (every other member is the interface's default).</summary>
    private sealed class CeilingProvider : IExternalModuleProvider
    {
        public double? Ceiling { get; set; }

        public double LimitWarpRate(double rate) => Ceiling is double c ? System.Math.Min(rate, c) : rate;

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
        {
        }
    }
}
