// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Block 1 (gimbal data join) and Block 2 (mount build) tests for gimbal thrust vectoring (plan 024).
/// Block 1: GimbalSpec catalogue join via BuildByPartName.
/// Block 2: Mount building as a public static pure function (like MomentOfInertia.Compute).
/// Covers catalogue join, thrust share apportionment (including twin-nozzle double-count fix),
/// lever arm computation from assembly CoM, and edge cases (no gimballed engine, commented-out blocks).
/// </summary>
public class GimbalMountBuildTests
{
    [Fact]
    public void BuildByPartName_ReturnsMapPerPart_and_parses_optional_response_speed()
    {
        // Arrange: two parts, one with gimbal, one without
        var gimbalPart = PartDefinition.Parse(@"
PART
{
    name = testEngine
    mass = 1.0
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal
        gimbalRange = 5
    }
}");

        var noGimbalPart = PartDefinition.Parse(@"
PART
{
    name = testPod
    mass = 0.5
}");

        var parts = new[] { gimbalPart, noGimbalPart };

        // Act
        var result = EnginePartData.BuildByPartName(parts);

        // Assert
        Assert.Single(result);
        Assert.True(result.ContainsKey("testEngine"));
        Assert.False(result.ContainsKey("testPod"));
        Assert.Single(result["testEngine"]);
        var spec = result["testEngine"][0];
        Assert.Equal("gimbal", spec.GimbalTransformName);
        Assert.Equal(5.0, spec.GimbalRangeDegrees);

        // A newer engine with gimbalResponseSpeed (docs/18 §5.1) parses its optional fields.
        var modernEngine = PartDefinition.Parse(@"
PART
{
    name = modernEngine
    mass = 1.5
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal
        gimbalRange = 3.5
        gimbalResponseSpeed = 16
        useGimbalResponseSpeed = true
    }
}");
        var modernResult = EnginePartData.BuildByPartName(new[] { modernEngine });
        Assert.Single(modernResult);
        var modernSpec = modernResult["modernEngine"][0];
        Assert.Equal(3.5, modernSpec.GimbalRangeDegrees);
        Assert.True(modernSpec.UseGimbalResponseSpeed);
        Assert.True(modernSpec.GimbalResponseSpeed.HasValue);
        Assert.Equal(16.0, modernSpec.GimbalResponseSpeed.Value);
    }

    [Fact]
    public void BuildByPartName_WithTwinNozzles_KeepsBothBlocks()
    {
        // Arrange: engine with two gimbal blocks (twin nozzles, docs/18 §5.1)
        var twinEngine = PartDefinition.Parse(@"
PART
{
    name = twinNozzleEngine
    mass = 2.0
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal_1
        gimbalRange = 4
    }
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal_2
        gimbalRange = 4
    }
}");

        var parts = new[] { twinEngine };

        // Act
        var result = EnginePartData.BuildByPartName(parts);

        // Assert
        Assert.Single(result);
        Assert.Equal(2, result["twinNozzleEngine"].Count);
        Assert.Equal("gimbal_1", result["twinNozzleEngine"][0].GimbalTransformName);
        Assert.Equal("gimbal_2", result["twinNozzleEngine"][1].GimbalTransformName);
    }

    [Fact]
    public void BuildByPartName_WithCommentedOutBlock_ParsedAsNotActive()
    {
        // Arrange: engine with a fully commented-out gimbal block (docs/18 §5.3),
        // matching the exact format in the shipped liquidEngineLV-1_v2.cfg:
        // every line including the MODULE line itself is prefixed with //.
        var engineWithCommentedGimbal = PartDefinition.Parse(@"
PART
{
    name = liquidEngineLV-1_v2
    mass = 0.9
    MODULE
    {
        name = ModuleEngines
        maxThrust = 50
    }
    //MODULE
    //{
    //    name = ModuleGimbal
    //    gimbalTransformName = engine
    //    gimbalRange = 5
    //}
}");

        var parts = new[] { engineWithCommentedGimbal };

        // Act
        var result = EnginePartData.BuildByPartName(parts);

        // Assert: the part should NOT appear in the result because the gimbal block is commented out.
        // If the config parser does NOT strip comment lines, this test will fail and the finding is
        // that an explicit filter is needed in BuildByPartName or TryParseGimbal.
        Assert.Empty(result);
    }

    [Fact]
    public void BuildGimbalMounts_SingleEngine_CreatesOneMount()
    {
        // Arrange: a single engine part with one gimbal block at a known lever arm
        var engine = PartDefinition.Parse(@"
PART
{
    name = engine1
    mass = 0.5
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal
        gimbalRange = 5
    }
}");

        var gimbalMap = EnginePartData.BuildByPartName(new[] { engine });
        var maxThrustMap = new Dictionary<string, double> { { "engine1", 100_000.0 } };

        // Part at (0, -2, 0), CoM at origin → lever arm is (0, -2, 0)
        var part = new CraftAssemblyPart("engine1", "engine1", new Pose(
            new Vec3(0, -2, 0), Quat.Identity), 0.5);

        // Act
        var mounts = DemoFreePlaySession.BuildGimbalMounts(
            new[] { part },
            centreOfMass: Vec3.Zero,
            gimbalsByPartName: gimbalMap,
            maxThrustByPartName: maxThrustMap,
            totalThrustNewtons: 100_000.0);

        // Assert
        Assert.Single(mounts);
        var mount = mounts[0];
        // Body frame, not assembly frame: the part pose goes in as assembly (stack along +Y)
        // and comes out converted by CraftAssembly.AssemblyToBodyPosition (stack along +Z),
        // which is what gives a centreline engine yaw authority as well as pitch. These
        // expectations previously read (0, -L, 0) and were encoding the missing conversion.
        // Tolerance, not exact equality: the assembly->body conversion is a quaternion
        // rotation, so the zeroed components come back as ~4e-16 rather than 0.
        Assert.Equal(0.0, mount.ComRelativePosition.X, 9);
        Assert.Equal(0.0, mount.ComRelativePosition.Y, 9);
        Assert.Equal(-2.0, mount.ComRelativePosition.Z, 9);
        Assert.Equal(5.0 * System.Math.PI / 180.0, mount.ConeHalfAngleRadians, tolerance: 1e-10);
        Assert.Equal(100_000.0, mount.ThrustShare);  // Entire thrust, single block
    }

    [Fact]
    public void BuildGimbalMounts_TwinNozzle_ShareDividedAcrossBlocks()
    {
        // Arrange: twin-nozzle engine (two gimbal blocks), part thrust must be divided so
        // the total torque capacity is correct. With two blocks on one 100kN engine,
        // each mount should get 50kN, not 100kN (regression guard for double-counting).
        var twinEngine = PartDefinition.Parse(@"
PART
{
    name = twinNozzle
    mass = 1.0
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal_1
        gimbalRange = 4
    }
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal_2
        gimbalRange = 4
    }
}");

        var gimbalMap = EnginePartData.BuildByPartName(new[] { twinEngine });
        var maxThrustMap = new Dictionary<string, double> { { "twinNozzle", 100_000.0 } };

        var part = new CraftAssemblyPart("twinNozzle", "twinNozzle", new Pose(
            new Vec3(0, -3, 0), Quat.Identity), 1.0);

        // Act
        var mounts = DemoFreePlaySession.BuildGimbalMounts(
            new[] { part },
            centreOfMass: Vec3.Zero,
            gimbalsByPartName: gimbalMap,
            maxThrustByPartName: maxThrustMap,
            totalThrustNewtons: 100_000.0);

        // Assert: two mounts from two gimbal blocks
        Assert.Equal(2, mounts.Count);
        // Each block gets half the part's share
        Assert.Equal(50_000.0, mounts[0].ThrustShare);
        Assert.Equal(50_000.0, mounts[1].ThrustShare);
        // Same lever arm for both (same part)
        // Body frame, not assembly frame: the part pose goes in as assembly (stack along +Y)
        // and comes out converted by CraftAssembly.AssemblyToBodyPosition (stack along +Z),
        // which is what gives a centreline engine yaw authority as well as pitch. These
        // expectations previously read (0, -L, 0) and were encoding the missing conversion.
        // Tolerance, not exact equality: the assembly->body conversion is a quaternion
        // rotation, so the zeroed components come back as ~4e-16 rather than 0.
        Assert.Equal(0.0, mounts[0].ComRelativePosition.X, 9);
        Assert.Equal(0.0, mounts[0].ComRelativePosition.Y, 9);
        Assert.Equal(-3.0, mounts[0].ComRelativePosition.Z, 9);
        // Tolerance, not exact equality: the assembly->body conversion is a quaternion
        // rotation, so the zeroed components come back as ~4e-16 rather than 0.
        Assert.Equal(0.0, mounts[1].ComRelativePosition.X, 9);
        Assert.Equal(0.0, mounts[1].ComRelativePosition.Y, 9);
        Assert.Equal(-3.0, mounts[1].ComRelativePosition.Z, 9);
    }

    [Fact]
    public void BuildGimbalMounts_NoGimballedEngine_ReturnsEmpty()
    {
        // Arrange: craft with a pod and no gimballed engine
        var pod = PartDefinition.Parse(@"
PART
{
    name = pod
    mass = 0.8
}");

        var gimbalMap = EnginePartData.BuildByPartName(new[] { pod });  // Empty result

        var part = new CraftAssemblyPart("pod", "pod", new Pose(
            new Vec3(0, 0, 0), Quat.Identity), 0.8);

        // Act
        var mounts = DemoFreePlaySession.BuildGimbalMounts(
            new[] { part },
            centreOfMass: Vec3.Zero,
            gimbalsByPartName: gimbalMap,
            maxThrustByPartName: null,
            totalThrustNewtons: 0);

        // Assert: no gimbals, empty result
        Assert.Empty(mounts);
    }

    // The invariant that makes gimbal torque consistent with the force actually applied: however
    // the shares are apportioned, they must sum to the vessel's total thrust. Both apportioning
    // branches got this wrong in turn — the parsed branch handed every block on a twin-nozzle part
    // the whole part's share (double), and the fallback then divided by the block count twice
    // (half). A per-mount assertion catches neither on its own; this does.
    [Fact]
    public void BuildGimbalMounts_ThrustSharesSumToTotal_WeightedBranch()
    {
        var big = PartDefinition.Parse(@"
PART
{
    name = bigEngine
    mass = 2.0
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal
        gimbalRange = 3
    }
}");
        var twin = PartDefinition.Parse(@"
PART
{
    name = twinEngine
    mass = 2.0
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal_1
        gimbalRange = 4
    }
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal_2
        gimbalRange = 4
    }
}");
        var gimbalMap = EnginePartData.BuildByPartName(new[] { big, twin });
        var thrustMap = new Dictionary<string, double>
        {
            { "bigEngine", 150_000.0 },
            { "twinEngine", 50_000.0 },
        };
        var parts = new[]
        {
            new CraftAssemblyPart("bigEngine", "bigEngine", new Pose(new Vec3(0, -2, 0), Quat.Identity), 1.0),
            new CraftAssemblyPart("twinEngine", "twinEngine", new Pose(new Vec3(0, -4, 0), Quat.Identity), 1.0),
        };

        var mounts = DemoFreePlaySession.BuildGimbalMounts(
            parts, Vec3.Zero, gimbalMap, thrustMap, totalThrustNewtons: 200_000.0);

        Assert.Equal(3, mounts.Count);
        var sum = 0.0;
        foreach (var m in mounts)
            sum += m.ThrustShare;
        Assert.Equal(200_000.0, sum, 6);

        // And the split follows the parsed thrusts: 150 kN of 200 kN to the single-nozzle engine,
        // the remaining 50 kN halved across the twin's two blocks.
        Assert.Equal(150_000.0, mounts[0].ThrustShare, 6);
        Assert.Equal(25_000.0, mounts[1].ThrustShare, 6);
        Assert.Equal(25_000.0, mounts[2].ThrustShare, 6);

        // Two single-nozzle engines of 60 kN and 40 kN max share a 100 kN total 60 : 40 by their maximum thrust,
        // and each keeps its own lever arm (-2 and -4 m aft of the centre of mass).
        var engine1 = PartDefinition.Parse(@"
PART
{
    name = engine1
    mass = 0.5
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal
        gimbalRange = 5
    }
}");
        var engine2 = PartDefinition.Parse(@"
PART
{
    name = engine2
    mass = 0.3
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal
        gimbalRange = 5
    }
}");
        var pairMap = EnginePartData.BuildByPartName(new[] { engine1, engine2 });
        var pairThrust = new Dictionary<string, double> { { "engine1", 60_000.0 }, { "engine2", 40_000.0 } };
        var pairParts = new[]
        {
            new CraftAssemblyPart("engine1", "engine1", new Pose(new Vec3(0, -2, 0), Quat.Identity), 0.5),
            new CraftAssemblyPart("engine2", "engine2", new Pose(new Vec3(0, -4, 0), Quat.Identity), 0.3),
        };
        var pairMounts = DemoFreePlaySession.BuildGimbalMounts(
            pairParts, Vec3.Zero, pairMap, pairThrust, totalThrustNewtons: 100_000.0);
        Assert.Equal(2, pairMounts.Count);
        Assert.Equal(60_000.0, pairMounts[0].ThrustShare, tolerance: 1.0);
        Assert.Equal(40_000.0, pairMounts[1].ThrustShare, tolerance: 1.0);
        Assert.Equal(0.0, pairMounts[0].ComRelativePosition.X, 9);
        Assert.Equal(0.0, pairMounts[0].ComRelativePosition.Y, 9);
        Assert.Equal(-2.0, pairMounts[0].ComRelativePosition.Z, 9);
        Assert.Equal(0.0, pairMounts[1].ComRelativePosition.X, 9);
        Assert.Equal(0.0, pairMounts[1].ComRelativePosition.Y, 9);
        Assert.Equal(-4.0, pairMounts[1].ComRelativePosition.Z, 9);
    }

    [Fact]
    public void BuildGimbalMounts_ThrustSharesSumToTotal_FallbackBranchWithNoParsedThrust()
    {
        // No max-thrust map at all — the equal-share fallback. A twin-nozzle part is the case that
        // breaks a fallback written per part rather than per block.
        var twin = PartDefinition.Parse(@"
PART
{
    name = twinEngine
    mass = 2.0
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal_1
        gimbalRange = 4
    }
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal_2
        gimbalRange = 4
    }
}");
        var gimbalMap = EnginePartData.BuildByPartName(new[] { twin });
        var parts = new[]
        {
            new CraftAssemblyPart("twinEngine", "twinEngine", new Pose(new Vec3(0, -4, 0), Quat.Identity), 1.0),
        };

        var mounts = DemoFreePlaySession.BuildGimbalMounts(
            parts, Vec3.Zero, gimbalMap, maxThrustByPartName: null, totalThrustNewtons: 80_000.0);

        Assert.Equal(2, mounts.Count);
        var sum = 0.0;
        foreach (var m in mounts)
            sum += m.ThrustShare;
        Assert.Equal(80_000.0, sum, 6);
        Assert.Equal(40_000.0, mounts[0].ThrustShare, 6);
        Assert.Equal(40_000.0, mounts[1].ThrustShare, 6);
    }

    // A centreline engine must steer BOTH pitch and yaw. The mount join takes part poses in the
    // assembly frame, where a stack runs along +Y, but ControlTorque's axes are body frame, where it
    // runs along +Z. Without the AssemblyToBodyPosition conversion the arm came through as
    // (0, -L, 0), and since yaw capacity is thrust x arm-in-the-XZ-plane, yaw authority was exactly
    // zero — half the gimbal silently missing, on every stack rocket. Every existing authority test
    // built its mounts with body-frame arms by hand and so could not see it.
    [Fact]
    public void CentrelineEngineMountHasBothPitchAndYawArm()
    {
        var engine = PartDefinition.Parse(@"
PART
{
    name = centreEngine
    mass = 1.5
    MODULE
    {
        name = ModuleGimbal
        gimbalTransformName = gimbal
        gimbalRange = 5
    }
}");
        var gimbalMap = EnginePartData.BuildByPartName(new[] { engine });

        // Assembly frame: the stack axis is +Y, so an engine below the CoM is at (0, -4, 0).
        var parts = new[]
        {
            new CraftAssemblyPart("centreEngine", "centreEngine", new Pose(new Vec3(0, -4, 0), Quat.Identity), 1.0),
        };

        var mounts = DemoFreePlaySession.BuildGimbalMounts(
            parts, Vec3.Zero, gimbalMap, maxThrustByPartName: null, totalThrustNewtons: 100_000.0);

        var arm = Assert.Single(mounts).ComRelativePosition;

        // Body frame: the same engine sits 4 m aft along -Z.
        Assert.Equal(0.0, arm.X, 9);
        Assert.Equal(0.0, arm.Y, 9);
        Assert.Equal(-4.0, arm.Z, 9);

        // Which is what gives it authority on both axes: pitch uses the Y-Z plane, yaw the X-Z one.
        var pitchArm = System.Math.Sqrt(arm.Y * arm.Y + arm.Z * arm.Z);
        var yawArm = System.Math.Sqrt(arm.X * arm.X + arm.Z * arm.Z);
        Assert.Equal(4.0, pitchArm, 9);
        Assert.Equal(4.0, yawArm, 9);
    }
}
