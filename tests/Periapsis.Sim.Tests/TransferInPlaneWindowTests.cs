// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Orbit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1191: the Transfer tool plans the first window by default; "wait for an in-plane window" waits for the one where the inclined target crosses the craft's plane at arrival.</summary>
public class TransferInPlaneWindowTests
{
    private const double Mu = 1e12;
    private const double Soi = 1_000_000.0;

    private static readonly OrbitalElements Chaser = new(800_000, 0.0, 0.0, 0.0, 0.0, 0.0, 0.0, 1);

    private static OrbitalElements InclinedMoon(double meanAnomaly) => new(3_000_000, 0.0, 0.5, 0.0, 0.0, meanAnomaly, 0.0, 1);

    [Theory]
    [InlineData(0.3)]
    [InlineData(4.0)]
    public void The_in_plane_option_arrives_at_the_node_line_and_the_default_is_the_earlier_window(double meanAnomaly)
    {
        var moon = InclinedMoon(meanAnomaly);
        Assert.True(TransferAim.TryAim(Mu, Chaser, moon, 0.0, 60.0, Soi, 0.0, out var fast, out var why1), why1);
        Assert.True(TransferAim.TryAim(Mu, Chaser, moon, 0.0, 60.0, Soi, 0.0, out var inPlane, out var why2, 0.0, waitForInPlaneWindow: true), why2);

        // The default is the first window, whatever the plane; the option never departs earlier.
        Assert.True(fast.DepartureUt <= inPlane.DepartureUt + 1e-6);
        // When the option finds a window the target is within the aimed fraction of its sphere of the craft's plane at arrival (a small angle: out of plane over the orbit radius), and the first
        // window's miss out of the plane is not smaller. (Some phases have none within the search horizon: the option then keeps the first window, as asserted by the departure above.)
        if (inPlane.OutOfPlaneMetres <= TransferAim.OutOfPlaneSoiFraction * Soi + 1.0)
        {
            var angle = System.Math.Asin(System.Math.Min(1.0, inPlane.OutOfPlaneMetres / moon.SemiMajorAxis));
            Assert.True(angle < 0.12, "angle " + angle);
            Assert.True(fast.OutOfPlaneMetres >= inPlane.OutOfPlaneMetres - 1.0);
        }
        // Both report the same plane difference, and the same Dv to the same orbit radius (an in-plane transfer from a circular orbit costs the same at any window).
        Assert.Equal(fast.RelativeInclinationRadians, inPlane.RelativeInclinationRadians, 6);
        // Plan 1330: the radius aimed at is the target's real one at arrival, which differs by window for an eccentric target: about the same Dv, not the same to a millimetre.
        Assert.InRange(inPlane.DeltaVPrograde, fast.DeltaVPrograde * 0.97, fast.DeltaVPrograde * 1.03);
    }

    [Fact]
    public void At_least_one_phase_needs_a_longer_wait_for_the_in_plane_window()
    {
        var longer = 0;
        foreach (var m in new[] { 0.3, 1.1, 2.0, 4.0, 5.0 })
        {
            var moon = InclinedMoon(m);
            TransferAim.TryAim(Mu, Chaser, moon, 0.0, 60.0, Soi, 0.0, out var fast, out _);
            TransferAim.TryAim(Mu, Chaser, moon, 0.0, 60.0, Soi, 0.0, out var inPlane, out _, 0.0, true);
            if (inPlane.DepartureUt > fast.DepartureUt + 1.0 && fast.OutOfPlaneMetres > TransferAim.OutOfPlaneSoiFraction * Soi)
                longer++;
        }
        Assert.True(longer >= 1);
    }
}
