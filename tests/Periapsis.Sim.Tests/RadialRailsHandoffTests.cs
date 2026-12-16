// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2371: a piece in physics whose state is radial (at rest on a body that does not turn, or falling straight down) is written back to rails
/// without throwing; the position is kept and the velocity changes by no more than a small tangential nudge.
/// </summary>
public sealed class RadialRailsHandoffTests
{
    private const double Mu = 3.986004418e14;
    private const double Radius = 6_371_000.0;

    [Theory]
    [InlineData(0.0)]       // at rest
    [InlineData(-120.0)]    // falling straight down
    [InlineData(300.0)]     // thrown straight up
    public void RadialStateFormsRails(double radialSpeed)
    {
        var r = new Vec3(3_000_000.0, 4_000_000.0, 3_000_000.0).Normalized * (Radius + 14_000.0);
        var v = r.Normalized * radialSpeed;
        var phys = new PhysicsState(1, r, v, 100.0, 500.0);

        Assert.ThrowsAny<ArgumentException>(() => phys.ToRails(Mu));
        var rails = phys.ToRailsAllowingRadial(Mu, "piece");
        var back = rails.RelativeState(Mu);

        Assert.True((back.Position - r).Magnitude < 1e-3, $"position moved {(back.Position - r).Magnitude} m");
        Assert.True((back.Velocity - v).Magnitude < 1.0, $"velocity moved {(back.Velocity - v).Magnitude} m/s");
    }

    [Fact]
    public void RadialStateOverThePoleFormsRails()
    {
        var r = new Vec3(0, 0, Radius + 1_000.0);
        var rails = new PhysicsState(1, r, Vec3.Zero, 0.0).ToRailsAllowingRadial(Mu);
        Assert.True((rails.RelativeState(Mu).Position - r).Magnitude < 1e-3);
    }

    [Fact]
    public void OrdinaryStateIsUnchanged()
    {
        var phys = new PhysicsState(1, new Vec3(Radius + 80_000.0, 0, 0), new Vec3(0, 7_800.0, 0), 5.0);
        Assert.Equal(phys.ToRails(Mu).Elements, phys.ToRailsAllowingRadial(Mu).Elements);
    }
}
