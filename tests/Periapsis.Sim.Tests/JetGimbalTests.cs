// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Globalization;
using System.IO;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 2112: a jet engine with a <c>ModuleGimbal</c> (the stock J-404) swings its nozzle and makes the torque, as a rocket's does.</summary>
[Trait("Tier", "Slow")]
public class JetGimbalTests
{
    private readonly ITestOutputHelper _out;
    public JetGimbalTests(ITestOutputHelper o) => _out = o;
    private static readonly CultureInfo Ci = CultureInfo.InvariantCulture;

    private static DemoFreePlaySession? Make(string craftName)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null) return null;
        var craft = Path.Combine(root, "Ships", "SPH", craftName + ".craft");
        if (!File.Exists(craft)) return null;
        var r = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = craft,
            RequestRunway = true, SpawnOnPad = true, AltitudeMetres = 100_000,
        });
        var s = r.Session;
        for (var i = 0; i < 30; i++) s.Step(1.0 / 60);
        return s;
    }

    /// <summary>Flies the Thunderbird (one J-404, gimbal 10 degrees, 8 deg/s) at 3 km / 200 m/s, the stick held from 1 s; returns the largest nozzle angles (rad) and gimbal torque (N m) seen.</summary>
    private (double Pitch, double Yaw, double TorqueX, double TorqueY, double Thrust) FlyHeld(bool assist, double pitchStick, double yawStick)
    {
        var s = Make("Thunderbird");
        Assert.NotNull(s);
        s.StabilityAssistEnabled = assist;
        s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude, 0, 0, 0, StageRequested: true));
        s.Step(1.0 / 60);
        double maxPitch = 0, maxYaw = 0, tx = 0, ty = 0, thrust = 0;
        for (var i = 0; i < 180; i++)
        {
            Plane355.Place(s, 3000, 200, 0);
            s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude, i < 60 ? 0 : pitchStick, i < 60 ? 0 : yawStick, 0));
            s.Step(1.0 / 60);
            var v = s.CaptureFrame().Vessels[DemoFreePlaySession.PrimaryVesselIndex];
            maxPitch = System.Math.Max(maxPitch, System.Math.Abs(v.GimbalPitchRadians));
            maxYaw = System.Math.Max(maxYaw, System.Math.Abs(v.GimbalYawRadians));
            if (v.ForceSnapshot is { } f)
            {
                // The snapshot's torque is in the body frame (a plane's control frame is turned from it), so the size is what is read.
                tx = System.Math.Max(tx, f.GimbalTorque.Magnitude);
                ty = tx;
            }
            thrust = System.Math.Max(thrust, s.ThrustForceNewtons);
        }
        _out.WriteLine(string.Format(Ci, "assist {0}: pitch stick {1} yaw stick {2}: nozzle pitch {3:F2} deg, yaw {4:F2} deg, gimbal torque x {5:F0} y {6:F0} N m, thrust {7:F0} N",
            assist, pitchStick, yawStick, maxPitch * 180 / System.Math.PI, maxYaw * 180 / System.Math.PI, tx, ty, thrust));
        return (maxPitch, maxYaw, tx, ty, thrust);
    }

    [InstallFact]
    public void Stock_jet_with_a_gimbal_swings_its_nozzle_to_the_limit_under_a_pitch_stick_with_the_assist_on_and_off()
    {
        // Plan 2112: the J-404's ModuleGimbal (range 10, 8 deg/s) is a gimbal like a rocket's: the sim deflects the thrust and makes the torque on a plane too.
        foreach (var assist in new[] { true, false })
        {
            var r = FlyHeld(assist, 1.0, 0);
            Assert.InRange(r.Pitch * 180 / System.Math.PI, 9.0, 10.0 + 1e-6);
            Assert.True(r.TorqueX > 1_000.0, $"assist {assist}: the nozzle swung but made no torque ({r.TorqueX:F0} N m)");
            Assert.True(r.Thrust > 50_000.0, $"the engine did not burn ({r.Thrust:F0} N)");
        }
    }

    [InstallFact]
    public void Stock_jet_with_a_gimbal_swings_its_nozzle_under_a_yaw_stick()
    {
        var r = FlyHeld(true, 0, 1.0);
        Assert.InRange(r.Yaw * 180 / System.Math.PI, 5.0, 10.0 + 1e-6);
        Assert.True(r.TorqueY > 1_000.0, $"the nozzle swung but made no yaw torque ({r.TorqueY:F0} N m)");
    }

    [Fact]
    public void A_pitch_only_mount_has_pitch_authority_and_no_yaw_authority()
    {
        // Plan 2112: B9's F119 (gimbalRange 0, gimbalRangeXP 20): the pitch half-range alone. A mount's capacity per axis is thrust x arm x sin(that axis's half-range).
        var mount = new FlightControls.GimbalMount(new Vec3(0, 0, -5), 20.0 * System.Math.PI / 180.0, 100_000.0, 0.0, -1, 20.0 * System.Math.PI / 180.0, 0.0);
        Assert.Equal(20.0 * System.Math.PI / 180.0, mount.PitchCone, 12);
        Assert.Equal(0.0, mount.YawCone, 12);
        var ctl = new FlightControls(1.0, Quat.Identity, PitchRate: 1.0, YawRate: 1.0);
        var result = FlightControls.ControlTorque(ctl, new AttitudeState(Quat.Identity, Vec3.Zero), momentOfInertia: 5_000.0, reactionWheelTorque: default, rcsThrusters: null, rcsEnabled: false, gimbalMounts: new[] { mount }, throttle: 1.0);
        Assert.True(System.Math.Abs(result.GimbalTorque.X) > 1_000.0, $"no pitch torque ({result.GimbalTorque.X})");
        Assert.True(System.Math.Abs(result.GimbalTorque.Y) < 1e-6, $"a pitch-only nozzle made yaw torque ({result.GimbalTorque.Y})");
        Assert.True(System.Math.Abs(result.GimbalPitchRadians) > 1e-3);
        Assert.Equal(0.0, result.GimbalYawRadians, 12);
    }
}
