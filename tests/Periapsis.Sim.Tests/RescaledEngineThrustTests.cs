// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Config;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Orbit;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Vessel;
using Periapsis.Sim.World;
using SimWorld = Periapsis.Sim.World.World;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2055: a part a DLL module rescales (TweakScale's exponent on a stock engine's <c>maxThrust</c>) burns at its rescaled thrust: the engine's thrust and
/// fuel flow follow <see cref="CraftAssemblyPart.EngineThrustFactor"/>, and a factor of one leaves the stock engine as it was.
/// Plan 2184: a resumed flight (read with no catalogue) burns it at the same factor.
/// </summary>
[Collection(SerialCollection.Name)] // sets the static ExternalModules.Provider
public class RescaledEngineThrustTests : IDisposable
{
    public void Dispose() => ExternalModules.Provider = null; // a test puts back the process-wide value it changed

    private static readonly BodyRecord Body = new(2, 1e14, 3.5316e12, null, 600_000);

    /// <summary>Plan 2184: a flight save of an engine a module rescaled keeps its thrust through a resume (save, then resume into a fresh session).</summary>
    [Fact]
    public void A_resumed_flight_burns_a_rescaled_engine_at_the_thrust_its_module_state_gives()
    {
        ExternalModules.Provider = new Rescaling(2.0);
        var catalogue = PartCatalogue.FromText(EngineConfig);
        var module = new ConfigNode("MODULE");
        module.Add(new ConfigPair("name", "TweakScale"));
        var parts = new[]
        {
            new CraftAssemblyPart("srb1", "srbTest", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0, KeptModules: new List<ConfigNode> { module }),
        };
        var world = new SimWorld(new[] { Body }, new Dictionary<int, Vec3> { [2] = Vec3.Zero });
        const double savedUt = 54321.5;
        world.AddVessel(new RailsVessel(2, new OrbitalElements(700_000, 0.01, 0, 0, 0, 0, savedUt, 2), savedUt, "Booster"),
            partNames: parts.Select(p => p.PartName).ToList(), assemblyParts: parts);
        world.SetActivatedPartIds(0, new HashSet<string>(StringComparer.Ordinal) { "srb1" });
        world.SetUniversalTime(savedUt);
        var text = world.ToFlightSaveText();

        var fresh = TestCraftHelper.CreateSession(spawnOnPad: false);
        FlightResume.Apply(fresh, text, catalogue);
        var resumed = Assert.Single(fresh.World.Vessels, v => v.AssemblyParts is { Count: > 0 });

        Assert.True(System.Math.Abs(resumed.AssemblyParts![0].EngineThrustFactor - 2.0) < 1e-9);
        var stock = Burn(1.0)!;
        var burning = ActiveEngines.BuildThruster(resumed.AssemblyParts!, new HashSet<string>(StringComparer.Ordinal) { "srb1" }, catalogue.ByName)!;
        Assert.True(System.Math.Abs(burning.ThrustForceNewtons / stock.ThrustForceNewtons - 2.0) < 1e-9);
    }

    /// <summary>A module provider that rescales every part with saved module state by <paramref name="factor"/>: the model, and a stock engine's maximum thrust.</summary>
    private sealed class Rescaling : IExternalModuleProvider
    {
        private readonly double _factor;

        public Rescaling(double factor) => _factor = factor;

        public IExternalPart? CreatePart(ExternalPartRequest request) => null;

        public bool SuppliesModule(string moduleName) => moduleName == "TweakScale";

        public void Step(double seconds, IReadOnlyList<ExternalVesselState> vessels)
        {
        }

        public ExternalPartScale? PartScale(PartDefinition definition, IReadOnlyList<ConfigNode>? craftModules) =>
            craftModules is { Count: > 0 }
                ? new ExternalPartScale(_factor, 0.001, new Dictionary<string, double>(StringComparer.Ordinal)) { EngineMaxThrustKn = 250.0 * _factor }
                : null;
    }

    private const string EngineConfig = """
        PART
        {
            name = srbTest
            title = Test Booster
            category = Engine
            mass = 0.001
            MODULE
            {
                name = ModuleEngines
                maxThrust = 250
                atmosphereCurve
                {
                    key = 0 280
                    key = 1 240
                }
                PROPELLANT
                {
                    name = SolidFuel
                    ratio = 1.0
                }
            }
        }
        """;

    private static PartCatalogue Catalogue() => PartCatalogue.FromText(EngineConfig);

    private static SimpleThruster? Burn(double factor)
    {
        var parts = new[]
        {
            new CraftAssemblyPart("srb1", "srbTest", new Pose(Vec3.Zero, Quat.Identity), 1.0, Stage: 0, EngineThrustFactor: factor),
        };
        return ActiveEngines.BuildThruster(parts, new HashSet<string>(StringComparer.Ordinal) { "srb1" }, Catalogue().ByName);
    }

    [Fact]
    public void A_stock_engine_without_a_rescale_keeps_its_thrust_and_fuel_flow()
    {
        var stock = Burn(1.0);
        Assert.NotNull(stock);
        Assert.True(stock!.ThrustForceNewtons > 0);
    }

    [Fact]
    public void A_rescaled_engine_burns_at_its_factor_of_thrust_and_fuel_flow()
    {
        var stock = Burn(1.0)!;
        var doubled = Burn(2.0)!;
        // The thrust, and with the same specific impulse the propellant flow that feeds it, follow the module's rescaled maxThrust.
        Assert.True(System.Math.Abs(doubled.ThrustForceNewtons / stock.ThrustForceNewtons - 2.0) < 1e-9);
        Assert.True(System.Math.Abs(doubled.PropellantMassFlowKgPerSec / stock.PropellantMassFlowKgPerSec - 2.0) < 1e-9);
        Assert.True(System.Math.Abs(doubled.SpecificImpulseSeconds - stock.SpecificImpulseSeconds) < 1e-9);
    }

    [Fact]
    public void A_shrunk_engine_burns_less()
    {
        var stock = Burn(1.0)!;
        var half = Burn(0.5)!;
        Assert.True(System.Math.Abs(half.ThrustForceNewtons / stock.ThrustForceNewtons - 0.5) < 1e-9);
    }

    [Fact]
    public void The_readouts_see_the_rescaled_thrust_through_StockEngineSpec_Rescaled()
    {
        // Plan 2059: the part window, the engine readouts and the spool weights read the same rescaled maximum as the thruster does.
        Assert.True(DemoEngineModule.TryParseStockEngine(Catalogue().ByName["srbTest"], out var spec) && spec is not null);
        Assert.True(System.Math.Abs(spec!.Rescaled(3.375).MaxThrustNewtons / spec.MaxThrustNewtons - 3.375) < 1e-9);
        Assert.Same(spec, spec.Rescaled(1.0));
        Assert.True(System.Math.Abs(spec.Rescaled(3.375).VacuumIspSeconds - spec.VacuumIspSeconds) < 1e-9);
    }
}
