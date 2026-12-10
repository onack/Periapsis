// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Model;
using Periapsis.Data.Scene;
using Periapsis.Data.Tests;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Career;
using Periapsis.Sim.Collision;
using Periapsis.Sim.Frames;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using GVec = Periapsis.Data.Geometry.Vec3d;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 443: the assembly building's and the hangar's structure biomes depend on the building's level. Which structures stand at a level
/// is the owner-approved wiki notes' (label [P]); which prefab child is which structure is read from the install's child names.
/// </summary>
public sealed class FacilityStructures443Tests
{
    private static readonly string[] Vab1 = { "VAB", "VAB Main Building" };
    private static readonly string[] Vab2 = { "VAB", "VAB Main Building", "VAB South Complex" };
    private static readonly string[] Vab3 = { "VAB", "VAB Main Building", "VAB Tanks", "VAB Round Tank", "VAB Pod Memorial" };
    private static readonly string[] Sph12 = { "SPH", "SPH Main Building" };
    private static readonly string[] Sph3 = { "SPH", "SPH Main Building", "SPH Tanks", "SPH Round Tank", "SPH Water Tower" };

    [Theory]
    [InlineData(1, new[] { "VAB", "VAB Main Building" })]
    [InlineData(2, new[] { "VAB", "VAB Main Building", "VAB South Complex" })]
    [InlineData(3, new[] { "VAB", "VAB Main Building", "VAB Tanks", "VAB Round Tank", "VAB Pod Memorial" })]
    public void The_assembly_building_has_the_structures_of_its_level(int level, string[] expected) =>
        Assert.Equal(expected.OrderBy(s => s), FacilityStructures.AvailableAt(FacilityBuildings.Vab, level).OrderBy(s => s));

    [Theory]
    [InlineData(1, new[] { "SPH", "SPH Main Building" })]
    [InlineData(2, new[] { "SPH", "SPH Main Building" })]
    [InlineData(3, new[] { "SPH", "SPH Main Building", "SPH Tanks", "SPH Round Tank", "SPH Water Tower" })]
    public void The_hangar_has_the_structures_of_its_level(int level, string[] expected) =>
        Assert.Equal(expected.OrderBy(s => s), FacilityStructures.AvailableAt(FacilityBuildings.Sph, level).OrderBy(s => s));

    // The south complex being level 2 only is asserted by the level sets above (levels 1 and 3 do not contain it).

    // The install's prefab child names (one per structure, as the tier prefabs list them).
    [Theory]
    [InlineData(FacilityBuildings.Vab, "VAB2", "VAB Main Building")]
    [InlineData(FacilityBuildings.Vab, "mainBuilding", "VAB Main Building")]
    [InlineData(FacilityBuildings.Vab, "SouthComplex", "VAB South Complex")]
    [InlineData(FacilityBuildings.Vab, "Tank", "VAB Tanks")]
    [InlineData(FacilityBuildings.Vab, "ksp_pad_cylTank", "VAB Round Tank")]
    [InlineData(FacilityBuildings.Vab, "Pod Memorial", "VAB Pod Memorial")]
    [InlineData(FacilityBuildings.Vab, "grounds", "VAB")]
    [InlineData(FacilityBuildings.Sph, "Building", "SPH Main Building")]
    [InlineData(FacilityBuildings.Sph, "Tower", "SPH Main Building")]
    [InlineData(FacilityBuildings.Sph, "Tank", "SPH Tanks")]
    [InlineData(FacilityBuildings.Sph, "ksp_pad_cylTank", "SPH Round Tank")]
    [InlineData(FacilityBuildings.Sph, "ksp_pad_waterTower", "SPH Water Tower")]
    [InlineData(FacilityBuildings.Sph, "Ground", "SPH")]
    public void A_prefab_child_names_its_structure(string building, string child, string expected) =>
        Assert.Equal(expected, FacilityStructures.StructureOf(building, child));

    [Fact]
    public void A_building_without_structures_names_none_and_has_no_structures_at_any_level()
    {
        Assert.Null(FacilityStructures.StructureOf(FacilityBuildings.LaunchPad, "Tank"));
        Assert.Null(FacilityStructures.StructureOf(null, "Tank"));
        Assert.Empty(FacilityStructures.AvailableAt(FacilityBuildings.LaunchPad, 3));
    }

    [Fact]
    public void A_structure_is_a_biome_with_its_own_key()
    {
        var biome = FacilityBiomes.ToResult("VAB South Complex");
        Assert.Equal("VAB South Complex", biome.Name);
        Assert.Equal("VABSouthComplex", biome.Key);
        Assert.Equal("VAB South Complex", biome.DisplayName);
        Assert.Equal("SPHWaterTower", FacilityBiomes.ToResult("SPH Water Tower").Key);
    }

    // ---- the collision world: each tier's prefab builds the structures of its level -----------------------------------------------

    private static readonly PrimitiveColliderCommon Common = new(0, 0, 0, 0, false, true);

    private static ObjectNode Child(string name, int grandchildren = 0)
    {
        var kids = new List<ObjectNode>();
        for (var i = 0; i < grandchildren; i++)
            kids.Add(Leaf("part" + i));
        return new ObjectNode(name, new float[] { 0, 0, 0 }, new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 }, Array.Empty<MeshData>(),
            kids, boxCollider: new SceneBoxCollider(Common, 1, 1, 1, 0, 0, 0));
    }

    private static ObjectNode Leaf(string name) =>
        new(name, new float[] { 0, 1, 0 }, new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 }, Array.Empty<MeshData>(),
            Array.Empty<ObjectNode>(), boxCollider: new SceneBoxCollider(Common, 1, 1, 1, 0, 0, 0));

    private static HashSet<string?> StructuresBuilt(string building, params string[] rootChildren)
    {
        var frame = SpaceCentreSiteFrame.Create(new GVec(600140, 0, 0), (0, 0, 0));
        var world = new FacilityCollisionWorld();
        var root = new ObjectNode(building + "Tier", new float[] { 0, 0, 0 }, new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 },
            Array.Empty<MeshData>(), rootChildren.Select(n => Child(n, 1)).ToList());
        new FacilityCollisionWorldBuilder(world, frame).AddFacility(building, 0, root, (0f, 0f, 0f), SceneQuaternion.Identity, (1f, 1f, 1f));
        return world.Shapes.Select(s => s.StructureName).ToHashSet();
    }

    [Fact]
    public void The_assembly_building_prefabs_build_the_structures_of_their_level()
    {
        // VABLevel1, VABLevel2 and VABLevel4 (the level 3 prefab), child names as the install lists them.
        Assert.Equal(Vab1.ToHashSet<string?>(), StructuresBuilt(FacilityBuildings.Vab, "VAB2", "grounds", "MarkerAnchor"));
        Assert.Equal(Vab2.ToHashSet<string?>(), StructuresBuilt(FacilityBuildings.Vab, "VAB3", "SouthComplex", "grounds"));
        Assert.Equal(
            Vab3.ToHashSet<string?>(),
            StructuresBuilt(FacilityBuildings.Vab, "model_vab_exterior_ground_collider_v44", "ksp_pad_cylTank", "Tank", "mainBuilding", "Pod Memorial"));
    }

    [Fact]
    public void The_hangar_prefabs_build_the_structures_of_their_level()
    {
        Assert.Equal(Sph12.ToHashSet<string?>(), StructuresBuilt(FacilityBuildings.Sph, "Building", "Ground"));
        Assert.Equal(Sph12.ToHashSet<string?>(), StructuresBuilt(FacilityBuildings.Sph, "Building", "Ground", "Tower"));
        Assert.Equal(
            Sph3.ToHashSet<string?>(),
            StructuresBuilt(FacilityBuildings.Sph, "model_sph_exterior_ground_collider_v46", "Tank", "ksp_pad_cylTank", "ksp_pad_waterTower", "mainBuilding"));
    }

    [Fact]
    public void A_structure_covers_everything_under_its_prefab_child()
    {
        // A collider several levels down (the tanks' ladders) still belongs to the tanks.
        var frame = SpaceCentreSiteFrame.Create(new GVec(600140, 0, 0), (0, 0, 0));
        var world = new FacilityCollisionWorld();
        var deep = Child("Tank", 1);
        var root = new ObjectNode("VABLevel4", new float[] { 0, 0, 0 }, new float[] { 0, 0, 0, 1 }, new float[] { 1, 1, 1 },
            Array.Empty<MeshData>(), new List<ObjectNode> { deep });
        new FacilityCollisionWorldBuilder(world, frame).AddFacility(FacilityBuildings.Vab, 0, root, (0f, 0f, 0f), SceneQuaternion.Identity, (1f, 1f, 1f));
        Assert.Equal(2, world.Shapes.Count);
        Assert.All(world.Shapes, s => Assert.Equal("VAB Tanks", s.StructureName));
    }

    [Fact]
    public void A_building_without_structures_builds_shapes_with_none()
    {
        Assert.Equal(new HashSet<string?> { null }, StructuresBuilt(FacilityBuildings.LaunchPad, "Tank", "building"));
    }

    // ---- the session: the level decides which structure is reported ---------------------------------------------------------------

    private const string SpinningBodyText = """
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

    private static DemoFreePlaySession SessionAt(int vabLevel, int sphLevel)
    {
        var session = TestCraftHelper.CreateSession(
            spawnOnPad: true, bodyId: 2, bodiesConfigText: SpinningBodyText, physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        var state = CareerState.ForNewGame("Career", DifficultyPresets.ForMode("Career"));
        state.FacilityLevels![FacilityBuildings.Vab] = vabLevel;
        state.FacilityLevels[FacilityBuildings.Sph] = sphLevel;
        session.Facilities = new FacilityLevels("Career", state, 3, FacilityPrices.None, null, null, FacilityLimitsTable.Default);
        // Off the pad deck, so only the probe's report names a facility.
        Assert.True(session.TryPrimaryPhys(out var phys, out var body));
        var theta = body.RotationAngleAt(session.UniversalTime);
        var fixedPos = BodyFixedFrame.FromInertial(phys.Position, theta);
        var up = fixedPos.Normalized;
        var seed = System.Math.Abs(up.X) < 0.9 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0);
        var tangent = (seed - up * Vec3.Dot(seed, up)).Normalized;
        session.SetPrimaryPhysics(phys with { Position = BodyFixedFrame.ToInertial(fixedPos + tangent * 500.0, theta) });
        for (var i = 0; i < 600 && !session.IsLanded; i++)
            session.Step(1.0 / 60.0);
        Assert.True(session.IsLanded);
        Assert.False(session.StandingOnPadDeck);
        return session;
    }

    private static string? Touch(DemoFreePlaySession session, string structure)
    {
        session.ReportFacilityTouch(new string?[] { structure, structure });
        return session.BiomeOfVessel(DemoFreePlaySession.PrimaryVesselIndex)?.Key;
    }

    [Theory]
    [InlineData(1, "VAB South Complex", null)]
    [InlineData(2, "VAB South Complex", "VABSouthComplex")]
    [InlineData(3, "VAB South Complex", null)]
    [InlineData(2, "VAB Pod Memorial", null)]
    [InlineData(3, "VAB Tanks", "VABTanks")]
    [InlineData(3, "VAB Pod Memorial", "VABPodMemorial")]
    [InlineData(1, "VAB Main Building", "VABMainBuilding")]
    [InlineData(1, "VAB", "VAB")]
    public void The_assembly_building_biome_follows_its_level(int level, string touched, string? expectedKey)
    {
        var session = SessionAt(level, 1);
        Assert.Equal(expectedKey, Touch(session, touched));
    }

    [Theory]
    [InlineData(1, "SPH Water Tower", null)]
    [InlineData(2, "SPH Tanks", null)]
    [InlineData(2, "SPH Main Building", "SPHMainBuilding")]
    [InlineData(3, "SPH Water Tower", "SPHWaterTower")]
    [InlineData(3, "SPH Tanks", "SPHTanks")]
    [InlineData(1, "SPH", "SPH")]
    public void The_hangar_biome_follows_its_level(int level, string touched, string? expectedKey)
    {
        var session = SessionAt(1, level);
        Assert.Equal(expectedKey, Touch(session, touched));
    }

    [Fact]
    public void The_science_subject_biome_changes_when_the_building_is_upgraded()
    {
        var session = SessionAt(2, 1);
        Assert.Equal("VABSouthComplex", Touch(session, "VAB South Complex"));
        // Upgraded to level 3 the south complex is gone: the same touch report no longer names it.
        session.Facilities!.SetLevel(FacilityBuildings.Vab, 3);
        Assert.Null(session.BiomeOfVessel(DemoFreePlaySession.PrimaryVesselIndex));
    }

    [Fact]
    public void A_sandbox_game_has_every_structure_at_its_top_level()
    {
        var session = SessionAt(1, 1);
        session.Facilities = null;
        Assert.Equal("VABTanks", Touch(session, "VAB Tanks"));
        Assert.Null(Touch(session, "VAB South Complex"));
    }

    // ---- the install's own names ---------------------------------------------------------------------------------------------------

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Every_structure_name_is_a_biome_name_in_the_install_dictionary()
    {
        if (KspCorpus.InstallRoot is not { } root)
            return;
        var values = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "GameData"), "dictionary.cfg", SearchOption.AllDirectories))
        {
            foreach (var line in File.ReadLines(file))
            {
                var eq = line.IndexOf('=');
                if (eq > 0 && line.TrimStart().StartsWith("#autoLOC_", StringComparison.Ordinal))
                    values.Add(line.Substring(eq + 1).Trim());
            }
        }
        Assert.True(values.Count > 1000, "the dictionary was not read");
        Assert.All(FacilityStructures.AllNames, n => Assert.Contains(n, values));
    }
}
