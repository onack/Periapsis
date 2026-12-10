// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 071b Verification: control switching, going outside, walking, boarding and flags, through the
/// session on a bare sphere (no elevation sampler: the ground is the sphere).
/// </summary>
public class EvaSessionTests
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

    private const string PodCraft = """
        ship = Test Pod
        version = periapsis-test
        type = VAB
        description = One-seat pod (not stock), for plan 071b.

        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
        }
        """;

    internal static DemoFreePlaySession CreatePodOnTheGround(double mu = 3.5316e12, double radius = Radius, string extraParts = "")
    {
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText + PodPart + extraParts);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-eva-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "pod.craft");
        File.WriteAllText(craftPath, PodCraft);
        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: BodyText.Replace("3.5316e12", mu.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Replace("radius = 600000", "radius = " + radius.ToString("R", System.Globalization.CultureInfo.InvariantCulture)),
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        var position = new Vec3(radius + 1.5, 0, 0);
        session.SetPrimaryPhysics(new PhysicsState(2, position, BodyFixedFrame.SurfaceVelocity(position, 21600),
            session.UniversalTime, session.PrimaryInventory?.TotalMassKg ?? 800));
        session.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));
        Run(session, 3.0);
        return session;
    }

    private static void Run(DemoFreePlaySession session, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            session.Step(0.02);
    }

    private static double Altitude(DemoFreePlaySession session)
    {
        session.TryPrimaryPhys(out var phys, out _);
        return phys.Position.Magnitude - Radius;
    }

    [Fact]
    public void World_MoveToFront_KeepsEveryStateVector_AndTheCount()
    {
        var session = TestCraftHelper.CreateSession(spawnOnPad: false, bodyId: 2, bodiesConfigText: BodyText);
        var world = session.World;
        var first = world.Vessels[0];
        world.AddVessel(first with { Kind = VesselKind.Eva });
        world.AddVessel(first with { Kind = VesselKind.Flag });
        var before = world.Vessels.Select(v => (v.Kind, v.Vessel.UniversalTime)).ToList();

        world.MoveToFront(2, out var remap);

        Assert.Equal(3, world.Vessels.Count);
        Assert.Equal(VesselKind.Flag, world.Vessels[0].Kind);
        Assert.Equal(VesselKind.Craft, world.Vessels[1].Kind);
        Assert.Equal(VesselKind.Eva, world.Vessels[2].Kind);
        Assert.Equal(0, remap(2));
        Assert.Equal(1, remap(0));
        Assert.Equal(2, remap(1));
        for (var i = 0; i < 3; i++)
            Assert.Equal(before[i].UniversalTime, world.Vessels[remap(i)].Vessel.UniversalTime);
    }

    [Fact]
    public void GoEva_ThenBoard_RoundTrip_FromAPodThatIsCrewedAtLaunch()
    {
        var session = CreatePodOnTheGround();
        Assert.True(session.IsLanded);
        var crew = session.PrimaryCrew;
        Assert.Single(crew);
        var name = crew.Values.Single().Single();
        Assert.Equal(CrewStatus.Assigned, session.Roster.Find(name)!.Status);
        Assert.Equal(CrewRole.Pilot, session.Roster.Find(name)!.Role);

        Assert.Null(session.GoEva(name));
        Assert.Equal(2, session.VesselCount);
        Assert.Equal(VesselKind.Eva, session.PrimaryKind);
        Assert.Equal(CrewStatus.Eva, session.Roster.Find(name)!.Status);
        Assert.Null(session.World.Vessels[1].Crew);
        Assert.NotNull(session.World.Vessels[1].LandedBodyFixed); // the pod is held where it stood

        Run(session, 1.0);
        Assert.True(session.EvaOnGround);
        Assert.InRange(Altitude(session), EvaMotion.RadiusMetres - 0.01, EvaMotion.RadiusMetres + 0.01);

        Assert.Null(session.Board());
        Assert.Equal(1, session.VesselCount);
        Assert.Equal(VesselKind.Craft, session.PrimaryKind);
        Assert.Equal(new[] { name }, session.PrimaryCrew.Values.Single());
        Assert.Equal(CrewStatus.Assigned, session.Roster.Find(name)!.Status);
    }

    [Fact]
    public void Walk_Forward_MovesSpeedTimesTime_AtConstantHeight_AndBoardingIsRefusedFarAway()
    {
        var session = CreatePodOnTheGround();
        var name = session.PrimaryCrew.Values.Single().Single();
        Assert.Null(session.GoEva(name));
        Run(session, 1.0);
        session.TryPrimaryPhys(out var start, out _);

        // Plan 323: the person comes out facing the pod and the pod is solid where it is, so walking forward ends at its hull; walk backwards, away from it.
        session.SetEvaInputOverride(new EvaInput(Forward: -1), 250);
        Run(session, 5.0);
        session.TryPrimaryPhys(out var end, out _);
        // Over 5 s the ground rotates under an inertial comparison; compare body-fixed positions.
        var body = session.World.Bodies.First(b => b.Id == 2);
        var a = BodyFixedFrame.FromInertial(start.Position, body.RotationAngleAt(start.UniversalTime));
        var b = BodyFixedFrame.FromInertial(end.Position, body.RotationAngleAt(end.UniversalTime));
        Assert.InRange((b - a).Magnitude, EvaMotion.WalkSpeedMetresPerSecond * 5 * 0.98, EvaMotion.WalkSpeedMetresPerSecond * 5 * 1.02);
        Assert.InRange(Altitude(session), EvaMotion.RadiusMetres - 0.01, EvaMotion.RadiusMetres + 0.01);

        Assert.NotNull(session.Board());
        Assert.Equal(VesselKind.Eva, session.PrimaryKind);
    }

    [Fact]
    public void Jetpack_Up_TooWeakToLift_KeepsThemStandingOnTheGround()
    {
        // Plan 156 (numbers of plan 358: the pack's 8.63 m/s^2 with a full tank against 9.8 m/s^2 here); holding up must not sink them through the ground. Jetpack on (R).
        var session = CreatePodOnTheGround();
        var name = session.PrimaryCrew.Values.Single().Single();
        Assert.Null(session.GoEva(name));
        Run(session, 1.0);
        session.RcsEnabled = true;
        session.SetEvaInputOverride(new EvaInput(Up: 1), 150);
        Run(session, 3.0);
        Assert.True(session.EvaOnGround);
        Assert.False(session.IsCrashed);
        Assert.InRange(Altitude(session), EvaMotion.RadiusMetres - 0.01, EvaMotion.RadiusMetres + 0.01);
    }

    [Fact]
    public void LaunchSite_SurvivesASave()
    {
        var session = CreatePodOnTheGround();
        session.PrimaryLaunchSite = "Runway";
        var loaded = World.World.FromFlightSave(session.World.ToFlightSaveText(), session.World.Bodies);
        Assert.Equal("Runway", loaded.Vessels[0].LaunchSite);
    }

    [Fact]
    public void PlantFlag_IsHeld_NotControllable_AndSurvivesASave()
    {
        var session = CreatePodOnTheGround();
        var name = session.PrimaryCrew.Values.Single().Single();
        Assert.Null(session.GoEva(name));
        Run(session, 1.0);
        Assert.Null(session.PlantFlag("First"));
        var flagIndex = session.VesselCount - 1;
        var flag = session.World.Vessels[flagIndex];
        Assert.Equal(VesselKind.Flag, flag.Kind);
        Assert.NotNull(flag.LandedBodyFixed);
        Assert.Equal(name, flag.FlagPlanter);
        Assert.NotNull(session.SwitchControlTo(flagIndex));

        Run(session, 2.0);
        Assert.Equal(flag.LandedBodyFixed, session.World.Vessels[flagIndex].LandedBodyFixed);

        var text = session.World.ToFlightSaveText();
        var loaded = World.World.FromFlightSave(text, session.World.Bodies);
        var loadedFlag = loaded.Vessels.Single(v => v.Kind == VesselKind.Flag);
        Assert.Equal(name, loadedFlag.FlagPlanter);
        Assert.NotNull(loadedFlag.LandedBodyFixed);
        Assert.True((loadedFlag.LandedBodyFixed!.Value - flag.LandedBodyFixed!.Value).Magnitude < 0.01);
        var loadedEva = loaded.Vessels.Single(v => v.Kind == VesselKind.Eva);
        Assert.Equal(new[] { name }, loadedEva.Crew!.Values.Single());
    }

    [Fact]
    public void SwitchControl_ToTheHeldPod_AndBack_KeepsBothWhereTheyWere()
    {
        var session = CreatePodOnTheGround();
        var name = session.PrimaryCrew.Values.Single().Single();
        Assert.Null(session.GoEva(name));
        Run(session, 1.0);
        session.TryPrimaryPhys(out var eva, out var body);
        var evaFixed = BodyFixedFrame.FromInertial(eva.Position, body.RotationAngleAt(eva.UniversalTime));

        Assert.Null(session.SwitchControlTo(1));
        Assert.Equal(VesselKind.Craft, session.PrimaryKind);
        Run(session, 1.0);
        Assert.InRange(Altitude(session), 0.0, 3.0);
        var heldEva = session.World.Vessels.Single(v => v.Kind == VesselKind.Eva);
        Assert.NotNull(heldEva.LandedBodyFixed);
        Assert.True((heldEva.LandedBodyFixed!.Value - evaFixed).Magnitude < 0.05);

        Assert.Null(session.SwitchControlTo(session.World.Vessels.ToList().FindIndex(v => v.Kind == VesselKind.Eva)));
        Assert.Equal(VesselKind.Eva, session.PrimaryKind);
        Run(session, 0.5);
        Assert.InRange(Altitude(session), EvaMotion.RadiusMetres - 0.02, EvaMotion.RadiusMetres + 0.02);
    }

    // ── A seat away from the centre of mass (reported in testing: could not board a rover's pod) ──

    private const string OffsetParts = """

        PART
        {
            name = testpod
            title = Test Pod
            category = Pods
            mass = 0.8
            CrewCapacity = 1
        }

        PART
        {
            name = testtank
            title = Test Tank
            category = FuelTank
            mass = 0.8
        }
        """;

    private const string OffsetCraft = """
        ship = Test Stack
        version = periapsis-test
        type = VAB
        description = Tank with a one-seat pod 2 m up the stack (not stock).

        PART
        {
            part = testtank_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = testpod_2
        }

        PART
        {
            part = testpod_2
            pos = 0,2,0
            rot = 0,0,0,1
        }
        """;

    /// <summary>A 1.25 m cube per part, so collision spheres come from real part extents (the in-game path).</summary>
    private const string OffsetCubes = """
        PART
        {
            url = Test/Parts/testpod
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1.25,1.25,1.25
            }
        }
        PART
        {
            url = Test/Parts/testtank
            DRAG_CUBE
            {
                cube = Default, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 1.25,1.25,1.25
            }
        }
        """;

    /// <summary>
    /// The pod is 1 m above the centre of mass along the stack (CoM is midway between the two equal
    /// masses). Standing upright, going outside must put the person beside the pod — at its height —
    /// and boarding straight back must work. Sphere centres are in the assembly frame; rotating them
    /// as if they were body-frame put the pod beside the CoM instead, and boarding found nothing.
    /// </summary>
    [Fact]
    public void GoEva_FromAPodAboveTheCom_ExitsBesideThePod_AndCanBoardBack()
    {
        var catalogue = PartCatalogue.FromText(TestCraftHelper.TestPartsText + OffsetParts);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-eva-offset-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "stack.craft");
        File.WriteAllText(craftPath, OffsetCraft);
        var session = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: BodyText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics(),
            dragCubes: Periapsis.Data.Parts.DragCubeSet.Parse(OffsetCubes));
        var position = new Vec3(Radius + 1.7, 0, 0);
        session.SetPrimaryPhysics(new PhysicsState(2, position, BodyFixedFrame.SurfaceVelocity(position, 21600),
            session.UniversalTime, session.PrimaryInventory?.TotalMassKg ?? 1600));
        // Nose (body +Z, the stack's +Y) along local up (+X).
        session.SetPrimaryAttitude(Quat.FromAxisAngle(Vec3.UnitY, System.Math.PI / 2));
        Run(session, 2.0);
        // The in-game path: one sphere per part from its extents, not the single bounding sphere.
        Assert.Equal(2, session.GetVesselCollisionSpheres().Count(c => c.PartInstanceId is not null));
        session.TryPrimaryPhys(out var craft, out _);
        var com = craft.Position.Magnitude;
        var name = session.PrimaryCrew.Values.Single().Single();

        Assert.Null(session.GoEva(name));
        session.TryPrimaryPhys(out var eva, out _);
        // The pod's centre is 1 m above the CoM; the person comes out beside it, not beside the CoM.
        Assert.InRange(eva.Position.Magnitude - com, 0.8, 1.2);

        Assert.Null(session.Board());
        Assert.Equal(VesselKind.Craft, session.PrimaryKind);
        Assert.Equal(new[] { name }, session.PrimaryCrew.Values.Single());
    }
}
