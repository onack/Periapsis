// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Periapsis.Testing;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 1818: the Aeris 4A flown with the aerodynamics mod's forces (<see cref="ExternalModules.ReplaceAerodynamics"/> on) and with ours (off), as the
/// existing fixtures fly it: level flight at 150 m/s and 1,000 m (Plane355: gear up, the stability assist, the trimmed throttle), and a take-off roll
/// from the runway (Brakes357: the runway session, the stage press, full throttle). Each run prints its numbers and the crash record of the session
/// (<c>LastImpact</c>, <c>IsCrashed</c>); the assertions only require the runs to produce numbers.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class FarFlightTests : IDisposable
{
    /// <summary>The folders these tests load (plan 2335): every <c>[ModFact]</c> in this class names the same ones.</summary>
    internal static readonly string[] Needs = { "FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll" };

    private readonly ITestOutputHelper _out;

    public FarFlightTests(ITestOutputHelper o) => _out = o;

    public void Dispose() => ExternalModules.Provider = null;

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Far_level_flight_at_150_m_s() => Level(replaceAero: true);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Our_aero_level_flight_at_150_m_s() => Level(replaceAero: false);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Far_take_off_roll() => TakeOff(replaceAero: true);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Our_aero_take_off_roll() => TakeOff(replaceAero: false);

    private void Level(bool replaceAero)
    {
        var s = Create(replaceAero, altitudeMetres: 100_000);
        if (s is null) return;
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        s.StabilityAssistEnabled = true;
        Stage(s);
        // Gear up at height (Plane355.Make), then the level state at 1,000 m and 150 m/s, AoA 0.
        Place(s, 5800, 300, 0);
        s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, null!, DemoFreePlaySession.ActionToggleGear);
        for (var i = 0; i < 60 * 8; i++) { Place(s, 5800, 300, 0); s.Step(1.0 / 60); }
        Place(s, 1000, 150, 0);
        var aoas = new List<double>();
        var alts = new List<double>();
        var speeds = new List<double>();
        for (var i = 0; i < 60 * 60; i++)
        {
            var r = Read(s);
            var throttle = Math.Clamp(0.5 + (150 - r.Speed) * 0.05, 0, 1); // the pilot's throttle holds 150 m/s (the Plane355 rule, scaled)
            s.SetControls(new FlightControls(throttle, s.CurrentControls.Attitude, 0, 0, 0));
            s.Step(1.0 / 60);
            if (i % 60 == 59) _out.WriteLine($"t {(i + 1) / 60.0:F0} s: altitude {r.Alt:F1} m, speed {r.Speed:F1} m/s, AoA {r.Aoa:F2} deg, throttle {throttle:F2}");
            if (i >= 12 * 60) { aoas.Add(r.Aoa); alts.Add(r.Alt); speeds.Add(r.Speed); }
        }
        Report($"level flight at 150 m/s, 1,000 m, replace aero {replaceAero}", s);
        _out.WriteLine($"trim AoA (12 to 60 s mean) {aoas.Average():F2} deg; altitude {alts.Min():F1} .. {alts.Max():F1} m (range {alts.Max() - alts.Min():F1}); speed {speeds.Min():F1} .. {speeds.Max():F1} m/s");
        Assert.True(aoas.All(a => !double.IsNaN(a)), "the level flight produced NaN");
    }

    /// <summary>Plan 1824: the altitude the climb is flown to (absolute, above the 1,000 m start); the hold band is 10 % of it either side.</summary>
    private const double ClimbTarget = 1_300.0;

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Far_climb_then_hold_altitude() => ClimbHold(replaceAero: true);

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")]
    public void Our_aero_climb_then_hold_altitude() => ClimbHold(replaceAero: false);

    /// <summary>
    /// Plan 1824 and plan 1852: the level-flight start, then a pitch pilot flies to 1,300 m and holds it. The throttle holds 150 m/s as in
    /// <see cref="Level"/>. The stability assist is off (it cancels a sustained pitch input). The pilot is two loops: the outer turns the altitude
    /// error (plus the climb rate, and an integral for the trim offset) into a target pitch angle clamped to +-15 deg; the inner turns the pitch-angle
    /// error and the pitch rate into the elevator (PD). Tuned on our aero in a sim probe (plan 1852, <c>docs/plans/1852-far-climb-pilot.md</c>).
    /// Assertions: the craft reaches 1,300 m within 60 s, and is in the 10 % band (1,170 to 1,430 m) from 60 to 90 s.
    /// </summary>
    private void ClimbHold(bool replaceAero)
    {
        var s = Create(replaceAero, altitudeMetres: 100_000);
        if (s is null) return;
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        // The stability assist holds the nose at its trim and cancels a sustained stick (a 30 s nose-up input left the AoA at 3.3 deg), so the
        // pilot flies without it; the pitch loop is the pilot.
        s.StabilityAssistEnabled = false;
        Stage(s);
        Place(s, 5800, 300, 0);
        s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, null!, DemoFreePlaySession.ActionToggleGear);
        for (var i = 0; i < 60 * 8; i++) { Place(s, 5800, 300, 0); s.Step(1.0 / 60); }
        Place(s, 1000, 150, 0);
        // Gains (plan 1852): altitude 0.05 deg/m, climb 0.5 deg per m/s, integral 0.003 deg per m s (clamp 20,000 m s); pitch 0.5 elevator per deg,
        // pitch rate 0.05 elevator per deg/s; the elevator is clamped to the full stick, +-1. The pitch gain is 0.5 because FAR's climb holds a 2 deg
        // pitch error at 0.2 (the elevator it needs is the error times the gain); the integral 0.001 reached 1,300 m at 62 s on FAR.
        const double kh = 0.05, kv = 0.5, ki = 0.003, kt = 0.5, kq = 0.05;
        var integral = 0.0;
        double? reachedAt = null;
        var held = new List<double>();
        for (var i = 0; i < 90 * 60; i++)
        {
            var r = Read(s);
            var error = ClimbTarget - r.Alt;
            integral = Math.Clamp(integral + error / 60.0, -20_000, 20_000);
            var targetPitch = Math.Clamp(kh * error - kv * VerticalSpeed(s) + ki * integral, -15, 15);
            var pitch = PitchAngle(s);
            var noseUpRate = NoseUpRate(s);
            var stick = Math.Clamp(kt * (targetPitch - pitch) - kq * noseUpRate, -1.0, 1.0);
            var throttle = Math.Clamp(0.5 + (150 - r.Speed) * 0.05, 0, 1);
            s.SetControls(new FlightControls(throttle, s.CurrentControls.Attitude, -stick, 0, 0)); // FlightControls.PitchRate: positive = nose down
            s.Step(1.0 / 60);
            if (reachedAt is null && r.Alt >= ClimbTarget) reachedAt = i / 60.0;
            if (i >= 60 * 60) held.Add(r.Alt);
            if (i % 300 == 299) _out.WriteLine($"t {(i + 1) / 60.0:F0} s: altitude {r.Alt:F1} m, climb {VerticalSpeed(s):F2} m/s, speed {r.Speed:F1} m/s, AoA {r.Aoa:F2} deg, pitch {pitch:F2} deg (target {targetPitch:F2}), elevator {stick:F3}, throttle {throttle:F2}");
        }
        Report($"climb to {ClimbTarget:F0} m, replace aero {replaceAero}", s);
        var lo = ClimbTarget * 0.9;
        var hi = ClimbTarget * 1.1;
        _out.WriteLine($"reached {ClimbTarget:F0} m at {(reachedAt is double t ? t.ToString("F1") : "never")} s; hold 60 to 90 s: altitude {held.Min():F1} .. {held.Max():F1} m (band {lo:F0} .. {hi:F0})");
        Assert.True(reachedAt is double at && at <= 60.0, "the craft did not climb to 1,300 m within 60 s");
        Assert.True(held.All(a => a >= lo && a <= hi), "the craft did not hold the 10 % band from 60 to 90 s");
    }

    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")] public void Taps_far_assist_3() => Taps(true, true, 3, 0.15, 0.5, false);
    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")] public void Taps_far_assist_6_alternating() => Taps(true, true, 6, 0.15, 0.4, true);
    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")] public void Taps_far_noassist_3() => Taps(true, false, 3, 0.15, 0.5, false);
    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll")] public void Taps_ours_assist_3() => Taps(false, true, 3, 0.15, 0.5, false);

    /// <summary>Plan 2104: the stability assist's hold across the envelope (altitude x speed) under FAR or our aero: three taps, then hands off; and hands off alone.</summary>
    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll"), Trait("Tier", "Slow")] public void Envelope_far_assist() => Envelope(true);
    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll"), Trait("Tier", "Slow")] public void Envelope_ours_assist() => Envelope(false);

    /// <summary>Plan 2104: the throttle that holds the envelope point's speed (the plane would otherwise drift up to 430 m/s and the point would not be the one named).</summary>
    private static double SpeedHold(DemoFreePlaySession s, double v) => Math.Clamp(0.5 + (v - Read(s).Speed) * 0.05, 0, 1);

    /// <summary>The altitudes (m) and, per altitude, the speeds (m/s) of the envelope: the plane's flyable range (plan 2105 widened it to 12 km and 700 m/s; the points left out cannot be held, the plane breaks up or stalls).</summary>
    private static readonly (double Alt, double[] Speeds)[] EnvelopePoints =
    {
        (1000, new[] { 200.0, 300, 350, 400, 450 }),
        (2000, new[] { 200.0, 300, 350, 400, 450, 550 }),
        (5000, new[] { 200.0, 300, 350, 400, 450, 550, 700 }),
        (8000, new[] { 200.0, 300, 350, 400, 450, 550, 700 }),
        (12000, new[] { 300.0, 350, 400, 450, 550, 700 }),
    };

    /// <summary>One envelope run's numbers: the pitch rate during the taps, the largest rate in the 3 s after, late (6 s on), the settling time, the peak load factor and joint stress.</summary>
    private sealed record PointResult(double During, double After, double Late, double Settle, double PeakG, double PeakStress, int Breaks, bool Held, double EndSpeed, double EndAlt);

    private DemoFreePlaySession? NewEnvelopeSession(bool replaceAero)
    {
        var s = Create(replaceAero, altitudeMetres: 100_000);
        if (s is null) return null;
        s.StructuralStrengthOverride = 1000; // the limits raised: a point that would break must not end the sweep; the stress is read back as its true ratio
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        s.StabilityAssistEnabled = true;
        Stage(s);
        Place(s, 5800, 300, 0);
        s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, null!, DemoFreePlaySession.ActionToggleGear);
        for (var i = 0; i < 60 * 8; i++) { Place(s, 5800, 300, 0); s.Step(1.0 / 60); }
        return s;
    }

    /// <summary>Plan 2105: the point placed, settled 4 s, then the stick schedule (start, seconds, stick) flown for 14 s after the last tap (hands off 20 s when there are none).</summary>
    private PointResult RunPoint(DemoFreePlaySession s, double alt, double v, (double Start, double Seconds, double Stick)[] taps)
    {
        Place(s, alt, v, 2.0);
        for (var i = 0; i < 60 * 4; i++) { s.SetControls(new FlightControls(SpeedHold(s, v), s.CurrentControls.Attitude, 0, 0, 0)); s.Step(1.0 / 60); }
        s.ResetStressPeak();
        var breaks0 = s.StressBreakCount;
        double during = 0, after = 0, late = 0, lastAbove = 0, peakG = 0, peakStress = 0;
        var end = taps.Length == 0 ? 0.0 : taps.Max(t => t.Start + t.Seconds);
        var total = (int)((taps.Length == 0 ? 20 : end + 14) * 60);
        var minSpeed = double.MaxValue;
        for (var i = 0; i < total; i++)
        {
            var t = i / 60.0;
            var stick = 0.0;
            foreach (var tap in taps)
                if (t >= tap.Start && t < tap.Start + tap.Seconds) stick = tap.Stick;
            s.SetControls(new FlightControls(SpeedHold(s, v), s.CurrentControls.Attitude, stick, 0, 0));
            s.Step(1.0 / 60);
            minSpeed = Math.Min(minSpeed, Read(s).Speed);
            peakG = Math.Max(peakG, s.FeltG);
            peakStress = Math.Max(peakStress, s.StressWorstRatio * s.StructuralStrength); // the true ratio: the sweep runs with the limits raised, so a point that would break does not end the session
            var w = s.ControlFrame.Inverse.Rotate(s.AngularVelocity) * (180 / Math.PI);
            var m = Math.Max(Math.Abs(w.X), Math.Max(Math.Abs(w.Z), Math.Abs(w.Y)));
            if (t < end) during = Math.Max(during, Math.Abs(w.X));
            else if (t < end + 3) after = Math.Max(after, m);
            if (t >= end + 6) late = Math.Max(late, m);
            if (t >= end && m >= 1.0) lastAbove = t - end;
        }
        var rd = Read(s);
        // "Held": the plane stayed in the neighbourhood of the point (it flew on; above 12 km it cannot keep 700 m/s level and slows to about 560 while the run lasts, which still counts).
        var held = minSpeed > 0.5 * v && rd.Alt > 0.5 * alt;
        return new PointResult(during, after, late, lastAbove, peakG, peakStress, s.StressBreakCount - breaks0, held, rd.Speed, rd.Alt);
    }

    private static readonly (double, double, double)[] ThreeTaps = { (0, 0.15, -0.7854), (0.5, 0.15, -0.7854), (1.0, 0.15, -0.7854) };
    private static readonly (double, double, double)[] SmallTap = { (0, 0.1, -0.3) };
    private static readonly (double, double, double)[] OneTap = { (0, 0.15, -0.7854) };

    private void Envelope(bool replaceAero)
    {
        var s = NewEnvelopeSession(replaceAero);
        if (s is null) return;
        var worst = 0.0;
        var worstSettle = 0.0;
        // Plan 2105: modes: three full taps; no taps; one small tap (0.1 s at 0.3 of the stick, the owner's small adjustment).
        foreach (var (alt, speeds) in EnvelopePoints)
            foreach (var v in speeds)
                foreach (var mode in new[] { 3, 0, 1 })
                {
                    var r = RunPoint(s, alt, v, mode == 3 ? ThreeTaps : mode == 1 ? SmallTap : System.Array.Empty<(double, double, double)>());
                    _out.WriteLine($"FAR={replaceAero} alt {alt,5} v {v,3} mode {mode}: during {r.During,6:F1} | 0-3 s after {r.After,6:F1} | late {r.Late,6:F1} | settle {r.Settle,5:F1} s | peak g {r.PeakG:F2} stress {r.PeakStress:F2} | end v {r.EndSpeed:F0} h {r.EndAlt:F0} {(r.Held ? "" : "NOT HELD")}");
                    if (!r.Held) continue;
                    worst = Math.Max(worst, r.Late);
                    if (mode != 0) worstSettle = Math.Max(worstSettle, r.Settle);
                    if (alt == 12000 && v == 700 && mode == 1)
                        Assert.True(r.Settle <= 3.0 && r.Late < 1.0, $"12 km / 700 m/s small tap: settle {r.Settle:F1} s, late {r.Late:F1} deg/s");
                }
        _out.WriteLine($"worst late {worst:F2} deg/s, worst settling time {worstSettle:F1} s");
        Assert.True(worst < EnvelopeLateBound, $"worst late rate {worst:F1} deg/s");
        Assert.True(worstSettle <= EnvelopeSettleBound, $"worst settling time {worstSettle:F1} s");
    }

    /// <summary>
    /// Plan 2105 (owner): a second tap on the peak of an oscillation and the stresses become too much. At the high-q points a second same-direction tap 0.3 to 1.5 s after the
    /// first, against one tap on a settled plane. Reports the peak load factor, the joint stress and the pitch rate of each; the plane must not break.
    /// </summary>
    [ModFact("FerramAerospaceResearch", "ModularFlightIntegrator", "KSPCommunityFixes", "ModuleManager.4.2.3.dll"), Trait("Tier", "Slow")]
    public void Second_tap_at_the_peak_far()
    {
        var s = NewEnvelopeSession(true);
        if (s is null) return;
        foreach (var (alt, v) in new[] { (5000.0, 450.0), (8000.0, 400.0), (12000.0, 700.0) })
        {
            var single = RunPoint(s, alt, v, OneTap);
            _out.WriteLine($"alt {alt} v {v} single tap: rate {single.During:F1}/{single.After:F1} g {single.PeakG:F2} stress {single.PeakStress:F2} settle {single.Settle:F1} breaks {single.Breaks} {(single.Held ? "" : "NOT HELD")}");
            foreach (var gap in new[] { 0.3, 0.6, 0.9, 1.2, 1.5 })
            {
                var r = RunPoint(s, alt, v, new[] { (0.0, 0.15, -0.7854), (gap, 0.15, -0.7854) });
                _out.WriteLine($"alt {alt} v {v} second tap at {gap:F1} s: rate {r.During:F1}/{r.After:F1} g {r.PeakG:F2} stress {r.PeakStress:F2} settle {r.Settle:F1} breaks {r.Breaks} {(r.Held ? "" : "NOT HELD")}");
                // Before plan 2105 the tap at the peak of the ring raised the load by up to 48 % over one tap (12 km / 700 m/s at 0.3 s: 7.5 to 11.1 g); with the ring gone it is within 12 %.
                Assert.True(r.PeakG <= 1.15 * single.PeakG, $"alt {alt} v {v}: second tap at {gap} s peaked at {r.PeakG:F2} g against {single.PeakG:F2} g for one tap");
                Assert.True(r.PeakStress < 1.0 && r.Held, $"alt {alt} v {v}: second tap at {gap} s: stress {r.PeakStress:F2}, held {r.Held}");
            }
        }
    }

    // Plan 2105: the bounds of the envelope: the largest rate 6 s after the last tap, and the time from the last tap until every body rate stays under 1 deg/s (0.52 and 2.9 on 2105's sweep).
    private const double EnvelopeLateBound = 1.0;
    private const double EnvelopeSettleBound = 3.0;

    private void Taps(bool replaceAero, bool assist, int taps, double tapSeconds, double period, bool alternate)
    {
        var s = Create(replaceAero, altitudeMetres: 100_000);
        if (s is null) return;
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        s.StabilityAssistEnabled = assist;
        Stage(s);
        Place(s, 5800, 300, 0);
        s.ExecuteAction(DemoFreePlaySession.PrimaryVesselIndex, null!, DemoFreePlaySession.ActionToggleGear);
        for (var i = 0; i < 60 * 8; i++) { Place(s, 5800, 300, 0); s.Step(1.0 / 60); }
        Place(s, 2000, 350, 2.0);
        for (var i = 0; i < 60 * 4; i++) { s.SetControls(new FlightControls(0.5, s.CurrentControls.Attitude, 0, 0, 0)); s.Step(1.0 / 60); }
        var rates = new List<double>();
        var line = "";
        const double seconds = 45;
        for (var i = 0; i < (int)(seconds * 60); i++)
        {
            var t = i / 60.0;
            var stick = 0.0;
            for (var k = 0; k < taps; k++)
                if (t >= k * period && t < k * period + tapSeconds) stick = (alternate && k % 2 == 1 ? 1 : -1) * 0.7854;
            s.SetControls(new FlightControls(0.5, s.CurrentControls.Attitude, stick, 0, 0));
            s.Step(1.0 / 60);
            var q = NoseUpRate(s);
            rates.Add(q);
            if (i % 60 == 59) line += $"{(i + 1) / 60.0:F0}s q{q:F1} aoa{Read(s).Aoa:F1} v{Read(s).Speed:F0} h{Read(s).Alt:F0} | ";
        }
        var end = taps * period;
        double Peak(double from, double to) { double m = 0; for (var i = (int)(from * 60); i < Math.Min(rates.Count, (int)(to * 60)); i++) m = Math.Max(m, Math.Abs(rates[i])); return m; }
        var late = Peak(end + 6, end + 14);
        _out.WriteLine($"FAR={replaceAero} assist={assist} taps={taps}x{tapSeconds}/{period} alt={alternate}: peak q during {Peak(0, end):F2}, 0-3 s after {Peak(end, end + 3):F2}, 6-14 s after {late:F2}");
        _out.WriteLine(line);
        // Plan 2103: at 8 rad/s the hold rang bang-bang at +-65 deg/s for 18 s or without end.
        Assert.True(late < 3.0, $"pitch rate {late:F2} deg/s from 6 to 14 s after the last tap");
    }

    private void TakeOff(bool replaceAero)
    {
        var s = Create(replaceAero, altitudeMetres: null);
        if (s is null) return;
        for (var i = 0; i < 180; i++) s.Step(1.0 / 60); // Brakes357's runway session settles
        s.StabilityAssistEnabled = true;
        Stage(s);
        var start = Altitude(s);
        double? liftOff = null;
        var maxAltitude = 0.0;
        var pitch = 0.0;
        var stop = false;
        for (var i = 0; i < 120 * 60 && !stop; i++)
        {
            var speed = Read(s).Speed;
            if (liftOff is null && speed >= 70.0) pitch = 0.2; // the nose comes up at 70 m/s
            if (liftOff is not null && Altitude(s) - start > 2.0) pitch = 0.0; // released at 2 m: the nose drops if the pull goes on (ours: AoA 25 deg at 82 s)
            s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude, pitch, 0, 0));
            s.Step(1.0 / 60);
            var alt = Altitude(s) - start;
            if (liftOff is null && alt > 1.0) liftOff = Read(s).Speed;
            maxAltitude = Math.Max(maxAltitude, alt);
            if (i % 120 == 119) _out.WriteLine($"t {(i + 1) / 60.0:F0} s: altitude above the start {alt:F1} m, speed {Read(s).Speed:F1} m/s, AoA {Read(s).Aoa:F1} deg, pitch {pitch:F2}, crashed {s.IsCrashed}");
            if (s.IsCrashed) stop = true;
        }
        Report($"take-off roll, replace aero {replaceAero}", s);
        _out.WriteLine($"take-off speed {(liftOff is double v ? v.ToString("F1") : "none")} m/s; max altitude above the start {maxAltitude:F1} m; crashed {s.IsCrashed}");
    }

    /// <summary>The session's crash record, when there is one (the closing speed of the impact, the time, the sim's message).</summary>
    private void Report(string what, DemoFreePlaySession s)
    {
        _out.WriteLine($"{what}: loads applied {s.ExternalAeroApplied}, crashed {s.IsCrashed}, landed {s.IsLanded}");
        if (s.LastImpact is { } impact)
            _out.WriteLine($"impact: time {impact.Time:F2} s, closing speed {impact.Speed:F1} m/s, {impact.FormattedMessage}");
    }

    private static DemoFreePlaySession? Create(bool replaceAero, double? altitudeMetres)
    {
        if (AppDomain.CurrentDomain.GetAssemblies().Any(a => (System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(a)?.Name ?? "").StartsWith("modhost-", StringComparison.Ordinal)))
            return null; // run alone (other tests' mod contexts in the process)
        var corpus = ModTier.RootRequired(Needs);
        var provider = new NativeModuleProvider(corpus, FerramAerospaceFromDllTests.Folders, FerramAerospaceFromDllTests.PluginRootCopy(corpus));
        ExternalModules.Provider = provider;
        ExternalModules.ReplaceAerodynamics = replaceAero;
        var data = InstallData.Read(corpus);
        return FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = corpus, CraftPath = Path.Combine(corpus, "Ships", "SPH", "Aeris 4A.craft"), Data = data, SpawnOnPad = true, RequestRunway = true,
            AltitudeMetres = altitudeMetres ?? 100_000, // the request's default (Brakes357's runway session takes it too)
        }).Session;
    }

    private static void Stage(DemoFreePlaySession s)
    {
        s.SetControls(new FlightControls(0.3, s.CurrentControls.Attitude, 0, 0, 0, StageRequested: true));
        s.Step(1.0 / 60);
    }

    private readonly record struct Reading(double Speed, double Alt, double Aoa);

    /// <summary>Speed over the air, height above the equatorial radius, and the angle of attack from the cockpit's forward axis (Plane355.Read).</summary>
    private static Reading Read(DemoFreePlaySession s)
    {
        Assert.True(s.TryPrimaryPhys(out var ph, out var body));
        var vAir = ph.Velocity - Periapsis.Sim.Frames.BodyFixedFrame.SurfaceVelocity(ph.Position, body.RotationPeriod);
        var vc = s.ControlAttitude.Inverse.Rotate(vAir);
        var aoa = Math.Atan2(-vc.Y, vc.Z) * 180 / Math.PI;
        return new Reading(Norm(vAir), Norm(ph.Position) - body.EquatorialRadius!.Value, aoa);
    }

    /// <summary>Plan 1852: the vertical speed along the local up (m/s), the pitch angle (nose up, deg), the nose-up pitch rate (deg/s).</summary>
    private static double VerticalSpeed(DemoFreePlaySession s)
    {
        Assert.True(s.TryPrimaryPhys(out var ph, out _));
        return Vec3.Dot(ph.Velocity, ph.Position.Normalized);
    }

    private static double PitchAngle(DemoFreePlaySession s)
    {
        Assert.True(s.TryPrimaryPhys(out var ph, out _));
        var nose = s.ControlAttitude.Rotate(Vec3.UnitZ);
        return Math.Asin(Math.Clamp(Vec3.Dot(nose, ph.Position.Normalized), -1.0, 1.0)) * 180 / Math.PI;
    }

    private static double NoseUpRate(DemoFreePlaySession s)
    {
        var w = s.ControlFrame.Inverse.Rotate(s.AngularVelocity);
        return -w.X * 180 / Math.PI; // the body X rate is nose-down positive (as FlightControls.PitchRate)
    }

    private static double Altitude(DemoFreePlaySession s)
    {
        Assert.True(s.TryPrimaryPhys(out var ph, out var body));
        return Norm(ph.Position) - body.EquatorialRadius!.Value;
    }

    private static double Norm(Vec3 v) => Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);

    /// <summary>Place like Plane355.Place: prograde at the height and speed, wings level, pitched nose-up by the AoA.</summary>
    private static void Place(DemoFreePlaySession s, double alt, double speed, double aoaDeg)
    {
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var radius = body.EquatorialRadius!.Value;
        var theta = body.RotationAngleAt(s.UniversalTime);
        var here = Periapsis.Sim.Frames.BodyFixedFrame.FromInertial(phys.Position, theta);
        var up = here.Normalized;
        var north = (Vec3.UnitZ - up * Vec3.Dot(Vec3.UnitZ, up)).Normalized;
        var east = Vec3.Cross(north, up).Normalized;
        var vBf = east * speed;
        var position = Periapsis.Sim.Frames.BodyFixedFrame.ToInertial(up * (radius + alt), theta);
        var velocity = Periapsis.Sim.Frames.BodyFixedFrame.ToInertial(vBf, theta) + Periapsis.Sim.Frames.BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod);
        s.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, position, velocity, s.UniversalTime, phys.Mass));
        var nose = vBf.Normalized;
        var aim = FromTo(Vec3.UnitZ, nose);
        var wantedTop = (up - nose * Vec3.Dot(up, nose)).Normalized;
        var top = aim.Rotate(Vec3.UnitY);
        var roll = Math.Atan2(Vec3.Dot(Vec3.Cross(top, wantedTop), nose), Vec3.Dot(top, wantedTop));
        aim = (Quat.FromAxisAngle(nose, roll) * aim).Normalized;
        var att = (aim * s.ControlFrame.Inverse).Normalized;
        s.SetPrimaryAttitude((Quat.FromAxisAngle(Vec3.UnitZ, theta) * att).Normalized);
        var c = s.ControlAttitude;
        var axis = Vec3.Cross(c.Rotate(Vec3.UnitZ), c.Rotate(Vec3.UnitY));
        var turned = (Quat.FromAxisAngle(axis.Normalized, aoaDeg * Math.PI / 180) * c * s.ControlFrame.Inverse).Normalized;
        s.SetPrimaryAttitude(turned);
    }

    private static Quat FromTo(Vec3 a, Vec3 b)
    {
        a = a.Normalized;
        b = b.Normalized;
        var axis = Vec3.Cross(a, b);
        if (axis.SqrMagnitude < 1e-18) return Quat.Identity;
        return Quat.FromAxisAngle(axis.Normalized, Math.Acos(Math.Clamp(Vec3.Dot(a, b), -1.0, 1.0)));
    }
}
