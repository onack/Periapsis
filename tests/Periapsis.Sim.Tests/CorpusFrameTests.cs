// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Frames;
using SysMath = System.Math;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Tests for the corpus ↔ sim axis remap (docs/17 §3.2, umbrella decision 10).
/// All self-consistency — no published coordinate values are asserted.
/// </summary>
public class CorpusFrameTests
{
    private const double Epsilon = 1e-9;

    [Fact]
    public void ToBodyFixed_Remap()
    {
        // (x, y, z) → (X, Y, Z) = (x, z, y)
        var result = CorpusFrame.ToBodyFixed(1.0, 2.0, 3.0);
        Assert.True(SysMath.Abs(result.X - 1.0) < Epsilon);
        Assert.True(SysMath.Abs(result.Y - 3.0) < Epsilon);
        Assert.True(SysMath.Abs(result.Z - 2.0) < Epsilon);
    }

    [Fact]
    public void ToBodyFixed_RoundTrip()
    {
        // The remap and its inverse round-trip exactly.
        double x = 1.5, y = -2.3, z = 4.7;
        var bodyFixed = CorpusFrame.ToBodyFixed(x, y, z);
        var back = CorpusFrame.FromBodyFixed(bodyFixed.X, bodyFixed.Y, bodyFixed.Z);
        Assert.True(SysMath.Abs(back.X - x) < Epsilon);
        Assert.True(SysMath.Abs(back.Y - y) < Epsilon);
        Assert.True(SysMath.Abs(back.Z - z) < Epsilon);
    }

    [Fact]
    public void RoundTripThroughDisplay_IsIdentity()
    {
        // Composing the remap with the display swap Vector3(X, Z, Y) gives the identity.
        // This is the check that carries weight — both conventions are our own code.
        double x = 3.14, y = -1.41, z = 2.72;
        var (rx, ry, rz) = CorpusFrame.RoundTripThroughDisplay(x, y, z);
        Assert.True(SysMath.Abs(rx - x) < Epsilon);
        Assert.True(SysMath.Abs(ry - y) < Epsilon);
        Assert.True(SysMath.Abs(rz - z) < Epsilon);
    }

    [Fact]
    public void Geodetic_Invertibility()
    {
        // A direction vector → (lat, lon, alt) → back to a direction must agree with the
        // original to 1e-9 relative, for a spread of vectors.
        double bodyRadius = 600_000.0;

        var testVectors = new (double x, double y, double z)[]
        {
            (bodyRadius + 100, 0, 0),           // equatorial, lon 0
            (0, bodyRadius + 200, 0),           // polar
            (0, 0, bodyRadius + 300),           // equatorial, lon 90
            (-bodyRadius, 0, 0),                // equatorial, lon 180
            (bodyRadius, bodyRadius, 0),        // mid-latitude
            (bodyRadius, -bodyRadius, bodyRadius), // negative components
        };

        foreach (var (x, y, z) in testVectors)
        {
            var (lat, lon, alt) = CorpusFrame.ToGeodetic(x, y, z, bodyRadius);
            var (bx, by, bz) = CorpusFrame.FromGeodetic(lat, lon, alt, bodyRadius);

            double r = SysMath.Sqrt(x * x + y * y + z * z);
            double tolerance = r * 1e-9;

            Assert.True(SysMath.Abs(bx - x) < tolerance, $"x mismatch: {bx} vs {x}");
            Assert.True(SysMath.Abs(by - y) < tolerance, $"y mismatch: {by} vs {y}");
            Assert.True(SysMath.Abs(bz - z) < tolerance, $"z mismatch: {bz} vs {z}");
        }
    }

    [Fact]
    public void Geodetic_PolarVector_GivesPlusMinus90Latitude_and_an_equatorial_vector_gives_zero()
    {
        // A purely polar vector gives latitude ±90°.
        double bodyRadius = 600_000.0;

        var (northLat, _, _) = CorpusFrame.ToGeodetic(0, bodyRadius + 1000, 0, bodyRadius);
        Assert.True(SysMath.Abs(northLat - 90.0) < 1e-6);

        var (southLat, _, _) = CorpusFrame.ToGeodetic(0, -(bodyRadius + 1000), 0, bodyRadius);
        Assert.True(SysMath.Abs(southLat - (-90.0)) < 1e-6);

        // A vector in the equatorial plane gives 0° latitude.
        var (equatorLat, _, _) = CorpusFrame.ToGeodetic(bodyRadius, 0, 0, bodyRadius);
        Assert.True(SysMath.Abs(equatorLat) < 1e-6);
    }

    [Fact]
    public void Geodetic_LongitudeFromAtan2()
    {
        // Longitude is defined by atan2(z, x) in the corpus convention.
        double bodyRadius = 600_000.0;

        var (_, lon0, _) = CorpusFrame.ToGeodetic(bodyRadius, 0, 0, bodyRadius);
        Assert.True(SysMath.Abs(lon0) < 1e-6);

        var (_, lon90, _) = CorpusFrame.ToGeodetic(0, 0, bodyRadius, bodyRadius);
        Assert.True(SysMath.Abs(lon90 - 90.0) < 1e-6);

        var (_, lon180, _) = CorpusFrame.ToGeodetic(-bodyRadius, 0, 0, bodyRadius);
        Assert.True(SysMath.Abs(SysMath.Abs(lon180) - 180.0) < 1e-6);
    }

    [Fact]
    public void Geodetic_AltitudeIsRMinusR()
    {
        // Altitude is r − R, so a vector whose magnitude equals R gives 0.
        double bodyRadius = 600_000.0;
        var (_, _, alt) = CorpusFrame.ToGeodetic(bodyRadius, 0, 0, bodyRadius);
        Assert.True(SysMath.Abs(alt) < 1e-6);

        var (_, _, altHigh) = CorpusFrame.ToGeodetic(bodyRadius + 5000, 0, 0, bodyRadius);
        Assert.True(SysMath.Abs(altHigh - 5000.0) < 1e-3);
    }
}
