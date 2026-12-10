// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1738: a rover drives (W) and steers ahead/behind along the horizontal facing of its controlling part (<see cref="DriveFacing"/>), not along
/// the old rule (body +Z projected off the suspension axis). Pure rules need no install; the craft checks use the stock <c>Crater Crawler</c>.
/// </summary>
public class ControlFacing1738Tests
{
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;

    // ---- pure rules (no install) ----

    [Fact]
    public void A_horizontal_facing_is_projected_off_the_axis_and_a_vertical_one_has_no_direction()
    {
        var axis = Vec3.UnitZ;
        var along = DriveFacing.HorizontalAlong(-Vec3.UnitY, axis);
        Assert.NotNull(along);
        Assert.True((along!.Value - -Vec3.UnitY).Magnitude < 1e-12);

        // A facing with a small tilt keeps only its horizontal part, normalised.
        var tilted = (-Vec3.UnitY + Vec3.UnitZ * 0.3).Normalized;
        var projected = DriveFacing.HorizontalAlong(tilted, axis);
        Assert.NotNull(projected);
        Assert.True(System.Math.Abs(projected!.Value.Magnitude - 1) < 1e-12);
        Assert.True(System.Math.Abs(Vec3.Dot(projected.Value, axis)) < 1e-12);

        // A facing along the axis (vertical) has no horizontal direction: the caller keeps the old rule.
        Assert.Null(DriveFacing.HorizontalAlong(Vec3.UnitZ, axis));
        Assert.Null(DriveFacing.HorizontalAlong(null, axis));

        // A command part faces its own plus Z; a part with no control declares no facing.
        Assert.Equal(Vec3.UnitZ, DriveFacing.PartFacingAxis(CommandPart()) ?? Vec3.Zero);
        Assert.Null(DriveFacing.PartFacingAxis(PlainPart()));
    }

    // ---- stock Crater Crawler ----

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Crater_Crawler_drives_and_steers_along_its_control_facing()
    {
        var session = CraterCrawler(craftText: null);
        if (session is null)
            return;
        var facing = session.ControlDriveFacing;
        Assert.NotNull(facing);
        Assert.True(System.Math.Abs(facing!.Value.Magnitude - 1) < 1e-9);
        Assert.True(System.Math.Abs(Vec3.Dot(facing.Value, Vec3.UnitY)) > 0.99, "the stock Crater Crawler's facing is along body Y (its wheelbase axis)");
        AssertWheelsRollAlong(session, facing.Value);
        var ahead = session.WheelSteerAxis(P);
        Assert.True(Vec3.Dot(ahead, facing.Value) > 0.999, "the ahead axis follows the facing");
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void A_lander_can_turned_on_its_side_makes_the_wheels_roll_along_its_facing_not_the_old_rule()
    {
        // The stock craft with its command pod turned 90 degrees about the craft's own Y: the facing becomes horizontal along body X, and the
        // old rule (body +Z, then -Y) would roll the wheels along -Y. The wheels must follow the pod.
        var text = CraterCrawlerTextWithLanderRotation("0,0.70710678,0,0.70710678");
        var session = CraterCrawler(text);
        if (session is null)
            return;
        var facing = session.ControlDriveFacing;
        Assert.NotNull(facing);
        Assert.True(System.Math.Abs(Vec3.Dot(facing!.Value, Vec3.UnitX)) > 0.99, $"facing {facing.Value}");
        AssertWheelsRollAlong(session, facing.Value);
        foreach (var e in session.PrimaryContactElements)
        {
            var oldRule = Vec3.UnitZ - e.AxisVesselFrame * Vec3.Dot(Vec3.UnitZ, e.AxisVesselFrame);
            if (oldRule.SqrMagnitude < 0.01)
                oldRule = -Vec3.UnitY - e.AxisVesselFrame * Vec3.Dot(-Vec3.UnitY, e.AxisVesselFrame);
            Assert.True(System.Math.Abs(Vec3.Dot(oldRule.Normalized, facing.Value)) < 0.5,
                "the discriminating case: the old rule and the facing differ on this craft");
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Crater_Crawler_controlled_from_a_docking_port_drives_along_the_port_face_or_the_old_rule()
    {
        var session = CraterCrawler(craftText: null);
        if (session is null)
            return;
        var port = session.World.Vessels[P].AssemblyParts!.First(p => p.PartName is { } n && n.StartsWith("dockingPort", StringComparison.Ordinal));
        session.World.SetControlPart(P, port.PartInstanceId);
        session.Step(1.0 / 30.0, 1.0);
        Assert.Equal(port.PartInstanceId, session.ControlPartId);
        var facing = session.ControlDriveFacing;
        Assert.NotNull(facing); // a docking port always declares its face
        foreach (var e in session.PrimaryContactElements)
        {
            var axis = e.AxisVesselFrame;
            if (DriveFacing.HorizontalAlong(facing, axis) is { } along)
            {
                Assert.True(Vec3.Dot(e.ForwardVesselFrame, along) > 0.999, $"wheel {e.PartId} rolls {e.ForwardVesselFrame}, not along the port face {along}");
                continue;
            }
            // The port's face is (near) vertical to this wheel: the old rule (body +Z, else -Y, projected off the axis) applies.
            var oldRule = Vec3.UnitZ - axis * Vec3.Dot(Vec3.UnitZ, axis);
            if (oldRule.SqrMagnitude < 0.01)
                oldRule = -Vec3.UnitY - axis * Vec3.Dot(-Vec3.UnitY, axis);
            Assert.True(Vec3.Dot(e.ForwardVesselFrame, oldRule.Normalized) > 0.999, $"wheel {e.PartId} rolls {e.ForwardVesselFrame}, not by the old rule");
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Every_stock_docking_port_faces_out_of_its_port_as_a_unit_direction()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var ports = catalogue.Parts.Where(DockingNodeData.IsDockingPart).ToList();
        Assert.NotEmpty(ports);
        foreach (var port in ports)
        {
            var facing = DriveFacing.PartFacingAxis(port);
            Assert.NotNull(facing);
            Assert.True(System.Math.Abs(facing!.Value.Magnitude - 1) < 1e-9, $"port {port.JoinKey} facing {facing.Value}");
        }
    }

    private static void AssertWheelsRollAlong(DemoFreePlaySession session, Vec3 facing)
    {
        var elements = session.PrimaryContactElements;
        Assert.NotEmpty(elements);
        foreach (var e in elements)
        {
            Assert.True(System.Math.Abs(e.ForwardVesselFrame.Magnitude - 1) < 1e-6, $"wheel {e.PartId} rolls along a unit direction");
            Assert.True(Vec3.Dot(e.ForwardVesselFrame, e.AxisVesselFrame) is > -1e-6 and < 1e-6, $"wheel {e.PartId} rolls across its own axis");
            Assert.True(Vec3.Dot(e.ForwardVesselFrame, facing) > 0.999, $"wheel {e.PartId} rolls {e.ForwardVesselFrame}, not along the facing {facing}");
        }
    }

    private static DemoFreePlaySession? CraterCrawler(string? craftText)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null)
            return null;
        var craftPath = Path.Combine(root, "Ships", "SPH", "Crater Crawler.craft");
        var partDatabase = Path.Combine(root, "PartDatabase.cfg");
        var physicsCfg = Path.Combine(root, "Physics.cfg");
        if (!File.Exists(craftPath) || !File.Exists(partDatabase) || !File.Exists(physicsCfg))
            return null;
        if (craftText is not null)
        {
            var dir = Path.Combine(TestTemp.Root, "p1738-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            craftPath = Path.Combine(dir, "Crater Crawler rotated.craft");
            File.WriteAllText(craftPath, craftText);
        }
        var dataDir = Path.Combine(root, "KSP_x64_Data");
        var gameData = Path.Combine(root, "GameData");
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var session = DemoFreePlaySession.Create(
            bodyId: Periapsis.Data.Scene.StockBodyConfigGenerator.GetBodyId("Kerbin"),
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: InstallCache.StockBodiesText(dataDir),
            spawnOnPad: true,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: Periapsis.Data.Physics.PhysicsConfig.ParseFile(physicsCfg),
            dragCubes: Periapsis.Data.Parts.DragCubeSet.ParseFile(partDatabase));
        // The contact elements are built on the first step: take a few, as the flight does.
        for (var k = 0; k < 3; k++)
            session.Step(1.0 / 30.0, 1.0);
        return session;
    }

    /// <summary>The stock craft text with the lander's <c>rot</c> replaced (the lander is the first command part of the file).</summary>
    private static string CraterCrawlerTextWithLanderRotation(string quaternion)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot!;
        var lines = File.ReadAllLines(Path.Combine(root, "Ships", "SPH", "Crater Crawler.craft"));
        var start = Array.FindIndex(lines, l => l.TrimStart().StartsWith("part = landerCabinSmall", StringComparison.Ordinal));
        if (start < 0)
            throw new InvalidOperationException("the Crater Crawler has no landerCabinSmall");
        for (var i = start; i < start + 8 && i < lines.Length; i++)
            if (lines[i].TrimStart().StartsWith("rot = ", StringComparison.Ordinal))
            {
                lines[i] = "\trot = " + quaternion;
                return string.Join("\n", lines) + "\n";
            }
        throw new InvalidOperationException("no rot line after the lander");
    }

    private static PartDefinition CommandPart() => Fixture("command", "ModuleCommand");
    private static PartDefinition PlainPart() => Fixture("plain", "ModuleReactionWheel");

    private static PartDefinition Fixture(string name, string module)
    {
        var text = "PART\n{\n\tname = " + name + "\n\tmodule = Part\n\tMODULE\n\t{\n\t\tname = " + module + "\n\t}\n}\n";
        var catalogue = PartCatalogue.FromText(text);
        return catalogue.ByName[name];
    }
}
