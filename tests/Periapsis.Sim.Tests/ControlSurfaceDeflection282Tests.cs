// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 282: control surfaces move on screen. The sim's deflection reaches the snapshot per part, a mirror pair of surfaces carries opposite
/// signs for roll, and the shared pose rule turns it into a rotation about the hinge whose sense is the one the lift change implies (the trailing edge
/// toward the lift normal's negative side), whichever way the model's own axes lie. Hand-computed cases; the drawn-node versions are the harness
/// <c>surfaces</c> scenario of the Godot head and <c>SurfacesReport</c> of the Unity one.
/// </summary>
public class ControlSurfaceDeflection282Tests
{
    private const double Deg = System.Math.PI / 180.0;
    private readonly ITestOutputHelper _output;

    public ControlSurfaceDeflection282Tests(ITestOutputHelper output) => _output = output;

    private static void Near(Vec3 expected, Vec3 actual, double eps = 1e-6) =>
        Assert.True((expected - actual).Magnitude < eps, $"expected {expected} got {actual}");

    /// <summary>An elevon model: root object, then the hinge transform turned -90 degrees about X (the stock wing models' rest), normal axis Z.</summary>
    private static (ModelExtract Model, LiftingSurfaceEntry Entry) ElevonModel(float[]? hingeRotation = null)
    {
        var s = (float)System.Math.Sqrt(0.5);
        var hinge = new ObjectNode("Elevon", new float[3], hingeRotation ?? new[] { -s, 0f, 0f, s }, new float[] { 1, 1, 1 },
            System.Array.Empty<MeshData>(), System.Array.Empty<ObjectNode>());
        var root = new ObjectNode("elevon", new float[3], new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 },
            System.Array.Empty<MeshData>(), new[] { hinge });
        var model = new ModelExtract("elevon", 4, System.Array.Empty<MeshData>(), System.Array.Empty<MaterialData>(), System.Array.Empty<string>(),
            rootObject: root);
        var entry = new LiftingSurfaceEntry("elevon", 1000, "Default", 'Z', 1, ControlRangeDegrees: 20, ControlAreaFraction: 1.0,
            ActuatorSpeedDegreesPerSecond: 30, ControlTransformName: "Elevon");
        return (model, entry);
    }

    [Fact]
    public void A_positive_deflection_moves_the_trailing_edge_toward_minus_the_lift_normal()
    {
        // The hinge axis is the transform's local X, and the normal is carried into its frame: the hinge frame is the part frame
        // turned -90 degrees about X, so the part's +Z normal is the hinge's -Y.
        var (model, entry) = ElevonModel();
        Assert.True(ControlSurfaceHinges.TryResolve(entry, model, out var hinge));
        Assert.Equal("Elevon", hinge.TransformName);
        Near(Vec3.UnitX, hinge.AxisLocal);
        Near(new Vec3(0, -1, 0), hinge.NormalLocal);

        // The elevon's trailing edge is the hinge frame's -Z (the stock models) = the part's -Y; forward flight along +Y, normal +Z.
        // Positive deflection raises the angle of attack, which adds lift along +n, so the trailing edge must move toward -Z (a flap down adds lift up).
        var forwardPart = Vec3.UnitY;
        var delta = PartPoseRules.ControlSurface(hinge, 10 * Deg, forwardPart);

        var trailingHinge = new Vec3(0, 0, -1);
        var movedHinge = delta.Rotation.Rotate(trailingHinge);
        var movedPart = hinge.PartToHinge.Inverse.Rotate(movedHinge);
        var restPart = hinge.PartToHinge.Inverse.Rotate(trailingHinge);
        Near(new Vec3(0, -1, 0), restPart);
        _output.WriteLine($"trailing edge in the part frame: rest {restPart}, deflected {movedPart}");
        Assert.True(movedPart.Z < -0.1, "a positive deflection must move the trailing edge toward the part's -Z (lift normal +Z)");
        Assert.Equal("Elevon", delta.TransformName);
    }

    [Fact]
    public void The_sense_follows_the_forward_direction_and_flips_with_the_normal()
    {
        var (model, entry) = ElevonModel();
        Assert.True(ControlSurfaceHinges.TryResolve(entry, model, out var hinge));
        var forward = ControlSurfaceHinges.AngleAboutHinge(hinge, 0.1, Vec3.UnitY);
        var backward = ControlSurfaceHinges.AngleAboutHinge(hinge, 0.1, -Vec3.UnitY);
        Assert.True(System.Math.Abs(forward + backward) < 1e-12 && System.Math.Abs(forward) > 0.05);

        // The same surface with the lift normal on -Z turns the other way for the same forward flight.
        var flipped = entry with { NormalSign = -1 };
        Assert.True(ControlSurfaceHinges.TryResolve(flipped, model, out var other));
        Assert.True(System.Math.Abs(ControlSurfaceHinges.AngleAboutHinge(other, 0.1, Vec3.UnitY) + forward) < 1e-12);
    }

    [Fact]
    public void An_airbrake_a_wing_and_a_missing_transform_have_no_hinge()
    {
        var (model, entry) = ElevonModel();
        Assert.False(ControlSurfaceHinges.TryResolve(entry with { IsAirbrake = true }, model, out _));
        Assert.False(ControlSurfaceHinges.TryResolve(entry with { ControlRangeDegrees = null }, model, out _));
        Assert.False(ControlSurfaceHinges.TryResolve(entry with { ControlTransformName = "nope" }, model, out _));
    }

    [Fact]
    public void The_snapshot_carries_each_surfaces_own_deflection_and_the_forward_direction_in_its_frame()
    {
        // Two parts, only one a surface; the vessel's forward is assembly +Z, and the part is turned 90 degrees about X.
        var turned = Quat.FromAxisAngle(Vec3.UnitX, 90 * Deg);
        var parts = new List<CraftAssemblyPart>
        {
            new("body_1", "body", new Pose(Vec3.Zero, Quat.Identity), 1.0),
            new("fin_1", "fin", new Pose(new Vec3(2, 0, 0), turned), 1.0),
        };
        var deflections = new Dictionary<string, double> { ["fin_1"] = 0.2 };
        var snapshot = SimPresentationAdapter.BuildVesselSnapshot(
            0, "v", assemblyParts: parts, rebaseToCentreOfMass: false,
            controlSurfaceDeflectionsByInstanceId: deflections, controlFrame: Quat.Identity);
        Assert.Equal(0.0, snapshot.Parts![0].ControlSurfaceDeflectionRadians);
        Assert.Equal(0.2, snapshot.Parts![1].ControlSurfaceDeflectionRadians, 12);
        var forwardAssembly = CraftAssembly.BodyToAssemblyPosition(Vec3.UnitZ);
        Near(forwardAssembly, snapshot.Parts![0].ControlSurfaceForwardPart);
        Near(turned.Inverse.Rotate(forwardAssembly), snapshot.Parts![1].ControlSurfaceForwardPart);
        Near(turned.Inverse.Rotate(CraftAssembly.BodyToAssemblyPosition(Vec3.UnitX)), snapshot.Parts![1].ControlAxes.Pitch);
        Near(turned.Inverse.Rotate(CraftAssembly.BodyToAssemblyPosition(Vec3.UnitY)), snapshot.Parts![1].ControlAxes.Yaw);
    }

    // -----------------------------------------------------------------------------------------------------
    // A mirror pair in flight: a roll command deflects the two sides in opposite senses
    // -----------------------------------------------------------------------------------------------------

    [Fact]
    public void A_roll_command_deflects_a_mirror_pair_in_opposite_senses_the_right_one_trailing_edge_up()
    {
        var entry = ControlSurfaces112M2Tests.Elevon();
        var entries = new Dictionary<string, LiftingSurfaceEntry> { ["elevon"] = entry };
        // Body frame (parts are given in it here): +Z nose, +Y roof, the pilot's right is -X (plan 281). Wings behind the centre of mass.
        var raw = new List<CraftAssemblyPart>
        {
            ControlSurfaces112M2Tests.Part("core_1", "core", new Vec3(0, 0, 0.5), 1000),
            ControlSurfaces112M2Tests.Part("right_1", "elevon", new Vec3(-3, 0, -2), 50),
            ControlSurfaces112M2Tests.Part("left_1", "elevon", new Vec3(3, 0, -2), 50),
        };
        var inertia = MomentOfInertia.Compute(raw, Vec3.Zero);
        var inventory = new ResourceInventory(1100);
        var bodies = new[] { new BodyRecord(1, 3.5316e12, 1e12, null) };
        var positions = new Dictionary<int, Vec3> { [1] = Vec3.Zero };
        var atmosphere = AtmosphereSource.FromExponential(ExponentialAtmosphere.Create(1.2, 5600, 70_000, 600_000.0));
        var worldAttitude = FlightControls.LookRotation(new Vec3(0, 1, 0), new Vec3(1, 0, 0));
        var state = new PhysicsState(1, new Vec3(601_000.0, 0, 0), new Vec3(0, 150, 0), 0, 1100);
        var session = FlightSession.FromPhysics(state, HandoffPolicy.Default, "pair", new AttitudeState(worldAttitude, Vec3.Zero));
        var surfaceState = new ControlSurfaceState();
        var controls = new FlightControls(0, worldAttitude, RollRate: 0.7854);

        for (var i = 0; i < 6; i++)
        {
            (session, inventory) = session.AdvancePowered(
                0.05, 0.05, bodies, positions, inventory, thruster: null, throttle: 0,
                tryRailsHandoffWhenCoasting: false, atmosphere: atmosphere,
                attitude: session.Attitude, bodyFrameParts: raw,
                dragCubesByPartName: new Dictionary<string, PartDragCubes>(),
                vesselPhysics: DragCubeSamplerTests.Fixture(), momentOfInertia: inertia, controls: controls,
                liftingSurfacesByPartName: entries,
                reactionWheelTorque: new ReactionWheelData.TorquePerAxis(0, 0, 0),
                controlFrame: Quat.Identity, controlSurfaces: surfaceState);
        }

        var right = surfaceState.DeflectionOf("right_1");
        var left = surfaceState.DeflectionOf("left_1");
        _output.WriteLine($"roll command: right surface {right / Deg:F2} deg, left surface {left / Deg:F2} deg");
        // The lift normal of these parts is body -Y, so a positive deflection (trailing edge toward -n) lifts the trailing edge UP: roll right needs the right
        // surface's trailing edge up (positive here) and the left one down.
        Assert.True(right > 2 * Deg, "the right surface's trailing edge goes up for a roll to the right");
        Assert.True(left < -2 * Deg, "the left surface's trailing edge goes down");
        Assert.True(System.Math.Abs(right + left) < 0.5 * Deg, "the pair is symmetric about zero");
    }
}

/// <summary>
/// Plan 282: a gimbal nozzle is drawn swinging the way the thrust the sim applies swings, for any mounting of the part. The sim deflects the thrust direction by
/// <c>R(K * Y, yaw) * R(K * X, pitch)</c> in the body frame; the node's pose delta, carried back through the node's own frame and the craft-file reflection, must move any
/// vector of the node to the same direction.
/// </summary>
public class GimbalSense282Tests
{
    private static void Near(Vec3 expected, Vec3 actual, double eps = 1e-9) =>
        Assert.True((expected - actual).Magnitude < eps, $"expected {expected} got {actual}");

    private static Quat RandomRotation(Random random) =>
        new Quat(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5).Normalized;

    [Fact]
    public void The_node_delta_moves_a_nozzle_axis_exactly_as_the_sim_deflects_the_thrust()
    {
        var random = new Random(282);
        for (var trial = 0; trial < 200; trial++)
        {
            var q = RandomRotation(random);                  // the part's rotation in the assembly frame
            var chain = RandomRotation(random);              // the model's rotation chain down to the gimbal node
            var k = trial % 2 == 0 ? Quat.Identity : RandomRotation(random);
            var pitch = (random.NextDouble() - 0.5) * 0.2;
            var yaw = (random.NextDouble() - 0.5) * 0.2;

            var axes = new PartControlAxes(
                q.Inverse.Rotate(CraftAssembly.BodyToAssemblyPosition(k.Rotate(Vec3.UnitZ))),
                q.Inverse.Rotate(CraftAssembly.BodyToAssemblyPosition(k.Rotate(Vec3.UnitX))),
                q.Inverse.Rotate(CraftAssembly.BodyToAssemblyPosition(k.Rotate(Vec3.UnitY))));
            var specs = new[] { new GimbalSpec("node", 90.0, null, false) };
            var delta = PartPoseRules.Gimbal(specs, pitch, yaw, axes, new Dictionary<string, Quat> { ["node"] = chain.Inverse })[0].Rotation;

            // A vector of the node's own frame, as the body frame sees it, before and after the delta.
            var nodeVector = new Vec3(random.NextDouble() - 0.5, random.NextDouble() - 0.5, random.NextDouble() - 0.5).Normalized;
            Vec3 Body(Vec3 v) => CraftAssembly.AssemblyToBodyPosition(q.Rotate(chain.Rotate(v)));

            var expected = Quat.FromAxisAngle(k.Rotate(Vec3.UnitY), yaw).Rotate(Quat.FromAxisAngle(k.Rotate(Vec3.UnitX), pitch).Rotate(Body(nodeVector)));
            Near(expected, Body(delta.Rotate(nodeVector)));
        }
    }

    [Fact]
    public void A_missing_node_or_zero_axes_keep_the_older_rule()
    {
        var specs = new[] { new GimbalSpec("node", 5.0, null, false) };
        var older = PartPoseRules.Gimbal(specs, 0.03, -0.02)[0].Rotation;
        var none = PartPoseRules.Gimbal(specs, 0.03, -0.02, default, new Dictionary<string, Quat>())[0].Rotation;
        Near(older.Rotate(Vec3.UnitZ), none.Rotate(Vec3.UnitZ));
        var axes = new PartControlAxes(Vec3.UnitZ, Vec3.UnitX, Vec3.UnitY);
        var missing = PartPoseRules.Gimbal(specs, 0.03, -0.02, axes, new Dictionary<string, Quat>())[0].Rotation;
        Near(older.Rotate(Vec3.UnitZ), missing.Rotate(Vec3.UnitZ));
    }
}
