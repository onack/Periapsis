// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Drag-cube blending and parachute cube selection (plan 050, Block 3).
/// </summary>
public class DragCubeBlendTests
{
    private readonly ITestOutputHelper _out;
    public DragCubeBlendTests(ITestOutputHelper o) => _out = o;

    private static DragCube Cube(string label, double area, double coeff, double length, double c, double e)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new DragCubeFace(area * (i + 1), coeff, length);
        return new DragCube(label, faces, new Vec3d(c, c, c), new Vec3d(e, e, e));
    }

    [Fact]
    public void Blend_end_points_equal_the_inputs_and_midpoint_is_halfway()
    {
        var a = Cube("A", 1.0, 0.5, 0.2, 0.0, 1.0);
        var b = Cube("B", 9.0, 0.9, 1.0, 2.0, 3.0);

        var at0 = DragCubeBlend.Blend(a, b, 0.0);
        var at1 = DragCubeBlend.Blend(a, b, 1.0);
        var mid = DragCubeBlend.Blend(a, b, 0.5);
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(a.Faces[i].Area, at0.Faces[i].Area, 12);
            Assert.Equal(b.Faces[i].Area, at1.Faces[i].Area, 12);
            Assert.Equal(b.Faces[i].Coefficient, at1.Faces[i].Coefficient, 12);
            Assert.Equal(b.Faces[i].Length, at1.Faces[i].Length, 12);
            Assert.Equal((a.Faces[i].Area + b.Faces[i].Area) / 2, mid.Faces[i].Area, 12);
            Assert.Equal(0.7, mid.Faces[i].Coefficient, 12);
            Assert.Equal(0.6, mid.Faces[i].Length, 12);
        }
        Assert.Equal(1.0, mid.Centre.X, 12);
        Assert.Equal(2.0, mid.Extent.Y, 12);

        // Clamped outside [0, 1].
        Assert.Equal(b.Faces[0].Area, DragCubeBlend.Blend(a, b, 1.5).Faces[0].Area, 12);
        Assert.Equal(a.Faces[0].Area, DragCubeBlend.Blend(a, b, -1).Faces[0].Area, 12);
    }

    [Fact]
    public void Chute_state_selects_packed_semi_deployed_or_a_blend()
    {
        var packed = Cube(DragCubeBlend.PackedLabel, 1, 0.5, 0.5, 0, 1);
        var semi = Cube(DragCubeBlend.SemiDeployedLabel, 5, 0.5, 0.5, 0, 1);
        var full = Cube(DragCubeBlend.DeployedLabel, 200, 0.5, 0.5, 0, 1);
        var cubes = new PartDragCubes("Squad/Parts/Utility/parachuteLarge/parachuteLarge", new[] { packed, semi, full });

        Assert.Same(packed, DragCubeBlend.ForParachuteState(new ParachuteState(ParachutePhase.Stowed), cubes));
        Assert.Same(packed, DragCubeBlend.ForParachuteState(new ParachuteState(ParachutePhase.Armed), cubes));
        Assert.Same(packed, DragCubeBlend.ForParachuteState(new ParachuteState(ParachutePhase.Cut), cubes));
        Assert.Same(semi, DragCubeBlend.ForParachuteState(new ParachuteState(ParachutePhase.SemiDeployed, 1), cubes));
        Assert.Same(full, DragCubeBlend.ForParachuteState(new ParachuteState(ParachutePhase.Deployed, 1), cubes));

        var opening = DragCubeBlend.ForParachuteState(new ParachuteState(ParachutePhase.SemiDeploying, 0.25), cubes)!;
        Assert.Equal(1 + 0.25 * (5 - 1), opening.Faces[0].Area, 12);
        var deploying = DragCubeBlend.ForParachuteState(new ParachuteState(ParachutePhase.Deploying, 0.5), cubes)!;
        Assert.Equal((5 + 200) / 2.0, deploying.Faces[0].Area, 12);

        // A missing label returns null, so the sampler falls back.
        var missing = new PartDragCubes("x/y", new[] { Cube("Default", 1, 0.5, 0.5, 0, 1) });
        Assert.Null(DragCubeBlend.ForParachuteState(new ParachuteState(ParachutePhase.Deployed, 1), missing));
        Assert.Null(DragCubeBlend.ForParachuteState(new ParachuteState(ParachutePhase.Deploying, 0.5), missing));
    }

    /// <summary>
    /// Plan 050 at sampler level, on real data: the Mk16-XL's <c>DEPLOYED</c> cube, supplied through
    /// <see cref="VesselDragOcclusion.CubeOverrides"/>, falling along the stack axis at Mach 0.02 in
    /// sea-level air. The expected area uses DRAG_CD with extrapolation (plan 054): deployed chute
    /// faces have Cd 6.5–8.6, which the curve evaluates as identity past its last key (tangent 1).
    /// Before plan 054 the curve clamped to 1 and the area was ~93.7 m²; with extrapolation the
    /// effective drag area rises to ~2064 m², matching the physical expectation for a parachute canopy.
    /// </summary>
    /// <remarks>
    /// Body frame runs the stack along +Z (<c>CraftAssembly.AssemblyToBodyBasis</c>), so the flow is
    /// along body Z, not Y — flow along body Y meets the canopy edge-on.
    /// </remarks>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Real_Mk16XL_deployed_override_gives_the_probed_drag_area()
    {
        var root = KspInstallRoot();
        Assert.NotNull(root);

        var byName = VesselAeroSampler.ResolveByPartName(DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        var physics = PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg"));
        Assert.True(byName.TryGetValue("parachuteLarge", out var cubes), "parachuteLarge must have drag cubes");
        var deployed = cubes!.ByLabel[DragCubeBlend.DeployedLabel];

        var parts = new[] { new CraftAssemblyPart("chute_1", "parachuteLarge", new Pose(Vec3.Zero, Quat.Identity), MassKg: 100.0) };
        var withOverride = new VesselDragOcclusion(
            new Dictionary<string, double[]>(), new Dictionary<string, string>(),
            CubeOverrides: new Dictionary<string, DragCube> { ["chute_1"] = deployed });
        var noOverride = new VesselDragOcclusion(
            new Dictionary<string, double[]>(), new Dictionary<string, string>());

        const double rho = 1.225, mach = 0.02, speed = 6.8;
        double Area(Vec3 flow, VesselDragOcclusion occ)
        {
            var r = VesselAeroSampler.Sample(Quat.Identity, flow * speed, mach, rho, parts, byName, physics, dragOcclusion: occ);
            return r.DragForce.Magnitude / (0.5 * rho * speed * speed);
        }

        var axialMinus = Area(new Vec3(0, 0, -1), withOverride);
        var axialPlus = Area(new Vec3(0, 0, 1), withOverride);
        var side = Area(new Vec3(0, 1, 0), withOverride);
        var packed = Area(new Vec3(0, 0, -1), noOverride);
        _out.WriteLine($"DEPLOYED: axial -Z {axialMinus:F2} m², +Z {axialPlus:F2} m², side +Y {side:F2} m²; "
            + $"no override -Z {packed:F2} m²");

        // Plan 054: DRAG_CD extrapolation raises the deployed area from ~93.7 m² (clamp) to ~2064 m².
        // The exact value depends on the installed PartDatabase.cfg face coefficients and the curve
        // extrapolation; pin it within 1 % of the measured value.
        const double expectedDeployedArea = 2063.92;
        Assert.InRange(axialMinus, expectedDeployedArea * 0.99, expectedDeployedArea * 1.01);
        Assert.InRange(axialPlus, expectedDeployedArea * 0.99, expectedDeployedArea * 1.01);
        Assert.True(side < axialMinus, "the canopy must present more area along the stack axis than edge-on");

        // Without the override the label choice picks PACKED: faces have Cd < 1, so extrapolation
        // does not affect them. 17.03 N in the same probe, 0.60 m². Plan 172 briefly made it 0.906 m² (Cd 1 for
        // coefficients of 1 or less); plan 174 withdrew that rule (the 0.906 fitted flattened cubes), so it is 0.6012 m² again.
        const double probePacked = 0.6012;
        Assert.InRange(packed, probePacked * 0.99, probePacked * 1.01);
    }

    private static string? KspInstallRoot()
    {
        var dataDir = Periapsis.Data.Tests.KspCorpus.KspDataDirectory;
        foreach (var c in new[] { dataDir, dataDir is null ? null : Path.GetDirectoryName(dataDir) })
            if (!string.IsNullOrEmpty(c) && File.Exists(Path.Combine(c, "PartDatabase.cfg")))
                return c;
        return null;
    }
}
