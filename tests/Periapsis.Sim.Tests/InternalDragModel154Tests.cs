// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 154: a surface with the internal drag model drops its cube drag; one without keeps it.</summary>
public class InternalDragModel154Tests
{
    private static DragCube Cube()
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new DragCubeFace(2.0, 0.5, 1.0);
        return new DragCube("Default", faces, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));
    }

    private static VesselAeroResult Run(bool internalModel, bool disabled = false)
    {
        var cubes = new Dictionary<string, PartDragCubes> { ["wing"] = new("x/wing", new[] { Cube() }) };
        var entries = new Dictionary<string, LiftingSurfaceEntry>
        {
            ["wing"] = new("wing", 2.0, "Default", 'Z', 1, UseInternalDragModel: internalModel),
        };
        var part = new CraftAssemblyPart("wing_1", "wing", new Pose(new Vec3(0, 0, -1), Quat.Identity), 100.0);
        var occlusion = new VesselDragOcclusion(new Dictionary<string, double[]>(), new Dictionary<string, string>(),
            DisabledLiftingSurfaces: disabled ? new HashSet<string> { "wing_1" } : null);
        return VesselAeroSampler.Sample(Quat.Identity, new Vec3(0, 0.3, 150), 0.45, 1.2, new[] { part }, cubes,
            DragCubeSamplerTests.Fixture(), liftingSurfacesByPartName: entries, dragOcclusion: occlusion);
    }

    [Fact]
    public void Internal_drag_model_removes_the_cube_force_and_keeps_surface_force()
    {
        var cube = Run(false);
        var surface = Run(true);

        Assert.True(cube.DragForce.Magnitude > 1.0);
        Assert.True(surface.DragForce.Magnitude < 1e-9, $"cube drag {surface.DragForce.Magnitude}");
        Assert.True(surface.LiftForce.Magnitude > 1.0);
        // Lift force is identical either way; the net differs by exactly the cube force.
        Assert.True((surface.LiftForce - cube.LiftForce).Magnitude < 1e-9);
        Assert.True((cube.NetForce - surface.NetForce - cube.DragForce).Magnitude < 1e-6);

        // A disabled surface keeps its cube drag.
        var plain = Run(false, disabled: true);
        var internalDisabled = Run(true, disabled: true);
        Assert.True((plain.DragForce - internalDisabled.DragForce).Magnitude < 1e-9);
        Assert.True(internalDisabled.DragForce.Magnitude > 1.0);
    }
}
