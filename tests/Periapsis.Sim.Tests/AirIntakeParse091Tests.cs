// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Craft;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 091 Block 1: <c>ModuleResourceIntake</c> and the jet keys of the stock engine module parse.
/// Expected numbers are the cfg values from <c>analysis-tools/intakecensus.py</c> (independent truth).
/// </summary>
public class AirIntakeParse091Tests
{
    private readonly ITestOutputHelper _out;
    public AirIntakeParse091Tests(ITestOutputHelper o) => _out = o;

    private const double Eps = 1e-9;

    [Fact]
    public void IntakeSpec_shock_cone_has_area_speed_and_no_mach_curve()
    {
        var def = PartDefinition.Parse(@"
PART
{
    name = shockConeIntake
    mass = 0.01
    MODULE
    {
        name = ModuleResourceIntake
        resourceName = IntakeAir
        checkForOxygen = true
        area = 0.0075
        intakeSpeed = 5
        intakeTransformName = Intake
    }
}");
        Assert.True(IntakeSpec.TryParse(def, out var spec));
        Assert.NotNull(spec);
        Assert.Equal("IntakeAir", spec.ResourceName);
        Assert.Equal(0.0075, spec.Area, Eps);
        Assert.Equal(5.0, spec.IntakeSpeed, Eps);
        Assert.Null(spec.MachCurve);
    }

    [Fact]
    public void IntakeSpec_circular_intake_reads_mach_curve()
    {
        var def = PartDefinition.Parse(@"
PART
{
    name = CircularIntake
    mass = 0.01
    MODULE
    {
        name = ModuleResourceIntake
        resourceName = IntakeAir
        area = 0.0075
        intakeSpeed = 10
        machCurve
        {
            key = 0 1
            key = 1.5 0.9
            key = 3 0.5
        }
    }
}");
        Assert.True(IntakeSpec.TryParse(def, out var spec));
        Assert.NotNull(spec);
        Assert.NotNull(spec.MachCurve);
        Assert.Equal(0.9, spec.MachCurve.Evaluate(1.5), Eps);
        Assert.Equal(1.0, spec.MachCurve.Evaluate(0), Eps);
    }

    [Fact]
    public void IntakeSpec_resource_name_defaults_to_intake_air_and_a_part_without_the_module_returns_false()
    {
        var def = PartDefinition.Parse(@"
PART
{
    name = bareIntake
    MODULE
    {
        name = ModuleResourceIntake
        area = 0.01
        intakeSpeed = 20
    }
}");
        Assert.True(IntakeSpec.TryParse(def, out var spec));
        Assert.Equal("IntakeAir", spec!.ResourceName);

        var plain = PartDefinition.Parse(@"
PART
{
    name = plainPart
    MODULE
    {
        name = ModuleJettison
    }
}");
        Assert.False(IntakeSpec.TryParse(plain, out var none));
        Assert.Null(none);
    }

    [Fact]
    public void StockEngine_turbofan_reads_vel_and_atm_curves_and_ignore_for_isp()
    {
        var def = PartDefinition.Parse(@"
PART
{
    name = turboFanEngine
    mass = 2.5
    MODULE
    {
        name = ModuleEnginesFX
        maxThrust = 130
        useVelCurve = True
        useAtmCurve = True
        atmChangeFlow = True
        engineType = Turbine
        PROPELLANT
        {
            name = LiquidFuel
            ratio = 1
        }
        PROPELLANT
        {
            name = IntakeAir
            ratio = 8
            ignoreForIsp = True
        }
        atmosphereCurve
        {
            key = 0 4000
        }
        velCurve
        {
            key = 0 1
            key = 0.72 1.716
            key = 2.4 0.6
        }
        atmCurve
        {
            key = 0 0
            key = 0.16 0.5
            key = 1 1
        }
    }
}");
        Assert.True(DemoEngineModule.TryParseStockEngine(def, out var spec));
        Assert.NotNull(spec);
        Assert.True(spec.UseVelCurve);
        Assert.True(spec.UseAtmCurve);
        Assert.NotNull(spec.VelCurve);
        Assert.NotNull(spec.AtmCurve);
        Assert.Equal(1.716, spec.VelCurve.Evaluate(0.72), Eps);
        Assert.Equal(0.5, spec.AtmCurve.Evaluate(0.16), Eps);

        Assert.Equal(2, spec.Propellants.Count);
        Assert.Equal("LiquidFuel", spec.Propellants[0].Name);
        Assert.False(spec.Propellants[0].IgnoreForIsp);
        Assert.Equal("IntakeAir", spec.Propellants[1].Name);
        Assert.Equal(8.0, spec.Propellants[1].Ratio, Eps);
        Assert.True(spec.Propellants[1].IgnoreForIsp);
    }

    [Fact]
    public void StockEngine_lowercase_true_and_four_field_keys_parse_and_a_rocket_has_no_jet_keys()
    {
        var def = PartDefinition.Parse(@"
PART
{
    name = jetLike
    MODULE
    {
        name = ModuleEngines
        maxThrust = 100
        useVelCurve = true
        velCurve
        {
            key = 0 0.5 0 0
            key = 1 1 0 0
        }
        PROPELLANT
        {
            name = IntakeAir
            ratio = 3
            ignoreForIsp = true
        }
    }
}");
        Assert.True(DemoEngineModule.TryParseStockEngine(def, out var jet));
        Assert.True(jet!.UseVelCurve);
        Assert.False(jet.UseAtmCurve);
        Assert.Null(jet.AtmCurve);
        Assert.Equal(0.5, jet.VelCurve!.Evaluate(0), Eps);
        Assert.True(jet.Propellants[0].IgnoreForIsp);

        var rocketDef = PartDefinition.Parse(@"
PART
{
    name = rocketEngine
    MODULE
    {
        name = ModuleEngines
        maxThrust = 215
        atmosphereCurve
        {
            key = 0 345
            key = 1 290
        }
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
    }
}");
        Assert.True(DemoEngineModule.TryParseStockEngine(rocketDef, out var spec));
        Assert.Null(spec!.VelCurve);
        Assert.Null(spec.AtmCurve);
        Assert.False(spec.UseVelCurve);
        Assert.False(spec.UseAtmCurve);
        Assert.All(spec.Propellants, p => Assert.False(p.IgnoreForIsp));
        Assert.Equal(345.0, spec.VacuumIspSeconds, Eps);
        Assert.Equal(290.0, spec.SeaLevelIspSeconds, Eps);
    }

    /// <summary>
    /// Corpus, over all of GameData (two of the 12 intakes sit in an expansion folder that the game's
    /// <c>Squad/Parts</c> catalogue does not load): 12/12 live parts with <c>ModuleResourceIntake</c> parse, and
    /// 7/7 engine modules with an <c>IntakeAir</c> propellant parse with both curves, both flags, and <c>ignoreForIsp</c> on IntakeAir.
    /// Denominators come from scanning the raw part nodes, not from the parser under test.
    /// </summary>
    [Trait("Tier", "Install")]
    [InstallFact]
    public void Corpus_every_intake_and_every_jet_module_parses()
    {
        var root = KspCorpus.InstallRootRequired;
        var gameDataPath = Path.Combine(root, "GameData");
        Assert.True(Directory.Exists(gameDataPath), "missing in the install: " + gameDataPath);

        var (catalogue, _) = InstallCache.PartCatalogueFrom(gameDataPath);

        int intakeDenominator = 0, intakeParsed = 0, jetDenominator = 0, jetParsed = 0;
        foreach (var part in catalogue.ListedParts)
        {
            foreach (var module in part.SourceNode.Nodes)
            {
                if (module.Name != "MODULE" || module.GetValues("name") is not { Count: > 0 } names)
                    continue;
                var moduleName = names[0].Trim();

                if (moduleName == IntakeSpec.ModuleName)
                {
                    intakeDenominator++;
                    if (IntakeSpec.TryParse(part, out var intake) && intake!.ResourceName == "IntakeAir"
                        && intake.Area > 0 && intake.IntakeSpeed > 0)
                        intakeParsed++;
                    else
                        _out.WriteLine($"intake not parsed: {part.Name}");
                }

                if ((moduleName == "ModuleEngines" || moduleName == "ModuleEnginesFX")
                    && module.Nodes.Any(n => n.Name == "PROPELLANT" && n.GetValues("name") is { Count: > 0 } pn
                                             && pn[0].Trim() == "IntakeAir"))
                {
                    jetDenominator++;
                    if (DemoEngineModule.TryParseStockEngine(part, out var spec) && spec is not null
                        && spec.VelCurve is not null && spec.AtmCurve is not null
                        && spec.UseVelCurve && spec.UseAtmCurve
                        && spec.Propellants.Any(p => p.Name == "IntakeAir" && p.IgnoreForIsp))
                        jetParsed++;
                    else
                        _out.WriteLine($"jet not parsed: {part.Name}");
                }
            }
        }

        _out.WriteLine($"ModuleResourceIntake: {intakeParsed} of {intakeDenominator} parsed");
        _out.WriteLine($"IntakeAir engine modules: {jetParsed} of {jetDenominator} parsed");
        Assert.Equal(12, intakeDenominator);
        Assert.Equal(intakeDenominator, intakeParsed);
        Assert.Equal(7, jetDenominator);
        Assert.Equal(jetDenominator, jetParsed);
    }
}
