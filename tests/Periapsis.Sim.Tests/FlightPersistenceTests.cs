// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using Periapsis.Data.Parts;
using Periapsis.Data.Physics;
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Vessel;
using SimWorld = Periapsis.Sim.World.World;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// 051 Block 3: a save keeps the vessel's lit engines, its chute states and its manoeuvre plan,
/// chute state follows the parts through a staging split, and a save written without the new keys
/// still loads.
/// </summary>
public class FlightPersistenceTests
{
    private readonly ITestOutputHelper _out;
    public FlightPersistenceTests(ITestOutputHelper o) => _out = o;

    private static readonly BodyRecord Body = new(2, 1e14, 3.5316e12, null, 600_000);

    private static SimWorld MakeWorld() =>
        new(new[] { Body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });

    private static RailsVessel MakeRails() =>
        new(2, new Periapsis.Sim.Orbit.OrbitalElements(700_000, 0.01, 0, 0, 0, 0, 0, 2), 0, "Persist");

    private static CraftAssemblyPart[] Stack() => new[]
    {
        new CraftAssemblyPart("pod_1", "pod", new Pose(new Vec3(0, 6, 0), Quat.Identity), 1.0, ParentInstanceId: null),
        new CraftAssemblyPart("chuteTop_2", "chute", new Pose(new Vec3(0, 7, 0), Quat.Identity), 0.1, ParentInstanceId: "pod_1"),
        new CraftAssemblyPart("dec_3", "decoupler", new Pose(new Vec3(0, 4, 0), Quat.Identity), 0.5, ParentInstanceId: "pod_1"),
        new CraftAssemblyPart("chuteLow_4", "chute", new Pose(new Vec3(1, 2, 0), Quat.Identity), 0.1, ParentInstanceId: "dec_3"),
        new CraftAssemblyPart("eng_5", "engine", new Pose(new Vec3(0, 0, 0), Quat.Identity), 1.5, ParentInstanceId: "dec_3"),
    };

    private static SimWorld WorldWithStack()
    {
        var world = MakeWorld();
        var parts = Stack();
        world.AddVessel(MakeRails(), partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        return world;
    }

    [Fact]
    public void Save_round_trip_keeps_activated_ids_chute_states_and_plan()
    {
        var world = WorldWithStack();
        world.SetActivatedPartIds(0, new HashSet<string>(StringComparer.Ordinal) { "eng_5", "chuteTop_2" });
        world.SetParachuteStates(0, new Dictionary<string, ParachuteState>(StringComparer.Ordinal)
        {
            ["chuteTop_2"] = new(ParachutePhase.SemiDeploying, 0.37251),
            ["chuteLow_4"] = new(ParachutePhase.Stowed, 0.0),
        });
        var nodes = new[]
        {
            new ManoeuvreNode(1234.5678901234, 12.345678901, -0.000123456789, 987.654321),
            new ManoeuvreNode(98765.4321, -3.0, 4.5, -6.25),
        };
        world.SetManoeuvreNodes(0, nodes, selectedIndex: 1);

        var loaded = SimWorld.FromFlightSave(world.ToFlightSaveText(), new[] { Body }).Vessels[0];

        Assert.Equal(new[] { "chuteTop_2", "eng_5" }, loaded.ActivatedPartIds!.OrderBy(s => s, StringComparer.Ordinal));

        Assert.Equal(2, loaded.ParachuteStates!.Count);
        Assert.Equal(ParachutePhase.SemiDeploying, loaded.ParachuteStates["chuteTop_2"].Phase);
        Assert.True(System.Math.Abs(loaded.ParachuteStates["chuteTop_2"].DeployFraction - 0.37251) < 1e-12);
        Assert.Equal(ParachutePhase.Stowed, loaded.ParachuteStates["chuteLow_4"].Phase);

        Assert.Equal(2, loaded.ManoeuvreNodes!.Count);
        for (var i = 0; i < nodes.Length; i++)
        {
            Assert.True(System.Math.Abs(loaded.ManoeuvreNodes[i].UniversalTime - nodes[i].UniversalTime) < 1e-9);
            Assert.True(System.Math.Abs(loaded.ManoeuvreNodes[i].DeltaVPrograde - nodes[i].DeltaVPrograde) < 1e-9);
            Assert.True(System.Math.Abs(loaded.ManoeuvreNodes[i].DeltaVNormal - nodes[i].DeltaVNormal) < 1e-9);
            Assert.True(System.Math.Abs(loaded.ManoeuvreNodes[i].DeltaVRadial - nodes[i].DeltaVRadial) < 1e-9);
        }
        Assert.Equal(1, loaded.ManoeuvreSelectedIndex);

        // A plan restore keeps the plan's UT order, and an empty restore clears the selection.
        var plan = new ManoeuvrePlan();
        plan.Restore(new[]
        {
            new ManoeuvreNode(500.0, 1, 2, 3),
            new ManoeuvreNode(200.0, 4, 5, 6),
        }, selectedIndex: 1);
        Assert.Equal(2, plan.Count);
        Assert.True(System.Math.Abs(plan.Nodes[0].UniversalTime - 200.0) < 1e-12);
        Assert.Equal(1, plan.SelectedIndex);
        plan.Restore(Array.Empty<ManoeuvreNode>(), selectedIndex: 0);
        Assert.Equal(0, plan.Count);
        Assert.Equal(-1, plan.SelectedIndex);
    }

    [Fact]
    public void Save_without_the_new_keys_loads_with_no_activation_chutes_or_plan()
    {
        // A vessel with none of the 051 state writes none of the keys, which is exactly what a
        // pre-051 save looks like.
        var text = WorldWithStack().ToFlightSaveText();
        Assert.DoesNotContain("PERIAPSIS_", text);

        var loaded = SimWorld.FromFlightSave(text, new[] { Body });

        Assert.Single(loaded.Vessels);
        Assert.Equal(5, loaded.Vessels[0].AssemblyParts!.Count);
        Assert.Null(loaded.Vessels[0].ActivatedPartIds);
        Assert.Null(loaded.Vessels[0].ParachuteStates);
        Assert.Null(loaded.Vessels[0].ManoeuvreNodes);
        Assert.Equal(-1, loaded.Vessels[0].ManoeuvreSelectedIndex);
    }

    [Fact]
    public void Staging_split_gives_each_piece_its_own_chute_states()
    {
        var world = WorldWithStack();
        world.SetParachuteStates(0, new Dictionary<string, ParachuteState>(StringComparer.Ordinal)
        {
            ["chuteTop_2"] = new(ParachutePhase.Armed, 0.0),
            ["chuteLow_4"] = new(ParachutePhase.Deployed, 1.0),
        });

        var debrisCount = world.DecouplerSplit(0, new HashSet<string> { "dec_3" });

        Assert.Equal(1, debrisCount);
        var primary = world.Vessels[0];
        var debris = world.Vessels[1];
        Assert.Contains(primary.AssemblyParts!, p => p.PartInstanceId == "chuteTop_2");
        Assert.Contains(debris.AssemblyParts!, p => p.PartInstanceId == "chuteLow_4");

        Assert.Equal(new[] { "chuteTop_2" }, primary.ParachuteStates!.Keys);
        Assert.Equal(ParachutePhase.Armed, primary.ParachuteStates["chuteTop_2"].Phase);
        Assert.Equal(new[] { "chuteLow_4" }, debris.ParachuteStates!.Keys);
        Assert.Equal(ParachutePhase.Deployed, debris.ParachuteStates["chuteLow_4"].Phase);
    }

    // -- Through the session, on real data: the engine burns on the first step after a resume --

    private const string EngineCraftText = """
        ship = persist engine test
        version = Periapsis 0.1
        type = VAB
        rot = 0,0,0,1
        PART
        {
        	part = mk1pod_v2_1
        	pos = 0,0,0
        	rot = 0,0,0,1
        	link = fuelTankSmallFlat_2
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        PART
        {
        	part = fuelTankSmallFlat_2
        	pos = 0,-0.9,0
        	rot = 0,0,0,1
        	link = liquidEngine_3
        	attN = node_stack_bottom,mk1pod_v2_1
        	istg = -1
        	dstg = 0
        	sqor = -1
        }
        PART
        {
        	part = liquidEngine_3
        	pos = 0,-1.9,0
        	rot = 0,0,0,1
        	attN = node_stack_bottom,fuelTankSmallFlat_2
        	istg = 0
        	dstg = 0
        	sqor = 0
        }
        """;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Resume_keeps_attitude_position_throttle_and_the_lit_engine()
    {
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;

        var dataDir = Path.Combine(root, "KSP_x64_Data");
        var gameData = Path.Combine(root, "GameData");
        var bodiesText = InstallCache.StockBodiesText(dataDir);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var physics = PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg"));
        var dragCubes = DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg"));

        var dir = Path.Combine(TestTemp.Root, "periapsis-persist-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "engine.craft");
        File.WriteAllText(craftPath, EngineCraftText);
        try
        {
            DemoFreePlaySession NewSession(bool onPad) => DemoFreePlaySession.Create(
                bodyId: StockBodyConfigGenerator.GetBodyId("Kerbin"),
                bodiesConfigText: bodiesText,
                spawnOnPad: onPad,
                externalCraftPath: craftPath,
                externalPartCatalogue: catalogue,
                externalResourceDensities: densities,
                physicsConfig: physics,
                dragCubes: dragCubes);

            // Fly: stage the engine at full throttle, climb for a few seconds, then save the way
            // the host does (PrepareWorldForSave, then the world's save text).
            var flying = NewSession(onPad: true);
            flying.SetControls(flying.CurrentControls with { Throttle = 0 });
            for (var i = 0; i < 10; i++)
                flying.Step(0.02);
            Assert.False(flying.IsThrusting);
            flying.SetControls(flying.CurrentControls with { Throttle = 1, StageRequested = true });
            flying.Step(0.02);
            flying.SetControls(flying.CurrentControls with { StageRequested = false });
            for (var i = 0; i < 150; i++)
                flying.Step(0.02);
            Assert.True(flying.IsThrusting);
            Assert.True(flying.TryGetPrimaryAltitudes(out _, out var savedAltitude));
            var savedAttitude = flying.EffectiveAttitude;
            flying.PrepareWorldForSave();
            var saveText = flying.World.ToFlightSaveText();
            Assert.Contains("PERIAPSIS_ACTIVATED_PART_IDS", saveText);

            // Resume the way the host does (DemoFreePlayHost resume path): a fresh session created
            // as an orbital spawn, so its own attitude and position differ from the save, then the
            // loaded records swapped in and ApplyLoadedVesselState. The throttle is not touched:
            // the save carries it.
            DemoFreePlaySession Resume(string text)
            {
                var session = NewSession(onPad: false);
                var loaded = SimWorld.FromFlightSave(
                    text, session.World.Bodies, session.World.BodyPositions, session.World.BodyVelocities);
                while (session.World.Vessels.Count > 0)
                    session.World.RemoveVessel(session.World.Vessels.Count - 1);
                foreach (var v in loaded.Vessels)
                    session.World.AddVessel(v);
                session.World.SetUniversalTime(loaded.UniversalTime);
                session.ApplyLoadedVesselState();
                return session;
            }

            var resumed = Resume(saveText);
            var q = resumed.EffectiveAttitude;
            var dot = System.Math.Abs(q.X * savedAttitude.X + q.Y * savedAttitude.Y + q.Z * savedAttitude.Z + q.W * savedAttitude.W);
            _out.WriteLine($"attitude |dot| = {dot:F9}");
            Assert.True(dot > 1 - 1e-9, $"resumed attitude differs from the saved one (|dot| = {dot})");
            Assert.True(resumed.TryGetPrimaryAltitudes(out _, out var resumedAltitude));
            _out.WriteLine($"altitude saved {savedAltitude:F2} m, resumed {resumedAltitude:F2} m");
            Assert.True(System.Math.Abs(resumedAltitude - savedAltitude) < 1.0);
            Assert.True(System.Math.Abs(resumed.CurrentControls.Throttle - 1.0) < 1e-12);
            _out.WriteLine($"before step: mode={resumed.FlightMode} thrust={resumed.ThrustForceNewtons:F0} N");
            resumed.Step(0.02);
            _out.WriteLine($"after step: mode={resumed.FlightMode} thrust={resumed.ThrustForceNewtons:F0} N thrusting={resumed.IsThrusting}");
            Assert.True(resumed.IsThrusting);

            // A pre-051 save (the activated-ids key stripped) resumes with the engine dark. The
            // contrast is what shows the key is what lights it.
            var stripped = string.Join("\n", saveText.Split('\n').Where(l => !l.Contains("PERIAPSIS_ACTIVATED_PART_IDS")));
            var dark = Resume(stripped);
            dark.Step(0.02);
            Assert.False(dark.IsThrusting);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Resume_of_a_craft_saved_on_the_pad_is_back_on_the_pad_deck()
    {
        // 056: a quicksave on the pad came back 50 m up with no space centre. The resume reset
        // SpawnedOnPad, so the pad deck (and the host's site build, which keys off it) was gone.
        var root = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;

        var dataDir = Path.Combine(root, "KSP_x64_Data");
        var gameData = Path.Combine(root, "GameData");
        var bodiesText = InstallCache.StockBodiesText(dataDir);
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(gameData, "Squad", "Parts"));
        var densities = Periapsis.Sim.Config.ResourceDefinitionConfig.DensitiesKgPerUnitFromDirectory(gameData);
        var physics = PhysicsConfig.ParseFile(Path.Combine(root, "Physics.cfg"));
        var dragCubes = DragCubeSet.ParseFile(Path.Combine(root, "PartDatabase.cfg"));

        var dir = Path.Combine(TestTemp.Root, "periapsis-persist-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "engine.craft");
        File.WriteAllText(craftPath, EngineCraftText);
        try
        {
            DemoFreePlaySession NewSession(bool onPad) => DemoFreePlaySession.Create(
                bodyId: StockBodyConfigGenerator.GetBodyId("Kerbin"),
                bodiesConfigText: bodiesText,
                spawnOnPad: onPad,
                externalCraftPath: craftPath,
                externalPartCatalogue: catalogue,
                externalResourceDensities: densities,
                physicsConfig: physics,
                dragCubes: dragCubes);

            var onPad = NewSession(onPad: true);
            onPad.SetControls(onPad.CurrentControls with { Throttle = 0 });
            for (var i = 0; i < 50; i++)
                onPad.Step(0.02);
            Assert.True(onPad.IsLanded);
            Assert.True(onPad.TryGetPrimaryAltitudes(out _, out var savedAltitude));
            onPad.PrepareWorldForSave();
            var saveText = onPad.World.ToFlightSaveText();

            var resumed = NewSession(onPad: false);
            var loaded = SimWorld.FromFlightSave(
                saveText, resumed.World.Bodies, resumed.World.BodyPositions, resumed.World.BodyVelocities);
            while (resumed.World.Vessels.Count > 0)
                resumed.World.RemoveVessel(resumed.World.Vessels.Count - 1);
            foreach (var v in loaded.Vessels)
                resumed.World.AddVessel(v);
            resumed.World.SetUniversalTime(loaded.UniversalTime);
            resumed.ApplyLoadedVesselState();

            Assert.True(resumed.SpawnedOnPad, "a craft loaded inside the pad footprint is on the pad");
            for (var i = 0; i < 100; i++)
                resumed.Step(0.02);
            Assert.True(resumed.TryGetPrimaryAltitudes(out _, out var resumedAltitude));
            _out.WriteLine($"altitude saved {savedAltitude:F2} m, after 2 s resumed {resumedAltitude:F2} m, landed={resumed.IsLanded}");
            Assert.True(resumed.IsLanded);
            Assert.True(System.Math.Abs(resumedAltitude - savedAltitude) < 0.5);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
