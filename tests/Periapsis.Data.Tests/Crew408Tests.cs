// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Crew;
using Periapsis.Data.Parts;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 408 (career step 11): the install's crew traits and the stability-assist parts, with denominators (<c>docs/35-crew-experience.md</c>). Install-backed tests return early without an install.</summary>
public class Crew408Tests
{
    private readonly ITestOutputHelper _out;

    public Crew408Tests(ITestOutputHelper output) => _out = output;

    private const string Sample = """
        EXPERIENCE_TRAIT
        {
            name = Pilot
            title = #autoLOC_500101 //#autoLOC_500101 = Pilot
            EFFECT
            {
                name = GeeForceTolerance
                modifiers = 1.3, 1.45, 1.6, 1.85, 2.0
            }
            EFFECT
            {
                name = EVAChuteSkill
                level = 0
            }
            EFFECT
            {
                name = AutopilotSkill
            }
        }
        """;

    [Fact]
    public void Sample_trait_reads_modifiers_levels_and_bare_effects()
    {
        var catalogue = TraitCatalogue.FromText(Sample);
        Assert.Empty(catalogue.Problems);
        var pilot = catalogue.Find("Pilot")!;
        Assert.Equal("#autoLOC_500101", pilot.TitleKey);
        Assert.Equal(new[] { 1.3, 1.45, 1.6, 1.85, 2.0 }, pilot.Find("GeeForceTolerance")!.Modifiers);
        Assert.Equal(0, pilot.Find("EVAChuteSkill")!.Level);
        Assert.Null(pilot.Find("AutopilotSkill")!.Level);
        Assert.Empty(pilot.Find("AutopilotSkill")!.Modifiers);
        Assert.Null(catalogue.Find("Nobody"));
    }

    [Fact]
    public void Sas_service_level_reads_the_module_key_and_defaults_to_zero()
    {
        var sasCatalogue = PartCatalogue.FromText("""
            PART
            {
                name = coreA
                module = Part
                MODULE
                {
                    name = ModuleSAS
                    SASServiceLevel = 3
                }
            }
            PART
            {
                name = coreB
                module = Part
                MODULE
                {
                    name = ModuleSAS
                }
            }
            PART
            {
                name = plain
                module = Part
                MODULE
                {
                    name = ModuleCommand
                }
            }
            """);
        var levels = SasServiceData.BuildByPartName(sasCatalogue.Parts);
        Assert.Equal(3, levels["coreA"]);
        Assert.Equal(0, levels["coreB"]);
        Assert.DoesNotContain("plain", levels.Keys);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_traits_are_the_four_with_the_stated_levels_and_modifier_lists()
    {
        var root = KspCorpus.InstallRootRequired;
        var catalogue = TraitCatalogue.FromInstall(root);
        _out.WriteLine($"{catalogue.All.Count} traits, problems: {catalogue.Problems.Count}");
        Assert.Empty(catalogue.Problems);
        Assert.Equal(new[] { "Pilot", "Engineer", "Scientist", "Tourist" }, catalogue.All.Select(t => t.Name).ToArray());
        Assert.Equal(0, catalogue.Find("Pilot")!.Find("EVAChuteSkill")!.Level);
        Assert.Equal(1, catalogue.Find("Engineer")!.Find("EVAChuteSkill")!.Level);
        Assert.Equal(1, catalogue.Find("Scientist")!.Find("EVAChuteSkill")!.Level);
        Assert.Null(catalogue.Find("Tourist")!.Find("EVAChuteSkill"));
        Assert.Equal(new[] { 1.05, 1.1, 1.15, 1.2, 1.25 }, catalogue.Find("Scientist")!.Find("VesselScienceReturn")!.Modifiers);
        Assert.Equal(new[] { 1.3, 1.45, 1.6, 1.85, 2.0 }, catalogue.Find("Pilot")!.Find("GeeForceTolerance")!.Modifiers);
        Assert.NotNull(catalogue.Find("Engineer")!.Find("RepairSkill"));
        Assert.Null(catalogue.Find("Engineer")!.Find("RepairSkill")!.Level);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_sas_parts_carry_service_levels_one_to_three()
    {
        var root = KspCorpus.InstallRootRequired;
        var (catalogue, _) = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData"));
        var levels = SasServiceData.BuildByPartName(catalogue.Parts);
        _out.WriteLine($"{levels.Count} parts with ModuleSAS of {catalogue.Parts.Count}; levels: " + string.Join(", ", levels.GroupBy(l => l.Value).OrderBy(g => g.Key).Select(g => $"{g.Key}: {g.Count()}")));
        Assert.True(levels.Count >= 10);
        Assert.Equal(3, levels["probeStackLarge"]);
        Assert.Equal(1, levels["probeCoreHex"]);
        Assert.Equal(0, levels["probeCoreCube"]);
        Assert.InRange(levels.Values.Max(), 3, 3);
    }
}
