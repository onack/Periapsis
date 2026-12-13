// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2332 (F2): an engine a provider supplies (a DLL engine such as the fuel mod's <c>ModuleEnginesRF</c>, which has no thrust in its config) burns the
/// thrust, impulse and propellants its provider reads (<see cref="ExternalEngineState"/>). A flamed-out one gives no thrust; a module the provider does not
/// read as an engine is no engine. A pad craft of one such engine and its propellant lifts off.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public class ExternalEngineTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null; // a test puts back the process-wide value it changed

    private const string EngineConfig = """
        PART
        {
            name = rfEngineTest
            title = Test RF Engine
            category = Engine
            mass = 0.5
            MODULE
            {
                name = ModuleEnginesRF
                thrustVectorTransformName = thrustTransform
            }
            RESOURCE
            {
                name = SolidFuel
                amount = 400
                maxAmount = 400
                flowMode = ALL_VESSEL
                stage = 0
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

    /// <summary>The engine a fake provider reads: the overhaul booster's numbers (533.3418 kN, an atmosphere curve of 260 s in vacuum and 240 s at sea level).</summary>
    private sealed class RfEngine : IExternalModuleProvider
    {
        public bool FlameOut { get; set; }

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public bool SuppliesModule(string moduleName) => moduleName == "ModuleEnginesRF";

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
        {
        }

        public ExternalEngineState? EngineState(string partId, int moduleIndex) =>
            moduleIndex == 0
                ? new ExternalEngineState(533.3418, 0, new List<(double Time, double Isp)> { (0, 260), (1, 240) },
                    new List<PropellantEntry> { new("SolidFuel", 1.0) }, Ignited: true, FlameOut: FlameOut, IgnitionsLeft: null,
                    EngineId: "Engine", EngineType: "SolidFuel")
                : null;
    }

    private static PartCatalogue Catalogue() => PartCatalogue.FromText(EngineConfig);

    private static SimpleThruster? Burn()
    {
        var parts = new[] { new CraftAssemblyPart("rf1", "rfEngineTest", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0) };
        return ActiveEngines.BuildThruster(parts, new HashSet<string>(StringComparer.Ordinal) { "rf1" }, Catalogue().ByName);
    }

    [Fact]
    public void A_supplied_engine_burns_the_thrust_its_provider_reads()
    {
        ExternalModules.Provider = new RfEngine();
        var thruster = Burn();
        Assert.NotNull(thruster);
        // 533.3418 kN at full throttle, within 0.1 % (the thruster's own number, not the config's: the config has none).
        Assert.True(System.Math.Abs(thruster!.ThrustForceNewtons / 533_341.8 - 1.0) < 1e-3, $"thrust {thruster.ThrustForceNewtons} N");
    }

    [Fact]
    public void A_module_the_provider_does_not_read_as_an_engine_is_no_engine()
    {
        ExternalModules.Provider = null;
        var thruster = Burn();
        Assert.True(thruster is null || System.Math.Abs(thruster.ThrustForceNewtons) < 1e-9);
    }

    [Fact]
    public void A_flamed_out_supplied_engine_gives_no_thrust()
    {
        ExternalModules.Provider = new RfEngine { FlameOut = true };
        var thruster = Burn();
        Assert.True(thruster is null || System.Math.Abs(thruster.ThrustForceNewtons) < 1e-9);
    }

    [Fact]
    public void The_engine_module_is_an_engine_by_name_and_by_state()
    {
        ExternalModules.Provider = new RfEngine();
        Assert.True(EngineModuleNames.IsEngine("ModuleEnginesRF"));
        Assert.True(EngineModuleNames.IsEngine("ModuleEnginesRF", "rf1", 0));
        Assert.False(EngineModuleNames.IsEngine("ModuleEnginesRF", "rf1", 1)); // no state at that index
        Assert.True(EngineModuleNames.IsEngine("ModuleEngines"));
        Assert.False(EngineModuleNames.IsEngine("ModuleRCS"));
    }

    /// <summary>A pad session of the engine and its propellant, with the provider set.</summary>
    private static DemoFreePlaySession PadCraft()
    {
        var catalogue = Catalogue();
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(DensityText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-2332f-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "rf.craft");
        File.WriteAllText(path, "ship = Rf Test\nversion = periapsis-test\ntype = VAB\n\nPART\n{\n\tpart = rfEngineTest_1\n\tpos = 0,0,0\n\trot = 0,0,0,1\n}\n");
        return DemoFreePlaySession.Create(
            bodyId: 2,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: true,
            externalCraftPath: path,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities);
    }

    [Fact]
    public void A_pad_craft_of_a_supplied_engine_and_its_propellant_lifts_off()
    {
        ExternalModules.Provider = new RfEngine();
        var s = PadCraft();
        Assert.True(s.TryGetPrimaryAltitudes(out var start, out _));
        s.SetControls(s.CurrentControls with { Throttle = 1.0 });
        for (var i = 0; i < 100; i++)
            s.Step(0.05);
        Assert.True(s.TryGetPrimaryAltitudes(out var radar, out _));
        Assert.True(radar > start + 10.0, $"radar {start} -> {radar} m");
        Assert.True(s.ThrustForceNewtons > 500_000);
    }

    [Fact]
    public void A_flamed_out_pad_craft_stays_on_the_pad()
    {
        ExternalModules.Provider = new RfEngine { FlameOut = true };
        var s = PadCraft();
        Assert.True(s.TryGetPrimaryAltitudes(out var start, out _));
        s.SetControls(s.CurrentControls with { Throttle = 1.0 });
        for (var i = 0; i < 100; i++)
            s.Step(0.05);
        Assert.True(s.TryGetPrimaryAltitudes(out var radar, out _));
        Assert.True(System.Math.Abs(radar - start) < 0.5, $"radar {start} -> {radar} m");
    }
}
