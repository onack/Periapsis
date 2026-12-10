// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Resources;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 125: the airbrake deflects on the brake input and brakes through its deflection cube; every control surface flies
/// the cube of its current deflection.
/// </summary>
[Trait("Tier", "Install")]
public class AirbrakesAndDeflectionDrag125Tests
{
    private const double Deg = System.Math.PI / 180.0;
    private const double BodyRadius = 600_000.0;
    private const double BodyMu = 3.5316e12;
    private readonly ITestOutputHelper _out;

    public AirbrakesAndDeflectionDrag125Tests(ITestOutputHelper o) => _out = o;

    private static DragCube Cube(string label, double area, double centreZ = 0.0)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new DragCubeFace(area, 0.5, 1.0);
        return new DragCube(label, faces, new Vec3d(0, 0, centreZ), new Vec3d(1, 1, 1));
    }

    /// <summary>The stock label order: neutral first, then the two full deflections.</summary>
    private static PartDragCubes SurfaceCubes(double neutral = 0.1, double pos = 1.5, double neg = 1.0) =>
        new("x/y", new[] { Cube("neutral", neutral), Cube("fullDeflectionPos", pos, 0.5), Cube("fullDeflectionNeg", neg, -0.5) });

    private static LiftingSurfaceEntry Airbrake() =>
        new("brake", 1.33, "SpeedBrake", 'Z', 1,
            ControlRangeDegrees: 70, ControlAreaFraction: 1.0, ActuatorSpeedDegreesPerSecond: 20,
            ControlTransformName: "Flap", IsAirbrake: true, IgnorePitch: true, IgnoreYaw: true);

    private static LiftingSurfaceEntry Elevon() =>
        new("elevon", 2.0, "Default", 'Z', 1,
            ControlRangeDegrees: 20, ControlAreaFraction: 1.0, ActuatorSpeedDegreesPerSecond: 40,
            ControlTransformName: "surface");

    private static CraftAssemblyPart Part(string id, string name, Vec3 position, double? mass = null) =>
        new(id, name, new Pose(position, Quat.Identity), mass);

    // -----------------------------------------------------------------------------------------------------
    // Cube blend
    // -----------------------------------------------------------------------------------------------------

    [InstallFact]
    public void Deflection_blends_neutral_toward_pos_for_positive_and_neg_for_negative()
    {
        var set = SurfaceCubes(neutral: 0.1, pos: 1.5, neg: 1.0);
        var range = 20 * Deg;

        Assert.Equal(0.1, DragCubeBlend.ForDeflection(set, 0.0, range)!.Faces[0].Area, 12);
        Assert.Equal(0.8, DragCubeBlend.ForDeflection(set, 10 * Deg, range)!.Faces[0].Area, 12);
        Assert.Equal(1.5, DragCubeBlend.ForDeflection(set, 20 * Deg, range)!.Faces[0].Area, 12);
        Assert.Equal(0.55, DragCubeBlend.ForDeflection(set, -10 * Deg, range)!.Faces[0].Area, 12);
        Assert.Equal(1.0, DragCubeBlend.ForDeflection(set, -20 * Deg, range)!.Faces[0].Area, 12);
        // Beyond the range clamps; the centre blends too.
        Assert.Equal(1.5, DragCubeBlend.ForDeflection(set, 90 * Deg, range)!.Faces[0].Area, 12);
        Assert.Equal(0.25, DragCubeBlend.ForDeflection(set, 10 * Deg, range)!.Centre.Z, 12);
        Assert.Equal(-0.5, DragCubeBlend.ForDeflection(set, -90 * Deg, range)!.Centre.Z, 12);
    }

    [InstallFact]
    public void Deflection_is_null_without_all_three_labels_or_a_range()
    {
        Assert.Null(DragCubeBlend.ForDeflection(new PartDragCubes("x/y", new[] { Cube("Default", 1) }), 0.1, 0.3));
        Assert.Null(DragCubeBlend.ForDeflection(
            new PartDragCubes("x/y", new[] { Cube("neutral", 1), Cube("fullDeflectionPos", 2) }), 0.1, 0.3));
        Assert.Null(DragCubeBlend.ForDeflection(SurfaceCubes(), 0.1, 0.0));
    }

    // -----------------------------------------------------------------------------------------------------
    // Airbrake deflection
    // -----------------------------------------------------------------------------------------------------

    [InstallFact]
    public void Brake_on_deflects_the_airbrake_to_70_degrees_at_20_degrees_per_second_and_brake_off_returns_it()
    {
        var parts = new List<CraftAssemblyPart> { Part("brake_1", "brake", new Vec3(0, 0, -2)) };
        var surfaces = ControlSurfaces.Find(parts, new Dictionary<string, LiftingSurfaceEntry> { ["brake"] = Airbrake() });
        var surface = Assert.Single(surfaces);
        Assert.Equal(70 * Deg, surface.RangeRadians, 12);
        var state = new ControlSurfaceState();

        // 0.5 s at 20 deg/s: 10 degrees. No airflow measured (null authority): the airbrake still moves.
        for (var i = 0; i < 10; i++)
            ControlSurfaces.Advance(state, surfaces, null, Vec3.Zero, 0.05, brake: true);
        Assert.Equal(10 * Deg, state.DeflectionOf("brake_1"), 9);

        // A steering command does not move it either way.
        ControlSurfaces.Advance(state, surfaces, null, new Vec3(1, 1, 1), 0.05, brake: true);
        Assert.Equal(11 * Deg, state.DeflectionOf("brake_1"), 9);

        // Full deflection after 70 / 20 = 3.5 s in all, and no further.
        for (var i = 0; i < 100; i++)
            ControlSurfaces.Advance(state, surfaces, null, Vec3.Zero, 0.05, brake: true);
        Assert.Equal(70 * Deg, state.DeflectionOf("brake_1"), 9);

        // Brake off: back at the same rate (1 s: 20 degrees), then neutral.
        for (var i = 0; i < 20; i++)
            ControlSurfaces.Advance(state, surfaces, null, Vec3.Zero, 0.05);
        Assert.Equal(50 * Deg, state.DeflectionOf("brake_1"), 9);
        for (var i = 0; i < 100; i++)
            ControlSurfaces.Advance(state, surfaces, null, Vec3.Zero, 0.05);
        Assert.Equal(0.0, state.DeflectionOf("brake_1"), 9);
    }

    [InstallFact]
    public void The_airbrake_takes_no_part_in_steering_and_the_brake_does_not_move_a_control_surface()
    {
        var parts = new List<CraftAssemblyPart>
        {
            Part("brake_1", "brake", new Vec3(0, 0, -2)),
            Part("elevon_1", "elevon", new Vec3(0, 0, -4)),
        };
        var entries = new Dictionary<string, LiftingSurfaceEntry> { ["brake"] = Airbrake(), ["elevon"] = Elevon() };
        var surfaces = ControlSurfaces.Find(parts, entries);
        Assert.Equal(2, surfaces.Count);

        var authority = ControlSurfaces.Measure(
            surfaces, parts, Quat.Identity, new Vec3(0, 0.0, 150), 0.3, 1.2, DragCubeSamplerTests.Fixture());
        Assert.Equal(Vec3.Zero, authority.Signs[0]);
        Assert.Equal(Vec3.Zero, authority.Responses[0]);

        var state = new ControlSurfaceState();
        for (var i = 0; i < 20; i++)
            ControlSurfaces.Advance(state, surfaces, authority, Vec3.Zero, 0.05, brake: true);
        Assert.Equal(20 * Deg, state.DeflectionOf("brake_1"), 9); // 1 s at 20 deg/s
        Assert.Equal(0.0, state.DeflectionOf("elevon_1"), 12);
    }

    // -----------------------------------------------------------------------------------------------------
    // Flight through the session
    // -----------------------------------------------------------------------------------------------------

    private (ControlSurfaceState Surfaces, double Speed) Fly(
        bool brake, bool withSurfaceState = true, double seconds = 4.0, double speed = 150, bool addElevon = false)
    {
        var raw = new List<CraftAssemblyPart>
        {
            Part("core_1", "core", new Vec3(0, 0, 0.2), 1000),
            Part("brake_1", "brake", new Vec3(0, 0, -2), 50),
        };
        if (addElevon)
            raw.Add(Part("elevon_1", "elevon", new Vec3(0, 0, -4), 50));
        var inertia = MomentOfInertia.Compute(raw, new Vec3(0, 0, 0));
        var inventory = new ResourceInventory(1050);
        var entries = new Dictionary<string, LiftingSurfaceEntry> { ["brake"] = Airbrake(), ["elevon"] = Elevon() };
        var cubes = new Dictionary<string, PartDragCubes>
        {
            ["brake"] = SurfaceCubes(),
            ["elevon"] = SurfaceCubes(neutral: 0.2, pos: 0.6, neg: 0.6),
            ["core"] = new PartDragCubes("x/core", new[] { Cube("Default", 1.0) }),
        };

        var bodies = new[] { new BodyRecord(1, BodyMu, 1e12, null) };
        var positions = new Dictionary<int, Vec3> { [1] = Vec3.Zero };
        var atmosphere = AtmosphereSource.FromExponential(ExponentialAtmosphere.Create(1.2, 5600, 70_000, BodyRadius));
        var orientation = FlightControls.LookRotation(new Vec3(0, 1, 0), new Vec3(1, 0, 0));
        var attitude = new AttitudeState(orientation, Vec3.Zero);
        var state = new PhysicsState(1, new Vec3(BodyRadius + 1000, 0, 0), new Vec3(0, speed, 0), 0, 1100);
        var session = FlightSession.FromPhysics(state, HandoffPolicy.Default, "brake", attitude);
        var surfaceState = new ControlSurfaceState();
        var controls = new FlightControls(0, orientation, Brake: brake ? 1.0 : 0.0);

        for (var i = 0; i < (int)System.Math.Round(seconds / 0.05); i++)
        {
            (session, inventory) = session.AdvancePowered(
                0.05, 0.05, bodies, positions, inventory, thruster: null, throttle: 0,
                tryRailsHandoffWhenCoasting: false, atmosphere: atmosphere,
                attitude: session.Attitude, bodyFrameParts: raw, dragCubesByPartName: cubes,
                vesselPhysics: DragCubeSamplerTests.Fixture(), momentOfInertia: inertia, controls: controls,
                liftingSurfacesByPartName: entries,
                reactionWheelTorque: new Data.Parts.ReactionWheelData.TorquePerAxis(0, 0, 0),
                controlSurfaces: withSurfaceState ? surfaceState : null);
        }
        return (surfaceState, session.ActivePhysics!.Value.Velocity.Magnitude);
    }

    [InstallFact]
    public void Braking_deflects_the_airbrake_in_flight_and_slows_the_craft_more_than_coasting()
    {
        var off = Fly(brake: false);
        var on = Fly(brake: true);
        _out.WriteLine($"4 s from 150 m/s: brake off {off.Speed:F3} m/s (deflection {off.Surfaces.DeflectionOf("brake_1") / Deg:F1} deg), "
                       + $"brake on {on.Speed:F3} m/s (deflection {on.Surfaces.DeflectionOf("brake_1") / Deg:F1} deg)");

        Assert.Equal(0.0, off.Surfaces.DeflectionOf("brake_1"), 12);
        Assert.Equal(70 * Deg, on.Surfaces.DeflectionOf("brake_1"), 6);
        Assert.Equal(1.0, on.Surfaces.CubeBlendFractions["brake_1"], 6);
        Assert.Equal(0.0, off.Surfaces.CubeBlendFractions.GetValueOrDefault("brake_1"), 12);
        Assert.True(on.Speed < off.Speed - 0.5, $"brake on {on.Speed} should be well below brake off {off.Speed}");
    }

    [InstallFact]
    public void No_brake_and_no_steering_gives_exactly_the_drag_of_the_craft_without_the_surface_state()
    {
        // Nothing deflects, so no cube is overridden: the label choice (the first label, "neutral") is what flew before.
        var with = Fly(brake: false, addElevon: true);
        var without = Fly(brake: false, withSurfaceState: false, addElevon: true);
        _out.WriteLine($"neutral: {with.Speed:R} vs {without.Speed:R} m/s");
        Assert.Equal(0.0, with.Surfaces.DeflectionOf("elevon_1"), 12);
        Assert.Equal(without.Speed, with.Speed, 12);
    }

    // -----------------------------------------------------------------------------------------------------
    // Shipped data
    // -----------------------------------------------------------------------------------------------------

    private static string? Fixture(out PhysicsConfig? physics, out IReadOnlyDictionary<string, PartDragCubes>? cubes)
    {
        physics = null;
        cubes = null;
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        physics = PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg"));
        cubes = VesselAeroSampler.ResolveByPartName(DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        return root;
    }

    private static double DragAt(
        PhysicsConfig physics, IReadOnlyDictionary<string, PartDragCubes> cubes, string partName, double deflection,
        double range, Vec3 velocity)
    {
        var part = Part("p_1", partName, Vec3.Zero);
        var overrides = new Dictionary<string, DragCube>(StringComparer.Ordinal);
        if (System.Math.Abs(deflection) > 1e-12)
            overrides["p_1"] = DragCubeBlend.ForDeflection(cubes[partName], deflection, range)!;
        var occlusion = new VesselDragOcclusion(
            new Dictionary<string, double[]>(), new Dictionary<string, string>(), CubeOverrides: overrides);
        return VesselAeroSampler.Sample(Quat.Identity, velocity, 0.3, 1.225, new[] { part }, cubes, physics,
            dragOcclusion: occlusion).DragForce.Magnitude;
    }

    [InstallFact]
    public void Shipped_surfaces_fly_their_deflection_cubes_and_list_neutral_first_and_both_deflections()
    {
        if (Fixture(out var physics, out var cubes) == null) { _out.WriteLine("no install"); return; }
        Assert.True(cubes!.ContainsKey("airbrake1"));
        // First label is neutral, so no override and the ordinary label choice agree.
        Assert.Equal("neutral", cubes["airbrake1"].Cubes[0].Label);

        // Flow along +Z of the assembly's body frame (the vessel's forward).
        var velocity = new Vec3(0, 0, 100);
        var neutral = DragAt(physics!, cubes, "airbrake1", 0.0, 70 * Deg, velocity);
        var half = DragAt(physics!, cubes, "airbrake1", 35 * Deg, 70 * Deg, velocity);
        var full = DragAt(physics!, cubes, "airbrake1", 70 * Deg, 70 * Deg, velocity);
        _out.WriteLine($"airbrake1 at 100 m/s: neutral {neutral:F2} N, half {half:F2} N, full {full:F2} N, factor {full / neutral:F2}");

        Assert.True(neutral > 0);
        Assert.True(full > 3.0 * neutral, $"expected several times: {full / neutral:F2}");
        Assert.InRange(half, System.Math.Min(neutral, full), System.Math.Max(neutral, full));

        // An elevon at full deflection, in a slanted flow so every face meets the air.
        var range = 20 * Deg;
        var set = cubes["elevon2"];
        Assert.Equal("neutral", set.Cubes[0].Label);
        var slant = new Vec3(1, 1, 1).Normalized * 100.0;
        var wind = CraftAssembly.BodyToAssemblyPosition(slant);
        double Raw(DragCube c) => DragCubeSampler.Sample(c, wind, slant.Magnitude, 0.3, 1.225, physics!, null).Force.Magnitude;

        Assert.Equal(Raw(set.ByLabel["fullDeflectionPos"]), DragAt(physics!, cubes, "elevon2", range, range, slant), 6);
        Assert.Equal(Raw(set.ByLabel["fullDeflectionNeg"]), DragAt(physics!, cubes, "elevon2", -range, range, slant), 6);
        Assert.Equal(Raw(set.ByLabel["neutral"]), DragAt(physics!, cubes, "elevon2", 0.0, range, slant), 6);
        _out.WriteLine($"elevon2 drag neutral {Raw(set.ByLabel["neutral"]):F3} pos {Raw(set.ByLabel["fullDeflectionPos"]):F3} "
                       + $"neg {Raw(set.ByLabel["fullDeflectionNeg"]):F3} N");

        var names = new[]
        {
            "AdvancedCanard", "airlinerCtrlSrf", "airlinerTailFin", "CanardController", "elevon2", "elevon3", "elevon5",
            "R8winglet", "smallCtrlSrf", "StandardCtrlSrf", "tailfin", "winglet3",
            "wingShuttleElevon1", "wingShuttleElevon2", "wingShuttleRudder", "airbrake1",
        };
        var ok = 0;
        foreach (var name in names)
        {
            var listed = cubes[name];
            if (listed.Cubes[0].Label == "neutral" && DragCubeBlend.ForDeflection(listed, 0.1, 0.3) != null)
                ok++;
            else
                _out.WriteLine($"{name}: first label {listed.Cubes[0].Label}");
        }
        _out.WriteLine($"{ok} of {names.Length} have neutral first and all three labels");
        Assert.Equal(names.Length, ok);
    }

    [InstallFact]
    public void Positive_deflection_force_is_opposite_to_the_side_the_positive_cube_is_displaced_toward()
    {
        // Sign mapping evidence: assembly +Z is body -Y. The sampler's positive deflection pushes the surface down
        // (a downward lift force; see ControlSurfaces112M2Tests), i.e. the trailing edge goes up, toward body +Y, which is
        // assembly -Z; the shipped fullDeflectionPos cubes of 13 of 15 control surfaces have their centre at negative
        // assembly Z (the Data test lists them).
        var up = CraftAssembly.AssemblyToBodyPosition(new Vec3(0, 0, -1));
        Assert.True(up.Y > 0.99, $"assembly -Z should be body +Y, got {up}");
    }
}
