// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2373 C: an engine pushes along its model's thrust transforms, and each engine's moment r x F is its own. Three canted spin motors round a stage
/// spin it up about its long axis; before, one shared direction through one centre of thrust gave them no roll at all.
/// </summary>
public class EngineThrustAxisTests
{
    private const double RadiusM = 0.73;
    private const double CantDeg = 10.0;
    private const double ThrustEachN = 1000.0;

    /// <summary>Three motors 120 degrees apart round the body +Z axis (assembly +Y), each turned so that its part +Y is the stack axis and its cant tips the push
    /// along its part +X (tangential once the part is turned round the axis).</summary>
    private static (List<CraftAssemblyPart> BodyParts, ActiveEngines.ThrusterGroup Group) Spinners(Vec3 pushAxisModel, int mirrorAxis = -1, double tiltDeg = 0.0, bool withAxes = true)
    {
        var assembly = new List<CraftAssemblyPart>();
        var indices = new List<int>();
        for (var k = 0; k < 3; k++)
        {
            var angle = k * 2.0 * System.Math.PI / 3.0;
            // Assembly frame: the stack runs along +Y; the motor sits at radius r in the XZ plane, turned about +Y by the same angle.
            var position = new Vec3(RadiusM * System.Math.Cos(angle), 0.0, RadiusM * System.Math.Sin(angle));
            // The part's X points out from the stack (radial), its Z along the ring (tangential). The craft's tilt (the realism craft's 10 degree attRot) is a
            // turn about the part's own radial X, applied in the part's frame after the turn round the stack.
            var rotation = Quat.FromAxisAngle(Vec3.UnitY, -angle) * Quat.FromAxisAngle(Vec3.UnitX, tiltDeg * System.Math.PI / 180.0);
            assembly.Add(new CraftAssemblyPart($"m{k}", "spinner", new Pose(position, rotation), 10.0, MirrorAxis: mirrorAxis));
            indices.Add(k);
        }
        var body = assembly.Select(p => p with { LocalPose = CraftAssembly.AssemblyToBodyPose(p.LocalPose) }).ToList();
        // A thruster whose force is the three motors' total.
        var mdot = 3 * ThrustEachN / (200.0 * SimpleThruster.StandardGravity);
        var group = new ActiveEngines.ThrusterGroup(new SimpleThruster("SolidFuel", 200.0, mdot), new HashSet<int>(), indices,
            withAxes ? new[] { pushAxisModel, pushAxisModel, pushAxisModel } : null);
        return (body, group);
    }

    /// <summary>A push canted along the part's own -Z (tangential round the ring): what a 10 degree turn about +X does to +Y.</summary>
    private static Vec3 Canted() => new(0.0, System.Math.Cos(CantDeg * System.Math.PI / 180.0), System.Math.Sin(CantDeg * System.Math.PI / 180.0));

    [Fact]
    public void Three_canted_motors_give_a_pure_roll_moment_of_r_times_the_tangential_thrust()
    {
        var (parts, group) = Spinners(Canted());
        var moment = PoweredPhysics.ThrustMomentBody(new[] { group }, parts, 3 * ThrustEachN);
        Assert.NotNull(moment);
        var expected = 3 * RadiusM * ThrustEachN * System.Math.Sin(CantDeg * System.Math.PI / 180.0); // 380.3 N m
        // Roll is about body Z (the stack axis); pitch and yaw cancel round the ring.
        Assert.True(System.Math.Abs(System.Math.Abs(moment!.Value.Z) - expected) < 1e-6 * expected, $"roll {moment.Value.Z:F3} N m, expected {expected:F3}");
        Assert.True(System.Math.Abs(moment.Value.X) < 1e-9 && System.Math.Abs(moment.Value.Y) < 1e-9, $"pitch/yaw {moment.Value}");
    }

    [Fact]
    public void Motors_that_push_along_their_part_axis_give_no_moment_round_a_symmetric_ring()
    {
        var (parts, group) = Spinners(Vec3.UnitY);
        var moment = PoweredPhysics.ThrustMomentBody(new[] { group }, parts, 3 * ThrustEachN);
        Assert.NotNull(moment);
        Assert.True(moment!.Value.Magnitude < 1e-9, $"{moment.Value}");
    }

    [Fact]
    public void A_flipped_motor_pushes_along_its_reflected_axis()
    {
        // Mirrored along the part's own Z, the cant reverses: the roll changes sign.
        var (parts, group) = Spinners(Canted());
        var (flippedParts, flippedGroup) = Spinners(Canted(), mirrorAxis: 2);
        var roll = PoweredPhysics.ThrustMomentBody(new[] { group }, parts, 3 * ThrustEachN)!.Value.Z;
        var flippedRoll = PoweredPhysics.ThrustMomentBody(new[] { flippedGroup }, flippedParts, 3 * ThrustEachN)!.Value.Z;
        Assert.True(System.Math.Abs(roll + flippedRoll) < 1e-9 && System.Math.Abs(roll) > 1.0, $"{roll} vs {flippedRoll}");
    }

    [Fact]
    public void Three_motors_tilted_by_the_craft_give_the_same_roll_as_a_canted_model()
    {
        // The realism craft's case: the motor's model pushes along +Y, the craft tilts each part 10 degrees about its own Z. Before plan 2373 C the
        // moment was taken through the mean direction and the centre of thrust, and this gave zero.
        var (parts, group) = Spinners(Vec3.UnitY, tiltDeg: CantDeg, withAxes: false);
        var moment = PoweredPhysics.ThrustMomentBody(new[] { group }, parts, 3 * ThrustEachN)!.Value;
        var expected = 3 * RadiusM * ThrustEachN * System.Math.Sin(CantDeg * System.Math.PI / 180.0);
        Assert.True(System.Math.Abs(System.Math.Abs(moment.Z) - expected) < 1e-6 * expected, $"roll {moment.Z:F3} N m, expected {expected:F3}");
        Assert.True(System.Math.Abs(moment.X) < 1e-9 && System.Math.Abs(moment.Y) < 1e-9, $"pitch/yaw {moment}");
        var (cantedParts, cantedGroup) = Spinners(Canted());
        var cantedRoll = PoweredPhysics.ThrustMomentBody(new[] { cantedGroup }, cantedParts, 3 * ThrustEachN)!.Value.Z;
        Assert.True(System.Math.Abs(moment.Z - cantedRoll) < 1e-9, $"tilted {moment.Z} vs canted model {cantedRoll}");
    }

    [Fact]
    public void An_engine_stack_on_the_axis_gives_the_centre_of_thrust_moment()
    {
        // One engine off the centre of mass along body X, pushing along +Z (an ordinary stack engine): the moment is r x F, as the centre-of-thrust form gave.
        var part = new CraftAssemblyPart("e", "engine", CraftAssembly.AssemblyToBodyPose(new Pose(new Vec3(0.5, -2.0, 0.0), Quat.Identity)), 100.0);
        var group = new ActiveEngines.ThrusterGroup(new SimpleThruster("LiquidFuel", 300.0, 10.0), new HashSet<int>(), new[] { 0 });
        var thrust = group.Thruster.ThrustForceNewtons;
        var moment = PoweredPhysics.ThrustMomentBody(new[] { group }, new[] { part }, thrust)!.Value;
        var centre = PoweredPhysics.CentreOfThrustBody(new[] { group }, new[] { part })!.Value;
        var expected = Vec3.Cross(centre, Vec3.UnitZ * thrust);
        Assert.True((moment - expected).Magnitude < 1e-9 * thrust, $"{moment} vs {expected}");
    }
}

/// <summary>Plan 2373 C: the push axes the install's engine models give (the separation motor is canted; the ordinary engines push along +Y).</summary>
[Trait("Tier", "Install")]
public class EngineThrustAxisInstallTests
{
    private readonly ITestOutputHelper _out;

    public EngineThrustAxisInstallTests(ITestOutputHelper output) => _out = output;

    [InstallFact]
    public void Stock_engine_models_push_along_plus_y_except_the_canted_ones()
    {
        var root = KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        int engines = 0, canted = 0;
        foreach (var def in catalogue.Parts)
        {
            if (!PartStagingEligibility.IsEngine(def))
                continue;
            engines++;
            if (EngineThrustAxisData.PushAxisOf(def, root) is { } a)
            {
                canted++;
                var angle = System.Math.Acos(System.Math.Clamp(a.Y, -1, 1)) * 180.0 / System.Math.PI;
                _out.WriteLine($"{def.JoinKey}: push ({a.X:F4}, {a.Y:F4}, {a.Z:F4}), {angle:F1} deg off +Y");
            }
        }
        _out.WriteLine($"{canted} of {engines} engine parts push off +Y");
        // The OMS engine's nozzle is canted 10 degrees; the separation motor (the realism set's spin motor is a copy of it) and the LV-T30 push along +Y:
        // a spin motor spins a stage only through the cant its craft gives the part.
        var oms = EngineThrustAxisData.PushAxisOf(catalogue.ByName["omsEngine"], root);
        Assert.NotNull(oms);
        Assert.True(System.Math.Abs(System.Math.Acos(oms!.Value.Y) * 180.0 / System.Math.PI - 10.0) < 0.5, $"omsEngine push {oms}");
        Assert.Null(EngineThrustAxisData.PushAxisOf(catalogue.ByName["sepMotor1"], root));
        Assert.Null(EngineThrustAxisData.PushAxisOf(catalogue.ByName["liquidEngine"], root));
        Assert.Equal(3, canted);
    }
}
