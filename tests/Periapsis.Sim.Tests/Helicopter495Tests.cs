// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Robotics;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// plan 495: the stock helicopter's thrust against the throttle, measured with the rotors at the saved 460 rpm, 1 km up, in still air. The blade's lift curve is the install's own (the fan blade peaks at a
/// sine of the angle of attack of 0.08, 4.6 degrees; the argument is the same sine as the wing sets' default curve, whose keys sit at sin 15, 30 and 45 degrees), and a blade at pitch meets the air in its rotor's plane,
/// so its angle of attack is its pitch. The pins are what this measures, not an original reading (<c>[H]</c>).
/// </summary>
[Trait("Tier", "Install")]
public class Helicopter495Tests
{
    private readonly ITestOutputHelper _output;

    public Helicopter495Tests(ITestOutputHelper output) => _output = output;

    private static string? Root => Periapsis.Data.Tests.KspCorpus.InstallRoot;

    private static DemoFreePlaySession? StartAloft()
    {
        if (Root is not { } root)
            return null;
        var file = Directory.EnumerateFiles(root, "Val-Thopter.craft", SearchOption.AllDirectories).FirstOrDefault();
        if (file is null)
            return null;
        var request = new FlightSessionRequest { InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = file, SpawnOnPad = true, AltitudeMetres = 1000 };
        var s = FlightSessionBootstrap.Create(request).Session;
        for (var i = 0; i < 10; i++)
            s.Step(1.0 / 60);
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var theta = body.RotationAngleAt(s.UniversalTime);
        var up = BodyFixedFrame.FromInertial(phys.Position, theta).Normalized;
        var position = BodyFixedFrame.ToInertial(up * (body.EquatorialRadius!.Value + 1000), theta);
        s.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, position, BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod), s.UniversalTime, phys.Mass));
        s.SetPrimaryAttitude(Plane355.FromTo(Vec3.UnitZ, position.Normalized));
        s.StabilityAssistEnabled = false;
        s.Step(0.02);
        var next = new Dictionary<string, ServoState>(StringComparer.Ordinal);
        foreach (var (id, state) in s.World.Vessels[0].ServoStates!)
            next[id] = s.GetRotorInfo(0, id) is { } info ? state with { Omega = info.TargetRpm * 2 * System.Math.PI / 60.0 } : state;
        s.World.SetServoStates(0, next);
        return s;
    }

    [InstallFact]
    public void The_stock_helicopters_thrust_peaks_a_few_degrees_into_the_throttle_and_full_throttle_is_past_the_peak()
    {
        var s = StartAloft();
        if (s is null)
            return;
        var rotors = s.World.Vessels[0].AssemblyParts!.Where(p => s.ServoParts.IsRotor(p.PartName)).Select(p => p.PartInstanceId).ToList();
        Assert.True(s.TryPrimaryPhys(out var phys, out _));
        var weight = phys.Mass * 9.81;
        var thrust = new Dictionary<double, double>();
        foreach (var throttle in new[] { 0.02, 0.05, 0.1, 0.2, 1.0 })
        {
            s.SetControls(new FlightControls(throttle, s.CurrentControls.Attitude));
            for (var i = 0; i < 10; i++)
                s.Step(0.02);
            var total = rotors.Sum(id => s.GetRotorInfo(0, id)!.Value.Thrust);
            thrust[throttle] = total;
            _output.WriteLine($"throttle {throttle:0.00}: {total:0} N, {total / weight:0.00} of the weight");
        }
        // The 5 percent throttle (a play head of a quarter of a second of the saved 5 s, about 5 degrees of pitch) is at the lift peak: well over the weight.
        Assert.True(thrust[0.05] > 1.5 * weight, $"{thrust[0.05]:0} N against {weight:0}");
        Assert.True(thrust[0.05] > thrust[0.02] && thrust[0.05] > thrust[0.2]);
        // Full throttle is the saved 20 degrees of the KAL, past the peak: the blades give most of the weight, not all of it.
        Assert.InRange(thrust[1.0] / weight, 0.6, 1.0);
    }
}
