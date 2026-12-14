// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Sim.Contracts;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2355 slice B: the survey and field-research distances are shares of the home body's radius. On the stock 600 km home they are the
/// stock metres (30 km, 300 km, 15 km, 1,200 km); on a body ten times the size they scale with it.
/// </summary>
public class ContractDistanceScaleTests
{
    private static ContractTuning Tuning(double homeRadiusMetres)
    {
        var tuning = new ContractTuning(ContractsCatalogue.FromText(ContractFixture426.CatalogueText, ""));
        tuning.HomeRadiusMetres = homeRadiusMetres;
        return tuning;
    }

    [Fact]
    public void On_the_stock_home_the_four_distances_are_the_stock_metres()
    {
        var t = Tuning(600_000.0);
        Assert.Equal(30_000.0, t.SurveyPreciseMinMetres, 9);
        Assert.Equal(300_000.0, t.SurveyPreciseFullMetres, 9);
        Assert.Equal(15_000.0, t.FieldResearchTravelNearMetres, 9);
        Assert.Equal(1_200_000.0, t.FieldResearchTravelFarMetres, 9);
    }

    [Fact]
    public void On_a_body_ten_times_the_stock_size_the_distances_scale_with_its_radius()
    {
        var stock = Tuning(600_000.0);
        var big = Tuning(6_371_000.0);
        var ratio = 6_371_000.0 / 600_000.0;
        Assert.Equal(stock.SurveyPreciseMinMetres * ratio, big.SurveyPreciseMinMetres, 6);
        Assert.Equal(stock.SurveyPreciseFullMetres * ratio, big.SurveyPreciseFullMetres, 6);
        Assert.Equal(stock.FieldResearchTravelNearMetres * ratio, big.FieldResearchTravelNearMetres, 6);
        Assert.Equal(stock.FieldResearchTravelFarMetres * ratio, big.FieldResearchTravelFarMetres, 6);
    }

    [Fact]
    public void The_survey_precise_threshold_moves_with_the_home_radius_in_the_generator()
    {
        // A waypoint 40 km out on the stock home is precise-eligible; on the big home it is inside the 0.05 R minimum (318 km) and stays loose.
        var stock = new ContractGenerator(Tuning(600_000.0));
        var big = new ContractGenerator(Tuning(6_371_000.0));
        Assert.True(stock.PreciseRewardMultiplier(40_000.0) > Tuning(600_000.0).SurveyPreciseRewardMultiplier);
        Assert.Equal(Tuning(6_371_000.0).SurveyPreciseRewardMultiplier, big.PreciseRewardMultiplier(40_000.0), 9);
    }
}
