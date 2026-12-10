// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Robotics;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// plan 470: the stock helicopter (the Val-Thopter) from what its own craft file saves on its blades: the second rear rotor's blades pitch the other way (<c>deployInvert</c>), every blade steers
/// (<c>ignorePitch</c>, <c>ignoreYaw</c>, <c>ignoreRoll</c> saved False) within the saved <c>authorityLimiter</c>, the steering authority told to the control law is what the blades give at their collective pitch,
/// and the assist trim is kept for a craft with rotors and no wing.
/// </summary>
public class Helicopter470Tests
{
    private readonly ITestOutputHelper _output;

    public Helicopter470Tests(ITestOutputHelper output) => _output = output;

    private static string? Root => Periapsis.Data.Tests.KspCorpus.InstallRoot;

    [Fact]
    public void A_blade_override_is_read_from_the_kept_text_and_only_what_differs_from_the_part_config_is_kept()
    {
        var saved = new ConfigNode("MODULE", new ConfigElement[]
        {
            new ConfigPair("name", "ModuleControlSurface"),
            new ConfigPair("ignorePitch", "False"),
            new ConfigPair("ignoreYaw", "True"),
            new ConfigPair("authorityLimiter", "3"),
            new ConfigPair("deployInvert", "True"),
            new ConfigPair("partDeployInvert", "False"),
        });
        var config = new ConfigNode("MODULE", new ConfigElement[]
        {
            new ConfigPair("name", "ModuleControlSurface"),
            new ConfigPair("ignorePitch", "true"),
            new ConfigPair("ignoreYaw", "true"),
            new ConfigPair("authorityLimiter", "5"),
        });
        var pairs = BladeControl.DifferingPairs(saved, config)!;
        Assert.Equal(new[] { "ignorePitch", "authorityLimiter", "deployInvert" }, pairs.OfType<ConfigPair>().Select(p => p.Key).ToArray());

        var text = ConfigWriter.WriteToString(new ConfigFile(pairs));
        var read = BladeControl.Parse(text)!;
        Assert.False(read.IgnorePitch);
        Assert.Null(read.IgnoreYaw);
        Assert.Equal(3.0, read.AuthorityLimiterPercent);
        Assert.True(read.DeployInvert);
        Assert.Null(BladeControl.Parse("axisGroup = None\n"));
        Assert.Null(BladeControl.DifferingPairs(config, config));
    }

    private static DemoFreePlaySession? StartAloft(bool assist, bool spun)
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
        // The rotors' axis is body +Z: stand it on the local vertical, and let assist take that attitude as its hold.
        s.SetPrimaryAttitude(Plane355.FromTo(Vec3.UnitZ, position.Normalized));
        s.StabilityAssistEnabled = false;
        s.Step(0.02);
        s.StabilityAssistEnabled = assist;
        if (spun)
        {
            var parts = s.World.Vessels[0].AssemblyParts!;
            var next = new Dictionary<string, ServoState>(StringComparer.Ordinal);
            foreach (var (id, state) in s.World.Vessels[0].ServoStates!)
                next[id] = s.GetRotorInfo(0, id) is { } info ? state with { Omega = info.TargetRpm * 2 * System.Math.PI / 60.0 } : state;
            s.World.SetServoStates(0, next);
        }
        return s;
    }

    private static double TiltDegrees(DemoFreePlaySession s)
    {
        Assert.True(s.TryPrimaryPhys(out var p, out _));
        return System.Math.Acos(System.Math.Clamp(Vec3.Dot(s.EffectiveAttitude.Rotate(Vec3.UnitZ), p.Position.Normalized), -1, 1)) * 180 / System.Math.PI;
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_stock_helicopters_blades_keep_what_the_craft_saved_on_them()
    {
        var s = StartAloft(true, false);
        if (s is null)
            return;
        var parts = s.World.Vessels[0].AssemblyParts!;
        var states = s.World.Vessels[0].ServoStates!;
        var blades = parts.Where(p => p.PartName == "smallFanBlade").ToList();
        Assert.Equal(12, blades.Count);
        var controls = blades.Select(b => BladeControl.Parse(states[b.PartInstanceId].Settings.Extra)).ToList();
        Assert.All(controls, c => Assert.NotNull(c));
        Assert.All(controls, c => Assert.False(c!.IgnorePitch ?? true));
        // Ten blades steer within 3 percent of their range; the two of the second rear rotor, which pitch the other way (deployInvert), are saved with 0 percent: they only cancel the first rear rotor's lift.
        Assert.Equal(10, controls.Count(c => c!.AuthorityLimiterPercent == 3.0));
        Assert.Equal(2, controls.Count(c => c!.AuthorityLimiterPercent == 0.0 && c.DeployInvert == true));
        // plan 784: the 4 blades of the first rear rotor and of the second carry precessionControl (the saved fact; docs/39 5c).
        Assert.Equal(4, controls.Count(c => c!.PrecessionControl == true));
    }

    [Fact]
    public void Precession_control_is_read_from_the_kept_text()
    {
        var read = BladeControl.Parse("precessionControl = True\n")!;
        Assert.True(read.PrecessionControl);
        Assert.Null(read.DeployInvert);
        Assert.False(read.IsEmpty);
        Assert.Contains("precessionControl", BladeControl.Keys);
    }

    [Theory]
    [InlineData(1.0, 0.0, 1.0)]
    [InlineData(-1.0, 0.0, -1.0)]
    public void Precession_control_looks_a_quarter_turn_ahead_along_the_spin(double omega, double expectX, double expectY)
    {
        // Rotor about +Z at the origin, blade on +X: a quarter turn ahead along +omega is +Y, along -omega is -Y.
        var rotor = new RotorBladeSet("r", Vec3.Zero, Vec3.UnitZ, omega, 0.0, new[] { "b" });
        var pose = new Pose(new Vec3(1, 0, 0), Quat.Identity);
        var fp = new Vec3(2, 0, 0);
        var link = new LinkMotion(Vec3.UnitZ, Vec3.Zero, Vec3.Zero, 0.0, fp);
        var (posed, moved) = RotorBladeAero.Advance(rotor, pose, link);
        Assert.True(System.Math.Abs(posed.Position.X - expectX) < 1e-9);
        Assert.True(System.Math.Abs(posed.Position.Y - expectY) < 1e-9);
        Assert.True(System.Math.Abs(moved!.Value.FlowPoint!.Value.X) < 1e-9);
        Assert.True(System.Math.Abs(moved.Value.FlowPoint!.Value.Y - 2.0 * expectY) < 1e-9);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void What_the_craft_saved_on_the_blades_survives_the_editor()
    {
        if (Root is not { } root)
            return;
        var file = Directory.EnumerateFiles(root, "Val-Thopter.craft", SearchOption.AllDirectories).FirstOrDefault();
        if (file is null)
            return;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var loaded = (Periapsis.Sim.Craft.EditorAssemblyDraftCraftLoader.LoadResult.Success)Periapsis.Sim.Craft.EditorAssemblyDraftCraftLoader.Load(Periapsis.Data.Craft.CraftDocument.Parse(File.ReadAllText(file)), catalogue);
        var blades = loaded.Draft.Entries.Where(e => e.PartName == "smallFanBlade").ToList();
        Assert.Equal(12, blades.Count);
        Assert.All(blades, b => Assert.NotNull(BladeControl.Parse(b.LaunchSettings?.Robotics?.Extra)));

        var written = Periapsis.Sim.Craft.EditorAssemblyDraftCraftWriter.Write(loaded.Draft, catalogue, "t");
        var again = (Periapsis.Sim.Craft.EditorAssemblyDraftCraftLoader.LoadResult.Success)Periapsis.Sim.Craft.EditorAssemblyDraftCraftLoader.Load(Periapsis.Data.Craft.CraftDocument.Parse(written.ToConfigString()), catalogue);
        var controls = again.Draft.Entries.Where(e => e.PartName == "smallFanBlade").Select(e => BladeControl.Parse(e.LaunchSettings?.Robotics?.Extra)).ToList();
        Assert.Equal(12, controls.Count);
        Assert.All(controls, c => Assert.NotNull(c));
        Assert.Equal(2, controls.Count(c => c!.DeployInvert == true));
        Assert.Equal(10, controls.Count(c => c!.AuthorityLimiterPercent == 3.0));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_two_rear_rotors_push_against_each_other_and_the_steering_authority_matches_the_blades()
    {
        var s = StartAloft(false, true);
        if (s is null)
            return;
        var rotors = s.World.Vessels[0].AssemblyParts!.Where(p => s.ServoParts.IsRotor(p.PartName)).Select(p => p.PartInstanceId).ToList();
        s.SetControls(new FlightControls(0.03, s.CurrentControls.Attitude));
        for (var i = 0; i < 10; i++)
            s.Step(0.02);
        var thrust = rotors.Select(id => (Id: id, Info: s.GetRotorInfo(0, id)!.Value)).ToList();
        foreach (var t in thrust)
            _output.WriteLine($"{t.Id}: {t.Info.Thrust:0} N at {t.Info.Rpm:0} rpm");
        var two = thrust.Where(t => t.Info.Blades == 2).Select(t => t.Info.Thrust).ToList();
        var four = thrust.Where(t => t.Info.Blades == 4).Select(t => t.Info.Thrust).ToList();
        Assert.Equal(2, two.Count);
        Assert.Equal(2, four.Count);
        Assert.All(four, f => Assert.True(f > 2500.0, $"a side rotor gives {f:0} N"));
        Assert.True(two.Min() < 0.0 && two.Max() > 0.0, "one rear rotor pushes down");
        Assert.True(System.Math.Abs(two.Sum()) < 0.25 * four.Min(), $"the rear rotors' net {two.Sum():0} N against a side rotor's {four.Min():0}");

        // The steering authority told to the control law is what the blades give at their pitch (same spun craft, merged).
        s.SetControls(new FlightControls(0.05, s.CurrentControls.Attitude));
        for (var i = 0; i < 25; i++)
            s.Step(0.02);
        var up = s.RotorSteeringProbe(new Vec3(1, 0, 0))!.Value;
        var down = s.RotorSteeringProbe(new Vec3(-1, 0, 0))!.Value;
        var achieved = 0.5 * (up.Torque.X - down.Torque.X);
        _output.WriteLine($"pitch authority told {up.Authority.X:0} N m, the blades give {achieved:0}");
        Assert.True(up.Authority.X > 100.0);
        Assert.InRange(achieved / up.Authority.X, 0.75, 1.25);
        var yawUp = s.RotorSteeringProbe(new Vec3(0, 1, 0))!.Value;
        var yawDown = s.RotorSteeringProbe(new Vec3(0, -1, 0))!.Value;
        Assert.InRange(0.5 * (yawUp.Torque.Y - yawDown.Torque.Y) / yawUp.Authority.Y, 0.75, 1.25);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_stock_helicopter_holds_a_hover_with_assist_on_the_trim_takes_the_thrust_moment()
    {
        var s = StartAloft(true, true);
        if (s is null)
            return;
        // A fifth of the throttle spans the blades' range (the play head reaches its last key at one second of five): 2 percent is a pitch of about 1.2 degrees, a thrust close to the weight.
        s.SetControls(new FlightControls(0.02, s.CurrentControls.Attitude));
        var worstTilt = 0.0;
        s.TryGetPrimaryAltitudes(out _, out var altStart);
        for (var t = 0; t < 12; t++)
        {
            for (var i = 0; i < 50; i++)
                s.Step(0.02);
            worstTilt = System.Math.Max(worstTilt, TiltDegrees(s));
        }
        s.TryGetPrimaryAltitudes(out _, out var altEnd);
        _output.WriteLine($"worst tilt {worstTilt:0.0} deg, altitude change {altEnd - altStart:0.0} m, pitch trim {s.AssistTrimTorque.X:0} N m");
        Assert.True(worstTilt < 20.0, $"the craft tipped to {worstTilt:0} degrees");
        Assert.True(System.Math.Abs(altEnd - altStart) < 15.0, $"the altitude changed by {altEnd - altStart:0} m");
        // Plan 471 weighed the pilot on top of the seat's config mass and the trim fell from 380 to about 80 N m; plan 475 takes the seat reduction (45 kg) off first, so a filled seat
        // weighs its config mass and the trim is back at 380 N m.
        Assert.True(System.Math.Abs(s.AssistTrimTorque.X) > 200.0, "the trim holds the thrust's moment about the centre of mass");
    }
}
