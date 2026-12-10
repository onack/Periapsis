// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Periapsis.Data.Parts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Math;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 082: an engine whose propellants include electric charge. The ion engine's figures are the
/// stock ones: 2 kN, Isp 4200 s vacuum, ElectricCharge ratio 1.8 and XenonGas ratio 0.1 at 0.1 kg/unit.
/// Propellant ratios are per unit of resource, so EC per kg of propellant is 1.8 / (0.1 * 0.1) = 180.
/// </summary>
public class IonEngine082Tests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _out;

    public IonEngine082Tests(Xunit.Abstractions.ITestOutputHelper output) => _out = output;

    private const double Eps = 1e-9;
    private const double XenonKgPerUnit = 0.1;

    private static readonly PropellantEntry[] IonPropellants =
    {
        new("ElectricCharge", 1.8),
        new("XenonGas", 0.1),
    };

    private static readonly Dictionary<string, double> Densities = new()
    {
        ["ElectricCharge"] = 0.0,
        ["XenonGas"] = XenonKgPerUnit,
        ["LiquidFuel"] = 5.0,
        ["Oxidizer"] = 5.0,
    };

    private const double FullMassFlowKgPerSec = 2000.0 / (4200.0 * SimpleThruster.StandardGravity);

    // ── Block A: mix and EC per kg ────────────────────────────────────────────

    [Fact]
    public void IonMix_IsAllXenon_WithNoEcEntry_AndDoesNotThrow()
    {
        var mix = DemoEngineModule.BuildPropellantMix(IonPropellants, Densities);
        var only = Assert.Single(mix);
        Assert.Equal("XenonGas", only.Name);
        Assert.True(System.Math.Abs(only.MassFraction - 1.0) < Eps);

        // The thruster constructor is what used to throw "Mass fraction must be positive".
        _ = new SimpleThruster(mix, 4200, FullMassFlowKgPerSec);

        // The EC per kg of the ion engine is 180 (1.8 / (0.1 * 0.1)).
        Assert.True(System.Math.Abs(DemoEngineModule.ElectricChargePerKg(IonPropellants, Densities) - 180.0) < Eps);

        // Without densities the fallback never picks electric charge.
        var fallback = DemoEngineModule.BuildPropellantMix(IonPropellants, null);
        Assert.Equal("XenonGas", Assert.Single(fallback).Name);
    }

    [Fact]
    public void ChemicalMix_IsUnchanged_and_has_no_EC_per_kg()
    {
        var mix = DemoEngineModule.BuildPropellantMix(
            new[] { new PropellantEntry("LiquidFuel", 0.9), new PropellantEntry("Oxidizer", 1.1) }, Densities);
        Assert.Equal(2, mix.Count);
        Assert.True(System.Math.Abs(mix[0].MassFraction - 0.45) < Eps);
        Assert.True(System.Math.Abs(mix[1].MassFraction - 0.55) < Eps);

        // EC per kg is zero for chemical engines, and without densities.
        var chem = new[] { new PropellantEntry("LiquidFuel", 0.9), new PropellantEntry("Oxidizer", 1.1) };
        Assert.True(DemoEngineModule.ElectricChargePerKg(chem, Densities) < Eps);
        Assert.True(DemoEngineModule.ElectricChargePerKg(IonPropellants, null) < Eps);
    }

    private const string PartsText = """
        PART
        {
            name = test.ion
            title = Test Ion Engine
            category = Engine
            mass = 0.25
            MODULE
            {
                name = ModuleEnginesFX
                maxThrust = 2
                PROPELLANT
                {
                    name = ElectricCharge
                    ratio = 1.8
                }
                PROPELLANT
                {
                    name = XenonGas
                    ratio = 0.1
                }
                atmosphereCurve
                {
                    key = 0 4200
                    key = 1 100
                }
            }
        }

        PART
        {
            name = test.chem
            title = Test Chemical Engine
            category = Engine
            mass = 1.5
            MODULE
            {
                name = ModuleEnginesFX
                maxThrust = 200
                PROPELLANT
                {
                    name = LiquidFuel
                    ratio = 0.9
                }
                PROPELLANT
                {
                    name = Oxidizer
                    ratio = 1.1
                }
                atmosphereCurve
                {
                    key = 0 300
                    key = 1 250
                }
            }
        }

        PART
        {
            name = test.pod
            title = Test Pod
            category = Pods
            mass = 0.8
            MODULE
            {
                // Plan 121: an uncrewed craft is steered and throttled only through a command part with charge.
                // No RESOURCE block, so it draws nothing and the EC figures below are unchanged.
                name = ModuleCommand
                minimumCrew = 0
            }
            RESOURCE
            {
                name = ElectricCharge
                amount = 1000
                maxAmount = 1000
                flowMode = ALL_VESSEL
                stage = 0
            }
            RESOURCE
            {
                name = XenonGas
                amount = 1000
                maxAmount = 1000
                flowMode = ALL_VESSEL
                stage = 0
            }
        }
        """;

    private static CraftAssemblyPart Part(string id, string name) =>
        new(id, name, new Pose(Vec3.Zero, Quat.Identity), MassKg: 100.0);

    [Fact]
    public void GroupEcPerKg_IsFlowWeighted_AcrossEngines()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var parts = new List<CraftAssemblyPart> { Part("ion_1", "test_ion"), Part("chem_1", "test_chem") };

        var ionOnly = ActiveEngines.BuildThruster(
            parts, new HashSet<string> { "ion_1" }, catalogue.ByName, Densities);
        Assert.NotNull(ionOnly);
        Assert.True(System.Math.Abs(ionOnly!.ElectricChargePerKg - 180.0) < 1e-6);
        Assert.True(System.Math.Abs(ionOnly.ThrustForceNewtons - 2000.0) < 1e-6);

        var chemOnly = ActiveEngines.BuildThruster(
            parts, new HashSet<string> { "chem_1" }, catalogue.ByName, Densities);
        Assert.NotNull(chemOnly);
        Assert.True(chemOnly!.ElectricChargePerKg < Eps);

        var both = ActiveEngines.BuildThruster(
            parts, new HashSet<string> { "ion_1", "chem_1" }, catalogue.ByName, Densities);
        Assert.NotNull(both);
        var chemFlow = chemOnly.PropellantMassFlowKgPerSec;
        var expected = FullMassFlowKgPerSec * 180.0 / (FullMassFlowKgPerSec + chemFlow);
        Assert.True(System.Math.Abs(both!.ElectricChargePerKg - expected) < 1e-6);
    }

    [Fact]
    public void TryCreateStockThruster_CarriesTheEcPerKg()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var craft = Periapsis.Data.Craft.CraftDocument.Parse(
            "ship = t\nversion = x\ntype = VAB\nPART\n{\n part = test.ion_1\n pos = 0,0,0\n rot = 0,0,0,1\n}\n");
        Assert.True(DemoEngineModule.TryCreateStockThruster(craft, catalogue, Densities, out var thruster));
        Assert.True(System.Math.Abs(thruster.ElectricChargePerKg - 180.0) < Eps);
        Assert.Equal("XenonGas", Assert.Single(thruster.PropellantMix).Name);
    }

    [Fact]
    public void ElectricEngineRate_IsFullFlowTimesEcPerKg()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var rates = DemoEngineModule.BuildElectricEngineRates(catalogue.ByName, Densities);
        Assert.Single(rates);
        Assert.True(System.Math.Abs(rates["test_ion"] - 8.74) < 0.01);
        Assert.True(System.Math.Abs(rates["test_ion"] - FullMassFlowKgPerSec * 180.0) < 1e-9);
    }

    // ── Block B: draw follows thrust ──────────────────────────────────────────

    private static EcPoolSnapshot IonSnapshot(ResourceInventory inv)
    {
        var parts = new List<CraftAssemblyPart> { Part("ion_1", "test_ion") };
        var catalogue = PartCatalogue.FromText(PartsText);
        return ElectricalSystem.BuildSnapshot(
            parts, inv,
            new Dictionary<string, SolarPanelEntry>(),
            new Dictionary<string, GeneratorEntry>(),
            new Dictionary<string, CommandModuleEntry>(),
            new Dictionary<string, ReactionWheelEcEntry>(),
            electricEngineRatePerSecByPartName: DemoEngineModule.BuildElectricEngineRates(catalogue.ByName, Densities));
    }

    private static World.World SunWorld()
    {
        var bodies = new List<BodyRecord> { new(0, Mu: 1.0, SphereOfInfluenceRadius: 1e9, ParentId: null) { Name = "Sun" } };
        return new World.World(bodies, new Dictionary<int, Vec3> { [0] = new Vec3(0, 0, 1e10) });
    }

    private static double Draw(IReadOnlyDictionary<string, double>? fractions, bool suspended = false)
    {
        var inv = new ResourceInventory(1.0, new[]
        {
            ResourceTank.Create(ResourceDefinition.ElectricCharge, 1000, 1000, stage: 0, ecFlowMode: EcFlowMode.PoolOnly),
        });
        var snapshot = IonSnapshot(inv);
        return ElectricalSystem.StepPool(
            snapshot, inv, Vec3.Zero, new PanelTrackingState(), 1.0, SunWorld(), Vec3.Zero, 0,
            engineThrustFractions: fractions, drawSuspended: suspended).TotalDraw;
    }

    [Fact]
    public void StepPool_DrawsEcInProportionToThrustFraction()
    {
        Assert.True(System.Math.Abs(Draw(new Dictionary<string, double> { ["ion_1"] = 1.0 }) - 8.74) < 0.01);
        Assert.True(System.Math.Abs(Draw(new Dictionary<string, double> { ["ion_1"] = 0.5 }) - 4.37) < 0.01);

        // Nothing is drawn when not burning, or when clamp-held.
        Assert.True(Draw(null) < Eps);
        Assert.True(Draw(new Dictionary<string, double>()) < Eps);
        Assert.True(Draw(new Dictionary<string, double> { ["other"] = 1.0 }) < Eps);
        Assert.True(Draw(new Dictionary<string, double> { ["ion_1"] = 1.0 }, suspended: true) < Eps);
    }

    // ── Block C: no charge, no thrust ─────────────────────────────────────────

    private static void AssertGroupNeedingEcIsNotLiveWhenThePoolIsEmpty()
    {
        ResourceInventory Inv(double ec) => new(1.0, new[]
        {
            ResourceTank.Create(ResourceDefinition.Create("XenonGas", XenonKgPerUnit), 10, 10),
            ResourceTank.Create(ResourceDefinition.ElectricCharge, ec, 100, stage: 0, ecFlowMode: EcFlowMode.PoolOnly),
        });
        var feed = new HashSet<int> { 0 };
        var mix = new[] { new PropellantMixEntry("XenonGas", 1.0) };
        var ion = new ActiveEngines.ThrusterGroup(
            new SimpleThruster(mix, 4200, FullMassFlowKgPerSec) { ElectricChargePerKg = 180 }, feed, new[] { 0 });
        var chem = new ActiveEngines.ThrusterGroup(
            new SimpleThruster(mix, 4200, FullMassFlowKgPerSec), feed, new[] { 1 });
        var groups = new[] { ion, chem };

        Assert.Equal(new[] { chem }, ActiveEngines.LiveGroups(groups, Inv(0)));
        Assert.Equal(2, ActiveEngines.LiveGroups(groups, Inv(5)).Count);
    }

    /// <summary>
    /// Plan 082 review: the pool is billed after the physics step, so a group must hold a whole step's cost to
    /// burn. With scraps of charge (an RTG's 0.03 EC per 0.02 s step against the engine's 0.175) it waits.
    /// </summary>
    [Fact]
    public void GroupNeedingEc_IsNotLive_UntilThePoolCoversTheStepCost()
    {
        ResourceInventory Inv(double ec) => new(1.0, new[]
        {
            ResourceTank.Create(ResourceDefinition.Create("XenonGas", XenonKgPerUnit), 10, 10),
            ResourceTank.Create(ResourceDefinition.ElectricCharge, ec, 100, stage: 0, ecFlowMode: EcFlowMode.PoolOnly),
        });
        var mix = new[] { new PropellantMixEntry("XenonGas", 1.0) };
        var stepCost = 180 * FullMassFlowKgPerSec * 1.0 * 0.02;
        var ion = new ActiveEngines.ThrusterGroup(
            new SimpleThruster(mix, 4200, FullMassFlowKgPerSec) { ElectricChargePerKg = 180 }, new HashSet<int> { 0 }, new[] { 0 })
        {
            EcRequiredForStep = stepCost,
        };

        Assert.Equal(0.1748, stepCost, 3);
        Assert.False(ActiveEngines.IsGroupLive(ion, Inv(0.03)));
        Assert.True(ActiveEngines.IsGroupLive(ion, Inv(0.18)));

        AssertGroupNeedingEcIsNotLiveWhenThePoolIsEmpty();
    }

    private const string CraftText = """
        ship = Ion Test
        version = periapsis-test
        type = VAB

        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.ion_2
        }

        PART
        {
            part = test.ion_2
            pos = 0,-1,0
            rot = 0,0,0,1
            link = test.pod_1
        }
        """;

    private const string ResourcesText = TestCraftHelper.TestResourcesText + """

        RESOURCE_DEFINITION
        {
            name = XenonGas
            density = 0.0001
        }
        """;

    private static DemoFreePlaySession Session()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(ResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-ion082-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "ion.craft");
        File.WriteAllText(craftPath, CraftText);

        // A pad fixture with a physics config, as AGENTS.md "Writing a flight test" requires.
        return DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: 0,
            bodiesConfigText: TestCraftHelper.TestBodiesText,
            spawnOnPad: true,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
    }

    private static double Amount(DemoFreePlaySession s, string resource) =>
        s.PrimaryInventory!.Tanks
            .Where(t => string.Equals(t.Definition.Name, resource, StringComparison.Ordinal))
            .Sum(t => t.Amount);

    private static void Run(DemoFreePlaySession s, double seconds)
    {
        var steps = (int)System.Math.Round(seconds / 0.05);
        for (var i = 0; i < steps; i++)
            s.Step(0.05);
    }

    [Fact]
    public void IonCraft_BurnsXenonAndEc_StopsAtEmpty_AndRestartsOnRefill()
    {
        var s = Session();
        s.SetControls(s.CurrentControls with { Throttle = 1.0 });

        // 10 s at full throttle.
        var xe0 = Amount(s, "XenonGas");
        var ec0 = Amount(s, "ElectricCharge");
        Run(s, 10.0);
        Assert.True(s.AttitudeDynamicsActive, "attitude dynamics never engaged, so the fixture is not a powered flight");
        var xenonUsed = xe0 - Amount(s, "XenonGas");
        var ecUsed = ec0 - Amount(s, "ElectricCharge");
        Assert.Contains("ion_2", s.BurningEnginePartIds.Single(), StringComparison.Ordinal);

        _out.WriteLine($"xenon used {xenonUsed:F4} units, EC used {ecUsed:F3}, thrust from mass flow {xenonUsed * XenonKgPerUnit / 10.0 * 4200.0 * SimpleThruster.StandardGravity:F1} N");
        // 0.04856 kg/s over 10 s is 0.486 units/s of xenon, 4.86 units; EC is 180 per kg, 87.4. No panels aboard.
        Assert.True(System.Math.Abs(xenonUsed - 4.856) < 0.06, $"xenon used {xenonUsed}");
        Assert.True(System.Math.Abs(ecUsed - 87.4) < 1.0, $"EC used {ecUsed}");
        // Thrust, measured as propellant mass flow times exhaust speed: about 2,000 N.
        var thrust = xenonUsed * XenonKgPerUnit / 10.0 * 4200.0 * SimpleThruster.StandardGravity;
        Assert.True(System.Math.Abs(thrust - 2000.0) < 25.0, $"thrust {thrust}");

        // Flat battery: no thrust, no xenon, not in the burning set.
        s.SetPooledEc(0);
        var xeFlat = Amount(s, "XenonGas");
        Run(s, 1.0);
        Assert.Empty(s.BurningEnginePartIds);
        Assert.True(System.Math.Abs(Amount(s, "XenonGas") - xeFlat) < Eps);
        Assert.True(s.AreEnginesStarved);

        // Charge returns: the engine burns again with no player action.
        s.SetPooledEc(500);
        Run(s, 1.0);
        Assert.Single(s.BurningEnginePartIds);
        Assert.True(xeFlat - Amount(s, "XenonGas") > 0.4);
    }
}
