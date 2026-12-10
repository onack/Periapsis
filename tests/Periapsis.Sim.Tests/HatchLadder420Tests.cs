// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 420: a person who goes outside from a part with a ladder next to its hatch starts holding that ladder (as in the original), a part with no ladder, or one whose ladder is far from the
/// hatch or retracted, keeps the hatch exit of plan 362; and a person holds the ladder close to the rungs (<see cref="EvaLadder.HoldOutMetres"/> out of the climb axis, not the box width
/// plus the person's radius). Hatches and ladders are set by hand; expected places are worked out from the geometry given.
/// </summary>
public class HatchLadder420Tests
{
    private const double Radius = 600_000.0;

    private const string BodyText = """
        BODY
        {
            id = 2
            name = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
            rotPeriod = 21600
        }
        """;

    private const string PodPart = """

        PART
        {
            name = test.pod
            title = Test Pod
            category = Pods
            mass = 0.8
            CrewCapacity = 1
        }
        """;

    private const string CraftText = """
        ship = Test Pod
        version = periapsis-test
        type = VAB
        description = One-seat pod (not stock), for plan 420.

        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
        }
        """;

    /// <summary>The hatch on the craft's +X side at z = 0.3, the way out +X.</summary>
    private static PartAirlock Hatch() => new("test_pod", "airlock", new LadderVector(1.0, 0, 0.3), new LadderVector(1, 0, 0));

    /// <summary>A ladder box at x = <paramref name="x"/>, z = 0.3, along +Z, its outward face (-SideB) toward +X, 0.25 m half widths, as a stock capsule ladder is.</summary>
    private static LadderBoxSpec Ladder(double x, bool retractable = false) =>
        new("ladder", LadderShape.Capsule, new LadderVector(x, 0, 0.3), new LadderVector(0, 0, 1), new LadderVector(0, 1, 0), new LadderVector(-1, 0, 0), 0.5, 0.25, 0.25, retractable);

    private static DemoFreePlaySession Craft()
    {
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText + PodPart);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-hatchladder-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "pod.craft");
        File.WriteAllText(craftPath, CraftText);
        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: BodyText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        var position = new Vec3(Radius + 1.5, 0, 0);
        session.SetPrimaryPhysics(new PhysicsState(2, position, BodyFixedFrame.SurfaceVelocity(position, 21600.0),
            session.UniversalTime, session.PrimaryInventory?.TotalMassKg ?? 800));
        session.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));
        for (var i = 0; i < 150; i++)
            session.Step(0.02);
        return session;
    }

    private static (DemoFreePlaySession Session, Vec3 Offset) GoOut(LadderBoxSpec? ladder, bool hatch = true)
    {
        var session = Craft();
        session.TryPrimaryPhys(out var craft, out _);
        if (hatch)
            session.AirlocksByPartName = new Dictionary<string, PartAirlock> { ["test_pod"] = Hatch() };
        if (ladder is not null)
            session.LaddersByPartName = new Dictionary<string, PartLadders> { ["test_pod"] = new PartLadders("test_pod", new[] { ladder }) };
        var name = session.PrimaryCrew.Values.Single().Single();
        Assert.Null(session.GoEva(name));
        session.TryPrimaryPhys(out var person, out _);
        return (session, person.Position - craft.Position);
    }

    private static Vec3 Flat(Vec3 v) => v - Vec3.UnitX * Vec3.Dot(v, Vec3.UnitX);

    [Fact]
    public void A_ladder_next_to_the_hatch_puts_the_person_out_holding_it()
    {
        var (session, offset) = GoOut(Ladder(1.1));
        Assert.True(session.EvaHeld);
        var hold = session.EvaHold!.Value;
        Assert.Equal(EvaLadder.OutwardFace, hold.Face);
        Assert.Equal(0, hold.LadderIndex);
        // The axis point nearest the hatch (z = 0.3 is the box's centre): the middle of the ladder.
        Assert.InRange(System.Math.Abs(hold.AxisPosition), 0.0, 0.05);
        // They hang at the ladder's axis (1.1 m out of the craft's middle in the drawn frame) plus the hold offset, on the side the hatch faces: about 1.15 m, not 1.75.
        Assert.InRange(Flat(offset).Magnitude, 1.05, 1.3);

        // They stay on the ladder as the craft moves: still held, still at the hold point relative to the craft.
        session.TryPrimaryPhys(out var before, out _);
        for (var i = 0; i < 100; i++)
            session.Step(0.02);
        Assert.True(session.EvaHeld);
        var host = Enumerable.Range(0, session.World.Vessels.Count).First(i => session.World.Vessels[i].Kind == Periapsis.Sim.World.VesselKind.Craft);
        Assert.True(session.TryHostPose(host, out var hostPosition, out _, out _, out _));
        session.TryPrimaryPhys(out var after, out _);
        Assert.InRange(Flat(after.Position - hostPosition).Magnitude, 1.05, 1.3);
        Assert.InRange((after.Position - before.Position).Magnitude, 0.0, 5000.0);
    }

    [Fact]
    public void A_part_with_no_ladder_or_no_hatch_keeps_the_hatch_exit_and_does_not_start_on_a_ladder()
    {
        var (session, offset) = GoOut(null);
        Assert.False(session.EvaHeld);
        // The hatch exit of plan 362: out of the hatch and clear of the part, about a metre from the craft's middle.
        Assert.InRange(Flat(offset).Magnitude, 0.8, 1.6);

        var (noHatch, _) = GoOut(Ladder(1.1), hatch: false);
        Assert.False(noHatch.EvaHeld);
    }

    [Fact]
    public void A_ladder_far_from_the_hatch_or_retracted_is_not_used()
    {
        // 2 m along the craft from the hatch (z = 0.3): its box ends 1 m short of the hatch, beyond the reach.
        var far = new LadderBoxSpec("ladder", LadderShape.Capsule, new LadderVector(1.1, 0, 2.3), new LadderVector(0, 0, 1), new LadderVector(0, 1, 0), new LadderVector(-1, 0, 0), 0.5, 0.25, 0.25, false);
        var (farSession, _) = GoOut(far);
        Assert.False(farSession.EvaHeld);

        var (retractedSession, _) = GoOut(Ladder(1.1, retractable: true));
        Assert.False(retractedSession.EvaHeld);
    }

    [Fact]
    public void Letting_go_leaves_with_the_speed_of_the_held_point()
    {
        var (session, _) = GoOut(Ladder(1.1));
        for (var i = 0; i < 10; i++)
            session.Step(0.02);
        Assert.True(session.EvaHeld);
        Assert.Null(session.ReleaseLadder());
        Assert.False(session.EvaHeld);
        session.TryPrimaryPhys(out var person, out _);
        // The craft stands on the turning ground: the held point moves with the surface, omega x r.
        var omega = new Vec3(0, 0, 2.0 * System.Math.PI / 21600.0);
        Assert.InRange((person.Velocity - Vec3.Cross(omega, person.Position)).Magnitude, 0.0, 0.01);
    }
}
