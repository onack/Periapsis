// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Data.Science;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>
/// Plan 405 (career step 05): the part-side modules of data collection, with denominators (<c>docs/33-science-data.md</c> sections 9 to 11).
/// Install-backed tests return early without an install (<see cref="KspCorpus"/>).
/// </summary>
public class Science405Tests
{
    private readonly ITestOutputHelper _out;

    public Science405Tests(ITestOutputHelper output) => _out = output;

    private const string Part = """
        PART
        {
            name = demo
            MODULE
            {
                name = ModuleScienceContainer
                reviewActionName = #autoLOC_1
                evaOnlyStorage = True
                storageRange = 1.3
                canTransferInVessel = True
            }
            MODULE
            {
                name = ModuleDataTransmitter
                antennaType = DIRECT
                packetInterval = 0.6
                packetSize = 2
                packetResourceCost = 12.0
                requiredResource = ElectricCharge
                antennaPower = 500000
            }
            MODULE
            {
                name = ModuleScienceLab
                containerModuleIndex = 0
                dataStorage = 750
                crewsRequired = 1
                RESOURCE_PROCESS
                {
                    name = ElectricCharge
                    amount = 10
                }
            }
            MODULE
            {
                name = ModuleScienceConverter
                dataProcessingMultiplier = 0.5
                scientistBonus = 0.25
                researchTime = 7
                scienceMultiplier = 5
                scienceCap = 500
                powerRequirement = 5
            }
            MODULE
            {
                name = ModuleScienceExperiment
                experimentID = probe
                experimentActionName = #autoLOC_2
                useStaging = False
                interactionRange = 1.5
                usageReqMaskInternal = 1
                usageReqMaskExternal = 8
            }
        }
        """;

    private static PartDefinition Definition() => PartCatalogue.FromText(Part).Parts[0];

    [Fact]
    public void The_sample_modules_read_every_key_they_state_and_a_plain_part_reads_none()
    {
        // Plan 2218 merge: a part with no modules (was A_part_without_the_modules_reads_none) is checked here too.
        A_part_without_the_modules_reads_none();

        var def = Definition();
        var container = Assert.Single(ScienceStorageModules.ReadContainers(def));
        Assert.True(container.EvaOnlyStorage);
        Assert.Equal(1.3, container.StorageRange, 9);
        Assert.True(container.CanTransferInVessel);
        Assert.False(container.CanBeTransferredToInVessel);
        Assert.False(container.AllowRepeatedSubjects);
        Assert.Equal("#autoLOC_1", container.ReviewActionName);
        var antenna = Assert.Single(ScienceStorageModules.ReadTransmitters(def));
        Assert.Equal("DIRECT", antenna.AntennaType);
        Assert.Equal(2.0, antenna.PacketSizeMits, 9);
        Assert.Equal(0.6, antenna.PacketIntervalSeconds, 9);
        Assert.Equal(12.0, antenna.PacketResourceCost, 9);
        Assert.Equal(500000, antenna.AntennaPower, 6);
        var lab = ScienceStorageModules.ReadLab(def)!;
        Assert.Equal(750, lab.DataStorage, 9);
        Assert.Equal(1, lab.CrewsRequired);
        Assert.Equal(10.0, lab.ChargePerSecond, 9);
        var converter = ScienceStorageModules.ReadConverter(def)!;
        Assert.Equal(0.5, converter.DataProcessingMultiplier, 9);
        Assert.Equal(5.0, converter.ScienceMultiplier, 9);
        Assert.Equal(500.0, converter.ScienceCap, 9);
        var experiment = Assert.Single(ScienceExperimentModules.ReadPart(def));
        Assert.Equal("#autoLOC_2", experiment.ExperimentActionName);
        Assert.False(experiment.UseStaging);
        Assert.Equal(1.5, experiment.InteractionRange!.Value, 9);
        Assert.True(experiment.HasUsageMasks);
        Assert.True(experiment.Resettable && experiment.ResettableOnEva); // absent keys read as true
    }

    private static void A_part_without_the_modules_reads_none()
    {
        var def = PartCatalogue.FromText("PART\n{\n name = plain\n}\n").Parts[0];
        Assert.Empty(ScienceStorageModules.ReadContainers(def));
        Assert.Empty(ScienceStorageModules.ReadTransmitters(def));
        Assert.Null(ScienceStorageModules.ReadLab(def));
        Assert.Null(ScienceStorageModules.ReadConverter(def));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Install_the_data_holding_and_moving_modules_census()
    {
        var root = KspCorpus.InstallRootRequired;
        var parts = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts")).Item1.Parts.ToList();
        var containers = parts.Select(p => (Part: p, Modules: ScienceStorageModules.ReadContainers(p))).Where(t => t.Modules.Count > 0).ToList();
        var antennas = parts.Select(p => (Part: p, Modules: ScienceStorageModules.ReadTransmitters(p))).Where(t => t.Modules.Count > 0).ToList();
        var labs = parts.Where(p => ScienceStorageModules.ReadLab(p) is not null).ToList();
        var experiments = parts.SelectMany(p => ScienceExperimentModules.ReadPart(p)).ToList();
        _out.WriteLine($"containers: {containers.Sum(c => c.Modules.Count)} modules over {containers.Count} of {parts.Count} parts; evaOnlyStorage on {containers.Sum(c => c.Modules.Count(m => m.EvaOnlyStorage))}; "
            + $"transfer keys on {containers.Sum(c => c.Modules.Count(m => m.CanTransferInVessel || m.CanBeTransferredToInVessel))}; repeated subjects allowed on {containers.Sum(c => c.Modules.Count(m => m.AllowRepeatedSubjects))}");
        _out.WriteLine($"antennas: {antennas.Sum(c => c.Modules.Count)} modules over {antennas.Count} parts; types {string.Join(", ", antennas.SelectMany(a => a.Modules).GroupBy(m => m.AntennaType).Select(g => g.Key + " " + g.Count()))}");
        _out.WriteLine($"labs: {labs.Count}; experiment modules {experiments.Count}: useStaging on {experiments.Count(m => m.UseStaging)}, usage masks stated on {experiments.Count(m => m.HasUsageMasks)}, "
            + $"resettable stated false on {experiments.Count(m => !m.Resettable)}, rerunnable on {experiments.Count(m => m.Rerunnable)}");
        // Base game (Squad/Parts, 358 parts): 25 containers on 25 parts (21 evaOnlyStorage, 5 with a transfer key, 5 allowing repeated subjects), 36 antennas on 36 parts
        // (25 internal, 6 relay, 5 direct), one lab, 36 experiment modules (none uses staging, 24 state usage masks, 1 states resettable = false, 34 rerunnable).
        Assert.Equal(25, containers.Sum(c => c.Modules.Count));
        Assert.Equal(25, containers.Count);
        Assert.Equal(21, containers.Sum(c => c.Modules.Count(m => m.EvaOnlyStorage)));
        Assert.Equal(5, containers.Sum(c => c.Modules.Count(m => m.CanTransferInVessel || m.CanBeTransferredToInVessel)));
        Assert.Equal(5, containers.Sum(c => c.Modules.Count(m => m.AllowRepeatedSubjects)));
        Assert.Equal(36, antennas.Sum(c => c.Modules.Count));
        Assert.Equal(25, antennas.SelectMany(a => a.Modules).Count(m => m.AntennaType == "INTERNAL"));
        Assert.All(antennas.SelectMany(a => a.Modules), m => Assert.True(m.PacketSizeMits > 0 && m.PacketIntervalSeconds > 0 && m.PacketResourceCost > 0 && m.RequiredResource == "ElectricCharge"));
        Assert.Single(labs);
        var lab = ScienceStorageModules.ReadLab(labs[0])!;
        Assert.Equal(750, lab.DataStorage, 9);
        Assert.Equal(0, lab.ContainerModuleIndex);
        var converter = ScienceStorageModules.ReadConverter(labs[0])!;
        Assert.Equal(7.0, converter.ResearchTime, 9);
        Assert.Equal(0.5, converter.DataProcessingMultiplier, 9);
        Assert.Equal(36, experiments.Count);
        Assert.Equal(0, experiments.Count(m => m.UseStaging)); // no experiment sits in a stage
        Assert.Equal(24, experiments.Count(m => m.HasUsageMasks));
        Assert.Equal(1, experiments.Count(m => !m.Resettable));
        Assert.Equal(34, experiments.Count(m => m.Rerunnable));
    }
}
