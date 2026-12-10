// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 088: a craft launched on the runway starts upright. These pin the pure attitude rule. The convention
/// they rely on, proven first: <c>FlightControls.LookRotation(forward, up)</c> maps body +Z to forward and
/// body +Y to up.
/// </summary>
public class RunwaySpawnAttitude088Tests
{
    private const double Eps = 1e-9;

    private static void AssertNear(Vec3 expected, Vec3 actual, string what)
    {
        Assert.True((expected - actual).Magnitude < 1e-6, $"{what}: expected {expected}, got {actual}");
    }

    [Fact]
    public void LookRotation_maps_body_Z_to_forward_and_body_Y_to_up()
    {
        var forward = new Vec3(1, 0, 0);
        var up = new Vec3(0, 1, 0);
        var q = FlightControls.LookRotation(forward, up);
        AssertNear(forward, q.Rotate(Vec3.UnitZ), "body +Z");
        AssertNear(up, q.Rotate(Vec3.UnitY), "body +Y");
    }

    [Fact]
    public void No_craft_down_stands_assembly_up_radial_and_rolls_down_the_strip()
    {
        // Radial-out +Y, strip along +X. Craft up is body +Z; forward is body -Y (the plane's nose).
        var radial = new Vec3(0, 1, 0);
        var strip = new Vec3(1, 0, 0);
        var q = SurfaceSpawnAttitude.Compute(radial, strip, null);
        AssertNear(radial, q.Rotate(Vec3.UnitZ), "body +Z -> radial-out");
        AssertNear(strip, q.Rotate(-Vec3.UnitY), "body -Y -> strip");
    }

    [Fact]
    public void Craft_down_body_minus_Y_puts_body_plus_Y_radial_and_forward_on_the_strip()
    {
        // Gear along body -Y: the craft's up is body +Y (the plan text says "+Y maps to -radial", which
        // contradicts its own "craft up is -craftDown"; the down direction maps to -radial, so +Y maps to +radial).
        var radial = new Vec3(0, 1, 0);
        var strip = new Vec3(1, 0, 0);
        var q = SurfaceSpawnAttitude.Compute(radial, strip, -Vec3.UnitY);
        AssertNear(radial, q.Rotate(Vec3.UnitY), "body +Y (up) -> radial-out");
        AssertNear(-radial, q.Rotate(-Vec3.UnitY), "body -Y (down) -> -radial");
        AssertNear(strip, q.Rotate(Vec3.UnitZ), "body +Z (forward) -> strip");
    }

    [Theory]
    [InlineData(0.0, 0.0, 0.0)]
    [InlineData(1.0, 1.0, -1.0)]
    public void Result_is_level_and_upright(double dx, double dy, double dz)
    {
        Vec3? down = dx == 0.0 && dy == 0.0 && dz == 0.0 ? null : new Vec3(dx, dy, dz).Normalized;
        var radial = new Vec3(0.3, 0.8, 0.5).Normalized;
        // A heading with a radial component, which must be projected out.
        var strip = new Vec3(1, 0.2, -0.4);
        var q = SurfaceSpawnAttitude.Compute(radial, strip, down);

        var (craftForward, craftUp) = SurfaceSpawnAttitude.CraftFrame(down);
        var upWorld = q.Rotate(craftUp);
        var forwardWorld = q.Rotate(craftForward);
        Assert.True(System.Math.Abs(Vec3.Dot(upWorld, radial) - 1.0) < Eps, "craft up . radial = 1");
        Assert.True(System.Math.Abs(Vec3.Dot(forwardWorld, radial)) < Eps, "craft forward . radial = 0");

        var level = strip - radial * Vec3.Dot(strip, radial);
        Assert.True(Vec3.Dot(forwardWorld, level.Normalized) > 1.0 - Eps, "craft forward along the strip");
    }

    [Fact]
    public void Pad_case_without_strip_is_the_old_pad_attitude()
    {
        var radial = new Vec3(0.3, 0.8, 0.5);
        var expected = FlightControls.LookRotation(radial, SurfaceSpawnAttitude.PadUpHint);
        var q = SurfaceSpawnAttitude.Compute(radial, null, null);
        AssertNear(expected.Rotate(Vec3.UnitZ), q.Rotate(Vec3.UnitZ), "body +Z");
        AssertNear(expected.Rotate(Vec3.UnitY), q.Rotate(Vec3.UnitY), "body +Y");
        AssertNear(expected.Rotate(Vec3.UnitX), q.Rotate(Vec3.UnitX), "body +X");
    }

    // ---- Session tests: the rule wired into Create and TrySpawnCraftOnSurface -------------------------

    private const string BodiesText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
        }
        """;

    private const string LegPart = """

        PART
        {
            name = test.leg
            title = Test Leg
            category = Ground
            mass = 0.001
            MODULE
            {
                name = ModuleWheelBase
                wheelType = LEG
                radius = 0.1
            }
            MODULE
            {
                name = ModuleWheelSuspension
                springRatio = 33
                damperRatio = 2.2
                suspensionDistance = 0.5
                maximumLoad = 0.05
            }
            MODULE
            {
                name = ModuleWheelDeployment
            }
        }
        """;

    private static string LegPartText(string name, string pos, string rot) =>
        "\nPART\n{\n    part = " + name + "\n    pos = " + pos + "\n    rot = " + rot
        + "\n    link = demo.probeCore_1\n    MODULE\n    {\n        name = ModuleWheelDeployment\n"
        + "        stateString = Deployed\n        position = 1\n    }\n}\n";

    /// <summary>A probe core and tank with four legs. <paramref name="legRot"/> turns the legs' local down.</summary>
    private static string LegCraft(string legRot) =>
        "ship = Test Lander\nversion = periapsis-test\ntype = SPH\n\n"
        + "PART\n{\n    part = demo.probeCore_1\n    pos = 0,0,0\n    rot = 0,0,0,1\n    link = demo.fuelTank_2\n}\n\n"
        + "PART\n{\n    part = demo.fuelTank_2\n    pos = 0,1,0\n    rot = 0,0,0,1\n    link = demo.probeCore_1\n}\n"
        + LegPartText("test.leg_3", "1,-0.3,1", legRot)
        + LegPartText("test.leg_4", "-1,-0.3,1", legRot)
        + LegPartText("test.leg_5", "1,-0.3,-1", legRot)
        + LegPartText("test.leg_6", "-1,-0.3,-1", legRot);

    private sealed record Fixture(string CraftPath, PartCatalogue Catalogue, IReadOnlyDictionary<string, double> Densities);

    private static Fixture MakeFixture(string? craftText = null)
    {
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText + LegPart);
        var densities = CraftResourceBuilder.DensityMap(
            ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-088-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "craft.craft");
        File.WriteAllText(path, craftText ?? TestCraftHelper.TestCraftText);
        return new Fixture(path, catalogue, densities);
    }

    private static DemoFreePlaySession Create(Fixture f, Vec3? position = null, Vec3? nose = null) =>
        DemoFreePlaySession.Create(
            bodyId: 2,
            bodiesConfigText: BodiesText,
            spawnOnPad: true,
            externalCraftPath: f.CraftPath,
            externalPartCatalogue: f.Catalogue,
            externalResourceDensities: f.Densities,
            surfaceSpawnBodyFixed: position,
            surfaceSpawnNoseBodyFixed: nose);

    private static (Vec3 Position, Vec3 Nose) Strip(DemoFreePlaySession pad)
    {
        var p = pad.PadBodyFixedPosition;
        var radialOut = p.Normalized;
        var east = Vec3.Cross(Vec3.UnitY, radialOut);
        east = east.SqrMagnitude > 1e-12 ? east.Normalized : Vec3.Cross(Vec3.UnitZ, radialOut).Normalized;
        return ((p + east * 1000.0).Normalized * p.Magnitude, east);
    }

    [Fact]
    public void Create_runway_toy_craft_stands_on_assembly_up_at_runway_plus_aft_clearance()
    {
        var f = MakeFixture();
        var (position, nose) = Strip(Create(f));
        var session = Create(f, position, nose);
        var phys = session.PrimaryPhysics!.Value;
        var radialOut = phys.Position.Normalized;

        Assert.True(Vec3.Dot(session.EffectiveAttitude.Rotate(Vec3.UnitZ).Normalized, radialOut) > 1.0 - 1e-9,
            "body +Z (assembly +Y) maps to radial-out");
        Assert.True(session.AftClearance > 0.1, "fixture sanity: the toy craft has an aft clearance");
        var expected = position.Magnitude + session.AftClearance;
        Assert.True(System.Math.Abs(phys.Position.Magnitude - expected) < 1e-6,
            $"CoM radius {phys.Position.Magnitude:F4} should be runway radius + AftClearance = {expected:F4}");
        Assert.False(session.IsRestingOnPad, "a runway spawn is never on the pad deck");

        // The same through TrySpawnCraftOnSurface (the path the game takes): same direction, same aft clearance.
        var spawned = Create(f);
        Assert.True(spawned.TrySpawnCraftOnSurface(f.CraftPath, f.Catalogue, f.Densities, position, nose));
        var spawnedPhys = spawned.PrimaryPhysics!.Value;
        Assert.True(Vec3.Dot(spawned.EffectiveAttitude.Rotate(Vec3.UnitZ).Normalized, spawnedPhys.Position.Normalized) > 1.0 - 1e-9);
        Assert.True(System.Math.Abs(spawnedPhys.Position.Magnitude - (position.Magnitude + spawned.AftClearance)) < 1e-6);
    }

    [Fact]
    public void Create_runway_craft_whose_legs_agree_with_assembly_down_gets_the_pad_rule()
    {
        // Identity rotation: the legs point along assembly -Y = body -Z, so no override.
        var f = MakeFixture(LegCraft("0,0,0,1"));
        var (position, nose) = Strip(Create(f));
        var session = Create(f, position, nose);
        var phys = session.PrimaryPhysics!.Value;
        Assert.True(Vec3.Dot(session.EffectiveAttitude.Rotate(Vec3.UnitZ).Normalized, phys.Position.Normalized) > 1.0 - 1e-9);
        Assert.True(System.Math.Abs(phys.Position.Magnitude - (position.Magnitude + session.AftClearance)) < 1e-6,
            "no override: the aft clearance applies");
    }

    [Fact]
    public void Create_runway_craft_built_with_legs_along_assembly_plus_Z_stands_on_them()
    {
        // Rotation of -90 degrees about X turns the legs' local down onto assembly +Z = body -Y: the legs are
        // 90 degrees from body -Z, so the override applies and craft up is body +Y.
        var f = MakeFixture(LegCraft("-0.70710678,0,0,0.70710678"));
        var (position, nose) = Strip(Create(f));
        var session = Create(f, position, nose);
        var phys = session.PrimaryPhysics!.Value;
        var radialOut = phys.Position.Normalized;

        var legDown = session.EffectiveAttitude.Rotate(-Vec3.UnitY).Normalized;
        Assert.True(Vec3.Dot(legDown, -radialOut) > 1.0 - 1e-6,
            $"the legs' down (body -Y) points at the ground, dot with -radial = {Vec3.Dot(legDown, -radialOut):F6}");
        var forward = session.EffectiveAttitude.Rotate(Vec3.UnitZ).Normalized;
        Assert.True(System.Math.Abs(Vec3.Dot(forward, radialOut)) < 1e-6, "level");
        Assert.True(Vec3.Dot(forward, nose.Normalized) > 0.999, "forward along the strip");

        // Height: sphere clearance along radial at the seeded attitude, not the aft clearance.
        var clearance = session.LowestPointBelowComMetres(radialOut);
        Assert.True(System.Math.Abs(phys.Position.Magnitude - (position.Magnitude + clearance)) < 1e-6,
            $"CoM radius {phys.Position.Magnitude:F4} should be runway radius + sphere clearance {clearance:F4}");
    }

    [Fact]
    public void TrySpawnCraftOnSurface_runway_matches_Create()
    {
        var f = MakeFixture(LegCraft("-0.70710678,0,0,0.70710678"));
        var (position, nose) = Strip(Create(f));
        var fromCreate = Create(f, position, nose);

        var session = Create(f);
        Assert.True(session.TrySpawnCraftOnSurface(f.CraftPath, f.Catalogue, f.Densities, position, nose));
        var phys = session.PrimaryPhysics!.Value;
        var created = fromCreate.PrimaryPhysics!.Value;

        var a = session.EffectiveAttitude;
        var b = fromCreate.EffectiveAttitude;
        foreach (var axis in new[] { Vec3.UnitX, Vec3.UnitY, Vec3.UnitZ })
            Assert.True((a.Rotate(axis) - b.Rotate(axis)).Magnitude < 1e-6, "same attitude as a fresh runway Create");
        Assert.True(System.Math.Abs(phys.Position.Magnitude - created.Position.Magnitude) < 1e-6,
            "same CoM radius as a fresh runway Create");
        Assert.False(session.IsRestingOnPad);
    }

}
