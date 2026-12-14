// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2359 (slice G): the curve stand-ins' append paths (<see cref="FloatCurve.Add(float, float, float, float)"/> and
/// <see cref="AnimationCurve.AddKey"/> for keys at or after the last one) and the binary search in <see cref="FloatCurve.Evaluate"/> give the same
/// keys and the same values, bit for bit, as the algorithms they replaced. Install-free. No elapsed-time assertion (AGENTS.md).
/// </summary>
public sealed class CurveStandInTests
{
    private const int Keys = 24_000;

    // Tier Slow (AGENTS.md: an install-free test over about 0.5 s): the reference is built by 24,000 middle inserts, each rebuilding the curve (about 38 s
    // in a Debug build of the stubs). The keys and the bits are the test; the time is not asserted.
    [Fact]
    [Trait("Tier", "Slow")]
    public void Keys_added_in_time_order_match_the_slow_path_to_the_bit()
    {
        var fast = new FloatCurve();
        for (var i = 0; i < Keys; i++)
            fast.Add(i * 5f, Value(i), Tangent(i), Tangent(i + 3));
        Assert.Equal(Keys, fast.KeyCount);
        Assert.Equal(Keys, fast.fCurve.length);

        // The slow path: the same keys added in reverse order, each one in front of the others (the middle-insert branch, which rebuilds the curve).
        var slow = new FloatCurve();
        for (var i = Keys - 1; i >= 0; i--)
            slow.Add(i * 5f, Value(i), Tangent(i), Tangent(i + 3));
        Assert.Equal(Keys, slow.KeyCount);
        Assert.Equal(Keys, slow.fCurve.length);

        var span = (Keys - 1) * 5f;
        for (var k = 0; k < 10; k++)
        {
            var t = 0.5f + k * (span - 1f) / 9f + 0.25f * k;
            AssertSameBits(slow.Evaluate(t), fast.Evaluate(t), $"Evaluate at {t}");
            AssertSameBits(slow.fCurve.Evaluate(t), fast.fCurve.Evaluate(t), $"fCurve.Evaluate at {t}");
        }
        // Keys themselves and the range.
        AssertSameBits(slow.Evaluate(5f * 100), fast.Evaluate(5f * 100), "Evaluate at a key time");
        AssertSameBits(slow.Evaluate(-1f), fast.Evaluate(-1f), "Evaluate before the first key");
        AssertSameBits(slow.Evaluate(span + 1f), fast.Evaluate(span + 1f), "Evaluate after the last key");
        AssertSameBits(slow.minTime, fast.minTime, "minTime");
        AssertSameBits(slow.maxTime, fast.maxTime, "maxTime");
    }

    [Fact]
    public void Random_order_keys_with_duplicate_times_match_the_pre_change_algorithm()
    {
        var rng = new System.Random(2359);
        var fast = new FloatCurve();
        var model = new PreSliceGFloatCurve();
        for (var n = 0; n < 200; n++)
        {
            // Times from a small set, so several keys share a time; the explicit and implicit forms are both used.
            var time = rng.Next(0, 40) * 0.5f;
            var value = rng.NextSingle() * 100f;
            if (rng.Next(2) == 0)
            {
                fast.Add(time, value);
                model.Add(time, value);
            }
            else
            {
                var tin = rng.NextSingle() - 0.5f;
                var tout = rng.NextSingle() - 0.5f;
                fast.Add(time, value, tin, tout);
                model.Add(time, value, tin, tout);
            }
        }

        Assert.Equal(model.Count, fast.KeyCount);
        var expected = model.CurveKeys();
        var actual = fast.Curve.keys;
        Assert.Equal(expected.Count, fast.fCurve.length);
        Assert.Equal(expected.Count, actual.Length);
        for (var i = 0; i < expected.Count; i++)
        {
            AssertSameBits(expected[i].time, fast.fCurve[i].time, $"fCurve key {i} time");
            AssertSameBits(expected[i].value, fast.fCurve[i].value, $"fCurve key {i} value");
            AssertSameBits(expected[i].inTangent, fast.fCurve[i].inTangent, $"fCurve key {i} in");
            AssertSameBits(expected[i].outTangent, fast.fCurve[i].outTangent, $"fCurve key {i} out");
            AssertSameBits(expected[i].time, actual[i].time, $"Curve key {i} time");
            AssertSameBits(expected[i].value, actual[i].value, $"Curve key {i} value");
        }

        var first = model.FirstTime;
        var last = model.LastTime;
        for (var k = -5; k <= 230; k++)
        {
            var t = first + (last - first) * k / 200f;
            AssertSameBits(model.Evaluate(t), fast.Evaluate(t), $"Evaluate at {t}");
        }
        foreach (var t in new float[] { first, last, first - 1f, last + 1f, float.NaN })
            AssertSameBits(model.Evaluate(t), fast.Evaluate(t), $"Evaluate at {t}");
    }

    /// <summary>A value that is not monotonic, so the interpolation is exercised away from a straight line.</summary>
    private static float Value(int i) => (float)Math.Sin(i * 0.001) * 1000f;

    /// <summary>A tangent per key, cycling over a few values.</summary>
    private static float Tangent(int i) => (i % 7) * 0.01f - 0.03f;

    private static void AssertSameBits(float expected, float actual, string what) =>
        Assert.True(BitConverter.SingleToInt32Bits(expected) == BitConverter.SingleToInt32Bits(actual),
            $"{what}: expected {expected:R}, got {actual:R}");

    /// <summary>
    /// The stand-ins as they were before plan 2359 slice G: <c>FloatCurve.Insert</c> (a linear search, then the curve rebuilt by
    /// <c>AnimationCurve.AddKey</c>, which scans from the start for each key) and <c>FloatCurve.Evaluate</c> (a linear search for the key). Kept
    /// here only as the reference the new paths are compared with.
    /// </summary>
    private sealed class PreSliceGFloatCurve
    {
        private readonly List<(float Time, float Value, float In, float Out, bool Explicit)> _keys = new();

        public int Count => _keys.Count;

        public float FirstTime => _keys[0].Time;

        public float LastTime => _keys[_keys.Count - 1].Time;

        public void Add(float time, float value) => Insert((time, value, 0f, 0f, false));

        public void Add(float time, float value, float inTangent, float outTangent) => Insert((time, value, inTangent, outTangent, true));

        private void Insert((float Time, float Value, float In, float Out, bool Explicit) key)
        {
            var i = _keys.FindIndex(k => k.Time > key.Time);
            if (i < 0)
                _keys.Add(key);
            else
                _keys.Insert(i, key);
        }

        public List<Keyframe> CurveKeys()
        {
            var curve = new List<Keyframe>();
            foreach (var k in _keys)
                OldAddKey(curve, new Keyframe(k.Time, k.Value, k.In, k.Out));
            return curve;
        }

        private static void OldAddKey(List<Keyframe> curve, Keyframe key)
        {
            var i = 0;
            while (i < curve.Count && curve[i].time < key.time)
                i++;
            if (i < curve.Count && Math.Abs(curve[i].time - key.time) < 1e-7f)
                return;
            curve.Insert(i, key);
        }

        private float Tangent(int i, bool outgoing)
        {
            var k = _keys[i];
            if (k.Explicit)
                return outgoing ? k.Out : k.In;
            if (i == 0 || i == _keys.Count - 1)
                return 0f;
            var a = _keys[i - 1];
            var b = _keys[i + 1];
            return (b.Value - a.Value) / (b.Time - a.Time);
        }

        public float Evaluate(float time)
        {
            var n = _keys.Count;
            if (n == 0)
                return 0f;
            if (float.IsNaN(time))
                return float.NaN;
            if (time <= _keys[0].Time)
                return _keys[0].Value;
            if (time >= _keys[n - 1].Time)
                return _keys[n - 1].Value;
            var hi = _keys.FindIndex(k => k.Time > time);
            var lo = hi - 1;
            var k0 = _keys[lo];
            var k1 = _keys[hi];
            var dt = k1.Time - k0.Time;
            var s = (time - k0.Time) / dt;
            var s2 = s * s;
            var s3 = s2 * s;
            return (2 * s3 - 3 * s2 + 1) * k0.Value + (s3 - 2 * s2 + s) * dt * Tangent(lo, true) + (-2 * s3 + 3 * s2) * k1.Value + (s3 - s2) * dt * Tangent(hi, false);
        }
    }
}
