// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Content;
using Periapsis.Data.Physics;
using Xunit;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 2359 (slice C): the install's <c>Physics.cfg</c> is seeded into the config database as a <c>PHYSICSGLOBALS</c> node before the patches run, so a mod's
/// <c>@PHYSICSGLOBALS</c> patch (RealismOverhaul, RSS) reaches the constants the simulation reads. Before this, those patches matched nothing.
/// The fixture tests write their own files under <see cref="TestTemp.Root"/>; the install-tier tests read a corpus and write nothing.
/// </summary>
public sealed class PhysicsGlobalsPatchTests
{
    private const double Epsilon = 1e-9;

    private static string NewFolder()
    {
        var root = Path.Combine(TestTemp.Root, "physglob-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void WritePhysics(string path)
    {
        // The file-scope keys and one curve node, as Physics.cfg has them (values differ from the install's; the fixture is about the seed, not the scalars).
        File.WriteAllText(path,
            "machConvectionFactor = 7\n" +
            "machTemperatureScalar = 21\n" +
            "newtonianConvectionFactorBase = 8.14\n" +
            "DRAG_TIP\n{\n\tkey = 0 0 0 0\n}\n");
    }

    private static string? Value(ConfigNode node, string key) => node.Pairs.FirstOrDefault(p => p.Key == key)?.Value?.Trim();

    [Fact]
    public void A_patch_on_PHYSICSGLOBALS_changes_its_key_and_leaves_the_others_as_the_file_has_them()
    {
        var root = NewFolder();
        try
        {
            var gameData = Path.Combine(root, "GameData");
            Directory.CreateDirectory(Path.Combine(gameData, "Mod"));
            File.WriteAllText(Path.Combine(gameData, "Mod", "Physics.patch.cfg"), "@PHYSICSGLOBALS:FOR[Mod]\n{\n\t@machConvectionFactor = 1.05\n}\n");
            var physics = Path.Combine(root, "Physics.cfg");
            WritePhysics(physics);

            var database = ConfigDatabase.Build(gameData, physicsPath: physics);

            var node = database.PhysicsGlobals;
            Assert.NotNull(node);
            Assert.Equal("PHYSICSGLOBALS", node!.Name);
            Assert.Equal("1.05", Value(node, "machConvectionFactor"));
            Assert.Equal("21", Value(node, "machTemperatureScalar"));
            Assert.Equal("8.14", Value(node, "newtonianConvectionFactorBase"));
            Assert.Single(node.Nodes, n => n.Name == "DRAG_TIP");
        }
        finally
        {
            TestTemp.TryDelete(root);
        }
    }

    [Fact]
    public void A_database_built_without_a_physics_file_seeds_nothing()
    {
        var root = NewFolder();
        try
        {
            var gameData = Path.Combine(root, "GameData");
            Directory.CreateDirectory(Path.Combine(gameData, "Mod"));
            File.WriteAllText(Path.Combine(gameData, "Mod", "Physics.patch.cfg"), "@PHYSICSGLOBALS:FOR[Mod]\n{\n\t@machConvectionFactor = 1.05\n}\n");

            var database = ConfigDatabase.Build(gameData);

            Assert.Null(database.PhysicsFile);
            Assert.Null(database.PhysicsGlobals);
        }
        finally
        {
            TestTemp.TryDelete(root);
        }
    }

    [Fact]
    public void A_seeded_node_with_no_patch_reads_as_the_file_does()
    {
        var root = NewFolder();
        try
        {
            var gameData = Path.Combine(root, "GameData");
            Directory.CreateDirectory(gameData);
            var physics = Path.Combine(root, "Physics.cfg");
            WritePhysics(physics);

            var database = ConfigDatabase.Build(gameData, physicsPath: physics);
            var node = database.PhysicsGlobals!;

            Assert.Equal("7", Value(node, "machConvectionFactor"));
            Assert.Equal("21", Value(node, "machTemperatureScalar"));
            Assert.Equal("8.14", Value(node, "newtonianConvectionFactorBase"));
        }
        finally
        {
            TestTemp.TryDelete(root);
        }
    }

    /// <summary>The stock install's <c>Physics.cfg</c>, seeded into an empty GameData (no patches): the constants are the install's own (8.14, 7, 21).</summary>
    [Trait("Tier", "Install")]
    public sealed class StockSeedInstallTests
    {
        [InstallFact]
        public void The_stock_Physics_cfg_seeded_with_no_patch_reads_the_stock_constants()
        {
            var physics = Path.Combine(KspCorpus.InstallRootRequired, "Physics.cfg");
            var root = Path.Combine(TestTemp.Root, "physglob-stock-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                var database = ConfigDatabase.Build(root, physicsPath: physics);
                var config = PhysicsConfig.FromNode(database.PhysicsGlobals!);
                var stock = PhysicsConfig.ParseFile(physics);

                Assert.True(Math.Abs(config.MachConvectionFactor - 7.0) < Epsilon, $"machConvectionFactor {config.MachConvectionFactor}");
                Assert.True(Math.Abs(config.MachTemperatureScalar - 21.0) < Epsilon, $"machTemperatureScalar {config.MachTemperatureScalar}");
                Assert.True(Math.Abs(config.NewtonianConvectionFactorBase - 8.14) < Epsilon, $"newtonianConvectionFactorBase {config.NewtonianConvectionFactorBase}");
                Assert.True(Math.Abs(config.MachConvectionFactor - stock.MachConvectionFactor) < Epsilon);
                Assert.True(Math.Abs(config.MachTemperatureScalar - stock.MachTemperatureScalar) < Epsilon);
                Assert.True(Math.Abs(config.NewtonianConvectionFactorBase - stock.NewtonianConvectionFactorBase) < Epsilon);
            }
            finally
            {
                TestTemp.TryDelete(root);
            }
        }
    }

    /// <summary>
    /// The realism set (RealismOverhaul's <c>RO_Physics.cfg</c>, RSS's <c>PhysicsModifier.cfg</c>) patched onto the install's <c>Physics.cfg</c>: the constants
    /// the simulation reads are the set's values (1.05, 7.5, 4.0), not the stock 7, 21, 8.14. Runs on a private copy of the realism set (<c>PERIAPSIS_RSS_CORPUS</c>).
    /// </summary>
    [Trait("Tier", "Install")]
    public sealed class RealismPatchInstallTests
    {
        [ModFact("RealismOverhaul", "RealSolarSystem", Set = "rss")]
        public void The_realism_set_patches_the_constants_the_simulation_reads()
        {
            var root = ModTier.RootRequiredIn("rss", "RealismOverhaul", "RealSolarSystem");
            var physics = Path.Combine(root, "Physics.cfg");

            var database = ConfigDatabase.Build(Path.Combine(root, "GameData"), physicsPath: physics);
            var config = PhysicsConfig.FromNode(database.PhysicsGlobals!);

            Assert.True(Math.Abs(config.MachConvectionFactor - 1.05) < Epsilon, $"machConvectionFactor {config.MachConvectionFactor}");
            Assert.True(Math.Abs(config.MachTemperatureScalar - 7.5) < Epsilon, $"machTemperatureScalar {config.MachTemperatureScalar}");
            Assert.True(Math.Abs(config.NewtonianConvectionFactorBase - 4.0) < Epsilon, $"newtonianConvectionFactorBase {config.NewtonianConvectionFactorBase}");
        }
    }
}
