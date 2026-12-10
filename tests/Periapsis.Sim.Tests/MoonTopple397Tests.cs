// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Scene;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 397: a lander put on the ground of the second body by the debug landing stands still, on its legs, at the tilt of the ground under it. The Kerbal X, which
/// the old known-bugs entry named, is not a lander: its legs hang above its first stage's bells, so on sloping ground it stands on the bells and leans, which is
/// the ground and not the contact solve (the same craft stays at 0 degrees on a flat site).
/// </summary>
public class MoonTopple397Tests
{
    private static (double Tilt, double Speed)? Measure(string craft, double lat, double lon, double seconds)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var result = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, CraftPath = Path.Combine(root, "Ships", "VAB", craft + ".craft"), Data = SharedElevation.Data(root), ElevationCatalog = SharedElevation.Get(root), AltitudeMetres = 100_000,
        });
        var session = result.Session;
        var target = session.DebugBodies().First(b => b.ParentId == result.BodyId).Id;
        Assert.True(session.DebugLandOnSurface(target, lat, lon, out var message), message);
        session.TryPrimaryPhys(out var phys0, out _);
        var axis0 = session.EffectiveAttitude.Inverse.Rotate(phys0.Position.Normalized);
        for (var i = 0; i < (int)(seconds / 0.02); i++)
            session.Step(0.02, warpRate: 1.0);
        session.TryPrimaryPhys(out var phys, out var body);
        var tilt = System.Math.Acos(System.Math.Clamp(Periapsis.Sim.Math.Vec3.Dot(session.EffectiveAttitude.Rotate(axis0), phys.Position.Normalized), -1, 1)) * 180 / System.Math.PI;
        return (tilt, (phys.Velocity - BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod)).Magnitude);
    }

    [Trait("Tier", "Slow")]
    [Fact]
    public void TwoStageLander_StandsStillOnItsLegsOnTheMoon()
    {
        var at5 = Measure("Two-Stage Lander", 0.0, 0.0, 5);
        var at10 = Measure("Two-Stage Lander", 0.0, 0.0, 10);
        if (at5 is not { } a || at10 is not { } b)
            return;
        Assert.True(b.Speed < 0.1, "speed " + b.Speed);
        Assert.True(System.Math.Abs(b.Tilt - a.Tilt) < 1.0, $"tilt {a.Tilt} then {b.Tilt}");
        Assert.True(b.Tilt < 10.0, "tilt " + b.Tilt);
    }
}
