// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 357: the stock Aeris 4A braking on its runway from touchdown speed (corpus-guarded).</summary>
public class Brakes357Tests
{
    private readonly ITestOutputHelper _out;
    public Brakes357Tests(ITestOutputHelper o) => _out = o;
    private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

    private static DemoFreePlaySession? RunwaySession()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null) return null;
        var craft = Path.Combine(root, "Ships", "SPH", "Aeris 4A.craft");
        if (!File.Exists(craft)) return null;
        var r = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craft,
            RequestRunway = true, SpawnOnPad = true,
        });
        var s = r.Session;
        for (var i = 0; i < 180; i++) s.Step(1.0 / 60);
        return s;
    }

    /// <summary>Brake from <paramref name="speed"/> along the nose; returns (distance, time, mean decel, peak decel).</summary>
    internal static (double Dist, double Time, double Mean, double Peak, double WheelLoadKN, double BrakeCapKN) Stop(DemoFreePlaySession s, double speed, bool print, ITestOutputHelper o)
    {
        Assert.True(s.TryPrimaryPhys(out var ph, out var body));
        var nose = s.ControlAttitude.Rotate(Vec3.UnitZ);
        var up = ph.Position.Normalized;
        var fwd = (nose - up * Vec3.Dot(nose, up)).Normalized;
        var v = fwd * speed + Sim.Frames.BodyFixedFrame.SurfaceVelocity(ph.Position, body.RotationPeriod);
        s.SetPrimaryPhysics(new PhysicsState(ph.DominantBodyId, ph.Position, v, s.UniversalTime, ph.Mass));
        s.SetControls(new FlightControls(0, s.CurrentControls.Attitude, 0, 0, 0, Brake: 1.0));
        double dist = 0, t = 0, peak = 0, last = speed, load = 0;
        Vec3 p0 = ph.Position;
        for (var i = 0; i < 60 * 60; i++)
        {
            s.Step(1.0 / 60);
            t += 1.0 / 60;
            Assert.True(s.TryPrimaryPhys(out var q, out _));
            var sp = (q.Velocity - Sim.Frames.BodyFixedFrame.SurfaceVelocity(q.Position, body.RotationPeriod)).Magnitude;
            peak = System.Math.Max(peak, (last - sp) * 60);
            if (print && i % 60 == 0) o.WriteLine($"t={t:F1} v={sp:F2}");
            dist += sp * (1.0 / 60);
            last = sp;
            if (sp < 0.3) break;
        }
        Assert.True(s.TryPrimaryPhys(out var e, out _));
        foreach (var c in s.ContactReadouts) load += c.LoadNewtons;
        return (dist, t, speed / t, peak, load / 1000, 0);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Aeris_stops_from_60_ms_on_the_runway()
    {
        var s = RunwaySession();
        Assert.NotNull(s);
        foreach (var c in s.ContactReadouts)
            _out.WriteLine($"wheel {c.PartId} {c.Kind} load {c.LoadNewtons:F0} N radius {c.RadiusMetres}");
        var (d, t, mean, peak, load, _) = Stop(s, 60, true, _out);
        _out.WriteLine(string.Create(Ci, $"60 m/s: distance {d:F1} m, time {t:F2} s, mean decel {mean:F2} m/s2, peak {peak:F2}, rest load {load:F1} kN"));
        Assert.True(t < 10 && d < 300, $"{d} m in {t} s");
    }

    [Fact]
    public void Low_speed_fade_is_zero_below_20_Pa_and_one_from_100_Pa()
    {
        Assert.Equal(0.0, Periapsis.Sim.Aero.ControlSurfaces.LowSpeedFade(0.0), 9);
        Assert.Equal(0.0, Periapsis.Sim.Aero.ControlSurfaces.LowSpeedFade(20.0), 9);
        Assert.Equal(0.5, Periapsis.Sim.Aero.ControlSurfaces.LowSpeedFade(60.0), 9);
        Assert.Equal(1.0, Periapsis.Sim.Aero.ControlSurfaces.LowSpeedFade(100.0), 9);
        Assert.Equal(1.0, Periapsis.Sim.Aero.ControlSurfaces.LowSpeedFade(5000.0), 9);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Aeris_at_rest_with_assist_does_not_flutter_its_surfaces_and_then_its_take_off_roll_moves_them_smoothly()
    {
        var s = RunwaySession();
        Assert.NotNull(s);
        s.StabilityAssistEnabled = true;
        // At rest first (merged from Aeris_at_rest_on_the_runway_with_assist_on_does_not_flutter_its_surfaces).
        {
            double restSum = 0, restPeak = 0; var restCount = 0;
            for (var i = 0; i < 600; i++)
            {
                s.Step(1.0 / 60);
                if (i < 60) continue;
                foreach (var d in s.ControlSurfaceDeflectionsRadians.Values) { restSum += d * d; restPeak = System.Math.Max(restPeak, System.Math.Abs(d)); restCount++; }
            }
            var restRms = System.Math.Sqrt(restSum / System.Math.Max(1, restCount)) * 180 / System.Math.PI;
            _out.WriteLine(string.Create(Ci, $"surfaces {s.ControlSurfaceDeflectionsRadians.Count}, rms {restRms:F4} deg, peak {restPeak * 180 / System.Math.PI:F4} deg, trim {s.AssistTrimTorque}"));
            Assert.True(restRms < 0.1);
        }
        s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude, 0, 0, 0, StageRequested: true));
        s.Step(1.0 / 60);
        double maxStep = 0, prev = 0, maxAbs = 0, speed = 0;
        for (var i = 0; i < 60 * 25; i++)
        {
            s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude, 0, 0, 0));
            s.Step(1.0 / 60);
            double sum = 0;
            foreach (var d in s.ControlSurfaceDeflectionsRadians.Values) sum += System.Math.Abs(d);
            if (i > 0) maxStep = System.Math.Max(maxStep, System.Math.Abs(sum - prev));
            maxAbs = System.Math.Max(maxAbs, sum);
            prev = sum;
            Assert.True(s.TryPrimaryPhys(out var q, out var body));
            speed = (q.Velocity - Sim.Frames.BodyFixedFrame.SurfaceVelocity(q.Position, body.RotationPeriod)).Magnitude;
        }
        _out.WriteLine(string.Create(Ci, $"roll: end speed {speed:F1} m/s, largest one-step change of summed deflection {maxStep * 180 / System.Math.PI:F3} deg, largest sum {maxAbs * 180 / System.Math.PI:F2} deg"));
        Assert.True(maxStep * 180 / System.Math.PI < 3.0);
    }
}
