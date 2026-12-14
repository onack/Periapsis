// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Craft;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2332 (G): a part whose provider gives resources (a DLL module's tanks, as the fuel mod's <c>ModuleFuelTanks</c> makes them at run time) spawns
/// with them when its craft was written by hand and saved no <c>RESOURCE</c> nodes: the same list the editor shows (<see cref="EditorPartResources"/>).
/// A craft that saved its resources keeps them, and a part no provider gives tanks to keeps its config's.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public class ExternalTankSpawnTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null; // a test puts back the process-wide value it changed

    private const string TankConfig = """
        PART
        {
            name = rfTankTest
            title = Test RF Tank
            category = Propulsion
            mass = 0.5
            MODULE
            {
                name = ModuleFuelTanks
            }
        }
        """;

    private const string DensityText = """
        RESOURCE_DEFINITION
        {
            name = SolidFuel
            density = 0.005
        }
        """;

    /// <summary>A tank the module gives: 400 units of SolidFuel, full (the capacity and the amount the module leaves).</summary>
    private sealed class RfTank : IExternalModuleProvider
    {
        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public bool SuppliesModule(string moduleName) => moduleName == "ModuleFuelTanks";

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
        {
        }

        public ExternalPartScale? PartScale(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) =>
            definition.Name == "rfTankTest"
                ? new ExternalPartScale(1.0, 0.5, new Dictionary<string, double> { ["SolidFuel"] = 400 })
                    { ResourceAmounts = new Dictionary<string, double> { ["SolidFuel"] = 400 } }
                : null;
    }

    private static PartCatalogue Catalogue() => PartCatalogue.FromText(TankConfig);

    private static IReadOnlyDictionary<string, double> Densities() =>
        CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(DensityText));

    /// <summary>A craft of one tank part, with the given body of the PART block (its saved nodes).</summary>
    private static CraftDocument Craft(string partBody = "") =>
        CraftDocument.Parse("ship = Tank Test\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = rfTankTest_1\n\tpos = 0,0,0\n\trot = 0,0,0,1\n" + partBody + "}\n");

    private static double SolidFuelOf(CraftInventoryBuild built) =>
        built.Inventory.Tanks.Where(t => t.Definition.Name == "SolidFuel").Sum(t => t.Amount);

    [Fact]
    public void A_hand_written_part_spawns_with_the_tanks_its_provider_gives()
    {
        ExternalModules.Provider = new RfTank();
        var built = CraftResourceBuilder.BuildInventory(Craft(), Catalogue().ByName, Densities());
        Assert.Equal(400.0, SolidFuelOf(built), 6);
    }

    /// <summary>Plan 2360: a tank whose module gives a capacity below the amount (a part switch's smaller default subtype) spawns full, not above full.</summary>
    private sealed class SmallTank : IExternalModuleProvider
    {
        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public bool SuppliesModule(string moduleName) => moduleName == "ModuleFuelTanks";

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
        {
        }

        public ExternalPartScale? PartScale(PartDefinition definition, IReadOnlyList<Periapsis.Data.Config.ConfigNode>? craftModules) =>
            new ExternalPartScale(1.0, 0.5, new Dictionary<string, double> { ["SolidFuel"] = 300 })
                { ResourceAmounts = new Dictionary<string, double> { ["SolidFuel"] = 400 } };
    }

    [Fact]
    public void An_amount_above_the_tanks_maximum_spawns_full_with_a_warning()
    {
        ExternalModules.Provider = new SmallTank();
        var built = CraftResourceBuilder.BuildInventory(Craft(), Catalogue().ByName, Densities());
        Assert.Equal(300.0, SolidFuelOf(built), 6);
        Assert.Contains(built.Warnings, w => w.Contains("above its maximum", StringComparison.Ordinal));
    }

    [Fact]
    public void A_part_with_no_provider_spawns_with_its_config_resources_only()
    {
        ExternalModules.Provider = null;
        var built = CraftResourceBuilder.BuildInventory(Craft(), Catalogue().ByName, Densities());
        Assert.Empty(built.Inventory.Tanks);
    }

    [Fact]
    public void A_craft_that_saved_its_resources_keeps_them()
    {
        ExternalModules.Provider = new RfTank();
        var saved = "\tRESOURCE\n\t{\n\t\tname = SolidFuel\n\t\tamount = 120\n\t\tmaxAmount = 400\n\t}\n";
        var built = CraftResourceBuilder.BuildInventory(Craft(saved), Catalogue().ByName, Densities());
        Assert.Equal(120.0, SolidFuelOf(built), 6);
    }

    [Fact]
    public void The_spawned_craft_has_the_fuel_in_its_wet_mass_and_its_flight_tank()
    {
        ExternalModules.Provider = new RfTank();
        // The part's dry mass 0.5 t (500 kg) and its 400 units of SolidFuel at the density file's 0.005 t per unit (5 kg each, 2,000 kg): 2,500 kg wet.
        var assembly = CraftAssembly.Build(Craft(), Catalogue().ByName, Densities());
        Assert.Single(assembly.Parts);
        Assert.True(assembly.Parts[0].MassKg is { } wet && System.Math.Abs(wet - 2500.0) < 1.0, $"wet mass {assembly.Parts[0].MassKg} kg");
    }

    [Fact]
    public void A_pad_craft_spawns_with_its_provider_tank_full()
    {
        ExternalModules.Provider = new RfTank();
        var dir = Path.Combine(TestTemp.Root, "periapsis-2332g-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "tank.craft");
        File.WriteAllText(path, "ship = Tank Test\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = rfTankTest_1\n\tpos = 0,0,0\n\trot = 0,0,0,1\n}\n");
        var s = DemoFreePlaySession.Create(
            bodyId: 2,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: true,
            externalCraftPath: path,
            externalPartCatalogue: Catalogue(),
            externalResourceDensities: Densities());
        var tanks = s.PrimaryInventory!.Tanks.Where(t => t.Definition.Name == "SolidFuel").ToList();
        Assert.Single(tanks);
        Assert.Equal(400.0, tanks[0].Amount, 6);
    }
}
