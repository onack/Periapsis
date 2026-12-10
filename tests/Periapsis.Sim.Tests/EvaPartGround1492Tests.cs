// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1492: the person outside stands and walks on the parts of a craft (a roof), is carried by one that moves, slides off one that is steeper than the slope limit, and jumps
/// out of a gap between parts. The fixture is a flat "rover" part 8 m long, 1 m high and 2 m wide (one drag-cube box) resting on a bare sphere.
/// </summary>
public class EvaPartGround1492Tests
{
    private readonly ITestOutputHelper _out;

    public EvaPartGround1492Tests(ITestOutputHelper output) => _out = output;

    private const double Radius = 600_000.0;
    private const double RoofHeight = 1.0; // the box is 1 m high, resting on the ground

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

    private const string RoverPart = """

        PART
        {
            name = test.rover
            title = Test Rover
            category = Pods
            mass = 0.8
            CrewCapacity = 1
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 8,1,2
            }
        }
        PART
        {
            name = test.slab
            title = Test Slab
            category = Structural
            mass = 0.8
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 8,1,2
            }
        }
        """;

    private static string Craft(string extra) => """
        ship = Test Rover
        version = periapsis-test
        type = VAB

        PART
        {
            part = test.rover_1
            pos = 0,0,0
            rot = 0,0,0,1
        }
        """ + extra;

    private static DemoFreePlaySession Create(string extraParts = "")
    {
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText + RoverPart);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-eva1492-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "rover.craft");
        File.WriteAllText(craftPath, Craft(extraParts));
        var session = DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: BodyText, spawnOnPad: false, elevationSampler: null,
            externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities, physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        var position = new Vec3(Radius + 1.5, 0, 0);
        session.SetPrimaryPhysics(new PhysicsState(2, position, BodyFixedFrame.SurfaceVelocity(position, 21600), session.UniversalTime, session.PrimaryInventory?.TotalMassKg ?? 800));
        session.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));
        Run(session, 3.0);
        return session;
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private static int CraftIndex(DemoFreePlaySession s) => Enumerable.Range(0, s.World.Vessels.Count).First(i => s.World.Vessels[i].Kind == Periapsis.Sim.World.VesselKind.Craft);

    private static Vec3 PersonBodyFixed(DemoFreePlaySession s)
    {
        s.TryPrimaryPhys(out var phys, out var body);
        return BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(phys.UniversalTime));
    }

    private static Vec3 CraftBodyFixed(DemoFreePlaySession s, int craft)
    {
        s.TryPrimaryPhys(out var person, out var body);
        var theta = body.RotationAngleAt(person.UniversalTime);
        return s.World.Vessels[craft].LandedBodyFixed ?? BodyFixedFrame.FromInertial(s.World.Vessels[craft].Vessel.RelativeState(body.Mu).Position, theta);
    }

    /// <summary>The craft's body-fixed centre, the long axis of its roof (body-fixed, unit), its width axis and up.</summary>
    private static (Vec3 Centre, Vec3 Long, Vec3 Side, Vec3 Up) RoofFrame(DemoFreePlaySession s, int craft)
    {
        s.TryPrimaryPhys(out var person, out var body);
        var theta = body.RotationAngleAt(person.UniversalTime);
        var centre = CraftBodyFixed(s, craft);
        var up = centre.Normalized;
        var box = s.PartBoxesOf(craft).Select(b => b.Box).First();
        Vec3[] axes = { box.AxisX, box.AxisY, box.AxisZ };
        double[] half = { box.HalfExtents.X, box.HalfExtents.Y, box.HalfExtents.Z };
        var longest = Array.IndexOf(half, half.Max());
        var longAxis = BodyFixedFrame.FromInertial(axes[longest], theta);
        longAxis = (longAxis - up * Vec3.Dot(longAxis, up)).Normalized;
        return (centre, longAxis, Vec3.Cross(up, longAxis).Normalized, up);
    }

    /// <summary>Puts the person outside at <paramref name="alongMetres"/> along the roof's long axis, their feet <paramref name="aboveRoofMetres"/> over the roof, facing along it.</summary>
    private static void PlaceOnRoof(DemoFreePlaySession s, int craft, double alongMetres, double aboveRoofMetres = 0.02)
    {
        var (centre, along, _, up) = RoofFrame(s, craft);
        s.TryPrimaryPhys(out var person, out var body);
        var theta = body.RotationAngleAt(person.UniversalTime);
        var bf = centre + along * alongMetres + up * (RoofHeight * 0.5 + EvaMotion.RadiusMetres + aboveRoofMetres);
        var inertial = BodyFixedFrame.ToInertial(bf, theta);
        var upHere = bf.Normalized;
        var current = EvaMotion.AlignUp(Quat.Identity, upHere);
        var forward = current.Rotate(Vec3.UnitZ);
        var angle = System.Math.Atan2(Vec3.Dot(Vec3.Cross(forward, along), upHere), Vec3.Dot(forward, along));
        var facing = (Quat.FromAxisAngle(upHere, angle) * current).Normalized;
        // The craft's own velocity (a rolling one) is the person's too.
        var rel = s.World.Vessels[craft].Vessel.RelativeState(body.Mu);
        var velocity = s.World.Vessels[craft].LandedBodyFixed is not null ? BodyFixedFrame.SurfaceVelocity(inertial, body.RotationPeriod) : rel.Velocity;
        s.SetPrimaryPhysics(new PhysicsState(2, inertial, velocity, person.UniversalTime, person.Mass));
        s.SetPrimaryAttitude((Quat.FromAxisAngle(Vec3.UnitZ, theta) * facing).Normalized);
    }

    private static (DemoFreePlaySession Session, int Craft) Outside(string extraParts = "")
    {
        var s = Create(extraParts);
        Assert.True(s.IsLanded);
        Assert.Null(s.GoEva(s.PrimaryCrew.Values.Single().Single()));
        Run(s, 1.0);
        Assert.True(s.EvaOnGround);
        var craft = CraftIndex(s);
        var (_, along, _, up) = RoofFrame(s, craft);
        // The fixture's assumption: the long box lies flat, 1 m high.
        Assert.InRange(System.Math.Abs(Vec3.Dot(along, up)), 0.0, 0.01);
        var box = s.PartBoxesOf(craft).Select(b => b.Box).First();
        Assert.InRange(box.HalfExtents.Y, 0.49, 0.51);
        return (s, craft);
    }

    [Fact]
    public void A_person_set_down_on_the_roof_stands_on_it_and_stays_put()
    {
        var (s, craft) = Outside();
        PlaceOnRoof(s, craft, alongMetres: 0.5, aboveRoofMetres: 0.3);
        var (centre, along, _, up) = RoofFrame(s, craft);
        Run(s, 3.0);
        var offset = PersonBodyFixed(s) - centre;
        _out.WriteLine($"on the roof: ground {s.EvaOnGround}, height over the craft centre {Vec3.Dot(offset, up):F3}, along {Vec3.Dot(offset, along):F3}");
        Assert.True(s.EvaOnGround);
        Assert.InRange(Vec3.Dot(offset, up), RoofHeight * 0.5 + EvaMotion.RadiusMetres - 0.03, RoofHeight * 0.5 + EvaMotion.RadiusMetres + 0.03);
        Assert.InRange(Vec3.Dot(offset, along), 0.45, 0.55); // did not slide
        Assert.False(s.IsCrashed);
        Assert.False(s.EvaLimp);
    }

    [Fact]
    public void A_person_walks_the_length_of_the_roof_steps_off_the_end_to_the_ground_and_boards_again()
    {
        var (s, craft) = Outside();
        PlaceOnRoof(s, craft, alongMetres: -3.5);
        var (centre, along, _, up) = RoofFrame(s, craft);
        var roofCentre = RoofHeight * 0.5 + EvaMotion.RadiusMetres;
        var maxAlong = double.MinValue;
        // 3.5 s at 2 m/s is about 7 m: the length of the roof. They stay on it the whole way.
        for (var i = 0; i < 160; i++)
        {
            s.SetEvaInputOverride(new EvaInput(Forward: 1), 1);
            s.Step(0.02);
            var offset = PersonBodyFixed(s) - centre;
            maxAlong = System.Math.Max(maxAlong, Vec3.Dot(offset, along));
            Assert.True(s.EvaOnGround, $"left the roof at step {i}, along {Vec3.Dot(offset, along):F2}");
            Assert.InRange(Vec3.Dot(offset, up), roofCentre - 0.05, roofCentre + 0.05);
        }
        _out.WriteLine($"walked to {maxAlong:F2} m along the roof (half length 4)");
        Assert.InRange(maxAlong, 2.5, 4.0);
        // On, off the end and down to the ground.
        for (var i = 0; i < 100; i++)
        {
            s.SetEvaInputOverride(new EvaInput(Forward: 1), 1);
            s.Step(0.02);
        }
        Run(s, 1.0);
        var end = PersonBodyFixed(s) - centre;
        _out.WriteLine($"after the end: ground {s.EvaOnGround}, along {Vec3.Dot(end, along):F2}, height {Vec3.Dot(end, up):F3} over the craft centre");
        Assert.True(s.EvaOnGround);
        Assert.False(s.IsCrashed);
        Assert.True(Vec3.Dot(end, along) > 4.0, "still over the roof");
        Assert.InRange(Vec3.Dot(end, up), -RoofHeight * 0.5 + EvaMotion.RadiusMetres - 0.05, -RoofHeight * 0.5 + EvaMotion.RadiusMetres + 0.05);
        // Back to the craft: walk toward it and board.
        for (var i = 0; i < 40; i++)
        {
            s.SetEvaInputOverride(new EvaInput(Forward: -1), 1);
            s.Step(0.02);
        }
        Assert.Null(s.Board());
        Assert.Equal(Periapsis.Sim.World.VesselKind.Craft, s.PrimaryKind);
    }

    [Fact]
    public void A_person_standing_on_a_roof_that_rolls_along_is_carried_with_it()
    {
        var s = Create();
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var up0 = phys.Position.Normalized;
        var travel = Vec3.Cross(up0, Vec3.UnitZ).Normalized;
        s.SetPrimaryPhysicsOnGround(phys with { Velocity = BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod) + travel * 3.0 });
        Assert.Null(s.GoEva(s.PrimaryCrew.Values.Single().Single()));
        var craft = CraftIndex(s);
        Assert.True(s.IsRolling(craft));
        PlaceOnRoof(s, craft, alongMetres: 0.0);
        Run(s, 0.1);
        var craft0 = CraftBodyFixed(s, craft);
        var person0 = PersonBodyFixed(s);
        var drift = 0.0;
        for (var i = 0; i < 75; i++) // 1.5 s
        {
            s.Step(0.02);
            Assert.True(s.EvaOnGround, $"fell off at step {i}");
            var rel = (PersonBodyFixed(s) - CraftBodyFixed(s, craft)) - (person0 - craft0);
            drift = System.Math.Max(drift, rel.Magnitude);
        }
        var moved = (CraftBodyFixed(s, craft) - craft0).Magnitude;
        _out.WriteLine($"the craft rolled {moved:F2} m in 1.5 s; the person drifted {drift:F3} m against it");
        Assert.True(moved > 3.0, "the craft did not roll");
        Assert.InRange(drift, 0.0, 0.15);
    }

    [Fact]
    public void A_person_between_two_parts_that_leave_less_than_their_width_can_jump_out()
    {
        // A second rover 2.5 m across from the first leaves a 0.5 m gap, narrower than the person (0.7 m).
        const string extra = """

            PART
            {
                part = test.slab_2
                pos = 0,0,2.5
                rot = 0,0,0,1
                link = test.rover_1
            }
            """;
        var (s, craft) = Outside(extra);
        var boxes = s.PartBoxesOf(craft).Select(b => b.Box).ToList();
        Assert.Equal(2, boxes.Count);
        s.TryPrimaryPhys(out var person, out var body);
        var theta = body.RotationAngleAt(person.UniversalTime);
        var centre = CraftBodyFixed(s, craft);
        var up = centre.Normalized;
        var gapCentre = centre + BodyFixedFrame.FromInertial((boxes[0].Centre + boxes[1].Centre) * 0.5, theta);
        // Hung 0.9 m over the floor of the gap (the floor is the ground, 0.5 m under the boxes' centres), pressed between both boxes.
        var bf = gapCentre - up * (RoofHeight * 0.5 - 0.9);
        var inertial = BodyFixedFrame.ToInertial(bf, theta);
        s.SetPrimaryPhysics(new PhysicsState(2, inertial, BodyFixedFrame.SurfaceVelocity(inertial, body.RotationPeriod), person.UniversalTime, person.Mass));
        s.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitZ, theta) * EvaMotion.AlignUp(Quat.Identity, bf.Normalized));
        s.SetEvaInputOverride(EvaInput.None, 1);
        s.Step(0.02);
        Assert.False(s.EvaOnGround);
        s.SetEvaInputOverride(new EvaInput(Jump: 1), 1);
        s.Step(0.02);
        s.TryPrimaryPhys(out var after, out _);
        var vUp = Vec3.Dot(after.Velocity - BodyFixedFrame.SurfaceVelocity(after.Position, body.RotationPeriod), after.Position.Normalized);
        _out.WriteLine($"vertical speed after the jump press while wedged: {vUp:F2} m/s");
        Assert.True(vUp > 2.0, "the jump key did nothing while wedged between the parts");
        for (var i = 0; i < 300; i++)
        {
            s.Step(0.02);
            if (i % 25 == 0)
            {
                var rel = PersonBodyFixed(s) - gapCentre;
                _out.WriteLine($"t={i * 0.02:F1}: up {Vec3.Dot(rel, up):F2}, ground {s.EvaOnGround}, clearance {s.LastEvaClearanceMetres}");
            }
        }
        Assert.True(s.EvaOnGround);
        Assert.False(s.IsCrashed);
    }

    // ---- the probe and the slope rule, without a session ----

    private sealed class NoGround : IGroundProbe
    {
        public bool TryCast(Vec3 origin, Vec3 unitDirection, double maxLength, out GroundHit hit)
        {
            hit = default;
            return false;
        }
    }

    /// <summary>A platform of one 6 m by 0.4 m by 3 m box turned by <paramref name="degrees"/> about Z, 5 m out along +X (which is up here).</summary>
    private static StandPlatform Tilted(double degrees)
    {
        var rot = Quat.FromAxisAngle(Vec3.UnitZ, degrees * System.Math.PI / 180);
        var box = new OrientedBox(Vec3.Zero, rot.Rotate(Vec3.UnitX), rot.Rotate(Vec3.UnitY), rot.Rotate(Vec3.UnitZ), new Vec3(0.2, 3.0, 1.5));
        return new StandPlatform(7, new[] { new PartBox("p", box) }, new Vec3(5, 0, 0), Quat.Identity, Vec3.Zero);
    }

    [Theory]
    [InlineData(0.0, false)]
    [InlineData(44.0, false)]
    [InlineData(60.0, true)]
    [InlineData(80.0, true)]
    public void A_roof_steeper_than_the_slope_limit_slides_the_person_a_gentler_one_holds_them(double degrees, bool slides)
    {
        // Up is +X; the plate's thin axis (X) is turned about Z, so its top normal leans away from +X by `degrees`.
        var platform = Tilted(degrees);
        var person = new Vec3(5.0 + 0.2 / System.Math.Cos(degrees * System.Math.PI / 180) + EvaMotion.RadiusMetres, 0, 0);
        var probe = new PartSurfaceProbe(new NoGround(), new[] { platform }, person, EvaMotion.RadiusMetres);
        Assert.True(probe.TryCast(person + new Vec3(2, 0, 0), new Vec3(-1, 0, 0), 4.0, out var hit));
        Assert.Equal(7, probe.PlatformIndex);
        var lean = System.Math.Acos(Vec3.Dot(hit.Normal.Normalized, Vec3.UnitX)) * 180 / System.Math.PI;
        _out.WriteLine($"plate turned {degrees}: normal leans {lean:F1} degrees");
        Assert.InRange(lean, degrees - 0.5, degrees + 0.5);
        // StepGround reads the slope against the person's radial up (their position's direction); put them a body's radius out along +X so that is +X.
        var shift = new Vec3(600_000, 0, 0);
        var step = EvaMotion.StepGround(hit.Point + shift + hit.Normal.Normalized * EvaMotion.RadiusMetres, Vec3.Zero, EvaMotion.AlignUp(Quat.Identity, Vec3.UnitX),
            hit.Point + shift, hit.Normal, new Vec3(-9.8, 0, 0), EvaInput.None, 0.02);
        Assert.Equal(slides, step.Sliding);
        if (slides)
            Assert.True(step.Velocity.Magnitude > 0, "gravity gives a sliding person speed");
    }

    [Fact]
    public void The_nearest_of_the_ground_and_a_part_is_what_the_person_stands_on_and_a_higher_face_is_not_ground()
    {
        var platform = Tilted(0.0);
        // Ground 0.1 m under the top of the plate: the plate (higher) wins where the ray meets both, the ground where it misses the plate.
        var plane = new PlaneGroundProbe(new Vec3(5.1, 0, 0), Vec3.UnitX);
        var person = new Vec3(5.2 + EvaMotion.RadiusMetres, 0, 0);
        var probe = new PartSurfaceProbe(plane, new[] { platform }, person, EvaMotion.RadiusMetres);
        Assert.True(probe.TryCast(person + new Vec3(2, 0, 0), new Vec3(-1, 0, 0), 4.0, out var hit));
        Assert.Equal(7, probe.PlatformIndex);
        Assert.InRange(hit.Point.X, 5.19, 5.21);
        var beside = person + new Vec3(0, 0, 5);
        probe = new PartSurfaceProbe(plane, new[] { platform }, beside, EvaMotion.RadiusMetres);
        Assert.True(probe.TryCast(beside + new Vec3(2, 0, 0), new Vec3(-1, 0, 0), 4.0, out hit));
        Assert.Equal(-1, probe.PlatformIndex);
        Assert.InRange(hit.Point.X, 5.09, 5.11);

        // A plate whose top is 1.2 m above the person's feet: they walk under it, not onto it.
        var feet = 5.0 + 0.2 - 1.2;
        var under = new Vec3(feet + EvaMotion.RadiusMetres, 0, 0);
        var underProbe = new PartSurfaceProbe(new NoGround(), new[] { platform }, under, EvaMotion.RadiusMetres);
        Assert.False(underProbe.TryCast(under + new Vec3(2, 0, 0), new Vec3(-1, 0, 0), 4.0, out _));
        Assert.Equal(-1, underProbe.PlatformIndex);
        // A kerb of 0.3 m is a step they take.
        var near = new Vec3(5.2 - 0.3 + EvaMotion.RadiusMetres, 0, 0);
        var low = new PartSurfaceProbe(new NoGround(), new[] { platform }, near, EvaMotion.RadiusMetres);
        Assert.True(low.TryCast(near + new Vec3(2, 0, 0), new Vec3(-1, 0, 0), 4.0, out var kerb));
        Assert.InRange(kerb.Point.X, 5.19, 5.21);
    }
}
