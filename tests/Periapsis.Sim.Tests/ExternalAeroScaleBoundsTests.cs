// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2365 (slice A2): a hosted mod's aerodynamic load is scaled by this sample's dynamic pressure over the load's. Two bounds keep the scale sane:
/// a load recorded below <see cref="VesselAeroSampler.MinExternalLoadDynamicPressurePa"/> is not scaled (the whole vessel is our own sample instead), and
/// the ratio is capped at <see cref="VesselAeroSampler.MaxExternalLoadScale"/>. Without either, the first Two-Stage Lander flight under the realism set ran away
/// to 1e31 m/s within one tick.
/// </summary>
public sealed class ExternalAeroScaleBoundsTests
{
    private const string Cfg = """
        dragMultiplier = 1
        dragCubeMultiplier = 1
        angularDragMultiplier = 1
        liftMultiplier = 1
        liftDragMultiplier = 1
        bodyLiftMultiplier = 1
        partRBMassMin = 1
        DRAG_TIP { key = 0 1 0 0 }
        DRAG_SURFACE { key = 0 1 0 0 }
        DRAG_TAIL { key = 0 1 0 0 }
        DRAG_MULTIPLIER { key = 0 1 0 0 }
        DRAG_CD { key = 0 1 0 0 }
        DRAG_CD_POWER { key = 0 1 0 0 }
        DRAG_PSEUDOREYNOLDS { key = 0 1 0 0 }
        LIFTING_SURFACE_CURVES
        {
            LIFTING_SURFACE
            {
                name = Default
                lift { key = 0 0 1 1
                       key = 1 1 1 1 }
                liftMach { key = 0 1 0 0 }
                drag { key = 0 0.1 0 0 }
                dragMach { key = 0 1 0 0 }
            }
        }
        """;

    private const double Density = 1.225;
    private const double Mach = 0.0;
    private const double Tolerance = 1e-9;

    private static readonly PhysicsConfig Physics = PhysicsConfig.Parse(Cfg);

    private static DragCube Cube(string label, double area)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new DragCubeFace(area, 0.5, 1.0);
        return new DragCube(label, faces, new Periapsis.Data.Geometry.Vec3d(0, 0, 0), new Periapsis.Data.Geometry.Vec3d(1, 1, 1));
    }

    private static readonly IReadOnlyDictionary<string, PartDragCubes> Cubes = new Dictionary<string, PartDragCubes>(StringComparer.Ordinal)
    {
        ["canopy"] = new PartDragCubes("x/y", new[] { Cube("Default", 1.0) }),
        ["pod"] = new PartDragCubes("x/y", new[] { Cube("Default", 2.0) }),
    };

    private static readonly CraftAssemblyPart Canopy = new("chute_1", "canopy", new Pose(Vec3.Zero, Quat.Identity), 10.0);
    private static readonly CraftAssemblyPart Pod = new("pod_1", "pod", new Pose(new Vec3(0, 0, 1), Quat.Identity), 1000.0);
    private static readonly IReadOnlyList<CraftAssemblyPart> Parts = new[] { Canopy, Pod };
    private static readonly IReadOnlyList<CraftAssemblyPart> NoParts = Array.Empty<CraftAssemblyPart>();
    private static readonly IReadOnlyDictionary<string, PartDragCubes> NoCubes = new Dictionary<string, PartDragCubes>(StringComparer.Ordinal);

    private static VesselDragOcclusion Occlusion(ExternalAeroLoad? external) =>
        new(new Dictionary<string, double[]>(), new Dictionary<string, string>(), ExternalAero: external);

    /// <summary>The pad case: a 1.5 N load recorded at 9.7e-12 Pa, sampled at 0.16 m/s. The answer is our own sample, not a 1e9 N scaled load.</summary>
    [Fact]
    public void Load_below_the_minimum_pressure_is_replaced_by_our_own_sample()
    {
        var flow = new Vec3(0, 0, -0.16);
        var external = new ExternalAeroLoad(new Vec3(0, 0, 1.479), Vec3.Zero, 9.711e-12);

        var withLoad = VesselAeroSampler.Sample(Quat.Identity, flow, Mach, Density, Parts, Cubes, Physics, dragOcclusion: Occlusion(external));
        var ownOnly = VesselAeroSampler.Sample(Quat.Identity, flow, Mach, Density, Parts, Cubes, Physics, dragOcclusion: Occlusion(null));

        Assert.True((withLoad.NetForce - ownOnly.NetForce).Magnitude <= Tolerance,
            $"net force with a pad-pressure load {withLoad.NetForce}, own sample {ownOnly.NetForce}");
        Assert.True(withLoad.NetForce.Magnitude < 1.0, $"net force {withLoad.NetForce} should be the vessel's own (well under 1 N at 0.16 m/s)");
    }

    /// <summary>A load recorded at 1 kPa, sampled at ten times that speed (a q ratio of 100): the scale is clamped to <see cref="VesselAeroSampler.MaxExternalLoadScale"/>.</summary>
    [Fact]
    public void Scale_is_clamped_to_the_maximum_ratio()
    {
        var external = new ExternalAeroLoad(new Vec3(0, 0, 1), Vec3.Zero, 1000.0);
        var speed = System.Math.Sqrt(2.0 * 1000.0 / Density) * 10.0;

        var result = VesselAeroSampler.Sample(Quat.Identity, new Vec3(0, 0, -speed), Mach, Density, NoParts, NoCubes, Physics,
            dragOcclusion: Occlusion(external));

        Assert.True(System.Math.Abs(result.NetForce.Z - VesselAeroSampler.MaxExternalLoadScale) <= Tolerance,
            $"net force z {result.NetForce.Z}: expected the clamp {VesselAeroSampler.MaxExternalLoadScale} times the load, not a ratio of 100");
    }

    /// <summary>
    /// The integrator case: a vessel at rest relative to the air at sea level (0.16 m/s of air speed), with the pad-pressure load of the lander. One
    /// step of 1/30 s changes the velocity by gravity alone, well under 1 m/s.
    /// </summary>
    [Fact]
    public void One_step_from_rest_with_a_pad_pressure_load_changes_speed_by_gravity_only()
    {
        const double radius = 600_000.0;
        const double mu = 9.81 * radius * radius;
        var atmosphere = AtmosphereSource.FromExponential(Periapsis.Sim.Aero.ExponentialAtmosphere.Create(Density, 5600, 70_000, radius));
        var state = new PhysicsState(0, new Vec3(0, radius, 0), new Vec3(0, 0, 0.16), 0.0, 7141.0);
        var attitude = new AttitudeState(Quat.Identity, Vec3.Zero);
        var external = new ExternalAeroLoad(new Vec3(0, 0, 1.479), Vec3.Zero, 9.711e-12);

        var (next, _, _) = PhysicsIntegrator.StepWithAttitude(state, attitude, mu, 1.0 / 30.0, 7141.0, Vec3.Zero, Vec3.Zero, 1.0e6, 1.0,
            atmosphere, NoParts, NoCubes, Physics, null, null, Occlusion(external));

        Assert.True((next.Velocity - state.Velocity).Magnitude < 1.0,
            $"speed changed by {(next.Velocity - state.Velocity).Magnitude} m/s in one step (1e9 N before plan 2365)");
    }
}
