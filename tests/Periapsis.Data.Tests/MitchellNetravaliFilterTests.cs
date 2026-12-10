// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;

namespace Periapsis.Data.Tests;

/// <summary>
/// Tests for the plan 008 Mitchell-Netravali (B=1, C=0) kernel in isolation — pure numerical
/// checks against the closed-form formula, no lat/lon or map fixtures involved. The
/// through-the-sampler behaviour (wrap/clamp, multi-instance summing) is
/// <see cref="BodyElevationSamplerTests"/>'s job, not this class's.
/// </summary>
public class MitchellNetravaliFilterTests
{
    [Fact]
    public void Kernel_ContinuousAtPieceBoundary()
    {
        // x=1 is exactly where the two piecewise formulas meet. Evaluate just to either side
        // rather than exactly at 1 so both pieces are actually exercised (at x=1 itself, ax < 1.0
        // is false and only the second piece ever runs).
        const double epsilon = 1e-9;

        double justBelow = MitchellNetravaliFilter.Kernel(1.0 - epsilon);
        double justAbove = MitchellNetravaliFilter.Kernel(1.0 + epsilon);

        Assert.Equal(justBelow, justAbove, 6);
    }

    [Fact]
    public void Kernel_MatchesClosedFormAtZero()
    {
        // k(0) = (3*0 - 6*0 + 4) / 6 = 4/6 exactly.
        Assert.Equal(4.0 / 6.0, MitchellNetravaliFilter.Kernel(0.0), 12);
    }

    [Fact]
    public void Kernel_MatchesClosedFormAtTwo()
    {
        // |x| = 2 is the exact edge of support; the kernel is defined to be zero here and beyond.
        Assert.Equal(0.0, MitchellNetravaliFilter.Kernel(2.0), 12);
    }

    [Theory]
    [InlineData(3.0)]
    [InlineData(3.137)] // arbitrary non-round value, spanning the same unit interval as the above
    public void GetAxisTaps_WeightsSumToOne(double fractionalCoordinate)
    {
        var (_, weights) = MitchellNetravaliFilter.GetAxisTaps(fractionalCoordinate);

        double sum = weights[0] + weights[1] + weights[2] + weights[3];
        Assert.Equal(1.0, sum, 9);
    }

    [Theory]
    [InlineData(3.0)]
    [InlineData(3.137)]
    public void GetAxisTaps_AllWeightsNonNegative(double fractionalCoordinate)
    {
        // The defining, testable property of the B=1/C=0 case: no negative lobes, hence no
        // ringing (plan 008).
        var (_, weights) = MitchellNetravaliFilter.GetAxisTaps(fractionalCoordinate);

        foreach (var weight in weights)
            Assert.True(weight >= 0.0, $"weight {weight} was negative");
    }
}
