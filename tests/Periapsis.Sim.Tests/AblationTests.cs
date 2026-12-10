// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.IO;
using System.Linq;
using Periapsis.Data.Content;
using Periapsis.Data.Parts;
using Periapsis.Sim.Config;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Thermal;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 118: heat shields spend their ablator. The model's numbers are a designed reading ([H]) of the
/// <c>ModuleAblator</c> keys, so these tests check the arithmetic the plan states, not stock behaviour.
/// </summary>
public class AblationTests
{
    /// <summary>The census values (plan 118 §1) with the kJ/kg figure the data layer carries converted to J/kg.</summary>
    private static readonly AblatorSpec Census = new(-7500, 0.1, 6_000_000, 0.01, 500);

    private static PartThermalInput Shield(double ablatorKg, double capacity = 2e5, double exposed = 0, double total = 6.0,
        double? maxKg = null) =>
        new("shield", capacity, 3300, 0.0, exposed, total, 0, ablatorKg, Census, maxKg ?? ablatorKg);

    private static PartThermalInput Pod(double capacity = 1e5) =>
        new("pod", capacity, 1400, 0.0, 0, 6.0, 0);

    // --- rate -----------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(1000.0)]
    [InlineData(2000.0)]
    [InlineData(3000.0)]
    public void Rate_IsLossConstTimesExpOfLossExpOverT(double kelvin)
    {
        var expected = 0.1 * System.Math.Exp(-7500.0 / kelvin);
        Assert.Equal(expected, PartThermalModel.AblationRatePerSecond(Census, kelvin), 12);
    }

    [Fact]
    public void Rate_MatchesThePlansQuotedFigures()
    {
        Assert.InRange(PartThermalModel.AblationRatePerSecond(Census, 2000), 0.0023, 0.0025);
        Assert.InRange(PartThermalModel.AblationRatePerSecond(Census, 3000), 0.0080, 0.0090);
    }

    [Theory]
    [InlineData(300.0)]
    [InlineData(500.0)]
    public void Rate_IsZeroAtOrBelowTheThreshold(double kelvin) =>
        Assert.Equal(0, PartThermalModel.AblationRatePerSecond(Census, kelvin));

    [Fact]
    public void ColdShield_LosesNothing()
    {
        var r = PartThermalModel.StepAblating(new[] { Shield(200) }, new[] { 450.0 }, null, ThermalFlow.Vacuum(280), 10);
        Assert.Equal(0, r.AblatorLostKg[0]);
    }

    // --- energy ---------------------------------------------------------------------------------------------

    [Fact]
    public void HeatRemoved_EqualsPyrolysisEnergyTimesMassLost()
    {
        const double capacity = 2e5, ablator = 200.0, t0 = 2500;
        // No convection, no radiation (emissivity 0), no links: ablation is the only heat path.
        var part = Shield(ablator, capacity);
        var r = PartThermalModel.StepAblating(new[] { part }, new[] { t0 }, null, ThermalFlow.Vacuum(280), 5.0);

        var lost = r.AblatorLostKg[0];
        Assert.True(lost > 0);
        var removed = capacity * (t0 - r.Temperatures[0]);
        Assert.Equal(6_000_000.0 * lost, removed, 3);
    }

    [Fact]
    public void Loss_NeverTakesTheShieldBelowItsThreshold()
    {
        // A tiny capacity makes the first substep's loss want far more cooling than the part has.
        var part = Shield(5000, capacity: 100);
        var r = PartThermalModel.StepAblating(new[] { part }, new[] { 3000.0 }, null, ThermalFlow.Vacuum(280), 5.0);
        Assert.True(r.Temperatures[0] >= 500 - 1e-9, $"{r.Temperatures[0]}");
        Assert.True(r.AblatorLostKg[0] <= 5000);
    }

    [Fact]
    public void Ablator_NeverGoesNegative_AndLossRateScalesWithTheFullMass()
    {
        // Huge capacity holds the shield at 3000 K: the loss over 1 s is rate x m_max, whatever remains.
        var rate = PartThermalModel.AblationRatePerSecond(Census, 3000);
        var flow = ThermalFlow.Vacuum(280);
        var half = PartThermalModel.StepAblating(new[] { Shield(50, 1e12, maxKg: 100) }, new[] { 3000.0 }, null, flow, 1.0);
        var full = PartThermalModel.StepAblating(new[] { Shield(100, 1e12, maxKg: 100) }, new[] { 3000.0 }, null, flow, 1.0);
        Assert.Equal(rate * 100, half.AblatorLostKg[0], 6);
        Assert.Equal(rate * 100, full.AblatorLostKg[0], 6);
        // A nearly empty shield loses only what is left.
        var last = PartThermalModel.StepAblating(new[] { Shield(0.1, 1e12, maxKg: 100) }, new[] { 3000.0 }, null, flow, 1.0);
        Assert.Equal(0.1, last.AblatorLostKg[0], 9);
    }

    [Fact]
    public void ShieldHeldHot_RunsDryInFiniteTime_ThenConductsNormally()
    {
        const double m = 100, hold = 3000.0, dt = 0.5;
        var rate = PartThermalModel.AblationRatePerSecond(Census, hold);
        var expected = m / (rate * m); // m / (lossConst exp(lossExp/T) m_max), m_max = m
        var shield = Shield(m, 1e12);
        var parts = new[] { shield, Pod() };
        var links = new[] { new ThermalLink(0, 1, 240) };
        var t = new[] { hold, 300.0 };
        var left = m;
        var time = 0.0;
        for (; left > 0 && time < 4 * expected; time += dt)
        {
            parts[0] = shield with { AblatorKg = left };
            var r = PartThermalModel.StepAblating(parts, t, links, ThermalFlow.Vacuum(280), dt);
            left -= r.AblatorLostKg[0];
            t = new[] { hold, r.Temperatures[1] }; // hold the shield
        }
        Assert.True(left <= 1e-9, $"still {left} kg after {time} s");
        Assert.InRange(time, expected * 0.95, expected * 1.05 + dt);

        // Empty now: it conducts exactly as a part with no ablator does.
        var emptied = new[] { shield with { AblatorKg = 0 }, Pod() };
        var plain = new[] { shield with { AblatorKg = 0, Ablator = null }, Pod() };
        var start = new[] { hold, 300.0 };
        var a = PartThermalModel.StepAblating(emptied, start, links, ThermalFlow.Vacuum(280), 5.0);
        var b = PartThermalModel.StepAblating(plain, start, links, ThermalFlow.Vacuum(280), 5.0);
        Assert.Equal(b.Temperatures[1], a.Temperatures[1], 9);
        Assert.Equal(0, a.AblatorLostKg[0]);
    }

    // --- insulation -----------------------------------------------------------------------------------------

    private static double PodTemperatureAfter(PartThermalInput shield, double seconds)
    {
        var parts = new[] { shield, Pod() };
        var t = new[] { 2000.0, 300.0 };
        var links = new[] { new ThermalLink(0, 1, 240) };
        // Hold the shield's temperature by keeping its capacity enormous, so only the link's conductance differs.
        for (var i = 0; i < (int)(seconds / 0.5); i++)
        {
            t = PartThermalModel.StepAblating(parts, t, links, ThermalFlow.Vacuum(280), 0.5).Temperatures;
            t[0] = 2000.0;
        }
        return t[1];
    }

    [Fact]
    public void ShieldWithAblator_HeatsItsPodAboutOneHundredTimesMoreSlowly()
    {
        // Ablation off for the comparison (loss exponent so steep nothing is lost), so only insulation differs.
        var steep = Census with { LossConst = 0 };
        var insulated = PodTemperatureAfter(Shield(200, 1e12) with { Ablator = steep }, 5.0) - 300;
        var bare = PodTemperatureAfter(Shield(0, 1e12) with { Ablator = steep }, 5.0) - 300;
        Assert.True(bare > 0 && insulated > 0);
        Assert.InRange(bare / insulated, 90, 110);
    }

    [Fact]
    public void EmptyShield_ConductsLikeAnyOtherPart()
    {
        var empty = PodTemperatureAfter(Shield(0, 1e12), 5.0);
        var plain = PodTemperatureAfter(new PartThermalInput("shield", 1e12, 3300, 0, 0, 6.0, 0), 5.0);
        Assert.Equal(plain, empty, 9);
    }

    [Fact]
    public void ShieldBelowItsThreshold_ConductsNormally()
    {
        // The pod at 300 K never insulates itself: the factor applies only while a shield is hot enough to ablate.
        var parts = new[] { Shield(200, 1e12), Pod() };
        var cold = PartThermalModel.StepAblating(parts, new[] { 450.0, 300.0 }, new[] { new ThermalLink(0, 1, 240) },
            ThermalFlow.Vacuum(280), 5.0);
        var plain = PartThermalModel.Step(new[] { parts[0] with { Ablator = null }, parts[1] },
            new[] { 450.0, 300.0 }, new[] { new ThermalLink(0, 1, 240) }, ThermalFlow.Vacuum(280), 5.0);
        Assert.Equal(plain.Temperatures[1], cold.Temperatures[1], 9);
    }

    // --- existing behaviour ---------------------------------------------------------------------------------

    [Fact]
    public void PartsWithoutAnAblator_AreBitIdenticalToStep()
    {
        var parts = new[]
        {
            new PartThermalInput("a", 2e5, 2000, 0.8, 1.5, 6, 0),
            new PartThermalInput("b", 5e4, 2000, 0.6, 0.2, 4, 300),
            new PartThermalInput("c", 1e5, 2000, 0.4, 0, 5, 0),
        };
        var t = new[] { 1400.0, 300.0, 800.0 };
        var links = new[] { new ThermalLink(0, 1, 400), new ThermalLink(1, 2, 250) };
        var flow = new ThermalFlow(250, 2600, 400);
        var a = PartThermalModel.Step(parts, t, links, flow, 1.234);
        var b = PartThermalModel.StepAblating(parts, t, links, flow, 1.234);
        Assert.Equal(a.Temperatures, b.Temperatures);
        Assert.All(b.AblatorLostKg, x => Assert.Equal(0, x));
    }

    // --- step size and warp ---------------------------------------------------------------------------------

    [Fact]
    public void LossAndTemperature_AgreeAcrossStepSizes()
    {
        var flow = new ThermalFlow(250, 3000, 80);
        var lostByStep = new System.Collections.Generic.List<double>();
        var tempByStep = new System.Collections.Generic.List<double>();
        foreach (var dt in new[] { 0.02, 0.05, 0.2, 1.0 })
        {
            var parts = new[] { Shield(300, 3e5, exposed: 1.5) with { Emissivity = 0.8 } };
            var t = new[] { 1500.0 };
            var lost = 0.0;
            var steps = (int)System.Math.Round(60 / dt);
            for (var i = 0; i < steps; i++)
            {
                var r = PartThermalModel.StepAblating(parts, t, null, flow, dt);
                t = r.Temperatures;
                lost += r.AblatorLostKg[0];
                parts[0] = parts[0] with { AblatorKg = parts[0].AblatorKg - r.AblatorLostKg[0] };
            }
            lostByStep.Add(lost);
            tempByStep.Add(t[0]);
        }
        var reference = lostByStep[0];
        Assert.True(reference > 1, "the case did not ablate");
        Assert.All(lostByStep, x => Assert.InRange(x, reference * 0.9, reference * 1.1));
        Assert.All(tempByStep, x => Assert.InRange(x, tempByStep[0] - 100, tempByStep[0] + 100));
    }

    [Fact]
    public void OneLongStep_MatchesTheSameTimeInSubsteps()
    {
        var flow = new ThermalFlow(250, 3000, 80);
        var part = Shield(300, 3e5, exposed: 1.5);
        var once = PartThermalModel.StepAblating(new[] { part }, new[] { 1500.0 }, null, flow, 4.0);
        var t = new[] { 1500.0 };
        var p = part;
        var lost = 0.0;
        for (var i = 0; i < 80; i++)
        {
            var r = PartThermalModel.StepAblating(new[] { p }, t, null, flow, 0.05);
            t = r.Temperatures;
            lost += r.AblatorLostKg[0];
            p = p with { AblatorKg = p.AblatorKg - r.AblatorLostKg[0] };
        }
        Assert.Equal(once.AblatorLostKg[0], lost, 6);
        Assert.Equal(once.Temperatures[0], t[0], 6);
    }

    // --- the session: the drain reaches the inventory -------------------------------------------------------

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

    private const string PartsText = """
        PART
        {
            name = test.pod
            title = Test Pod
            category = Pods
            mass = 0.8
            CrewCapacity = 1
        }
        PART
        {
            name = test.shield
            title = Test Shield
            category = Utility
            mass = 0.1
            maxTemp = 3300
            RESOURCE
            {
                name = Ablator
                amount = 200
                maxAmount = 200
            }
            MODULE
            {
                name = ModuleAblator
                ablativeResource = Ablator
                lossExp = -7500
                lossConst = 0.1
                pyrolysisLossFactor = 6000
                reentryConductivity = 0.01
                ablationTempThresh = 500
            }
        }
        """;

    private const string CraftText = """
        ship = Shield Test
        version = periapsis-test
        type = VAB

        PART
        {
            part = test.pod_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test.shield_2
        }
        PART
        {
            part = test.shield_2
            pos = 0,-1,0
            rot = 0,0,0,1
        }
        """;

    private const string ResourcesText = """
        RESOURCE_DEFINITION
        {
            name = Ablator
            density = 0.001
        }
        RESOURCE_DEFINITION
        {
            name = ElectricCharge
            density = 0
        }
        """;

    internal static DemoFreePlaySession CreateSession()
    {
        var catalogue = PartCatalogue.FromText(PartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(ResourcesText));
        var dir = Path.Combine(TestTemp.Root, "periapsis-118-" + System.Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "shield.craft");
        File.WriteAllText(craftPath, CraftText);
        return DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: BodyText,
            spawnOnPad: true,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
    }

    private static ResourceTank AblatorTank(DemoFreePlaySession s) =>
        ((ResourceInventory)s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Inventory!).Tanks
            .Single(t => t.Definition.Name == "Ablator");

    [Fact]
    public void Session_DrainsTheShieldsTank_AndTheVesselLosesThatMass()
    {
        var s = CreateSession();
        var before = AblatorTank(s);
        var massBefore = ((ResourceInventory)s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Inventory!).TotalMassKg;
        Assert.Equal(200, before.Amount, 9);

        Assert.True(s.SetPartTemperature("test.shield_2", 2500));
        for (var i = 0; i < 100; i++)
            s.Step(0.05);

        var after = AblatorTank(s);
        var massAfter = ((ResourceInventory)s.World.Vessels[DemoFreePlaySession.PrimaryVesselIndex].Inventory!).TotalMassKg;
        Assert.True(after.Amount < before.Amount, $"ablator {before.Amount} -> {after.Amount}; readouts={s.ThermalReadouts.Count} " + string.Join(",", s.ThermalReadouts.Select(r => r.InstanceId + ":" + r.Kelvin + ":" + r.AblatorMaxUnits)) + $" tanks={string.Join(",", ((ResourceInventory)s.World.Vessels[0].Inventory!).Tanks.Select(t => t.OwnerPartInstanceId + "/" + t.Definition.Name))}");
        Assert.True(after.Amount >= 0);
        // Mass follows the inventory: the drop is exactly the units lost times the resource's density.
        Assert.Equal((before.Amount - after.Amount) * before.Definition.DensityKgPerUnit, massBefore - massAfter, 6);

        var readout = s.ThermalReadouts.Single(r => r.InstanceId == "test.shield_2");
        Assert.True(readout.HasAblator);
        Assert.Equal(200, readout.AblatorMaxUnits, 9);
        Assert.Equal(after.Amount, readout.AblatorUnits, 9);
        Assert.False(s.ThermalReadouts.Single(r => r.InstanceId == "test.pod_1").HasAblator);
    }

    [Fact]
    public void Session_ColdShield_KeepsItsAblator()
    {
        var s = CreateSession();
        for (var i = 0; i < 40; i++)
            s.Step(0.05);
        Assert.Equal(200, AblatorTank(s).Amount, 9);
    }
}
