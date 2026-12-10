// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Content;
using Periapsis.Data.Craft;
using Periapsis.Data.Geometry;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 193 M2 and M3: cargo and service bays, shields and the heat shield open and close, launch in the state their
/// craft saved, and fly the drag cube of that state (<c>B</c> closed, <c>A</c> open). The fixture cubes carry an area per
/// face written here (A: 4 per face, B: 1 per face), so every expectation is a constant of the fixture, not the code's own
/// arithmetic.
/// </summary>
public class AnimateGenericDeploy193Tests
{
    private readonly ITestOutputHelper _out;
    public AnimateGenericDeploy193Tests(ITestOutputHelper o) => _out = o;

    private const double OpenFaceArea = 4.0, ClosedFaceArea = 1.0;
    private const double OpenTotal = 6 * OpenFaceArea, ClosedTotal = 6 * ClosedFaceArea;

    private static string CubeLine(string label, double area) =>
        $"cube = {label}, " + string.Join(", ", Enumerable.Repeat($"{area},0.5,1", 6)) + ", 0,0,0, 1,1,1";

    private static string Cubes() => $$"""
            DRAG_CUBE
            {
                {{CubeLine("A", OpenFaceArea)}}
                {{CubeLine("B", ClosedFaceArea)}}
            }
        """;

    private static readonly string Parts = $$"""
        PART
        {
            name = test.pod
            mass = 0.8
            CrewCapacity = 1
        }
        PART
        {
            name = test.bay
            mass = 0.5
            MODULE
            {
                name = ModuleAnimateGeneric
                animationName = Open
            }
        {{Cubes()}}
        }
        PART
        {
            name = test.shield
            mass = 0.2
            MODULE
            {
                name = ModuleAnimateGeneric
                animationName = Inflate
                disableAfterPlaying = True
            }
        {{Cubes()}}
        }
        PART
        {
            name = test.reverser
            mass = 0.3
            MODULE
            {
                name = ModuleEnginesFX
                thrustVectorTransformName = thrustTransform
            }
            MODULE
            {
                name = ModuleAnimateGeneric
                animationName = Reverse
            }
        {{Cubes()}}
        }
        PART
        {
            name = test.claw
            mass = 0.3
            MODULE
            {
                name = ModuleGrappleNode
            }
            MODULE
            {
                name = ModuleAnimateGeneric
                animationName = Grab
            }
        {{Cubes()}}
        }
        PART
        {
            name = test.plainAB
            mass = 0.3
        {{Cubes()}}
        }
        PART
        {
            name = test.animNoCubes
            mass = 0.3
            MODULE
            {
                name = ModuleAnimateGeneric
                animationName = Open
            }
        }
        """;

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

    private static string CraftText(string bayAnimTime = "1", string shieldAnimTime = "0", string reverserAnimTime = "0.15") => $$"""
        ship = Bays
        version = periapsis-test
        type = VAB
        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.bay_2
            link = test.shield_3
            link = test.reverser_4
            link = test.plainAB_5
        }
        PART
        {
            part = test.bay_2
            pos = 0.6,0,0
            rot = 0,0,0,1
            MODULE
            {
                name = ModuleAnimateGeneric
                animTime = {{bayAnimTime}}
                animSpeed = 1
            }
        }
        PART
        {
            part = test.shield_3
            pos = -0.6,0,0
            rot = 0,0,0,1
            MODULE
            {
                name = ModuleAnimateGeneric
                animTime = {{shieldAnimTime}}
            }
        }
        PART
        {
            part = test.reverser_4
            pos = 0,0.6,0
            rot = 0,0,0,1
            MODULE
            {
                name = ModuleAnimateGeneric
                animTime = {{reverserAnimTime}}
            }
        }
        PART
        {
            part = test.plainAB_5
            pos = 0,-0.6,0
            rot = 0,0,0,1
        }
        """;

    private const int P = DemoFreePlaySession.PrimaryVesselIndex;
    private const string Bay = "test.bay_2", Shield = "test.shield_3", Reverser = "test.reverser_4", Plain = "test.plainAB_5";

    private static DemoFreePlaySession CreateSession(string craftText)
    {
        var catalogue = PartCatalogue.FromText(Parts);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-193-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "bays.craft");
        File.WriteAllText(craftPath, craftText);
        return DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: BodyText,
            spawnOnPad: false,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
    }

    private static double Total(DragCube? cube) => cube!.Faces.Sum(f => f.Area);

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private static DeployState StateOf(DemoFreePlaySession s, string id) => s.DeployStateOf(s.World.Vessels[P], id);

    // ── M3: the resolver ──

    private static DragCube Cube(string label, double area)
    {
        var faces = new DragCubeFace[6];
        for (var i = 0; i < 6; i++)
            faces[i] = new DragCubeFace(area, 0.5, 1.0);
        return new DragCube(label, faces, new Vec3d(0, 0, 0), new Vec3d(1, 1, 1));
    }

    [Fact]
    public void Resolver_runs_from_cube_B_at_zero_to_cube_A_at_one()
    {
        var set = new PartDragCubes("x/y", new[] { Cube("Default", 7), Cube("A", 5), Cube("B", 1) });
        Assert.Equal(1.0, DragCubeBlend.ForAnimateGenericFraction(set, 0.0)!.Faces[0].Area, 12);
        Assert.Equal(3.0, DragCubeBlend.ForAnimateGenericFraction(set, 0.5)!.Faces[0].Area, 12);
        Assert.Equal(5.0, DragCubeBlend.ForAnimateGenericFraction(set, 1.0)!.Faces[0].Area, 12);
        Assert.Equal(1.0, DragCubeBlend.ForAnimateGenericFraction(set, -2)!.Faces[0].Area, 12);
        Assert.Equal(5.0, DragCubeBlend.ForAnimateGenericFraction(set, 9)!.Faces[0].Area, 12);
        Assert.Null(DragCubeBlend.ForAnimateGenericFraction(new PartDragCubes("x/y", new[] { Cube("A", 5) }), 0.5));
        Assert.Null(DragCubeBlend.ForAnimateGenericFraction(new PartDragCubes("x/y", new[] { Cube("a", 5), Cube("b", 1) }), 0.5));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Resolver_on_a_shipped_cargo_bay_matches_the_cube_areas_in_the_data()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var dragCubes = VesselAeroSampler.ResolveByPartName(DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        Assert.True(dragCubes.TryGetValue("mk3CargoBayL", out var cubes));
        double Sum(string label) => cubes!.ByLabel[label].Faces.Sum(f => f.Area);
        // The census numbers (plan 193 M1): A (animation position 1, closed for this bay) 160.7 m2, B 221.4 m2.
        Assert.Equal(160.7, Sum("A"), 0);
        Assert.Equal(221.4, Sum("B"), 0);
        Assert.Equal(Sum("B"), Total(DragCubeBlend.ForAnimateGenericFraction(cubes!, 0)), 9);
        Assert.Equal(Sum("A"), Total(DragCubeBlend.ForAnimateGenericFraction(cubes!, 1)), 9);
    }

    // ── M2: scope ──

    [Fact]
    public void Scope_rule_reads_modules_and_cubes_not_names()
    {
        var cat = PartCatalogue.FromText(Parts);
        bool Toggle(string name)
        {
            var def = cat.ByName[name.Replace('.', '_')];
            var cubes = def.TryGetDragCubes() is { } list ? new PartDragCubes("p", list) : null;
            return AnimateGenericDeploy.IsToggleable(def, cubes);
        }

        Assert.True(Toggle("test.bay"));
        Assert.True(Toggle("test.shield"));
        Assert.False(Toggle("test.reverser"));    // ModuleEnginesFX
        Assert.False(Toggle("test.claw"));        // ModuleGrappleNode
        Assert.False(Toggle("test.plainAB"));     // A/B cubes, no animation module
        Assert.False(Toggle("test.animNoCubes")); // animation module, no cubes
        Assert.True(AnimateGenericDeploy.IsOneShot(cat.ByName["test_shield"]));
        Assert.False(AnimateGenericDeploy.IsOneShot(cat.ByName["test_bay"]));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Scope_rule_over_the_stock_parts_matches_the_census_list()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var catalogue = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts")).Catalogue;
        var dragCubes = VesselAeroSampler.ResolveByPartName(DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));

        // The parts of the M1 census that the plan puts in scope, written down from the plan text.
        var expected = new[]
        {
            "ServiceBay_125_v2", "ServiceBay_250_v2", "mk2CargoBayL", "mk2CargoBayS", "mk3CargoBayL", "mk3CargoBayM",
            "mk3CargoBayS", "mk3CargoRamp", "dockingPort1", "dockingPortLateral", "mk2DockingPort", "GooExperiment",
            "science_module", "InflatableHeatShield",
        }.OrderBy(n => n, System.StringComparer.Ordinal).ToArray();

        var actual = catalogue.Parts
            .Where(d => AnimateGenericDeploy.HasModule(d)
                        && AnimateGenericDeploy.IsToggleable(d, dragCubes.TryGetValue(d.JoinKey, out var c) ? c : null))
            .Select(d => d.JoinKey)
            .OrderBy(n => n, System.StringComparer.Ordinal)
            .ToArray();
        _out.WriteLine(string.Join(", ", actual));
        Assert.Equal(expected, actual);
        Assert.True(AnimateGenericDeploy.IsOneShot(catalogue.ByName["InflatableHeatShield"]));
    }

    // ── M2: launch state ──

    [Fact]
    public void Launch_state_comes_from_the_saved_animTime()
    {
        var cat = PartCatalogue.FromText(Parts);
        var craft = CraftDocument.Parse(CraftText(bayAnimTime: "1", shieldAnimTime: "0.3", reverserAnimTime: "0.15"));
        var assembly = CraftAssembly.Build(craft, cat);
        var cubes = cat.Parts.Where(d => d.TryGetDragCubes() is not null)
            .ToDictionary(d => d.JoinKey, d => new PartDragCubes("p", d.TryGetDragCubes()!), System.StringComparer.Ordinal);

        var states = CraftDeployStates.ForLaunch(craft, assembly.Parts, cat.ByName, cubes);
        Assert.Equal(DeployPhase.Extended, states[Bay].Phase);
        // 0.3 on a toggleable part settles at the nearer end: closed.
        Assert.Equal(DeployPhase.Retracted, states[Shield].Phase);
        // A part with no toggle keeps its exact saved fraction, paused.
        Assert.Equal(DeployPhase.Extending, states[Reverser].Phase);
        Assert.Equal(0.15, states[Reverser].FractionTowardExtended, 12);
        Assert.False(states.ContainsKey(Plain));

        // Without cubes nothing says a part toggles, so a mid value keeps its exact fraction.
        var noCubes = CraftDeployStates.ForLaunch(CraftDocument.Parse(CraftText("0.6")), assembly.Parts, cat.ByName);
        Assert.Equal(DeployPhase.Extending, noCubes[Bay].Phase);
        Assert.Equal(0.6, noCubes[Bay].FractionTowardExtended, 12);
        // With cubes 0.6 settles at the nearer end: open.
        Assert.Equal(DeployPhase.Extended, CraftDeployStates.ForLaunch(
            CraftDocument.Parse(CraftText("0.6")), assembly.Parts, cat.ByName, cubes)[Bay].Phase);
    }

    [Fact]
    public void Session_launches_an_open_bay_with_the_A_cube_and_a_craft_with_no_animTime_launches_closed()
    {
        var s = CreateSession(CraftText(bayAnimTime: "1"));
        Assert.Equal(DeployPhase.Extended, StateOf(s, Bay).Phase);
        Assert.Equal(OpenTotal, Total(s.DeployDragCubeOf(P, Bay)), 9);
        Assert.Equal(ClosedTotal, Total(s.DeployDragCubeOf(P, Shield)), 9);
        // A part with A/B cubes and no animation module is not touched by this path.
        Assert.Null(s.DeployDragCubeOf(P, Plain));

        var closed = CreateSession(CraftText().Replace("animTime = 1", "animSpeed = 1"));
        Assert.Equal(DeployPhase.Retracted, StateOf(closed, Bay).Phase);
        Assert.Equal(ClosedTotal, Total(closed.DeployDragCubeOf(P, Bay)), 9);
    }

    // ── M2: the toggle ──

    [Fact]
    public void Toggle_runs_the_three_second_transition_and_the_cube_follows()
    {
        var s = CreateSession(CraftText(bayAnimTime: "0"));
        var action = Assert.Single(s.GetAvailableActions(P, Bay), a => a.ActionId == DemoFreePlaySession.ActionToggleAnimation);
        Assert.Equal("Open", action.Label); // plan 477: the module names no event here, so the neutral words for a closed part
        Assert.True(action.Enabled);

        Assert.Null(s.ExecuteAction(P, Bay, DemoFreePlaySession.ActionToggleAnimation));
        Assert.Equal(DeployPhase.Extending, StateOf(s, Bay).Phase);
        Run(s, 1.5);
        Assert.Equal(0.5, StateOf(s, Bay).FractionTowardExtended, 2);
        // Half way: the average of the two cubes' areas.
        Assert.Equal((OpenTotal + ClosedTotal) / 2, Total(s.DeployDragCubeOf(P, Bay)), 1);
        Run(s, 1.6);
        Assert.Equal(DeployPhase.Extended, StateOf(s, Bay).Phase);
        Assert.Equal(OpenTotal, Total(s.DeployDragCubeOf(P, Bay)), 9);

        // Toggle again: it closes.
        Assert.Null(s.ExecuteAction(P, Bay, DemoFreePlaySession.ActionToggleAnimation));
        Assert.Equal(DeployPhase.Retracting, StateOf(s, Bay).Phase);
        Run(s, 3.2);
        Assert.Equal(DeployPhase.Retracted, StateOf(s, Bay).Phase);
        Assert.Equal(ClosedTotal, Total(s.DeployDragCubeOf(P, Bay)), 9);
    }

    [Fact]
    public void One_shot_part_toggles_once_only()
    {
        var s = CreateSession(CraftText(shieldAnimTime: "0"));
        Assert.Null(s.ExecuteAction(P, Shield, DemoFreePlaySession.ActionToggleAnimation));
        Run(s, 3.2);
        Assert.Equal(DeployPhase.Extended, StateOf(s, Shield).Phase);

        var action = Assert.Single(s.GetAvailableActions(P, Shield), a => a.ActionId == DemoFreePlaySession.ActionToggleAnimation);
        Assert.False(action.Enabled);
        Assert.NotNull(s.ExecuteAction(P, Shield, DemoFreePlaySession.ActionToggleAnimation));
        Run(s, 3.2);
        Assert.Equal(DeployPhase.Extended, StateOf(s, Shield).Phase);
    }

    [Fact]
    public void Part_with_no_toggle_has_no_action_and_keeps_its_saved_fraction()
    {
        var s = CreateSession(CraftText(reverserAnimTime: "0.15"));
        Assert.DoesNotContain(s.GetAvailableActions(P, Reverser), a => a.ActionId == DemoFreePlaySession.ActionToggleAnimation);
        Assert.DoesNotContain(s.GetAvailableActions(P, Plain), a => a.ActionId == DemoFreePlaySession.ActionToggleAnimation);
        Assert.NotNull(s.ExecuteAction(P, Reverser, DemoFreePlaySession.ActionToggleAnimation));

        // The cube of the saved animTime: B plus 15% of the way to A, in total area.
        var expected = ClosedTotal + 0.15 * (OpenTotal - ClosedTotal);
        Assert.Equal(expected, Total(s.DeployDragCubeOf(P, Reverser)), 9);
        Run(s, 6);
        Assert.Equal(0.15, StateOf(s, Reverser).FractionTowardExtended, 12);
        Assert.Equal(expected, Total(s.DeployDragCubeOf(P, Reverser)), 9);
    }

    // ── M2: save and load ──

    [Fact]
    public void Flight_save_round_trips_the_state_mid_travel_and_for_a_fixed_fraction()
    {
        var s = CreateSession(CraftText(bayAnimTime: "0", reverserAnimTime: "0.15"));
        Assert.Null(s.ExecuteAction(P, Bay, DemoFreePlaySession.ActionToggleAnimation));
        Run(s, 1.2); // 0.4 of the way

        var text = s.World.ToFlightSaveText();
        var loaded = Periapsis.Sim.Save.FlightSave.FindVessels(text)[0].DeployStates!;
        Assert.Equal(DeployPhase.Extending, loaded[Bay].Phase);
        Assert.Equal(0.4, loaded[Bay].FractionTowardExtended, 2);
        Assert.Equal(0.15, loaded[Reverser].FractionTowardExtended, 6);
    }

    [Fact]
    public void Craft_writer_writes_animTime_and_the_loader_reads_it_back()
    {
        var cat = PartCatalogue.FromText(Parts);
        var draft = new EditorAssemblyDraft();
        var id = draft.PlaceRoot("test.bay", massTonnes: 0.5);
        draft.SetLaunchSettings(id, new PartLaunchSettings { Deploy = PartLaunchSettings.DeployChoice.Extended });

        var doc = EditorAssemblyDraftCraftWriter.Write(draft, cat, "Bay");
        var module = Assert.Single(doc.Parts[0].ChildNodes, n => n.GetValues("name").FirstOrDefault() == "ModuleAnimateGeneric");
        Assert.Equal("1", module.GetValues("animTime")[0]);
        Assert.Equal(1.0, AnimateGenericDeploy.ReadAnimTime(doc.Parts[0]));
    }

    [Fact]
    public void Drag_at_a_fixed_airspeed_differs_between_closed_and_open_by_the_cube_difference()
    {
        var cat = PartCatalogue.FromText(Parts);
        var rawCubes = cat.ByName["test_bay"].TryGetDragCubes()!;
        var set = new PartDragCubes("p", rawCubes);
        var dragCubes = new System.Collections.Generic.Dictionary<string, PartDragCubes>(System.StringComparer.Ordinal) { ["test_bay"] = set };
        var physics = DemoFreePlayRotationTests.MinimalPhysics();
        var part = new CraftAssemblyPart("b1", "test_bay", new Pose(new Vec3(0, 0, 0), Quat.Identity), 500.0);
        var bodyParts = new[] { part with { LocalPose = CraftAssembly.AssemblyToBodyPose(part.LocalPose) } };

        var velocity = new Vec3(1, 1, 1).Normalized * 100.0;
        const double mach = 0.3, rho = 1.225;
        double DragWith(double fraction)
        {
            var overrides = new System.Collections.Generic.Dictionary<string, DragCube>(System.StringComparer.Ordinal)
            {
                ["b1"] = DragCubeBlend.ForAnimateGenericFraction(set, fraction)!,
            };
            var occlusion = new VesselDragOcclusion(
                new System.Collections.Generic.Dictionary<string, double[]>(),
                new System.Collections.Generic.Dictionary<string, string>(), CubeOverrides: overrides);
            return VesselAeroSampler.Sample(Quat.Identity, velocity, mach, rho, bodyParts, dragCubes, physics,
                dragOcclusion: occlusion).DragForce.Magnitude;
        }

        // Expected: the fixture's own cubes sampled straight (no resolver, no blend, no override).
        var wind = CraftAssembly.BodyToAssemblyPosition(velocity);
        double Raw(string label) => DragCubeSampler.Sample(
            rawCubes.Single(c => c.Label == label), wind, velocity.Magnitude, mach, rho, physics, null).Force.Magnitude;

        Assert.Equal(Raw("B"), DragWith(0.0), 6);
        Assert.Equal(Raw("A"), DragWith(1.0), 6);
        Assert.True(DragWith(1.0) > DragWith(0.0));
        Assert.Equal(Raw("A") - Raw("B"), DragWith(1.0) - DragWith(0.0), 6);
    }
}
