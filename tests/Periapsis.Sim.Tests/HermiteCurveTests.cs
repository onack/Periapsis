// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Curves;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Fixture-based tests for <see cref="HermiteCurve"/> (docs/01-config-container-format.md §6). Expected
/// values below are worked out independently in these comments from the cubic-Hermite formula
/// (parameterised over s = (t - t0) / dt, tangents scaled by the segment's dt) rather than asserted
/// against whatever the evaluator happens to produce.
/// </summary>
public class HermiteCurveTests
{
    // --- 4-field (explicit tangent) fixture -------------------------------------------------
    //
    // K0: t=0, v=0, outTangent=1
    // K1: t=2, v=1, inTangent=0
    //
    // Single segment, dt=2. Basis functions at s: h00=2s^3-3s^2+1, h10=s^3-2s^2+s,
    // h01=-2s^3+3s^2, h11=s^3-s^2. Tangents scaled by dt: m0=outTangent(K0)*dt=2, m1=inTangent(K1)*dt=0.
    //
    // At t=1 (s=0.5): h00=0.5, h10=0.125, h01=0.5, h11=-0.125
    //   value = 0.5*0 + 0.125*2 + 0.5*1 + (-0.125)*0 = 0.25 + 0.5 = 0.75
    // At t=0.5 (s=0.25): h00=0.84375, h10=0.140625, h01=0.15625, h11=-0.046875
    //   value = 0.84375*0 + 0.140625*2 + 0.15625*1 + (-0.046875)*0 = 0.28125 + 0.15625 = 0.4375

    private static readonly HermiteCurve FourField = new(new[]
    {
        Keyframe.Explicit(time: 0, value: 0, inTangent: 0, outTangent: 1),
        Keyframe.Explicit(time: 2, value: 1, inTangent: 0, outTangent: 0),
    });

    [Fact]
    public void FourField_interior_exact_and_clamped_values()
    {
        Assert.Equal(0.75, FourField.Evaluate(1), precision: 9);
        Assert.Equal(0.4375, FourField.Evaluate(0.5), precision: 9);
        Assert.Equal(0.0, FourField.Evaluate(0));
        Assert.Equal(1.0, FourField.Evaluate(2));
        Assert.Equal(0.0, FourField.Evaluate(-5));
        Assert.Equal(1.0, FourField.Evaluate(10));
    }

    // --- 2-field (implicit tangent) fixture -------------------------------------------------
    //
    // K0: t=0, v=0 (boundary -> flat tangent, 0)
    // K1: t=1, v=2 (interior -> central-difference tangent = (v2-v0)/(t2-t0) = (1-0)/(3-0) = 1/3)
    // K2: t=3, v=1 (boundary -> flat tangent, 0)
    //
    // Segment [K0,K1], dt=1: m0 = out(K0)*dt = 0, m1 = in(K1)*dt = 1/3.
    //   At t=0.5 (s=0.5): h00=0.5,h10=0.125,h01=0.5,h11=-0.125
    //     value = 0.5*0 + 0.125*0 + 0.5*2 + (-0.125)*(1/3) = 1 - 1/24 = 0.958333...
    //
    // Segment [K1,K2], dt=2: m0 = out(K1)*dt = (1/3)*2 = 2/3, m1 = in(K2)*dt = 0.
    //   At t=2 (s=(2-1)/2=0.5): h00=0.5,h10=0.125,h01=0.5,h11=-0.125
    //     value = 0.5*2 + 0.125*(2/3) + 0.5*1 + (-0.125)*0 = 1 + 1/12 + 0.5 = 1.583333...

    private static readonly HermiteCurve TwoField = new(new[]
    {
        Keyframe.Implicit(time: 0, value: 0),
        Keyframe.Implicit(time: 1, value: 2),
        Keyframe.Implicit(time: 3, value: 1),
    });

    [Fact]
    public void TwoField_central_difference_interior_exact_and_clamped_values()
    {
        Assert.Equal(1 - 1.0 / 24.0, TwoField.Evaluate(0.5), precision: 9);
        Assert.Equal(1 + 1.0 / 12.0 + 0.5, TwoField.Evaluate(2), precision: 9);
        Assert.Equal(0.0, TwoField.Evaluate(0));
        Assert.Equal(2.0, TwoField.Evaluate(1));
        Assert.Equal(1.0, TwoField.Evaluate(3));
        Assert.Equal(0.0, TwoField.Evaluate(-100));
        Assert.Equal(1.0, TwoField.Evaluate(100));
    }

    [Fact]
    public void Single_keyframe_curve_returns_constant_value_everywhere()
    {
        var curve = new HermiteCurve(new[] { Keyframe.Implicit(time: 5, value: 42) });
        Assert.Equal(42.0, curve.Evaluate(-10));
        Assert.Equal(42.0, curve.Evaluate(5));
        Assert.Equal(42.0, curve.Evaluate(10));
    }

    // --- Extrapolation mode (plan 054) ---------------------------------------------------
    //
    // DRAG_CD's last key is (1, 1, inTangent=1, outTangent=1). With extrapolation, evaluating
    // at coefficient 6.5 should give ~6.5 (identity), not clamp to 1.
    //
    // Fixture: K0(t=0.05, v=0.0025), K1(t=0.4, v=0.15), K2(t=0.9, v=0.89), K3(t=1, v=1, outTangent=1)
    // Past K3 with tangent 1: value(1+x) = 1 + 1·x = 1 + x, i.e. identity for x > 0.

    private static readonly HermiteCurve DragCdLike = new(new[]
    {
        Keyframe.Explicit(0.05, 0.0025, 0, 0),
        Keyframe.Explicit(0.4, 0.15, 0, 0),
        Keyframe.Explicit(0.9, 0.89, 0, 0),
        Keyframe.Explicit(1.0, 1.0, 1, 1),
    });

    [Fact]
    public void Extrapolate_follows_out_tangent_past_last_key_and_clamps_elsewhere()
    {
        // At t=6.5 (past last key t=1, tangent=1): value = 1 + 1*(6.5-1) = 6.5
        Assert.Equal(6.5, DragCdLike.Evaluate(6.5, extrapolate: true), precision: 9);
        Assert.Equal(8.6, DragCdLike.Evaluate(8.6, extrapolate: true), precision: 9);

        // Only the high end extrapolates; below the first key the value clamps.
        Assert.Equal(0.0025, DragCdLike.Evaluate(-1.0, extrapolate: true), precision: 9);

        // Default behaviour unchanged: clamp.
        Assert.Equal(1.0, DragCdLike.Evaluate(6.5));
        Assert.Equal(0.0025, DragCdLike.Evaluate(-1.0));

        // Inside the key range, extrapolation mode makes no difference.
        Assert.Equal(DragCdLike.Evaluate(0.5), DragCdLike.Evaluate(0.5, extrapolate: true), precision: 12);
        Assert.Equal(DragCdLike.Evaluate(0.05), DragCdLike.Evaluate(0.05, extrapolate: true), precision: 12);
        Assert.Equal(DragCdLike.Evaluate(1.0), DragCdLike.Evaluate(1.0, extrapolate: true), precision: 12);
    }

    [Fact]
    public void Extrapolate_single_keyframe_returns_constant()
    {
        var curve = new HermiteCurve(new[] { Keyframe.Explicit(5, 42, 1, 1) });
        // Single keyframe: no tangent to extrapolate along, stays constant.
        Assert.Equal(42.0, curve.Evaluate(-10, extrapolate: true));
        Assert.Equal(42.0, curve.Evaluate(10, extrapolate: true));
    }

    [Fact]
    public void Extrapolate_ignores_nonzero_in_tangent_at_first_key()
    {
        // First key has inTangent=2, but the low end clamps regardless.
        var curve = new HermiteCurve(new[]
        {
            Keyframe.Explicit(0, 10, 2, 0),
            Keyframe.Explicit(1, 5, 0, 0),
        });
        Assert.Equal(10.0, curve.Evaluate(-3, extrapolate: true), precision: 9);
    }
}
