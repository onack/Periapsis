// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text.RegularExpressions;
using Periapsis.Data.Contracts;
using Periapsis.Data.Parts;
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Periapsis.Data.Science;
using Periapsis.Data.Tests;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 513: a part test of a stack separator (a decoupler module that cuts both sides) completes when it is staged, on the pad and in flight, through the whole session path
/// (staging press, the split, the contract clock), and every stageable part the contract generator can pick reaches the activation hook or the polled check.
/// </summary>
public class PartTestStaging513Tests
{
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

    private const string Parts = """
        PART
        {
            name = test_pod
            title = Test Pod
            category = Pods
            mass = 0.8
        }
        PART
        {
            name = test_separator
            title = Test Separator
            category = Coupling
            mass = 0.05
            MODULE
            {
                name = ModuleDecouple
                ejectionForce = 50
                isOmniDecoupler = true
            }
        }
        PART
        {
            name = test_tank
            title = Test Tank
            category = FuelTank
            mass = 0.1
            RESOURCE
            {
                name = LiquidFuel
                amount = 90
                maxAmount = 90
            }
        }
        PART
        {
            name = test_engine
            title = Test Engine
            category = Engine
            mass = 0.1
            MODULE
            {
                name = demo.engine
                resource = LiquidFuel
                isp = 250
                massFlow = 0.059
            }
        }
        """;

    private const string Craft = """
        ship = Separator Test
        version = periapsis-test
        type = VAB

        PART
        {
            part = test_pod_1
            pos = 0,0,0
            rot = 0,0,0,1
            link = test_tank_2
        }
        PART
        {
            part = test_tank_2
            pos = 0,-1,0
            rot = 0,0,0,1
            link = test_separator_3
        }
        PART
        {
            part = test_separator_3
            pos = 0,-2,0
            rot = 0,0,0,1
            link = test_tank_4
            istg = 0
        }
        PART
        {
            part = test_tank_4
            pos = 0,-3,0
            rot = 0,0,0,1
            link = test_engine_5
        }
        PART
        {
            part = test_engine_5
            pos = 0,-4,0
            rot = 0,0,0,1
            istg = 0
        }
        """;

    private static (DemoFreePlaySession Session, CareerState State) CareerPadSession(bool spawnOnPad, string? separatorCfg = null, string partName = "Separator_0")
    {
        var catalogue = PartCatalogue.FromText(separatorCfg is null ? Parts : Parts + "\n" + separatorCfg);
        var densities = new Dictionary<string, double> { ["LiquidFuel"] = 5.0, ["Oxidizer"] = 5.0, ["ElectricCharge"] = 0.0 };
        var dir = Path.Combine(TestTemp.Root, "periapsis-513-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "separator.craft");
        File.WriteAllText(craftPath, separatorCfg is null ? Craft : Craft.Replace("test_separator", partName.Replace('_', '.')));
        var s = DemoFreePlaySession.Create(
            bodyId: 2,
            altitudeAboveSurface: DemoFreePlaySession.DefaultAltitudeMetres,
            bodiesConfigText: BodyText,
            spawnOnPad: spawnOnPad,
            elevationSampler: null,
            externalCraftPath: craftPath,
            externalPartCatalogue: catalogue,
            externalResourceDensities: densities,
            physicsConfig: DemoFreePlayRotationTests.MinimalPhysics());
        s.GameMode = GameModeRules.Career;
        s.Difficulty = DifficultyPresets.ForMode(GameModeRules.Career);
        s.ContractCatalogue = ContractsCatalogue.FromText(ContractFixture.CatalogueText, ContractFixture.AgentsText);
        var state = new CareerState { Funds = 50_000 };
        s.Funds = new FundsAccount(state, () => s.Difficulty);
        s.BindContracts(state, 5, null);
        for (var i = 0; i < 10; i++)
            s.Step(0.02);
        return (s, state);
    }

    private static Contract AcceptTest(DemoFreePlaySession s, string partName, ContractSituation situation, List<ParamConstraint>? constraints = null)
    {
        var contract = new Contract
        {
            Id = 900,
            TypeName = ContractTypes.Test,
            State = ContractState.Active,
            Body = "Earth",
        };
        contract.Parameters.Add(new ContractParameter
        {
            Id = 1,
            Kind = ParameterKind.TestPart,
            Body = "Earth",
            PartName = partName,
            TestSituation = situation,
            UseStaging = true,
            Constraints = constraints ?? new List<ParamConstraint>(),
        });
        s.Contracts!.Book.Contracts.Add(contract);
        return contract;
    }

    private static void StageOnce(DemoFreePlaySession s)
    {
        s.SetControls(s.CurrentControls with { Throttle = 0, StageRequested = true });
        s.Step(0.02);
        s.SetControls(s.CurrentControls with { StageRequested = false });
        for (var i = 0; i < 100; i++)
            s.Step(0.02);
    }

    [Fact]
    public void A_stack_separator_test_staged_on_the_pad_completes()
    {
        var (s, _) = CareerPadSession(spawnOnPad: true);
        var contract = AcceptTest(s, "test_separator", ContractSituation.Landed);
        StageOnce(s);
        Assert.True(contract.State == ContractState.Completed, "state " + contract.State + ", detail " + contract.Parameters[0].Detail);
    }

    [Fact]
    public void A_stack_separator_test_staged_in_orbit_completes_and_not_when_asked_landed()
    {
        var (s, _) = CareerPadSession(spawnOnPad: false);
        var wrong = AcceptTest(s, "test_separator", ContractSituation.Landed);
        var right = AcceptTest(s, "test_separator", ContractSituation.Orbiting);
        right.Id = 901;
        StageOnce(s);
        Assert.True(wrong.State == ContractState.Active, "landed test must not count in orbit");
        Assert.True(right.State == ContractState.Completed, "state " + right.State + ", detail " + right.Parameters[0].Detail);
    }

    private readonly Xunit.Abstractions.ITestOutputHelper _out;

    public PartTestStaging513Tests(Xunit.Abstractions.ITestOutputHelper output) => _out = output;

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Every_stage_tested_part_of_the_install_completes_its_landed_test_when_staged_on_the_pad()
    {
        var root = KspCorpus.InstallRootRequired;
        var failures = new List<string>();
        var tried = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "GameData", "Squad", "Parts"), "*.cfg", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            if (!Regex.IsMatch(text, @"useStaging\s*=\s*True", RegexOptions.IgnoreCase))
                continue;
            var name = PartCatalogue.FromText(text).Parts.Single().Name;
            tried++;
            try
            {
                var (s, _) = CareerPadSession(spawnOnPad: true, text, name);
                var contract = AcceptTest(s, name, ContractSituation.Landed);
                StageOnce(s);
                if (contract.State != ContractState.Completed)
                    failures.Add(name + ": " + contract.State + " / " + contract.Parameters[0].Detail);
            }
            catch (Exception ex)
            {
                failures.Add(name + ": threw " + ex.GetType().Name + " " + ex.Message);
            }
        }
        _out.WriteLine(tried + " stage-tested parts; failures: " + string.Join(" | ", failures));
        Assert.True(tried >= 50, "the install has 54");
        Assert.Empty(failures);
    }
}
