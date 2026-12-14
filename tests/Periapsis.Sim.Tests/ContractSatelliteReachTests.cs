// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Sim.Contracts;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2355 slice A: a satellite contract's highest orbit is the share of the home body's sphere of influence that the
/// prestige's AltitudeDifficulty allows (the realism pack's reading, [P]), not a fixed fraction of the body radius. A stock-sized body
/// and a body ten times the stock size (the realism pack's home body: radius 6,371 km, atmosphere 140 km, sphere of influence 924,000 km).
/// </summary>
public class ContractSatelliteReachTests
{
    private const double StockRadius = 600_000;
    private const double StockAtmosphere = 70_000;
    private const double StockSoi = 84_159_286;
    private const double BigRadius = 6_371_000;
    private const double BigAtmosphere = 140_000;
    private const double BigSoi = 924_000_000;

    private static ContractBodyInfo Home(double radius, double atmosphereTop, double soi) =>
        new("Home", true, false, true, true, radius, atmosphereTop, soi, 1.0);

    private static ContractWorldInfo World(ContractBodyInfo home) =>
        new(new[] { home }, Array.Empty<ContractTestPart>(), name => true, name => name, null);

    private static ContractBook Book()
    {
        var book = new ContractBook();
        book.Milestones.AddRange(new[] { "Launch", "Space", "Orbit:Home" });
        return book;
    }

    /// <summary>The fixture catalogue with a Satellite block carrying the given altitude difficulty for every prestige.</summary>
    private static ContractGenerator Generator(double difficulty)
    {
        var diff = difficulty.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var block = """
            Satellite
            {
                MaximumExistent = 9999
                TrivialAltitudeDifficulty = DIFF
                SignificantAltitudeDifficulty = DIFF
                ExceptionalAltitudeDifficulty = DIFF
                Expiration
                {
                    MinimumExpireDays = 1
                    MaximumExpireDays = 2
                    DeadlineDays = 10
                }
                Funds
                {
                    BaseAdvance = 1000
                    BaseReward = 2000
                    BaseFailure = 0
                }
                Science
                {
                    BaseReward = 0
                }
                Reputation
                {
                    BaseReward = 6
                    BaseFailure = 3
                }
            }
            """.Replace("DIFF", diff);
        var text = ContractFixture426.CatalogueText.Replace("AverageAvailableContracts = 3", "AverageAvailableContracts = 3\n" + block);
        return new ContractGenerator(new ContractTuning(ContractsCatalogue.FromText(text, "")) { DaySeconds = 100.0 });
    }

    /// <summary>The periapsis (m) of every satellite offer of the given prestige over a fixed set of seeds.</summary>
    private static List<double> Periapses(ContractGenerator generator, ContractBodyInfo home, ContractPrestige prestige, int draws)
    {
        var book = Book();
        var world = World(home);
        var result = new List<double>();
        for (var salt = 0; salt < draws; salt++)
        {
            if (generator.TryMake(book, world, ContractTypes.Satellite, new ContractRandom(11, 3, salt), 0.0, 1.0) is { } c && c.Prestige == prestige)
                result.Add(c.Parameters.Single().PeriapsisAltitude ?? double.NaN);
        }
        return result;
    }

    [Fact]
    public void Stock_body_trivial_satellite_periapsis_stays_above_the_atmosphere_and_below_the_sphere_share()
    {
        var home = Home(StockRadius, StockAtmosphere, StockSoi);
        var min = StockAtmosphere + 0.1 * StockRadius;
        var max = min + 0.2 * (StockSoi - min);
        var made = Periapses(Generator(0.2), home, ContractPrestige.Trivial, 400);
        Assert.NotEmpty(made);
        Assert.All(made, p => Assert.True(p >= min - 1.0 && p <= max + 1.0, $"periapsis {p} outside [{min}, {max}]"));
    }

    [Fact]
    public void Ten_times_body_trivial_satellite_orbits_stay_within_the_pack_reach_and_above_the_atmosphere()
    {
        var home = Home(BigRadius, BigAtmosphere, BigSoi);
        var min = BigAtmosphere + 0.1 * BigRadius;
        var max = min + 0.009 * (BigSoi - min);
        var made = Periapses(Generator(0.009), home, ContractPrestige.Trivial, 400);
        Assert.NotEmpty(made);
        Assert.All(made, p => Assert.True(p >= min - 1.0 && p <= max + 1.0, $"periapsis {p} outside [{min}, {max}]"));
    }

    [Fact]
    public void Ten_times_body_exceptional_satellite_reaches_past_the_old_three_radius_cap_with_the_pack_share()
    {
        // Fails on main: the 3 R cap held every satellite below 19,113 km whatever the difficulty said.
        var home = Home(BigRadius, BigAtmosphere, BigSoi);
        var made = Periapses(Generator(0.6), home, ContractPrestige.Exceptional, 800);
        Assert.NotEmpty(made);
        Assert.Contains(made, p => p > 3.0 * BigRadius);
        var min = BigAtmosphere + 0.1 * BigRadius;
        Assert.All(made, p => Assert.True(p >= min - 1.0 && p <= min + 0.6 * (BigSoi - min) + 1.0));
    }
}
