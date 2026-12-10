// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors

using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

public class MapFarVesselHideTests
{
    private const double PixelsPerRadian = 1300.0;

    [Fact]
    public void FarCameraMakesTheSphereAFewPixelsAndHidesTheVessel_CloseCameraKeepsIt_AndTheThresholdIsExclusive()
    {
        // A planet's sphere of influence of 8.4e7 m seen from 5e10 m: about 2 pixels.
        var far = OrbitLines.ApparentOrbitPixels(8.4e7, 0.0, 5e10, PixelsPerRadian);
        Assert.True(far < OrbitLines.FarVesselHideSoiPixels);
        Assert.True(OrbitLines.HideVesselAtFarZoom(true, false, false, far));

        var close = OrbitLines.ApparentOrbitPixels(8.4e7, 0.0, 5e8, PixelsPerRadian);
        Assert.True(close > OrbitLines.FarVesselHideSoiPixels);
        Assert.False(OrbitLines.HideVesselAtFarZoom(true, false, false, close));

        Assert.False(OrbitLines.HideVesselAtFarZoom(true, false, false, OrbitLines.FarVesselHideSoiPixels));
        Assert.True(OrbitLines.HideVesselAtFarZoom(true, false, false, OrbitLines.FarVesselHideSoiPixels - 0.01));
    }

    [Fact]
    public void ActiveVesselTargetAndStarOrbitAreNeverHidden()
    {
        Assert.False(OrbitLines.HideVesselAtFarZoom(true, true, false, 0.5));
        Assert.False(OrbitLines.HideVesselAtFarZoom(true, false, true, 0.5));
    }

    [Fact]
    public void FlightViewIsNotAffected()
    {
        Assert.False(OrbitLines.HideVesselAtFarZoom(false, false, false, 0.5));
    }
}
