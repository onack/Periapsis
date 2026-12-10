// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Collision;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 332: fragile deployables (tolerance, covering colliders, wind break), the faster panel tracking, and the debug placements.</summary>
public class DeployableBreakage332Tests
{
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

    private const string Parts = """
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
            name = testpanel
            title = Test Panel
            category = Electrical
            mass = 0.02
            MODULE
            {
                name = ModuleDeployableSolarPanel
                animationName = deploy
                retractable = false
                chargeRate = 1.0
                impactResistance = 2
                impactResistanceRetracted = 4
            }
        }
        PART
        {
            name = teststurdy
            title = Sturdy
            category = Electrical
            mass = 0.02
            MODULE
            {
                name = ModuleDeployableSolarPanel
                animationName = deploy
                retractable = false
                chargeRate = 1.0
            }
        }
        """;

    private const string Cubes = """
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
            url = Test/Parts/testpanel
            DRAG_CUBE
            {
                cube = RETRACTED, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 0.3,0.3,0.1
                cube = EXTENDED_A, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,1.5,0, 0.1,3.0,1.0
            }
        }
        PART
        {
            url = Test/Parts/teststurdy
            DRAG_CUBE
            {
                cube = RETRACTED, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,0,0, 0.3,0.3,0.1
                cube = EXTENDED_A, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 1,1,1, 0,1.5,0, 0.1,3.0,1.0
            }
        }
        """;

    private const string Craft = """
        ship = Panels
        version = periapsis-test
        type = VAB

        PART
        {
            part = testpod_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = testpanel_2
            link = teststurdy_3
        }
        PART
        {
            part = testpanel_2
            pos = 0.6,0,0
            rot = 0,0,-0.70710678,0.70710678
        }
        PART
        {
            part = teststurdy_3
            pos = -0.6,0,0
            rot = 0,0,0,1
        }
        """;

    private const int P = DemoFreePlaySession.PrimaryVesselIndex;
    private const string Panel = "testpanel_2", Sturdy = "teststurdy_3";

    private static DemoFreePlaySession CreateSession(string? extraParts = null, string? craftText = null)
    {
        var catalogue = PartCatalogue.FromText(Parts + extraParts);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-332-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "panels.craft");
        File.WriteAllText(craftPath, craftText ?? Craft);
        return DemoFreePlaySession.Create(
            bodyId: 2, altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres, bodiesConfigText: BodyText, spawnOnPad: false, elevationSampler: null,
            externalCraftPath: craftPath, externalPartCatalogue: catalogue, externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics(), dragCubes: DragCubeSet.Parse(Cubes));
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private static PartDefinition Def(PartCatalogue catalogue, string name) =>
        catalogue.TryGet(name, out var def) && def is not null ? def : throw new System.InvalidOperationException(name);

    [Fact]
    public void ResistanceOf_reads_the_module_key_and_skips_a_part_without_one()
    {
        var catalogue = PartCatalogue.FromText(Parts);
        Assert.Equal(2.0, DeployableBreakage.ResistanceOf(Def(catalogue, "testpanel"))!.Value, precision: 9);
        Assert.Null(DeployableBreakage.ResistanceOf(Def(catalogue, "teststurdy")));
        Assert.Null(DeployableBreakage.ResistanceOf(Def(catalogue, "testpod")));

        // Air breaks a part above its tolerance in kilopascals, and not below.
        Assert.False(DeployableBreakage.BrokenByAir(2.0, 1.99));
        Assert.True(DeployableBreakage.BrokenByAir(2.0, 2.01));
    }

    [Fact]
    public void Cover_spheres_tile_a_flat_plate_within_the_cap_and_stay_inside_its_box()
    {
        var plate = DeployableBreakage.CoverSpheres(new Vec3(0.1, 3.0, 1.0));
        Assert.InRange(plate.Count, 2, DeployableBreakage.MaxCoverSpheres);
        foreach (var (offset, radius) in plate)
        {
            Assert.True(radius >= DeployableBreakage.MinCoverRadiusMetres - 1e-9);
            Assert.True(System.Math.Abs(offset.Y) <= 1.5 + 1e-9);
            Assert.True(System.Math.Abs(offset.Z) <= 0.5 + 1e-9);
            Assert.True(System.Math.Abs(offset.X) < 1e-9, "the thin side carries no offset");
        }
        // The row reaches both ends of the long side.
        Assert.True(plate.Max(s => s.Offset.Y) > 1.0);
        Assert.True(plate.Min(s => s.Offset.Y) < -1.0);
        Assert.Empty(DeployableBreakage.CoverSpheres(Vec3.Zero));
    }

    [Fact]
    public void Panel_tracking_is_three_and_a_half_times_the_old_rate()
    {
        Assert.Equal(2.0 * 3.5 * System.Math.PI / 180.0, PanelTrackingState.TrackingSpeedRadPerSec, precision: 12);
        Assert.Equal(3.5, PanelTrackingState.TrackingSpeedMultiplier, precision: 12);
    }

    [Fact]
    public void An_extended_panel_carries_covering_colliders_that_follow_its_deploy_state()
    {
        var s = CreateSession();
        int Count() => s.GetVesselCollisionSpheres().Count(c => c.PartInstanceId == Panel);
        var folded = s.GetVesselCollisionSpheres().Single(c => c.PartInstanceId == Panel);
        Assert.Equal(1, Count());

        Assert.Null(s.ExecuteAction(P, Panel, DemoFreePlaySession.ActionDeployPanel));
        Run(s, 6.0);
        Assert.True(Count() > 1, "an extended panel is covered by several spheres");
        var reach = s.GetVesselCollisionSpheres().Where(c => c.PartInstanceId == Panel).Max(c => (c.CentreBodyMetres - folded.CentreBodyMetres).Magnitude);
        Assert.True(reach > 1.0, $"the covers reach out along the plate ({reach:F2} m)");
        // The panel that never deployed keeps its one sphere.
        Assert.Equal(1, s.GetVesselCollisionSpheres().Count(c => c.PartInstanceId == Sturdy));
    }

    [Fact]
    public void Air_above_the_tolerance_tears_an_extended_panel_off_and_a_folded_one_stays()
    {
        var s = CreateSession();
        Assert.Equal(0, s.BreakExtendedDeployables(50.0)); // folded: nothing to break
        Assert.Null(s.ExecuteAction(P, Panel, DemoFreePlaySession.ActionDeployPanel));
        Assert.Null(s.ExecuteAction(P, Sturdy, DemoFreePlaySession.ActionDeployPanel));
        Run(s, 6.0);

        Assert.Equal(0, s.BreakExtendedDeployables(1.5)); // below the 2 kPa tolerance
        Assert.Equal(1, s.BreakExtendedDeployables(2.5));
        var ids = s.World.Vessels.SelectMany(v => v.AssemblyParts ?? System.Array.Empty<CraftAssemblyPart>()).Select(p => p.PartInstanceId).ToList();
        // Plan 430: the panel stays on the craft, broken (an engineer can repair it), and is retracted.
        Assert.Contains(Panel, ids);
        Assert.True(s.IsPartBroken(P, Panel));
        Assert.False(DeployableBreakage.IsExtended(s.DeployStateOf(s.World.Vessels[P], Panel)));
        Assert.Contains(Sturdy, ids); // no tolerance in its config: it never breaks
        Assert.False(s.IsPartBroken(P, Sturdy));
        Assert.Equal(1, s.DeployableBreakCount);
        Assert.Equal(0, s.BreakExtendedDeployables(2.5)); // already broken and retracted: nothing more to break
    }

    [Fact]
    public void Debug_orbit_puts_the_craft_in_a_circular_orbit_at_the_altitude()
    {
        var s = CreateSession();
        Assert.True(s.DebugSetCircularOrbit(2, 250_000, out var message), message);
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        Assert.Equal(600_000 + 250_000, phys.Position.Magnitude, precision: 3);
        Assert.Equal(System.Math.Sqrt(body.Mu / phys.Position.Magnitude), phys.Velocity.Magnitude, precision: 3);
        Assert.InRange(Vec3.Dot(phys.Position.Normalized, phys.Velocity.Normalized), -1e-9, 1e-9);
        Assert.False(s.IsLanded);

        Assert.False(s.DebugSetCircularOrbit(2, -5, out _));
        Assert.False(s.DebugSetCircularOrbit(2, 1e12, out _));
        Assert.False(s.DebugSetCircularOrbit(99, 1000, out _));
    }

    [Fact]
    public void Debug_landing_rests_the_craft_on_the_surface_at_the_latitude_and_longitude()
    {
        var s = CreateSession();
        Assert.True(s.DebugLandOnSurface(2, 12.5, -40.0, out var message), message);
        Assert.True(s.IsLanded);
        Run(s, 3.0);
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));
        var bodyFixed = BodyFixedFrame.FromInertial(phys.Position, body.RotationAngleAt(phys.UniversalTime));
        var (lat, lon, radius) = BodyFixedFrame.ToSpherical(bodyFixed);
        Assert.Equal(12.5, lat * 180.0 / System.Math.PI, precision: 2);
        Assert.Equal(-40.0, lon * 180.0 / System.Math.PI, precision: 2);
        Assert.InRange(radius - 600_000, -0.01, 5.0);
        Assert.True(s.IsLanded);
        Assert.False(s.IsCrashed);
        Assert.False(s.DebugLandOnSurface(2, 95, 0, out _));
    }

    /// <summary>
    /// The craft stands upright; the panel's plate lies out sideways, past the pod. A wall is put where only the plate can reach it, and the craft moves toward it by
    /// a step that does not bring the pod to it. Folded, the move is clear; extended, the probe reports a contact that belongs to the panel.
    /// </summary>
    [Fact]
    public void An_extended_panel_strikes_a_wall_the_pod_does_not_reach_and_a_folded_one_does_not()
    {
        var s = CreateSession();
        Assert.True(s.DebugLandOnSurface(2, 0, 0, out var landed), landed);
        Assert.Null(s.ExecuteAction(P, Panel, DemoFreePlaySession.ActionDeployPanel));
        Run(s, 6.0);
        Assert.True(s.TryPrimaryPhys(out var phys, out var body));

        Vec3 BodyFixedPosition() => BodyFixedFrame.FromInertial(s.TryPrimaryPhys(out var p, out var b) ? p.Position : default, b.RotationAngleAt(p.UniversalTime));
        var theta = body.RotationAngleAt(phys.UniversalTime);
        var attitude = (Quat.FromAxisAngle(Vec3.UnitZ, -theta) * s.EffectiveAttitude).Normalized;
        var origin = BodyFixedPosition();
        var up = origin.Normalized;

        // Where each sphere stands in the body-fixed frame, as the probe works it out.
        (Vec3 Centre, double Radius, string? Part)[] Placed() => s.GetFacilityCollisionSpheres()
            .Select(c => (origin + attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(c.CentreBodyMetres)), c.RadiusMetres, c.PartInstanceId)).ToArray();
        var spheres = Placed();
        var panelSpheres = spheres.Where(c => c.Part == Panel).ToArray();
        Assert.True(panelSpheres.Length > 1);
        // The wall faces the panel's side: the horizontal direction of the panel's farthest sphere.
        var far = panelSpheres.OrderByDescending(c => (c.Centre - origin - up * Vec3.Dot(c.Centre - origin, up)).Magnitude).First();
        var horizontal = far.Centre - origin;
        horizontal -= up * Vec3.Dot(horizontal, up);
        var direction = horizontal.Normalized;
        double Reach(IEnumerable<(Vec3 Centre, double Radius, string? Part)> set) => set.Max(c => Vec3.Dot(c.Centre - origin, direction) + c.Radius);
        var panelReach = Reach(panelSpheres);
        var restReach = Reach(spheres.Where(c => c.Part != Panel));
        Assert.True(panelReach - restReach > 1.0, $"the plate reaches well past the pod ({panelReach:F2} against {restReach:F2} m)");

        var wallFace = panelReach + 0.3;
        var step = 0.6;
        Assert.True(restReach + step + 0.2 < wallFace, "the pod does not reach the wall after the step");
        var side = Vec3.Cross(up, direction).Normalized;
        var world = new FacilityCollisionWorld();
        world.AddBox("test wall", false, 0, "Test", origin + direction * (wallFace + 0.5), direction, up, side, new Vec3(0.5, 6, 6));
        s.AttachFacilityCollision(world);
        var probe = s.FacilityProbe!;

        FacilityProbeResult Move(Vec3 bodyFixed)
        {
            var inertial = BodyFixedFrame.ToInertial(bodyFixed, theta);
            s.SetPrimaryPhysics(new PhysicsState(2, inertial, BodyFixedFrame.SurfaceVelocity(inertial, body.RotationPeriod), s.UniversalTime, phys.Mass));
            s.SetPrimaryAttitude(s.EffectiveAttitude);
            return probe.Measure(s, 0.02);
        }

        // Extended: the first pose seeds the probe's last clear pose, the second reaches the wall with the plate.
        Assert.Empty(Move(origin).Contacts);
        var extended = Move(origin + direction * step);
        Assert.NotEmpty(extended.Contacts);
        Assert.All(extended.Contacts, c => Assert.Equal(Panel, c.PartInstanceId));

        // Folded: the same two poses, the panel's states set back to folded, touch nothing.
        var folded = new Dictionary<string, DeployState>(s.World.Vessels[P].DeployStates!) { [Panel] = new DeployState(DeployPhase.Retracted, 0.0) };
        s.World.SetDeployStates(P, folded);
        probe.Reset();
        Assert.Empty(Move(origin).Contacts);
        Assert.Empty(Move(origin + direction * step).Contacts);
        Assert.Equal(1, s.GetFacilityCollisionSpheres().Count(c => c.PartInstanceId == Panel));
    }

    /// <summary>A slow hit on a wall: an extended panel (tolerance 2 m/s) goes, a folded one and the pod (the part default) stay.</summary>
    [Fact]
    public void A_three_metre_a_second_hit_breaks_an_extended_panel_and_nothing_else()
    {
        foreach (var extended in new[] { true, false })
        {
            var s = CreateSession();
            Assert.True(s.DebugLandOnSurface(2, 0, 0, out var landed), landed);
            Assert.Null(s.ExecuteAction(P, Panel, DemoFreePlaySession.ActionDeployPanel));
            Run(s, 6.0);
            if (!extended)
            {
                var states = new Dictionary<string, DeployState>(s.World.Vessels[P].DeployStates!) { [Panel] = new DeployState(DeployPhase.Retracted, 0.0) };
                s.World.SetDeployStates(P, states);
            }
            Assert.True(s.TryPrimaryPhys(out var phys, out var body));
            var theta = body.RotationAngleAt(phys.UniversalTime);
            var origin = BodyFixedFrame.FromInertial(phys.Position, theta);
            var up = origin.Normalized;
            // The horizontal direction the extended panel's plate lies toward: the wall is on that side.
            var attitude = (Quat.FromAxisAngle(Vec3.UnitZ, -theta) * s.EffectiveAttitude).Normalized;
            var plate = s.GetFacilityCollisionSpheres().Where(c => c.PartInstanceId == Panel).Select(c => origin + attitude.Rotate(CraftAssembly.AssemblyToBodyPosition(c.CentreBodyMetres))).ToArray();
            var side = plate.Select(c => c - origin).OrderByDescending(v => (v - up * Vec3.Dot(v, up)).Magnitude).First();
            side -= up * Vec3.Dot(side, up);
            var direction = side.Normalized;
            var velocity = BodyFixedFrame.ToInertial(direction * 3.0, theta) + BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod);
            s.SetPrimaryPhysics(new PhysicsState(2, phys.Position, velocity, s.UniversalTime, phys.Mass));
            s.SetPrimaryAttitude(s.EffectiveAttitude);
            var wall = new ObstacleContact(BodyFixedFrame.FromInertial(phys.Position, theta) + direction, -direction, 0.05, Panel);
            s.ReportFacilityContacts(new[] { wall }, collisionReady: true);
            s.Step(0.02);

            var ids = s.World.Vessels.SelectMany(v => v.AssemblyParts ?? System.Array.Empty<CraftAssemblyPart>()).Select(p => p.PartInstanceId).ToList();
            Assert.Contains("testpod_1", ids);
            Assert.Equal(extended, !ids.Contains(Panel));
            Assert.Contains(Sturdy, ids);
        }
    }

    [Fact]
    public void The_editor_draws_a_part_extended_by_its_choice_and_otherwise_by_its_default()
    {
        const string gear = """
            PART
            {
                name = testgear
                mass = 0.05
                MODULE { name = ModuleWheelBase
                    wheelType = FREE
                    radius = 0.2 }
                MODULE { name = ModuleWheelSuspension
                    suspensionDistance = 0.2 }
                MODULE { name = ModuleWheelDeployment }
            }
            """;
        var catalogue = PartCatalogue.FromText(Parts + gear);
        var panel = Def(catalogue, "testpanel");
        var wheel = Def(catalogue, "testgear");
        // Nothing chosen: panels fold, wheeled gear is down.
        Assert.False(PartWindowModel.EditorStartsExtended(panel, default));
        Assert.True(PartWindowModel.EditorStartsExtended(wheel, default));
        // A choice wins either way.
        Assert.True(PartWindowModel.EditorStartsExtended(panel, new PartLaunchSettings().WithDeploy(PartLaunchSettings.DeployChoice.Extended)));
        Assert.False(PartWindowModel.EditorStartsExtended(wheel, new PartLaunchSettings().WithDeploy(PartLaunchSettings.DeployChoice.Retracted)));
    }

    [Fact]
    public void A_debug_landing_puts_the_landing_legs_down()
    {
        const string leg = """
            PART
            {
                name = testleg
                mass = 0.05
                MODULE { name = ModuleWheelBase
                    wheelType = LEG
                    radius = 0.1 }
                MODULE { name = ModuleWheelSuspension
                    suspensionDistance = 0.3 }
                MODULE { name = ModuleWheelDeployment }
            }
            """;
        var craft = Craft.Replace("link = teststurdy_3", "link = teststurdy_3" + System.Environment.NewLine + "            link = testleg_4") + System.Environment.NewLine + """
            PART
            {
                part = testleg_4
                pos = 0,-1,0
                rot = 0,0,0,1
            }
            """;
        var s = CreateSession(leg, craft);
        const string Leg = "testleg_4";
        Assert.Equal(DeployPhase.Retracted, s.DeployStateOf(s.World.Vessels[P], Leg).Phase);
        Assert.True(s.DebugLandOnSurface(2, 0, 0, out var message), message);
        Assert.Equal(DeployPhase.Extended, s.DeployStateOf(s.World.Vessels[P], Leg).Phase);
        Assert.True(s.IsLanded);
        // The panel that is not a leg is not touched.
        Assert.Equal(DeployPhase.Retracted, s.DeployStateOf(s.World.Vessels[P], Panel).Phase);
    }
}
