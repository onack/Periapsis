// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Scene;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Science;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 793: the place of a field-research contract (a biome and a situation) and the raster of the cells that satisfy it.</summary>
public class ContractAreaTests
{
    private readonly ITestOutputHelper _out;
    public ContractAreaTests(ITestOutputHelper o) => _out = o;

    private static Contract Research(string? biome, ScienceSituation situation, ParameterState state = ParameterState.Incomplete) => new()
    {
        Body = "Home",
        State = ContractState.Offered,
        Parameters =
        {
            new ContractParameter { Id = 1, Kind = ParameterKind.ResearchSubject, Body = "Home", BiomeName = biome, SiteName = ContractGenerator.ResearchSituationWords(situation), State = state },
        },
    };

    [Theory]
    [InlineData(ScienceSituation.Splashed, ContractAreaSituation.Splashed)]
    [InlineData(ScienceSituation.Landed, ContractAreaSituation.Landed)]
    [InlineData(ScienceSituation.FlyingLow, ContractAreaSituation.Any)]
    public void A_research_line_with_a_biome_has_a_place(ScienceSituation situation, ContractAreaSituation expected)
    {
        var area = ContractArea.Of(Research("Deserts", situation));
        Assert.NotNull(area);
        Assert.Equal(new ContractArea("Home", "Deserts", expected), area);
    }

    [Fact]
    public void A_contract_with_a_place_is_offered_in_the_station_and_one_without_is_not_and_no_biome_or_a_finished_line_means_no_place()
    {
        Assert.True(MissionControlModel.HasWaypoints(Research("Deserts", ScienceSituation.Splashed)));
        Assert.False(MissionControlModel.HasWaypoints(Research(null, ScienceSituation.Splashed)));

        // Merged from No_biome_or_a_finished_line_means_no_place.
        Assert.Null(ContractArea.Of(Research(null, ScienceSituation.Splashed)));
        Assert.Null(ContractArea.Of(Research("Deserts", ScienceSituation.Splashed, ParameterState.Complete)));
        Assert.Null(ContractArea.Of(new Contract { Body = "Home" }));
    }

    [Fact]
    public void A_line_of_any_kind_with_a_biome_has_a_place_and_survey_waypoints_are_discs()
    {
        var line = new Contract { Body = "Home", Parameters = { new ContractParameter { Id = 1, Kind = ParameterKind.ReachSituation, Goal = SituationGoal.Landed, BiomeName = "Deserts" } } };
        Assert.Equal(new ContractArea("Home", "Deserts", ContractAreaSituation.Landed), ContractArea.Of(line));

        var survey = new Contract
        {
            Body = "Home",
            Parameters =
            {
                new ContractParameter { Id = 1, Kind = ParameterKind.SurveyPoint, Latitude = 1.0, Longitude = 2.0, RangeMetres = 500.0 },
                new ContractParameter { Id = 2, Kind = ParameterKind.SurveyPoint, Latitude = 3.0, Longitude = 4.0, RangeMetres = 500.0, State = ParameterState.Complete },
            },
        };
        var place = ContractArea.Of(survey);
        Assert.NotNull(place);
        Assert.Single(place!.Discs!);
        Assert.Equal(place, ContractArea.Of(survey));
        Assert.Equal(place.GetHashCode(), ContractArea.Of(survey)!.GetHashCode());
        Assert.Equal("Survey sites (1)", place.Describe());
        Assert.True(ContractAreaMap.BuildDiscs(place, 600_000.0)!.CellCount >= 1);

        // Merged from The_place_reads_in_words.
        Assert.Equal("Splashed down in Deserts", new ContractArea("Home", "Deserts", ContractAreaSituation.Splashed).Describe());
        Assert.Equal("Landed in Deserts", new ContractArea("Home", "Deserts", ContractAreaSituation.Landed).Describe());
        Assert.Equal("Deserts", new ContractArea("Home", "Deserts", ContractAreaSituation.Any).Describe());
    }

    private static readonly Lazy<BodyElevationCatalog?> Shared = new(() => BodyElevationCatalog.Load(Periapsis.Data.Tests.KspCorpus.InstallRoot!));

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Splashed_and_landed_cells_of_the_deserts_add_up_to_the_biome()
    {
        var catalogue = Shared.Value!;
        var biomes = new BiomeLookup(catalogue.Biomes!, null);
        const int home = 5;
        ContractAreaMap Build(ContractAreaSituation s) => ContractAreaMap.Build(catalogue.Sampler, biomes, home, new ContractArea("Home", "Deserts", s), 1024)!;
        var wet = Build(ContractAreaSituation.Splashed);
        var dry = Build(ContractAreaSituation.Landed);
        var all = Build(ContractAreaSituation.Any);
        _out.WriteLine($"1024 x 512 texels: splashed {wet.CellCount}, landed {dry.CellCount}, whole biome {all.CellCount}");
        Assert.True(all.CellCount > 0);
        Assert.Equal(all.CellCount, wet.CellCount + dry.CellCount);
        Assert.True(dry.CellCount > wet.CellCount);
        Assert.Null(ContractAreaMap.Build(catalogue.Sampler, biomes, home, new ContractArea("Home", "No such biome", ContractAreaSituation.Any), 256));
        var rgba = wet.ToRgba();
        var drawn = 0;
        for (var i = 3; i < rgba.Length; i += 4)
            drawn += rgba[i] > 0 ? 1 : 0;
        Assert.True(drawn >= wet.CellCount); // the drawing grows each cell, so it is never less than the exact cells
        for (var y = 0; y < wet.Height; y++)
            for (var x = 0; x < wet.Width; x++)
                if (wet.Covers(x, y))
                    Assert.True(rgba[(y * wet.Width + x) * 4 + 3] > 0);
    }
}
