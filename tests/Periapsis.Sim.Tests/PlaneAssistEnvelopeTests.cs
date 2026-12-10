// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 2104: the stability assist's hold settles across the plane's flight envelope (altitude x speed), not at one point.</summary>
[Trait("Tier", "Install")]
public class PlaneAssistEnvelopeTests
{
    private readonly ITestOutputHelper _out;
    public PlaneAssistEnvelopeTests(ITestOutputHelper o) => _out = o;
    private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

    public static readonly double[] Altitudes = { 1000, 2000, 5000, 8000 };
    public static readonly double[] Speeds = { 200, 300, 350, 400, 450 };

    /// <summary>Peaks of |pitch|, |roll|, |yaw| rate (deg/s) in a window.</summary>
    internal readonly record struct Peaks(double Pitch, double Roll, double Yaw)
    {
        internal double Max => System.Math.Max(Pitch, System.Math.Max(Roll, Yaw));
    }

    /// <summary>Flies one envelope point (state set directly, 4 s to settle, then the taps and hands off); returns the rate peaks from 6 s after the last tap to the end, and the whole trace.</summary>
    internal static Peaks FlyPoint(DemoFreePlaySession s, double alt, double speed, int taps, double seconds, out double peakDuring, out Peaks first3)
    {
        Plane355.Place(s, alt, speed, 2.0);
        for (var i = 0; i < 60 * 4; i++) Step(s, 0, speed);
        var period = 0.5;
        var end = taps * period;
        Peaks late = default, early = default;
        peakDuring = 0;
        var steps = (int)(seconds * 60);
        for (var i = 0; i < steps; i++)
        {
            var t = i / 60.0;
            var stick = 0.0;
            for (var k = 0; k < taps; k++)
                if (t >= k * period && t < k * period + 0.15) stick = -0.7854;
            Step(s, stick, speed);
            var r = PlaneHandling355Tests.Read(s);
            var w = s.ControlFrame.Inverse.Rotate(s.AngularVelocity);
            var p = System.Math.Abs(r.PitchRate);
            var ro = System.Math.Abs(w.Z * 180 / System.Math.PI);
            var ya = System.Math.Abs(r.YawRate);
            if (t < end) peakDuring = System.Math.Max(peakDuring, p);
            else if (t < end + 3) early = new Peaks(System.Math.Max(early.Pitch, p), System.Math.Max(early.Roll, ro), System.Math.Max(early.Yaw, ya));
            if (t >= end + 6) late = new Peaks(System.Math.Max(late.Pitch, p), System.Math.Max(late.Roll, ro), System.Math.Max(late.Yaw, ya));
        }
        first3 = early;
        return late;
    }

    private static void Step(DemoFreePlaySession s, double stick, double speed)
    {
        // The throttle holds the point's speed, or the plane would drift to another point during the run.
        var throttle = System.Math.Clamp(0.5 + (speed - PlaneHandling355Tests.Read(s).Speed) * 0.05, 0, 1);
        s.SetControls(new Periapsis.Sim.Physics.FlightControls(throttle, s.CurrentControls.Attitude, stick, 0, 0));
        s.Step(1.0 / 60);
    }

    [InstallFact, Trait("Tier", "Slow")]
    public void Envelope_table_our_aero()
    {
        if (Plane355.Make() is null) return;
        // Plan 2218: one plane per altitude, the four flown side by side (a point sets its own state, so the rows do not depend on each other).
        var rows = new List<string>[Altitudes.Length];
        var worstByAltitude = new double[Altitudes.Length];
        Parallel.For(0, Altitudes.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, a =>
        {
            var s = Plane355.Make()!;
            s.StabilityAssistEnabled = true;
            s.SetControls(new Periapsis.Sim.Physics.FlightControls(0.5, s.CurrentControls.Attitude, 0, 0, 0, StageRequested: true));
            s.Step(1.0 / 60);
            var alt = Altitudes[a];
            rows[a] = new List<string>();
            foreach (var v in Speeds)
                foreach (var taps in new[] { 3, 0 })
                {
                    var late = FlyPoint(s, alt, v, taps, 20 + (taps == 0 ? 6 : 0), out var during, out var early);
                    rows[a].Add(string.Format(Ci, "alt {0,5} v {1,3} taps {2}: during {3,6:F1} | 0-3 s after p{4,6:F1} r{5,6:F1} y{6,6:F1} | late p{7,6:F1} r{8,6:F1} y{9,6:F1}",
                        alt, v, taps, during, early.Pitch, early.Roll, early.Yaw, late.Pitch, late.Roll, late.Yaw));
                    worstByAltitude[a] = System.Math.Max(worstByAltitude[a], late.Max);
                }
        });
        foreach (var line in rows.SelectMany(r => r))
            _out.WriteLine(line);
        var worst = worstByAltitude.Max();
        // Plan 2105: the bound is 1 deg/s (plan 2104 had 3; our aero was under 0.3 there).
        Assert.True(worst < 1.0, $"worst late rate {worst:F1} deg/s");
    }
}
