// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 2103: pitch taps on the stock plane at 350 m/s, 2 km: the nose settles, it does not keep wobbling.</summary>
[Trait("Tier", "Install")]
public class PlanePitchTaps2103Tests
{
    private readonly ITestOutputHelper _out;
    public PlanePitchTaps2103Tests(ITestOutputHelper o) => _out = o;
    private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

    private static void Fly(DemoFreePlaySession s, double stick)
    {
        s.SetControls(new Periapsis.Sim.Physics.FlightControls(0.5, s.CurrentControls.Attitude, stick, 0, 0));
        s.Step(1.0 / 60);
    }

    /// <summary>Taps of tapSeconds every periodSeconds, count of them, alternating sign if alternate; then hands off. Returns the pitch-rate trace (deg/s).</summary>
    internal static List<double> Run(bool assist, double alt, double speed, int taps, double tapSeconds, double periodSeconds, bool alternate, double seconds, out string line)
    {
        var s = Plane355.Make()!;
        s.StabilityAssistEnabled = assist;
        s.SetControls(new Periapsis.Sim.Physics.FlightControls(0.5, s.CurrentControls.Attitude, 0, 0, 0, StageRequested: true));
        s.Step(1.0 / 60);
        Plane355.Place(s, alt, speed, 2.0);
        for (var i = 0; i < 60 * 4; i++) Fly(s, 0);
        var rates = new List<double>();
        line = "";
        var steps = (int)(seconds * 60);
        for (var i = 0; i < steps; i++)
        {
            var t = i / 60.0;
            var stick = 0.0;
            for (var k = 0; k < taps; k++)
                if (t >= k * periodSeconds && t < k * periodSeconds + tapSeconds) stick = (alternate && k % 2 == 1 ? 1 : -1) * 0.7854;
            Fly(s, stick);
            var r = PlaneHandling355Tests.Read(s);
            rates.Add(r.PitchRate);
            if (i % 30 == 29) line += string.Format(Ci, "{0:F1}s q{1:F1} aoa{2:F1} | ", (i + 1) / 60.0, r.PitchRate, r.Aoa);
        }
        return rates;
    }

    /// <summary>Largest |pitch rate| in the window [from, to) seconds.</summary>
    internal static double Peak(List<double> rates, double from, double to)
    {
        double m = 0;
        for (var i = (int)(from * 60); i < System.Math.Min(rates.Count, (int)(to * 60)); i++) m = System.Math.Max(m, System.Math.Abs(rates[i]));
        return m;
    }

    [InstallTheory]
    [InlineData(3, 0.15, 0.5, false)]
    [InlineData(6, 0.15, 0.4, true)]
    public void With_assist_on_a_tap_train_settles_and_stays_settled(int taps, double tapSeconds, double period, bool alternate)
    {
        var rates = Run(true, 2000, 350, taps, tapSeconds, period, alternate, 20, out var line);
        var end = taps * period;
        var early = Peak(rates, end, end + 3);
        var late = Peak(rates, end + 6, 20);
        _out.WriteLine($"assist on, taps={taps}x{tapSeconds}/{period} alt={alternate}: peak q during {Peak(rates, 0, end):F2}, 0-3 s after {early:F2}, from 6 s after {late:F2}");
        _out.WriteLine(line);
        // The hold's ring (plan 2103) kept the nose swinging by tens of deg/s for many seconds after the last tap.
        Assert.True(late < 3.0, $"pitch rate {late:F2} deg/s from 6 s after the last tap");
    }
}
