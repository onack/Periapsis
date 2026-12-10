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

/// <summary>plan 467: the generic part-field axis bindings of the install's crafts (the census) and what they do in flight (the Arrow-E's rotors follow the throttle).</summary>
public class AxisBindings467Tests
{
    private readonly ITestOutputHelper _output;

    public AxisBindings467Tests(ITestOutputHelper output) => _output = output;

    private static string? Root => Periapsis.Data.Tests.KspCorpus.InstallRoot;

    [Fact]
    public void A_bound_field_is_read_with_its_axis_and_inversion_and_an_unbound_one_is_not()
    {
        const string text = "AXISGROUPS\n{\n\ttargetAngle\n\t{\n\t\taxisGroup = TranslateZ\n\t\taxisInverted = TranslateZ\n\t}\n\ttraverseVelocity\n\t{\n\t\taxisGroup = None\n\t\taxisInverted = None\n\t}\n\trpmLimit\n\t{\n\t\taxisGroup = MainThrottle\n\t\taxisInverted = Yaw, Roll\n\t}\n}\n";
        var list = AxisBindings.Parse(text);
        Assert.Equal(2, list.Count);
        Assert.Equal(new AxisBinding("targetAngle", "TranslateZ", true), list[0]);
        Assert.Equal(new AxisBinding("rpmLimit", "MainThrottle", false), list[1]);
        Assert.Empty(AxisBindings.Parse(null));
        Assert.Empty(AxisBindings.Parse("servoMotorLimit = 100\n"));
    }

    [Fact]
    public void An_axis_value_is_a_share_of_the_field_range_the_middle_of_a_signed_axis_is_half()
    {
        Assert.Equal(0.0, AxisBindings.Fraction("MainThrottle", 0.0, false), 9);
        Assert.Equal(1.0, AxisBindings.Fraction("MainThrottle", 1.0, false), 9);
        Assert.Equal(0.5, AxisBindings.Fraction("TranslateZ", 0.0, false), 9);
        Assert.Equal(0.0, AxisBindings.Fraction("TranslateZ", 1.0, true), 9);
        Assert.Equal(1.0, AxisBindings.Fraction("Yaw", -1.0, true), 9);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Census_of_the_install_crafts_axis_bindings_is_printed()
    {
        if (Root is not { } root)
            return;
        var files = Directory.EnumerateFiles(root, "*.craft", SearchOption.AllDirectories).ToList();
        var withNode = 0;
        var bound = new Dictionary<string, int>(StringComparer.Ordinal);
        var boundCrafts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            if (!text.Contains("AXISGROUPS", StringComparison.Ordinal))
                continue;
            withNode++;
            var parsed = Periapsis.Data.Config.ConfigParser.Parse(text);
            if (parsed.File is not { } cfg)
                continue;
            foreach (var part in cfg.Elements.OfType<Periapsis.Data.Config.ConfigNode>().Where(n => n.Name == "PART"))
            {
                foreach (var module in part.Nodes.Where(n => n.Name == "MODULE"))
                {
                    foreach (var b in AxisBindings.Read(module))
                    {
                        var key = $"{b.Field} on {b.Axis}{(b.Inverted ? " (inverted)" : string.Empty)}";
                        bound[key] = bound.GetValueOrDefault(key) + 1;
                        boundCrafts.Add(Path.GetFileName(file));
                    }
                }
            }
        }
        _output.WriteLine($"{files.Count} crafts, {withNode} with an AXISGROUPS node, {boundCrafts.Count} with a bound field ({string.Join(", ", boundCrafts)})");
        foreach (var kv in bound.OrderBy(k => k.Key, StringComparer.Ordinal))
            _output.WriteLine($"  {kv.Value} x {kv.Key}");
        Assert.True(boundCrafts.Count >= 6);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_stock_helicopter_from_the_runway_at_full_throttle_is_printed()
    {
        // The Val-Thopter's tail hinge (soft limits -75 to -15, saved -45) is bound to TranslateZ, inverted: at rest it holds the saved -45 (this needs the brackets of its saved soft limits read), forward is toward -75.
        var targets = new List<double>();
        foreach (var tz in new[] { 0.0, 0.6, -0.6 })
        {
            _output.WriteLine($"--- TranslateForward {tz}");
            targets.Add(FlyHelicopter(tz));
        }
        if (Root is null)
            return;
        Assert.Equal(-45.0, targets[0], 3);
        Assert.Equal(-63.0, targets[1], 3);
        Assert.Equal(-27.0, targets[2], 3);
    }

    private double FlyHelicopter(double translateForward)
    {
        if (Root is not { } root)
            return 0.0;
        var file = Directory.EnumerateFiles(root, "Val-Thopter.craft", SearchOption.AllDirectories).FirstOrDefault();
        if (file is null)
            return 0.0;
        var lastTarget = 0.0;
        var request = new FlightSessionRequest { InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = file, SpawnOnPad = true, RequestRunway = true };
        var s = FlightSessionBootstrap.Create(request).Session;
        var attitude = s.CurrentControls.Attitude;
        s.SetControls(new FlightControls(1.0, attitude));
        _output.WriteLine($"stability assist {s.StabilityAssistEnabled}");
        var rotors = s.World.Vessels[0].AssemblyParts!.Where(p => s.ServoParts.IsRotor(p.PartName)).Select(p => p.PartInstanceId).ToList();
        var all = s.World.Vessels[0].AssemblyParts!;
        foreach (var id in rotors)
        {
            var pos = all.First(p => p.PartInstanceId == id).LocalPose.Position;
            _output.WriteLine($"rotor {id} at ({pos.X:0.00}, {pos.Y:0.00}, {pos.Z:0.00})");
        }
        var hinges = all.Where(p => s.ServoParts.TryGet(p.PartName, out _)).Select(p => p.PartInstanceId).ToList();
        foreach (var id in hinges)
        {
            var pos = all.First(p => p.PartInstanceId == id).LocalPose.Position;
            _output.WriteLine($"servo {id} at ({pos.X:0.00}, {pos.Y:0.00}, {pos.Z:0.00})");
        }
        for (var t = 0; t < 16; t++)
        {
            for (var i = 0; i < 25; i++)
            {
                s.SetControls(new FlightControls(1.0, s.CurrentControls.Attitude) with { TranslateForward = translateForward });
                s.Step(0.02);
            }
            if (t % 2 == 0)
                continue;
            Assert.True(s.TryPrimaryPhys(out var p, out _));
            var r = p.Position.Normalized;
            var cosY = Vec3.Dot(s.EffectiveAttitude.Rotate(Vec3.UnitY), r);
            var cosZ = Vec3.Dot(s.EffectiveAttitude.Rotate(Vec3.UnitZ), r);
            s.TryGetPrimaryAltitudes(out _, out var alt);
            var thrusts = string.Join(" ", rotors.Select(id => s.GetRotorInfo(0, id)).Select(i => i!.Value.Thrust.ToString("0")));
            var hing = string.Join(" ", hinges.Select(id => s.GetServoInfo(0, id)).Select(i => $"{i!.Value.Coordinate:0.0}/{i.Value.Target:0.0}"));
            lastTarget = s.GetServoInfo(0, hinges[0])!.Value.Target;
            _output.WriteLine($"t={(t + 1) * 0.5:0.0} s: alt {alt:0.0} m, up.Y {cosY:0.00} up.Z {cosZ:0.00}, rates {s.AngularVelocity.X:0.00} {s.AngularVelocity.Y:0.00} {s.AngularVelocity.Z:0.00}, thrusts {thrusts}, servos {hing}");
        }
        return lastTarget;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_Seahawk_blade_pitch_follows_TranslateZ_through_the_saved_angle_at_rest()
    {
        if (Root is not { } root)
            return;
        var file = Directory.EnumerateFiles(root, "Seahawk.craft", SearchOption.AllDirectories).FirstOrDefault();
        if (file is null)
            return;
        var request = new FlightSessionRequest { InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = file, SpawnOnPad = true, AltitudeMetres = 1000 };
        var s = FlightSessionBootstrap.Create(request).Session;
        var rotor = s.World.Vessels[0].AssemblyParts!.First(p => s.ServoParts.IsRotor(p.PartName)).PartInstanceId;
        double PitchAt(double translateForward)
        {
            s.SetControls(new FlightControls(0.0, s.CurrentControls.Attitude) with { TranslateForward = translateForward });
            for (var i = 0; i < 100; i++)
                s.Step(0.02);
            return s.GetRotorInfo(0, rotor)!.Value.Pitch;
        }
        var rest = PitchAt(0.0);
        var forward = PitchAt(1.0);
        var back = PitchAt(-1.0);
        _output.WriteLine($"blade pitch share: rest {rest:0.000}, TranslateZ +1 {forward:0.000}, -1 {back:0.000}");
        // The saved deploy angle is 10 degrees of the propeller's 60 degree range; the ends are the full range either way.
        Assert.InRange(rest, 10.0 / 60.0 - 0.02, 10.0 / 60.0 + 0.02);
        Assert.True(forward > 0.9 && back < -0.9);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_Arrow_E_rotors_follow_the_throttle()
    {
        if (Root is not { } root)
            return;
        var file = Directory.EnumerateFiles(root, "Arrow-E.craft", SearchOption.AllDirectories).FirstOrDefault();
        if (file is null)
            return;
        var request = new FlightSessionRequest { InstallRoot = root, Data = Periapsis.Sim.Tests.SharedElevation.Data(root), ElevationCatalog = Plane355.SharedElevation.Value, CraftPath = file, SpawnOnPad = true, AltitudeMetres = 1000 };
        var s = FlightSessionBootstrap.Create(request).Session;
        s.UnlimitedPropellant = true;
        var rotors = s.World.Vessels[0].AssemblyParts!.Where(p => s.ServoParts.IsRotor(p.PartName)).Select(p => p.PartInstanceId).ToList();
        Assert.True(rotors.Count >= 2);
        var attitude = s.CurrentControls.Attitude;
        double Rpm(double throttle)
        {
            s.SetControls(new FlightControls(throttle, attitude));
            for (var i = 0; i < 400; i++)
                s.Step(0.02);
            return rotors.Select(id => s.GetRotorInfo(0, id)).Where(i => i.HasValue).Max(i => System.Math.Abs(i!.Value.Rpm));
        }
        var half = Rpm(0.5);
        var full = Rpm(1.0);
        var idle = Rpm(0.0);
        _output.WriteLine($"rotor rpm: throttle 0.5 -> {half:0}, 1 -> {full:0}, 0 -> {idle:0}");
        // The rpm target is the throttle's share of the 460 limit (half throttle: half the rpm); with the throttle closed the rotors only coast down (a motor off, its drag slows them slowly: 289 of 460 after 8 s).
        Assert.InRange(half / full, 0.4, 0.6);
        Assert.True(idle < full * 0.8);
    }
}
