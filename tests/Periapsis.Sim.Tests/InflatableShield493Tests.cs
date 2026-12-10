// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using System.Linq;
using Periapsis.Data.Localization;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Scene;
using Periapsis.Sim.Aero;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Physics;
using Periapsis.Sim.Presentation;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 493: the install's 10 m inflatable heat shield end to end in flight, built in the editor from the install's own part files: it inflates by its own button once, it is not a stage
/// (staging leaves it on the craft), the heat area it presents follows the inflated cube the drag flies, the inflated state is saved, and the part window's labels come from the module's
/// localization keys. Corpus-guarded.
/// </summary>
[Trait("Tier", "Install")]
[Collection(SerialCollection.Name)] // sets the ambient localization
public class InflatableShield493Tests
{
    private readonly ITestOutputHelper _out;
    public InflatableShield493Tests(ITestOutputHelper o) => _out = o;

    private const string Shield = "InflatableHeatShield";
    private const int P = DemoFreePlaySession.PrimaryVesselIndex;

    private static Quat FromTo(Vec3 a, Vec3 b)
    {
        a = a.Normalized;
        b = b.Normalized;
        var axis = Vec3.Cross(a, b);
        if (axis.SqrMagnitude < 1e-18)
            return Dot(a, b) > 0 ? Quat.Identity : Quat.FromAxisAngle(Vec3.UnitX, System.Math.PI);
        return Quat.FromAxisAngle(axis.Normalized, System.Math.Acos(System.Math.Clamp(Dot(a, b), -1.0, 1.0)));
    }

    private static double Dot(Vec3 a, Vec3 b) => Vec3.Dot(a, b);

    private sealed record Fixture(DemoFreePlaySession Session, string ShieldId, string EngineId, string Root, IReadOnlyDictionary<string, PartDragCubes> Cubes);

    /// <summary>A pod with the shield below it and an engine on its top (so a staging has something to fire), flying tail first at the given altitude and speed; null without an install.</summary>
    private Fixture? Reentry(double altitude, double speed, double flightPathDegrees)
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRoot;
        if (root == null) { _out.WriteLine("no install"); return null; }
        var gameData = Path.Combine(root, "GameData");
        var dataDir = Path.Combine(root, "KSP_x64_Data");
        LocalizationDictionary.Ambient = LocalizationDictionary.Load(File.ReadAllText(Path.Combine(gameData, "Squad", "Localization", "dictionary.cfg")));
        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameData);
        var pod = catalogue.ByName["mk1pod_v2"];
        var shield = catalogue.ByName[Shield];
        var engine = catalogue.ByName["liquidEngine"];
        AttachmentNode Node(PartDefinition d, string key) => d.GetAttachmentNodes().First(n => n.Key == key);

        var draft = new EditorAssemblyDraft();
        var podId = draft.PlaceRoot(pod.Name);
        var shieldId = draft.Attach(podId, Node(pod, "node_stack_bottom"), shield.Name, Node(shield, "node_stack_bottom"));
        var engineId = draft.Attach(podId, Node(pod, "node_stack_top"), engine.Name, Node(engine, "node_stack_bottom"));
        new EditorStaging(catalogue).AutoStagePrimaryParts(draft);
        var craftText = EditorAssemblyDraftCraftWriter.Write(draft, catalogue, "Shield492").ToConfigString();
        var dir = Path.Combine(TestTemp.Root, "periapsis-492-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "shield.craft");
        File.WriteAllText(craftPath, craftText);

        var bodiesText = InstallCache.StockBodiesText(dataDir);
        var cubes = VesselAeroSampler.ResolveByPartName(DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));
        var session = DemoFreePlaySession.Create(
            bodyId: StockBodyConfigGenerator.GetBodyId("Kerbin"),
            altitudeAboveSurface: altitude,
            bodiesConfigText: bodiesText,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData),
            physicsConfig: PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg")),
            dragCubes: DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg")));

        Assert.True(session.TryPrimaryPhys(out var phys, out var body));
        var up = phys.Position.Normalized;
        var east = Vec3.Cross(Vec3.UnitZ, up);
        east = east.SqrMagnitude > 1e-12 ? east.Normalized : Vec3.UnitX;
        var gamma = flightPathDegrees * System.Math.PI / 180.0;
        var direction = east * System.Math.Cos(gamma) + up * System.Math.Sin(gamma);
        var velocity = BodyFixedFrame.SurfaceVelocity(phys.Position, body.RotationPeriod) + direction * speed;
        session.SetPrimaryPhysics(new PhysicsState(phys.DominantBodyId, phys.Position, velocity, session.UniversalTime, phys.Mass));
        // The nose (the pod's top) points away from the motion: the shield, below the pod, leads.
        var noseNow = session.ControlAttitude.Rotate(Vec3.UnitZ);
        session.SetPrimaryAttitude((FromTo(noseNow, -direction) * session.EffectiveAttitude).Normalized);

        var parts = session.World.Vessels[P].AssemblyParts!;
        return new Fixture(session, parts.Single(p => p.PartName == Shield).PartInstanceId,
            parts.Single(p => p.PartName == "liquidEngine").PartInstanceId, root, cubes);
    }

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        for (var i = 0; i < (int)System.Math.Round(seconds / 0.02); i++)
            s.Step(0.02);
    }

    private static double Area(PartDragCubes cubes, string label) => cubes.ByLabel[label].Faces.Sum(f => f.Area);

    [InstallFact]
    public void The_shield_inflates_by_its_own_button_once_and_its_heat_area_follows_the_inflated_cube()
    {
        var f = Reentry(60_000, 2500, -8);
        Assert.NotNull(f);
        var s = f.Session;
        var cubes = f.Cubes[Shield];

        // The part window names the inflate and jettison buttons from the install, before anything is pressed.
        var labels = s.GetAvailableActions(P, f.ShieldId).Select(a => a.Label).ToList();
        _out.WriteLine(string.Join(" | ", labels));
        Assert.Contains("Inflate Heat Shield", labels);
        Assert.Contains("Jettison Heat Shield", labels);
        Assert.DoesNotContain(labels, l => l.Contains("autoLOC", StringComparison.OrdinalIgnoreCase));

        s.Step(0.02);
        var folded = s.ThermalBudget(Shield).Single();
        _out.WriteLine($"folded: exposed {folded.ExposedArea:F2} of total {folded.TotalArea:F2} m2 (cube B {Area(cubes, "B"):F2}, A {Area(cubes, "A"):F2})");
        Assert.Equal(Area(cubes, "B"), folded.TotalArea, 3);
        Assert.True(folded.ExposedArea > 1.0, "the shield leads into the flow");

        var button = Assert.Single(s.GetAvailableActions(P, f.ShieldId), a => a.ActionId == DemoFreePlaySession.ActionToggleAnimation);
        Assert.Equal("Inflate Heat Shield", button.Label); // plan 485: #autoLOC_502007 through the install's dictionary
        Assert.True(button.Enabled);
        Assert.Null(s.ExecuteAction(P, f.ShieldId, DemoFreePlaySession.ActionToggleAnimation));
        Run(s, 3.5);
        Assert.Equal(DeployPhase.Extended, s.DeployStateOf(s.World.Vessels[P], f.ShieldId).Phase);

        var inflated = s.ThermalBudget(Shield).Single();
        _out.WriteLine($"inflated: exposed {inflated.ExposedArea:F2} of total {inflated.TotalArea:F2} m2");
        // The heat area is the cube the drag flies: A, not the folded B.
        Assert.Equal(Area(cubes, "A"), inflated.TotalArea, 3);
        Assert.True(inflated.ExposedArea > 3.0 * folded.ExposedArea, $"exposed {folded.ExposedArea:F2} -> {inflated.ExposedArea:F2}");
        var dragCube = s.DeployDragCubeOf(P, f.ShieldId)!;
        Assert.Equal(inflated.TotalArea, dragCube.Faces.Sum(x => x.Area), 6);

        // One shot: the button stays but is disabled, and pressing it does nothing.
        var after = Assert.Single(s.GetAvailableActions(P, f.ShieldId), a => a.ActionId == DemoFreePlaySession.ActionToggleAnimation);
        Assert.False(after.Enabled);
        Assert.NotNull(s.ExecuteAction(P, f.ShieldId, DemoFreePlaySession.ActionToggleAnimation));

        // The inflated state is saved and comes back.
        var saved = Periapsis.Sim.Save.FlightSave.FindVessels(s.World.ToFlightSaveText())[0].DeployStates!;
        Assert.Equal(DeployPhase.Extended, saved[f.ShieldId].Phase);
        Assert.Equal(1.0, saved[f.ShieldId].FractionTowardExtended, 6);
    }

    [InstallFact]
    public void Staging_fires_the_engine_and_leaves_the_shield_on_the_craft()
    {
        var f = Reentry(60_000, 300, -8);
        Assert.NotNull(f);
        var s = f.Session;
        var before = s.World.Vessels[P].AssemblyParts!.Count;
        s.Step(0.02);
        for (var press = 0; press < 3; press++)
        {
            s.SetControls(s.CurrentControls with { StageRequested = true });
            s.Step(0.02);
            s.SetControls(s.CurrentControls with { StageRequested = false });
            Run(s, 0.5);
        }
        var parts = s.World.Vessels[P].AssemblyParts!;
        Assert.Single(s.World.Vessels);
        Assert.Equal(before, parts.Count);
        Assert.Contains(parts, p => p.PartInstanceId == f.ShieldId);
        Assert.Contains(f.EngineId, s.World.Vessels[P].ActivatedPartIds ?? (System.Collections.Generic.IReadOnlyCollection<string>)Array.Empty<string>());
    }

    [InstallFact]
    public void A_dive_into_the_atmosphere_heats_an_inflated_shield_over_a_larger_area_than_a_folded_one()
    {
        double Peak(bool inflate)
        {
            var f = Reentry(55_000, 2800, -10)!;
            var s = f.Session;
            if (inflate)
                Assert.Null(s.ExecuteAction(P, f.ShieldId, DemoFreePlaySession.ActionToggleAnimation));
            var peakConvective = 0.0;
            for (var i = 0; i < 50 * 8; i++)
            {
                s.Step(0.02);
                if (i % 10 == 0 && s.ThermalBudget(Shield) is { Count: 1 } b)
                    peakConvective = System.Math.Max(peakConvective, b[0].ConvectiveWatts);
            }
            return peakConvective;
        }

        Assert.NotNull(Periapsis.Data.Tests.KspCorpus.InstallRoot);
        var folded = Peak(false);
        var inflated = Peak(true);
        _out.WriteLine($"peak convective heat into the shield over 8 s: folded {folded:F0} W, inflated {inflated:F0} W");
        Assert.True(inflated > 2.0 * folded);
    }
}
