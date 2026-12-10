// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 355: how the stock <c>Aeris 4A</c> handles, measured on the shared sim with the reference install (corpus-guarded: each test
/// returns when there is none). 300 m/s at 5.8 km on the home body, gear up, engines staged, the throttle trimmed to hold the speed.
/// Control-frame axes: +Z nose, +Y up, +X the pilot's left. AoA is measured from the cockpit's forward axis.
/// </summary>
[Trait("Tier", "Slow")]
public class PlaneHandling355Tests
{
    private readonly ITestOutputHelper _out;
    public PlaneHandling355Tests(ITestOutputHelper o) => _out = o;
    private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

    internal static Vec3 Com(IReadOnlyList<CraftAssemblyPart> parts)
    {
        Vec3 sum = Vec3.Zero; double m = 0;
        foreach (var p in parts) { var w = p.MassKg ?? 0; sum += p.MassPoint * w; m += w; }
        return sum / m;
    }

    /// <summary>State readout: speed, altitude, vertical speed, AoA, sideslip, pitch rate (deg/s, nose DOWN positive), yaw rate.</summary>
    internal readonly record struct Reading(double Speed, double Alt, double Vs, double Aoa, double Beta, double PitchRate, double YawRate);

    internal static Reading Read(DemoFreePlaySession s)
    {
        Assert.True(s.TryPrimaryPhys(out var ph, out var body));
        var vAir = ph.Velocity - Sim.Frames.BodyFixedFrame.SurfaceVelocity(ph.Position, body.RotationPeriod);
        var up = ph.Position.Normalized;
        var c = s.ControlAttitude;
        var vc = c.Inverse.Rotate(vAir);
        var aoa = System.Math.Atan2(-vc.Y, vc.Z) * 180 / System.Math.PI;
        var beta = System.Math.Atan2(vc.X, vc.Z) * 180 / System.Math.PI;
        var w = s.ControlFrame.Inverse.Rotate(s.AngularVelocity);
        return new Reading(vAir.Magnitude, ph.Position.Magnitude - body.EquatorialRadius!.Value, Vec3.Dot(ph.Velocity, up), aoa, beta,
            w.X * 180 / System.Math.PI, w.Y * 180 / System.Math.PI);
    }

    internal static double PitchAngle(DemoFreePlaySession s)
    {
        Assert.True(s.TryPrimaryPhys(out var ph, out _));
        var nose = s.ControlAttitude.Rotate(Vec3.UnitZ);
        return System.Math.Asin(Vec3.Dot(nose, ph.Position.Normalized)) * 180 / System.Math.PI;
    }

    private static void Stage(DemoFreePlaySession s)
    {
        s.SetControls(new FlightControls(0.3, s.CurrentControls.Attitude, 0, 0, 0, StageRequested: true));
        s.Step(1.0 / 60);
    }

    private static void Fly(DemoFreePlaySession s, double stick = 0, double yaw = 0)
    {
        s.SetControls(new FlightControls(0.3, s.CurrentControls.Attitude, stick, yaw, 0));
        s.Step(1.0 / 60);
    }

    private static DemoFreePlaySession? Fresh(bool assist, double aoa, double beta = 0)
    {
        var s = Plane355.Make();
        if (s is null) return null;
        s.StabilityAssistEnabled = assist;
        Stage(s);
        Plane355.PlaceSideslip(s, 5800, 300, aoa, beta);
        return s;
    }

    // -----------------------------------------------------------------------------------------------------
    // Geometry against the owner's picture of the reference SPH (docs/plans/355-plane-handling.md section 2)
    // -----------------------------------------------------------------------------------------------------

    [InstallFact]
    public void Centre_of_mass_and_centre_of_lift_sit_where_the_reference_editor_shows_them()
    {
        var s = Plane355.Make();
        Assert.NotNull(s);
        s.CaptureDragBreakdown = true;
        var kInv = s.ControlFrame.Inverse;
        var parts = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!;
        var com = Com(parts);

        // Distance from the centre of mass forward to the canards (the white winglets): 3.7 to 3.9 m in the picture at 125 to 130 px/m.
        var canard = parts.First(p => p.PartName == "R8winglet");
        var toCanard = kInv.Rotate(CraftAssembly.AssemblyToBodyPosition(canard.MassPoint - com)).Z;
        // Distance from the centre of mass back to the vertical tail (delta.small): about 3.0 m in the picture.
        var fin = parts.First(p => p.PartName == "delta_small");
        var toFin = -kInv.Rotate(CraftAssembly.AssemblyToBodyPosition(fin.MassPoint - com)).Z;

        // Centre of lift along the nose axis, behind the centre of mass, with the flow along the cockpit axis (the editor's own case).
        Plane355.Place(s, 5800, 300, 0);
        s.Step(0.02);
        double lift = 0, moment = 0;
        foreach (var p in s.LastDragBreakdown)
        {
            lift += kInv.Rotate(p.SurfaceForce + p.CubeForce).Y;
            moment += -kInv.Rotate(p.SurfaceTorque + p.CubeTorque).X;
        }
        var behindAtZero = -moment / lift;   // pitch moment is nose up positive, so a lift behind the CoM gives a negative moment

        Plane355.Place(s, 5800, 300, 3);
        s.Step(0.02);
        double lift3 = 0, moment3 = 0;
        foreach (var p in s.LastDragBreakdown)
        {
            lift3 += kInv.Rotate(p.SurfaceForce + p.CubeForce).Y;
            moment3 += -kInv.Rotate(p.SurfaceTorque + p.CubeTorque).X;
        }
        var behindAtThree = -moment3 / lift3;
        var neutralPoint = -(moment3 - moment) / (lift3 - lift);

        _out.WriteLine(string.Format(Ci, "centre of mass to canard {0:F2} m (picture 3.7 to 3.9), to vertical tail {1:F2} m (picture 3.0); centre of lift behind the CoM at AoA 0 {2:F2} m (picture 0.84), at 3 deg {3:F2} m; neutral point {4:F2} m behind",
            toCanard, toFin, behindAtZero, behindAtThree, neutralPoint));
        Assert.InRange(toCanard, 3.4, 4.3);
        Assert.InRange(toFin, 2.7, 3.4);
        Assert.InRange(behindAtZero, 0.65, 1.05);
        // Stable: the neutral point is behind the centre of mass.
        Assert.True(neutralPoint > 0.2, $"neutral point {neutralPoint:F2} m behind the centre of mass");
    }

    [InstallFact]
    public void Whole_craft_lift_still_matches_the_reference_readings()
    {
        var s = Plane355.Make();
        Assert.NotNull(s);
        s.CaptureDragBreakdown = true;
        var kInv = s.ControlFrame.Inverse;
        // OBS-2026-10-11 section 4.2, 160 m/s at 500 m: whole-vessel lift (N). Within 15 % (the AoA 0 reading is the loosest, +8.5 %).
        foreach (var (aoa, want) in new[] { (0.0, 53111.0), (3.0, 210629.0), (7.0, 434116.0), (10.0, 608196.0) })
        {
            Plane355.Place(s, 500, 160, aoa);
            s.Step(0.02);
            Assert.True(s.TryPrimaryPhys(out var ph, out var body));
            var vAir = ph.Velocity - Sim.Frames.BodyFixedFrame.SurfaceVelocity(ph.Position, body.RotationPeriod);
            var up = Vec3.Cross(vAir.Normalized, Vec3.Cross(s.ControlAttitude.Rotate(Vec3.UnitY), vAir.Normalized)).Normalized;
            double lift = 0;
            foreach (var p in s.LastDragBreakdown)
                lift += Vec3.Dot(s.EffectiveAttitude.Rotate(p.SurfaceForce + p.CubeForce), up);
            _out.WriteLine(string.Format(Ci, "AoA {0}: lift {1:F0} N, reference {2:F0}, ratio {3:F3}", aoa, lift, want, lift / want));
            Assert.InRange(lift / want, 0.9, 1.15);
        }
    }

    [InstallFact]
    public void The_scalar_inertia_is_not_smaller_than_the_pitch_inertia_of_the_parts()
    {
        var s = Plane355.Make();
        Assert.NotNull(s);
        var f = typeof(DemoFreePlaySession).GetField("_partExtentsByPartName", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var ext = (IReadOnlyDictionary<string, Periapsis.Data.Parts.DragCube>)f.GetValue(s)!;
        var kInv = s.ControlFrame.Inverse;
        var parts = s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].AssemblyParts!;
        var com = Com(parts);
        double ix = 0, iy = 0, iz = 0;
        foreach (var p in parts)
        {
            var m = p.MassKg ?? 0;
            var r = kInv.Rotate(CraftAssembly.AssemblyToBodyPosition(p.MassPoint - com));
            ix += m * (r.Y * r.Y + r.Z * r.Z); iy += m * (r.X * r.X + r.Z * r.Z); iz += m * (r.X * r.X + r.Y * r.Y);
            if (!ext.TryGetValue(p.PartName, out var cube)) continue;
            var e = cube.Extent;
            Vec3 Axis(Vec3 a) => kInv.Rotate(CraftAssembly.AssemblyToBodyPosition(p.LocalPose.Rotation.Rotate(a)));
            var ax = Axis(Vec3.UnitX); var ay = Axis(Vec3.UnitY); var az = Axis(Vec3.UnitZ);
            double Ext(Func<Vec3, double> c) => System.Math.Abs(c(ax)) * e.X + System.Math.Abs(c(ay)) * e.Y + System.Math.Abs(c(az)) * e.Z;
            double a0 = Ext(v => v.X), b0 = Ext(v => v.Y), c0 = Ext(v => v.Z);
            ix += m / 12 * (b0 * b0 + c0 * c0); iy += m / 12 * (a0 * a0 + c0 * c0); iz += m / 12 * (a0 * a0 + b0 * b0);
        }
        var scalar = double.Parse(s.DescribeMassProperties().Split((char)10)[0].Split("inertia=")[1].Split(' ')[0], Ci);
        _out.WriteLine(string.Format(Ci, "scalar inertia {0:F0}; tensor from part masses and boxes: pitch {1:F0}, yaw {2:F0}, roll {3:F0} kg m2", scalar, ix, iy, iz));
        // The scalar (half the trace) is above the pitch inertia, close to the yaw inertia, and several times the roll inertia: it is not
        // what makes the plane feel light in pitch.
        Assert.True(scalar > ix, "the scalar is at least the pitch inertia");
        Assert.InRange(scalar / iy, 0.9, 1.1);
        Assert.True(scalar > 3 * iz, "roll inertia is much smaller than the scalar");
    }

    // -----------------------------------------------------------------------------------------------------
    // Acceptance (1): the stick centred, cruise holds altitude
    // -----------------------------------------------------------------------------------------------------

    [InstallTheory]
    [InlineData(1.0, 4.1)]
    [InlineData(0.1, 2.4)]
    public void With_the_stick_centred_and_assist_on_cruise_holds_altitude(double fuel, double startAoa)
    {
        var s = Plane355.Make();
        Assert.NotNull(s);
        Plane355.SetFuel(s, fuel);
        s.StabilityAssistEnabled = true;
        Stage(s);
        Plane355.Place(s, 5800, 300, startAoa);
        double maxVs = -1e9, minVs = 1e9;
        for (var step = 0; step < 60 * 72; step++)
        {
            var r = Read(s);
            var throttle = System.Math.Clamp(0.5 + (300 - r.Speed) * 0.05, 0, 1);   // the pilot's throttle holds 300 m/s
            s.SetControls(new FlightControls(throttle, s.CurrentControls.Attitude, 0, 0, 0));
            s.Step(1.0 / 60);
            if (step >= 12 * 60) { maxVs = System.Math.Max(maxVs, r.Vs); minVs = System.Math.Min(minVs, r.Vs); }
        }
        _out.WriteLine(string.Format(Ci, "fuel {0}: vertical speed over 60 s (after a 12 s settle) {1:F1} .. {2:F1} m/s", fuel, minVs, maxVs));
        Assert.InRange(maxVs, -5.0, 5.0);
        Assert.InRange(minVs, -5.0, 5.0);
    }

    [InstallFact]
    public void Without_assist_the_trim_is_set_by_the_geometry_and_needs_a_fifth_of_the_stick()
    {
        var s = Plane355.Make();
        Assert.NotNull(s);
        s.StabilityAssistEnabled = false;
        // Hands off: the nose settles where the pitch moment is zero, below the angle that lifts the weight.
        Plane355.Place(s, 5800, 300, 0.0);
        for (var i = 0; i < 60 * 8; i++) Fly(s);
        var trimAoa = Read(s).Aoa;
        _out.WriteLine(string.Format(Ci, "hands off, assist off: the nose settles at AoA {0:F2} deg (level flight at 300 m/s needs about 4.1)", trimAoa));
        Assert.InRange(trimAoa, -2.0, -0.5);

        // A fifth of the stick back holds about the level angle.
        Plane355.Place(s, 5800, 300, 4.1);
        double lastAoa = 0;
        for (var i = 0; i < 60 * 8; i++) { Fly(s, stick: -0.2 * 0.7854); lastAoa = Read(s).Aoa; }
        _out.WriteLine(string.Format(Ci, "20 % back stick settles at AoA {0:F2} deg", lastAoa));
        Assert.InRange(lastAoa, 3.0, 5.6);
    }

    // -----------------------------------------------------------------------------------------------------
    // Acceptance (2): a sharp full elevator input settles without a bounce
    // -----------------------------------------------------------------------------------------------------

    [InstallFact]
    public void A_sharp_full_elevator_pulse_settles_with_a_slight_overshoot()
    {
        var s = Fresh(assist: true, aoa: 4.1);
        Assert.NotNull(s);
        for (var i = 0; i < 60 * 4; i++) Fly(s);
        double release = 0, highest = -99, lowest = 99, aoaMinLate = 99, aoaFinal = 0;
        for (var step = 0; step < 60 * 10; step++)
        {
            var t = step / 60.0;
            Fly(s, stick: t < 0.5 ? -0.7854 : 0.0);   // full back stick for half a second
            var r = Read(s); var pitch = PitchAngle(s);
            if (step == 30) release = pitch;
            if (t > 0.5) { highest = System.Math.Max(highest, pitch); lowest = System.Math.Min(lowest, pitch); }
            if (t > 3) aoaMinLate = System.Math.Min(aoaMinLate, r.Aoa);
            aoaFinal = r.Aoa;
        }
        _out.WriteLine(string.Format(Ci, "assist on: pitch at release {0:F1}, highest after release {1:F1} (beyond release {2:F1} deg), lowest after {3:F1}; AoA after 3 s: lowest {4:F1}, at 10 s {5:F1}",
            release, highest, highest - release, lowest, aoaMinLate, aoaFinal));
        // The nose carries on past the release attitude by what its rate allows the surfaces to brake: about 2.5 degrees of a 14 degree pull.
        Assert.True(highest - release < 3.5, $"overshoot beyond the release attitude {highest - release:F1} deg");
        // And does not swing back below the held attitude by more than the trim takes to build (seconds, not a second oscillation).
        Assert.True(release - lowest < 7.0, $"sag below the held attitude {release - lowest:F1} deg");
        // The angle of attack decays monotonically to its settled value: no bounce.
        Assert.True(System.Math.Abs(aoaFinal - aoaMinLate) < 0.5, $"AoA settles: min after 3 s {aoaMinLate:F2}, at 10 s {aoaFinal:F2}");
    }

    [InstallFact]
    public void Without_assist_the_free_short_period_response_is_damped()
    {
        var s = Plane355.Make();
        Assert.NotNull(s);
        s.StabilityAssistEnabled = false;
        Plane355.Place(s, 5800, 300, -1.2 + 6.0);
        var samples = new List<double>();
        for (var step = 0; step < 60 * 5; step++) { Fly(s); samples.Add(Read(s).Aoa); }
        var extrema = new List<(double T, double Aoa)>();
        for (var i = 1; i < samples.Count - 1; i++)
            if ((samples[i] > samples[i - 1] && samples[i] >= samples[i + 1]) || (samples[i] < samples[i - 1] && samples[i] <= samples[i + 1]))
                extrema.Add((i / 60.0, samples[i]));
        Assert.True(extrema.Count >= 3);
        var settled = -1.2;
        var a1 = System.Math.Abs(extrema[0].Aoa - settled); var a3 = System.Math.Abs(extrema[2].Aoa - settled);
        var period = extrema[2].T - extrema[0].T;
        var delta = System.Math.Log(a1 / a3);
        var zeta = delta / System.Math.Sqrt(4 * System.Math.PI * System.Math.PI + delta * delta);
        _out.WriteLine(string.Format(Ci, "assist off: short-period period {0:F2} s, damping ratio {1:F2}", period, zeta));
        Assert.InRange(period, 1.7, 2.6);
        Assert.True(zeta > 0.2, $"damping ratio {zeta:F2}");
    }

    // -----------------------------------------------------------------------------------------------------
    // Acceptance (3): a sideslip disturbance weathervanes back within a few seconds
    // -----------------------------------------------------------------------------------------------------

    [InstallTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_sideslip_disturbance_weathervanes_back_within_a_few_seconds(bool assist)
    {
        var s = Fresh(assist, aoa: 4.1, beta: 5.0);
        Assert.NotNull(s);
        double worstLate = 0;
        var line = "";
        for (var step = 0; step < 60 * 10; step++)
        {
            Fly(s);
            var b = Read(s).Beta;
            var t = (step + 1) / 60.0;
            if (step % 30 == 29) line += string.Format(Ci, "{0:F1}s:{1:F1} ", t, b);
            if (t > 3.5) worstLate = System.Math.Max(worstLate, System.Math.Abs(b));
        }
        _out.WriteLine($"assist {assist}: sideslip from 5 degrees: {line}");
        // Within 3.5 s the sideslip is inside a degree and stays there (assist off: it rings once or twice first).
        Assert.True(worstLate <= 1.0, $"sideslip after 3.5 s {worstLate:F2} deg");
    }

    [InstallFact]
    public void With_assist_on_the_sideslip_does_not_swing_through_the_airflow()
    {
        var s = Fresh(assist: true, aoa: 4.1, beta: 5.0);
        Assert.NotNull(s);
        double first = 0, opposite = 0;
        for (var step = 0; step < 60 * 10; step++)
        {
            Fly(s);
            var b = Read(s).Beta;
            if (step == 5) first = b;
            if (step > 5 && b * first < 0) opposite = System.Math.Max(opposite, System.Math.Abs(b));
        }
        _out.WriteLine($"assist on: sideslip first {first:F1}, largest on the other side {opposite:F2} deg");
        // About a degree past the airflow is accepted (owner, 2026-11-29): the stiffer hold of plan 2062 swings a plane
        // 1.09 degrees through; 0.3 was the aim before it. 1.25 keeps a margin and still catches a real swing.
        Assert.True(opposite < 1.25, $"overshoot through the airflow {opposite:F2} deg");
    }
}
