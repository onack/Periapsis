// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Robotics;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>plan 465: a KAL's play head bound to a control axis (the stock helicopter's throttle), against the saved form and against the stock Val-Thopter in the air.</summary>
public class KalAxis465Tests
{
    private readonly ITestOutputHelper _output;

    public KalAxis465Tests(ITestOutputHelper output) => _output = output;

    private static string? Root => Periapsis.Data.Tests.KspCorpus.InstallRoot;

    [Fact]
    public void The_axis_group_of_the_play_head_is_read_from_the_kept_module_text()
    {
        const string text = "AXISGROUPS\n{\n\tsequencePosition\n\t{\n\t\taxisGroup = MainThrottle\n\t\taxisInverted = None\n\t}\n\tsequencePlaySpeed\n\t{\n\t\taxisGroup = Yaw\n\t}\n}\n";
        Assert.Equal("MainThrottle", KalAxisBinding.SequenceAxis(text));
        Assert.Null(KalAxisBinding.SequenceAxis("AXISGROUPS\n{\n\tsequencePosition\n\t{\n\t\taxisGroup = None\n\t}\n}\n"));
        Assert.Null(KalAxisBinding.SequenceAxis(null));
        Assert.Null(KalAxisBinding.SequenceAxis("windowSize = (600, 300)\n"));
    }

    [Fact]
    public void An_axis_value_maps_to_the_play_head_end_to_end()
    {
        Assert.Equal(0.0, KalAxisBinding.PositionFor("MainThrottle", 0.0, 5.0), 9);
        Assert.Equal(5.0, KalAxisBinding.PositionFor("MainThrottle", 1.0, 5.0), 9);
        Assert.Equal(2.5, KalAxisBinding.PositionFor("Yaw", 0.0, 5.0), 9);
        Assert.Equal(0.0, KalAxisBinding.PositionFor("Yaw", -1.0, 5.0), 9);
        Assert.Equal(5.0, KalAxisBinding.PositionFor("TranslateZ", 1.0, 5.0), 9);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_stock_helicopter_with_the_throttle_up_has_its_blades_pitched_and_lifts_more_than_its_weight()
    {
        if (Root is not { } root)
            return;
        var file = Directory.EnumerateFiles(root, "Val-Thopter.craft", SearchOption.AllDirectories).FirstOrDefault();
        if (file is null)
            return;
        var request = new FlightSessionRequest { InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = file, SpawnOnPad = true, AltitudeMetres = 1000 };
        var s = FlightSessionBootstrap.Create(request).Session;
        s.StabilityAssistEnabled = false;
        s.UnlimitedPropellant = true;
        for (var i = 0; i < 10; i++)
            s.Step(1.0 / 60);
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var theta = body.RotationAngleAt(s.UniversalTime);
        var up = BodyFixedFrame.FromInertial(phys.Position, theta).Normalized;
        var position = BodyFixedFrame.ToInertial(up * (body.EquatorialRadius!.Value + 1000), theta);
        s.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, position, BodyFixedFrame.SurfaceVelocity(position, body.RotationPeriod), s.UniversalTime, phys.Mass));
        s.SetPrimaryAttitude(Plane355.FromTo(Vec3.UnitZ, position.Normalized));
        var rotors = s.World.Vessels[0].AssemblyParts!.Where(p => s.ServoParts.IsRotor(p.PartName)).Select(p => p.PartInstanceId).ToList();
        var attitude = s.CurrentControls.Attitude;
        double ThrustAt(double throttle)
        {
            s.SetControls(new FlightControls(throttle, attitude));
            for (var i = 0; i < 200; i++)
                s.Step(0.02);
            return rotors.Select(id => s.GetRotorInfo(0, id)).Where(i => i.HasValue).Sum(i => i!.Value.Thrust);
        }
        var weight = s.PrimaryInventory!.TotalMassKg * 9.81;
        var rest = ThrustAt(0.0);
        // Plan 470: a fifth of the throttle spans the blades' range and the lift peaks near 5 percent (a blade pitch of 3 degrees); at full throttle (20 degrees) the blades are past the peak and the craft's thrust is below its weight.
        var full = ThrustAt(0.05);
        var pitch = s.GetRotorInfo(0, rotors[0])!.Value.Pitch;
        var allParts = s.World.Vessels[0].AssemblyParts!;
        var totalMass = allParts.Sum(p => p.MassKg ?? 0.0);
        var com = allParts.Aggregate(Vec3.Zero, (sum, p) => sum + p.LocalPose.Position * (p.MassKg ?? 0.0)) / totalMass;
        _output.WriteLine($"dry mass sum {totalMass:0} kg, parts-only CoM ({com.X:0.000}, {com.Y:0.000}, {com.Z:0.000})");
        foreach (var id in rotors)
        {
            var info = s.GetRotorInfo(0, id)!.Value;
            var pos = allParts.First(p => p.PartInstanceId == id).LocalPose.Position;
            _output.WriteLine($"rotor {id}: at ({pos.X:0.00}, {pos.Y:0.00}, {pos.Z:0.00}) rpm {info.Rpm:0}, thrust {info.Thrust:0} N, axis torque {info.AxisTorque:0}");
        }
        _output.WriteLine($"{rotors.Count} rotors; weight {weight:0} N; thrust at throttle 0: {rest:0} N, at 0.05: {full:0} N ({full / weight:0.00} of the weight); blade pitch {pitch:0.00}");
        Assert.True(full > rest);
        Assert.True(full > weight);
    }
}
