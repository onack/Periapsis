// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Save;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 214 Verification: grab distance and speed limits, climb clamp and transfer, the retracted ladder refusing, the person
/// riding along with a vessel on the turning ground, release velocity against vessel velocity plus spin times lever arm, and the
/// save round trip. Expected values are computed here from the geometry and the body's spin, not by the code under test.
/// </summary>
public class EvaLadder214Tests
{
    private const double Radius = 600_000.0;
    private const double RotationPeriod = 21600.0;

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

        PART
        {
            name = test.ladderpod
            title = Test Ladder Pod
            category = Pods
            mass = 0.8
            CrewCapacity = 1
            MODULE
            {
                name = RetractableLadder
                ladderColliderName = ladderCollider
                ladderRetractAnimationName = Retract
            }
        }
        """;

    private static string CraftText(string part) => $$"""
        ship = Test Pod
        version = periapsis-test
        type = VAB
        description = One-seat pod (not stock), for plan 214.

        PART
        {
            part = {{part}}_1
            pos = 0,0,0
            rot = 0,0,0,1
        }
        """;

    /// <summary>
    /// A ladder box in the part frame, standing along the part's nose axis (+Z), 0.15 m half widths. <paramref name="x"/> is the box's offset on the
    /// craft's right as built (the file's +X); the data layer hands the sim the model carried to the body frame (plan 281), where that is body -X, so the
    /// side axis is the body's -X as well.
    /// </summary>
    private static LadderBoxSpec Box(double x, double z, double halfLength = 1.0, bool retractable = false, string name = "Ladder") =>
        new(name, LadderShape.Box,
            new LadderVector(-x, 0, z), new LadderVector(0, 0, 1), new LadderVector(-1, 0, 0), new LadderVector(0, 1, 0),
            halfLength, 0.15, 0.15, retractable);

    /// <summary>A pod standing on the ground, nose up, with <paramref name="boxes"/> as its ladders; its crew member outside.</summary>
    private static (DemoFreePlaySession Session, string Name) Create(IReadOnlyList<LadderBoxSpec> boxes, string part = "test.pod", double spinPeriod = RotationPeriod)
    {
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText + PodPart);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-ladder-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "pod.craft");
        File.WriteAllText(craftPath, CraftText(part));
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
        session.SetPrimaryPhysics(new PhysicsState(2, position, BodyFixedFrame.SurfaceVelocity(position, spinPeriod),
            session.UniversalTime, session.PrimaryInventory?.TotalMassKg ?? 800));
        session.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));
        Run(session, 3.0);
        session.LaddersByPartName = new Dictionary<string, PartLadders>(StringComparer.Ordinal)
        {
            [part.Replace('.', '_')] = new PartLadders(part.Replace('.', '_'), boxes),
        };
        var name = session.PrimaryCrew.Values.Single().Single();
        Assert.Null(session.GoEva(name));
        Assert.Equal(VesselKind.Eva, session.PrimaryKind);
        return (session, name);
    }

    private static void Run(DemoFreePlaySession session, double seconds, EvaInput? hold = null)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
        {
            if (hold is { } input)
                session.SetEvaInputOverride(input, 1);
            session.Step(0.02);
        }
    }

    private static PhysicsState Person(DemoFreePlaySession session)
    {
        session.TryPrimaryPhys(out var phys, out _);
        return phys;
    }

    private static int HostIndex(DemoFreePlaySession session)
    {
        for (var i = 1; i < session.World.Vessels.Count; i++)
            if (session.World.Vessels[i].Kind == VesselKind.Craft)
                return i;
        throw new InvalidOperationException("no craft");
    }

    private static double Theta(DemoFreePlaySession session)
    {
        session.TryPrimaryPhys(out var phys, out var body);
        return body.RotationAngleAt(phys.UniversalTime);
    }

    private static Vec3 Mirror(Vec3 v) => new(-v.X, v.Y, v.Z);

    // ── Pure rules ────────────────────────────────────────────────────────────────────────────────

    private static LadderVolume Upright(double x = 0, double halfLength = 1.0) =>
        new(new Vec3(x, 0, 0), Vec3.UnitZ, Vec3.UnitX, Vec3.UnitY, halfLength, 0.15, 0.1);

    [Fact]
    public void DistanceTo_IsZeroInside_AndThePerAxisGapOutside()
    {
        var v = Upright();
        Assert.Equal(0.0, EvaLadder.DistanceTo(v, new Vec3(0.1, 0.05, 0.9)), 9);
        // 0.45 m beyond the 0.15 m half width: 0.3 m. 0.8 m above the 1.0 m end: sqrt(0.3^2 + 0.8^2).
        Assert.Equal(0.3, EvaLadder.DistanceTo(v, new Vec3(0.45, 0, 0)), 9);
        Assert.Equal(System.Math.Sqrt(0.09 + 0.64), EvaLadder.DistanceTo(v, new Vec3(0.45, 0, 1.8)), 9);
    }

    [Fact]
    public void Climb_MovesAtTheClimbSpeed_AndStopsAtTheEnd()
    {
        var t = EvaLadder.Climb(0.0, 1.0, 1, 1.0, 1.0, out var end);
        Assert.Equal(EvaLadder.ClimbSpeedMetresPerSecond, t, 9);
        Assert.Equal(0, end);

        // Pushing on past the +1 end clamps and reports it; toward -Climb (direction -1) the same push is the other end.
        t = EvaLadder.Climb(0.9, 1.0, 1, 1.0, 1.0, out end);
        Assert.Equal(1.0, t, 9);
        Assert.Equal(1, end);
        t = EvaLadder.Climb(-0.9, 1.0, -1, 1.0, 1.0, out end);
        Assert.Equal(-1.0, t, 9);
        Assert.Equal(-1, end);

        // Half input moves at half speed; input beyond one is limited to one.
        Assert.Equal(0.5 * EvaLadder.ClimbSpeedMetresPerSecond, EvaLadder.Climb(0, 0.5, 1, 1.0, 5.0, out _), 9);
        Assert.Equal(EvaLadder.ClimbSpeedMetresPerSecond, EvaLadder.Climb(0, 3.0, 1, 1.0, 5.0, out _), 9);
    }

    [Theory]
    [InlineData(0.133, true)]
    [InlineData(0.357, false)] // the smallest gap between ladders that are not meant to join (docs/28 §4)
    [InlineData(1.0, false)]
    public void FindTransfer_JoinsLaddersWhoseEndsTouch(double gap, bool joins)
    {
        var lower = Upright(0, 1.0);
        var upper = new LadderVolume(new Vec3(0, 0, 1.0 + gap + 0.5), Vec3.UnitZ, Vec3.UnitX, Vec3.UnitY, 0.5, 0.15, 0.1);
        var found = EvaLadder.FindTransfer(new[] { lower, upper }, 0, 1, out var otherEnd);
        if (joins)
        {
            Assert.Equal(1, found);
            Assert.Equal(-1, otherEnd); // the new ladder is entered at its lower end
        }
        else
        {
            Assert.Equal(-1, found);
        }
        // A ladder never joins itself.
        Assert.Equal(-1, EvaLadder.FindTransfer(new[] { Upright() }, 0, 1, out _));
    }

    [Fact]
    public void FaceToward_PicksTheSideTheDirectionPointsAt()
    {
        var v = Upright();
        Assert.Equal(0, EvaLadder.FaceToward(v, new Vec3(0.8, 0.1, 0)));
        Assert.Equal(1, EvaLadder.FaceToward(v, new Vec3(-0.8, 0.1, 0)));
        Assert.Equal(2, EvaLadder.FaceToward(v, new Vec3(0.1, 0.8, 0)));
        Assert.Equal(3, EvaLadder.FaceToward(v, new Vec3(0.1, -0.8, 0)));
    }

    [Fact]
    public void HoldPoint_IsOutFromTheClimbAxisByTheHoldOffset_NotTheBoxWidth()
    {
        // Plan 420: the person stood the box's half width plus their radius plus 0.05 m out (0.55 m here); the rungs are 0.15 m behind the collider's axis, so they hang 0.05 m out of it.
        var v = Upright(x: 2.0);
        var p = EvaLadder.HoldPoint(v, 0.5, 0);
        Assert.Equal(2.0 + EvaLadder.HoldOutMetres, p.X, 9);
        Assert.Equal(0.5, p.Z, 9);
        Assert.True(EvaLadder.HoldOutMetres < 0.15 + EvaMotion.RadiusMetres);
        // Past the end it stays on the end.
        Assert.Equal(1.0, EvaLadder.HoldPoint(v, 5.0, 1).Z, 9);
    }

    [Fact]
    public void OutwardFace_IsTheNegativeSideBFace()
    {
        var v = Upright();
        Assert.Equal(-v.SideB, v.FaceDirection(EvaLadder.OutwardFace));
    }

    // ── Save ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void HoldCodec_RoundTrips_ANameWithSeparators()
    {
        var hold = new EvaLadderHold("Crater, Crawler = 2", "mk1pod_v2_1", 3, -0.123456789012345, 2);
        Assert.Equal(hold, EvaLadderHoldCodec.Parse(EvaLadderHoldCodec.Format(hold)));
        Assert.Null(EvaLadderHoldCodec.Parse(null));
        Assert.Null(EvaLadderHoldCodec.Parse("host=a,part=b"));
        Assert.Null(EvaLadderHoldCodec.Parse(DockedNamesCodec.Format(new Dictionary<string, string>
        {
            ["host"] = "a", ["part"] = "b", ["ladder"] = "0", ["t"] = "0", ["face"] = "9",
        })));
    }

    [Fact]
    public void HoldSurvivesAFlightSaveRoundTrip()
    {
        var body = new BodyRecord(2, 1e14, 3.5316e12, null, 600_000);
        var world = new SimWorld(new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        var rails = new RailsVessel(2, new OrbitalElements(700_000, 0, 0, 0, 0, 0, 0, 2), 0, "Rider");
        world.AddVessel(new WorldVessel(rails, null, PartNames: new[] { "kerbalEVA" }, Kind: VesselKind.Eva));
        var hold = new EvaLadderHold("Host", "part_7", 1, 0.37, 3);
        world.SetEvaHold(0, hold);

        var loaded = SimWorld.FromFlightSave(world.ToFlightSaveText(), new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });

        Assert.Equal(hold, loaded.Vessels[0].EvaHold);
        world.SetEvaHold(0, null);
        var cleared = SimWorld.FromFlightSave(world.ToFlightSaveText(), new[] { body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        Assert.Null(cleared.Vessels[0].EvaHold);
    }

    // ── Grab ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Grab_NeedsALadderWithinReach()
    {
        var (session, _) = Create(new[] { Box(1.0, 0.0) });
        Assert.Equal("no ladder in reach", session.GrabLadder());

        Assert.Null(session.PlaceEvaNearLadder(standOffMetres: 0.4));
        Assert.True(session.TryHostPose(HostIndex(session), out var hostPosition, out _, out var hostAttitude, out _));
        // The ladder's centre in the body frame: the craft's right as built, body -X (plan 281). The person stands at 0.4 m from its face.
        var centre = hostPosition + hostAttitude.Rotate(Mirror(new Vec3(1.0, 0, 0)));
        var gap = (Person(session).Position - centre).Magnitude;
        Assert.InRange(gap, 0.0, EvaLadder.GrabReachMetres + 1.2);

        Assert.Null(session.GrabLadder());
        Assert.True(session.EvaHeld);
        Assert.NotNull(session.EvaHold);

        // The held person stands at the held point on the ladder's axis, out by the hold offset, and stays there.
        var hold = session.EvaHold!.Value;
        Run(session, 0.1);
        Assert.True(session.TryHostPose(HostIndex(session), out hostPosition, out _, out hostAttitude, out _));
        // The ladder runs along body +Z at drawn x = -1; the person is on the side they were put on, out by half width + radius +
        // clearance, at the held position along the axis.
        Assert.Equal(EvaLadder.OutwardFace, hold.Face);
        var faceDirection = hold.Face switch { 0 => Vec3.UnitX, 1 => -Vec3.UnitX, 2 => Vec3.UnitY, _ => -Vec3.UnitY };
        var expectedBody = new Vec3(-1.0, 0, 0) + Vec3.UnitZ * hold.AxisPosition
            + Mirror(faceDirection) * EvaLadder.HoldOutMetres;
        // The face directions are mirrored along with the box, so compare in the drawn frame: mirror back the face part only.
        var expected = hostPosition + hostAttitude.Rotate(expectedBody);
        Assert.InRange((Person(session).Position - expected).Magnitude, 0.0, 1e-6);
    }

    [Fact]
    public void Release_TakesTheCamerasHeading_FeetDownOverTheGround_Plan575()
    {
        var (session, _) = Create(new[] { Box(1.0, 0.0) });
        Assert.Null(session.PlaceEvaNearLadder(standOffMetres: 0.4));
        Assert.Null(session.GrabLadder());
        var camForward = new Vec3(0.2, -0.9, -0.3).Normalized;
        session.EvaCameraForward = camForward;
        session.EvaCameraUp = new Vec3(0.5, 0.5, 0.7).Normalized; // not the ground's up: over ground the feet go down regardless
        Assert.Null(session.ReleaseLadder());
        var up = Person(session).Position.Normalized;
        var att = session.EffectiveAttitude;
        Assert.True(Vec3.Dot(att.Rotate(Vec3.UnitY), up) > System.Math.Cos(1 * System.Math.PI / 180.0));
        var want = (camForward - up * Vec3.Dot(camForward, up)).Normalized;
        Assert.True(Vec3.Dot(att.Rotate(Vec3.UnitZ), want) > System.Math.Cos(2 * System.Math.PI / 180.0));
    }

    [Fact]
    public void Grab_RefusesWhenFarAway_AndWhenMovingTooFast()
    {
        var (session, _) = Create(new[] { Box(1.0, 0.0) });
        Assert.Null(session.PlaceEvaNearLadder());
        var near = Person(session);

        // 5 m up the radial direction, out of reach of a ladder 2 m tall at the pod.
        session.SetPrimaryPhysics(near with { Position = near.Position + near.Position.Normalized * 5.0 });
        Assert.Equal("no ladder in reach", session.GrabLadder());

        // In reach, but 4 m/s relative to the vessel (limit 2.5).
        session.SetPrimaryPhysics(near with { Velocity = near.Velocity + near.Position.Normalized * 4.0 });
        Assert.Equal(ActionText.TooFastRelative, session.GrabLadder());
        Assert.False(session.EvaHeld);

        // Back to the vessel's pace: allowed.
        session.SetPrimaryPhysics(near);
        Assert.Null(session.GrabLadder());
    }

    // ── Riding along ──────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Held_PersonStaysPutOnTheVesselWhileTheGroundTurns()
    {
        var (session, _) = Create(new[] { Box(1.0, 0.0) });
        Assert.Null(session.PlaceEvaNearLadder());
        Assert.Null(session.GrabLadder());
        Run(session, 0.2);
        var host = HostIndex(session);

        session.TryHostPose(host, out var hostPosition0, out _, out var hostAttitude0, out _);
        var relative0 = hostAttitude0.Inverse.Rotate(Person(session).Position - hostPosition0);
        var bodyFixed0 = BodyFixedFrame.FromInertial(Person(session).Position, Theta(session));

        Run(session, 30.0);

        session.TryHostPose(host, out var hostPosition1, out var hostVelocity1, out var hostAttitude1, out _);
        var person = Person(session);
        var relative1 = hostAttitude1.Inverse.Rotate(person.Position - hostPosition1);
        Assert.InRange((relative1 - relative0).Magnitude, 0.0, 1e-6);
        // The vessel stands on the turning ground: its inertial position moved 30 s of the spin (several km at this radius)...
        Assert.True((hostPosition1 - hostPosition0).Magnitude > 1000.0);
        // ...and so did the person, by the same angle: fixed in the body frame.
        var bodyFixed1 = BodyFixedFrame.FromInertial(person.Position, Theta(session));
        Assert.InRange((bodyFixed1 - bodyFixed0).Magnitude, 0.0, 1e-6);
        // Their velocity is the spin velocity of where they are: omega x r, from the period.
        var omega = new Vec3(0, 0, 2.0 * System.Math.PI / RotationPeriod);
        Assert.InRange((person.Velocity - Vec3.Cross(omega, person.Position)).Magnitude, 0.0, 1e-6);
        Assert.InRange((hostVelocity1 - Vec3.Cross(omega, hostPosition1)).Magnitude, 0.0, 1e-6);
    }

    // ── Climb ─────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Climb_MovesUpAtTheClimbSpeed_AndStopsAtTheTopEnd()
    {
        var (session, _) = Create(new[] { Box(1.0, 0.0, halfLength: 1.0) });
        Assert.Null(session.PlaceEvaNearLadder());
        Assert.Null(session.GrabLadder());
        var start = session.EvaHold!.Value.AxisPosition;
        var height0 = Person(session).Position.Magnitude;

        Run(session, 1.0, new EvaInput(Forward: 1));
        var afterOne = session.EvaHold!.Value.AxisPosition;
        Assert.Equal(EvaLadder.ClimbSpeedMetresPerSecond, afterOne - start, 3);
        // Up the axis is up in the world: the nose points away from the ground.
        Assert.InRange(Person(session).Position.Magnitude - height0, EvaLadder.ClimbSpeedMetresPerSecond - 0.01, EvaLadder.ClimbSpeedMetresPerSecond + 0.01);

        Run(session, 10.0, new EvaInput(Forward: 1));
        Assert.Equal(1.0, session.EvaHold!.Value.AxisPosition, 6); // the top end, and no further

        // Backwards the other way, to the bottom.
        Run(session, 10.0, new EvaInput(Forward: -1));
        Assert.Equal(-1.0, session.EvaHold!.Value.AxisPosition, 6);
    }

    [Fact]
    public void Climb_ContinuesOnATouchingLadder_AndStopsAtTheEndWhenTheNextLadderIsTooFar()
    {
        // Two ladders in line: the first from z = -1 to 1, the second starting 0.2 m above it.
        var touching = new[] { Box(1.0, 0.0, 1.0), Box(1.0, 1.0 + 0.2 + 0.5, 0.5) };
        var (session, _) = Create(touching);
        Assert.Null(session.PlaceEvaNearLadder());
        Assert.Null(session.GrabLadder());
        Assert.Equal(0, session.EvaHold!.Value.LadderIndex);

        Run(session, 6.0, new EvaInput(Forward: 1));
        var hold = session.EvaHold!.Value;
        Assert.Equal(1, hold.LadderIndex);
        Assert.True(hold.AxisPosition > -0.5); // started at the lower end of the second ladder and is climbing it

        // A 0.5 m gap is too far to join: the climb stops at the top end of the first ladder.
        var (apart, _) = Create(new[] { Box(1.0, 0.0, 1.0), Box(1.0, 1.0 + 0.5 + 0.5, 0.5) });
        Assert.Null(apart.PlaceEvaNearLadder());
        Assert.Null(apart.GrabLadder());
        Run(apart, 8.0, new EvaInput(Forward: 1));
        var apartHold = apart.EvaHold!.Value;
        Assert.Equal(0, apartHold.LadderIndex);
        Assert.Equal(1.0, apartHold.AxisPosition, 6);
    }

    // ── Release ───────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void Release_GivesTheVelocityOfTheHeldPoint()
    {
        var (session, _) = Create(new[] { Box(1.0, 0.0) });
        Assert.Null(session.PlaceEvaNearLadder());
        Assert.Null(session.GrabLadder());
        Run(session, 0.5);
        var host = HostIndex(session);
        session.TryHostPose(host, out var hostPosition, out var hostVelocity, out _, out var omega);
        var person = Person(session);

        // The vessel's velocity plus its spin times the lever arm to where the person is.
        var expected = hostVelocity + Vec3.Cross(omega, person.Position - hostPosition);
        Assert.Null(session.ReleaseLadder());
        Assert.False(session.EvaHeld);
        Assert.InRange((Person(session).Velocity - expected).Magnitude, 0.0, 1e-6);

        // Not holding any more.
        Assert.Equal("not holding a ladder", session.ReleaseLadder());
    }

    [Fact]
    public void Jump_AddsASpeedAwayFromTheLadder()
    {
        var (session, _) = Create(new[] { Box(1.0, 0.0) });
        Assert.Null(session.PlaceEvaNearLadder());
        Assert.Null(session.GrabLadder());
        var hold = session.EvaHold!.Value;
        Run(session, 0.5);
        session.TryHostPose(HostIndex(session), out var hostPosition, out var hostVelocity, out var hostAttitude, out var omega);
        var person = Person(session);
        var away = hostAttitude.Rotate(Mirror(hold.Face switch { 0 => Vec3.UnitX, 1 => -Vec3.UnitX, 2 => Vec3.UnitY, _ => -Vec3.UnitY }));
        var expected = hostVelocity + Vec3.Cross(omega, person.Position - hostPosition) + away * EvaLadder.JumpSpeedMetresPerSecond;

        Assert.Null(session.ReleaseLadder(jump: true));
        Assert.InRange((Person(session).Velocity - expected).Magnitude, 0.0, 1e-6);
    }

    [Fact]
    public void JetpackUp_WhileHolding_IsAJump()
    {
        var (session, _) = Create(new[] { Box(1.0, 0.0) });
        Assert.Null(session.PlaceEvaNearLadder());
        Assert.Null(session.GrabLadder());
        Run(session, 0.1, new EvaInput(Up: 1));
        Assert.False(session.EvaHeld);

        // Grabbed again, a switch of control to the craft lets go of the ladder: the person is then vessel 1 and holds nothing.
        Assert.Null(session.PlaceEvaNearLadder());
        Assert.Null(session.GrabLadder());
        Assert.Null(session.SwitchControlTo(HostIndex(session)));
        Assert.All(session.World.Vessels.Where(v => v.Kind == VesselKind.Eva), v => Assert.Null(v.EvaHold));
    }

    // ── Board from the ladder ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void Board_WorksFromTheLadder()
    {
        var (session, name) = Create(new[] { Box(1.0, 0.0) });
        Assert.Null(session.PlaceEvaNearLadder());
        Assert.Null(session.GrabLadder());
        Run(session, 0.2);
        Assert.Null(session.Board());
        Assert.Equal(VesselKind.Craft, session.PrimaryKind);
        Assert.Contains(name, session.PrimaryCrew.Values.SelectMany(n => n));
        Assert.DoesNotContain(session.World.Vessels, v => v.Kind == VesselKind.Eva);
    }

    // ── Telescopic ladders ────────────────────────────────────────────────────────────────────────

    [Fact]
    public void RetractedLadder_RefusesToBeGrabbed_UntilExtended()
    {
        var (session, _) = Create(new[] { Box(1.0, 0.0, retractable: true, name: "ladderCollider") }, part: "test.ladderpod");
        var host = HostIndex(session);
        var partId = session.World.Vessels[host].AssemblyParts![0].PartInstanceId;

        // A craft file with no saved state launches it retracted.
        Assert.False(session.DeployStateOf(session.World.Vessels[host], partId).IsExtended);
        Assert.False(session.LadderSitesOf(host).Single().Usable);
        // With nothing usable anywhere there is no ladder to put the person beside.
        Assert.Equal("no usable ladder on any vessel", session.PlaceEvaNearLadder());

        // Extended, the person is put beside it; retracted under their hands, grabbing says so.
        session.World.SetDeployStates(host, new Dictionary<string, DeployState>(StringComparer.Ordinal) { [partId] = new DeployState(DeployPhase.Extended, 1.0) });
        Assert.Null(session.PlaceEvaNearLadder());
        session.World.SetDeployStates(host, new Dictionary<string, DeployState>(StringComparer.Ordinal) { [partId] = new DeployState(DeployPhase.Retracted, 0.0) });
        Assert.Equal("the ladder is retracted", session.GrabLadder());
        Assert.False(session.EvaHeld);
    }

    [Fact]
    public void ExtendLadder_ThenGrab_ThenRetractWhileHeld_LetsGo()
    {
        var (session, _) = Create(new[] { Box(1.0, 0.0, retractable: true, name: "ladderCollider") }, part: "test.ladderpod");
        var host = HostIndex(session);
        var partId = session.World.Vessels[host].AssemblyParts![0].PartInstanceId;

        // The person is on another vessel's controls, so the part action refuses until control is back; extend through the world.
        var states = new Dictionary<string, DeployState>(StringComparer.Ordinal) { [partId] = new DeployState(DeployPhase.Extended, 1.0) };
        session.World.SetDeployStates(host, states);
        Assert.True(session.LadderSitesOf(host).Single().Usable);
        Assert.Null(session.PlaceEvaNearLadder());
        Assert.Null(session.GrabLadder());
        Assert.True(session.EvaHeld);

        // Retract it under the person's hands: they let go.
        session.World.SetDeployStates(host, new Dictionary<string, DeployState>(StringComparer.Ordinal) { [partId] = new DeployState(DeployPhase.Retracted, 0.0) });
        Run(session, 0.1);
        Assert.False(session.EvaHeld);
    }

    [Fact]
    public void LadderActions_AreOfferedForARetractablePart_AndToggleItsState()
    {
        var (session, name) = Create(new[] { Box(1.0, 0.0, retractable: true, name: "ladderCollider") }, part: "test.ladderpod");
        var host = HostIndex(session);
        var partId = session.World.Vessels[host].AssemblyParts![0].PartInstanceId;
        Assert.True(session.IsRetractableLadderPart(session.World.Vessels[host].AssemblyParts![0].PartName));
        Assert.False(session.IsRetractableLadderPart("test_pod"));

        // Back in the pod, the part window offers Extend; running it extends over a few seconds.
        Assert.Null(session.SwitchControlTo(host));
        var vessel = DemoFreePlaySession.PrimaryVesselIndex;
        Assert.Contains(session.GetAvailableActions(vessel, partId), a => a.ActionId == DemoFreePlaySession.ActionExtendLadder && a.Enabled);
        Assert.Null(session.ExecuteAction(vessel, partId, DemoFreePlaySession.ActionExtendLadder));
        Run(session, 8.0);
        Assert.True(session.DeployStateOf(session.World.Vessels[vessel], partId).IsExtended);
        Assert.Contains(session.GetAvailableActions(vessel, partId), a => a.ActionId == DemoFreePlaySession.ActionRetractLadder);
    }

    [Fact]
    public void LadderActions_AreRefusedOnAPartWithoutTheModule()
    {
        var (session, _) = Create(new[] { Box(1.0, 0.0) });
        var host = HostIndex(session);
        var partId = session.World.Vessels[host].AssemblyParts![0].PartInstanceId;
        Assert.Null(session.SwitchControlTo(host));
        var vessel = DemoFreePlaySession.PrimaryVesselIndex;
        Assert.DoesNotContain(session.GetAvailableActions(vessel, partId),
            a => a.ActionId is DemoFreePlaySession.ActionExtendLadder or DemoFreePlaySession.ActionRetractLadder);
        Assert.Equal("not a telescopic ladder", session.ExecuteAction(vessel, partId, DemoFreePlaySession.ActionExtendLadder));
    }

    // ── Launch state from a craft file ────────────────────────────────────────────────────────────

    private static CraftDeployStatesProbe Launch(string moduleText)
    {
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText + PodPart);
        var craft = Periapsis.Data.Craft.CraftDocument.Parse($$"""
            ship = Ladder Pod
            version = periapsis-test
            type = VAB

            PART
            {
                part = test.ladderpod_1
                pos = 0,0,0
                rot = 0,0,0,1
            {{moduleText}}
            }
            """);
        var states = CraftDeployStates.ForLaunch(craft, Array.Empty<CraftAssemblyPart>(), catalogue.ByName);
        return new CraftDeployStatesProbe(states, craft.Parts[0]);
    }

    private sealed record CraftDeployStatesProbe(IReadOnlyDictionary<string, DeployState> States, Periapsis.Data.Craft.CraftPart Part);

    [Theory]
    [InlineData("Extended", DeployPhase.Extended)]
    [InlineData("Retracted", DeployPhase.Retracted)]
    public void CraftFile_SavedStateName_IsTheLaunchState(string saved, DeployPhase expected)
    {
        var probe = Launch($$"""
                MODULE
                {
                    name = RetractableLadder
                    StateName = {{saved}}
                    isEnabled = True
                }
            """);
        Assert.Equal(expected, probe.States["test.ladderpod_1"].Phase);
        Assert.Equal(expected, CraftDeployStates.ReadLadderState(probe.Part)!.Value.Phase);
    }

    [Fact]
    public void CraftFile_WithNoLadderBlock_LaunchesRetracted()
    {
        var probe = Launch("");
        Assert.Equal(DeployPhase.Retracted, probe.States["test.ladderpod_1"].Phase);
        Assert.Null(CraftDeployStates.ReadLadderState(probe.Part));

        // A state name that cannot be read launches retracted too.
        var unreadable = Launch("""
                MODULE
                {
                    name = RetractableLadder
                    StateName = Somewhere
                }
            """);
        Assert.Equal(DeployPhase.Retracted, unreadable.States["test.ladderpod_1"].Phase);
    }

    /// <summary>Plan 348: a person holding a ladder reports it for the figure's clip (CrewMotionOf), with the climb speed along the ladder: up with W, down with S, none standing still.</summary>
    [Fact]
    public void CrewMotion_OnALadder_ReportsTheHoldAndTheClimbSpeed()
    {
        var (session, _) = Create(new[] { Box(1.0, 0.0) });
        Assert.Null(session.PlaceEvaNearLadder());
        Assert.False(session.CrewMotionOf(0).OnLadder);
        Assert.Null(session.GrabLadder());
        Run(session, 0.1);
        var held = session.CrewMotionOf(0);
        Assert.True(held.OnLadder);
        Assert.False(held.OnGround);
        Assert.Equal(0.0, held.ClimbSpeed, 1e-9);

        Run(session, 0.3, new EvaInput(Forward: 1));
        Assert.Equal(EvaLadder.ClimbSpeedMetresPerSecond, session.CrewMotionOf(0).ClimbSpeed, 1e-9);
        Run(session, 0.1, new EvaInput(Forward: -0.5));
        Assert.Equal(-0.5 * EvaLadder.ClimbSpeedMetresPerSecond, session.CrewMotionOf(0).ClimbSpeed, 1e-9);

        Assert.Null(session.ReleaseLadder());
        Run(session, 0.1);
        Assert.False(session.CrewMotionOf(0).OnLadder);
    }
}
