// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 298: the patch centre and the focus clamp both heads share, against values worked out by hand.</summary>
public class MapPatchCamera298Tests
{
    [Fact]
    public void Patch_centre_puts_the_patch_start_on_the_end_of_the_current_line()
    {
        var current = new[]
        {
            new ForwardOrbitPath.Point(0, new Vec3(1, 2, 3), 2),
            new ForwardOrbitPath.Point(10, new Vec3(100, 50, 0), 2),
        };
        var next = new[]
        {
            new ForwardOrbitPath.Point(10, new Vec3(-20, 30, 0), 3),
            new ForwardOrbitPath.Point(20, new Vec3(5, 5, 5), 3),
        };

        var centre = OrbitLines.PatchCentre(new Vec3(1000, 0, 0), current, next);

        // Crossing = (1000+100, 50, 0); centre = crossing - (-20, 30, 0).
        Assert.Equal(1120.0, centre.X, 1e-9);
        Assert.Equal(20.0, centre.Y, 1e-9);
        Assert.Equal(0.0, centre.Z, 1e-9);

        // Focusing the star from a close camera clamps to 2.5 radii; a far camera is held to 40 radii.
        // 2.6e8 m star, camera 1.5e6 m out (framed on a moon): left there it is inside the star.
        Assert.Equal(6.5e8, MapCameraRules.FocusBodyOrbitMetres(1.5e6, 2.6e8), 1.0);
        Assert.Equal(1.04e10, MapCameraRules.FocusBodyOrbitMetres(1e12, 2.6e8), 1.0);
    }
}
