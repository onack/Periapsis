// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text.RegularExpressions;
using Periapsis.Data.Contracts;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.SpaceObjects;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1120: the install's comet contracts (CometDetection, CometSample), Sentinel's inclination and eccentricity variants and ARM's solar ejection. The install's numbers are in the fixture's catalogue as
/// Contracts.cfg states them; the rest is worked by hand.
/// </summary>
public class CometContractTests
{
    private const string Telescope = "SentinelModule";

    private static ContractWorldInfo World(bool telescope, params ContractComet[] comets) =>
        new ContractFixture426().BuildWorld() with { UnlockedPartHasModule = m => telescope && (m == Telescope || m == "ModuleGrappleNode"), Comets = () => comets };

    private static ContractBook Book(params string[] milestones)
    {
        var book = new ContractBook();
        book.Milestones.AddRange(milestones);
        return book;
    }

    private static ContractGenerator Generator(Func<string, string>? edit = null) =>
        new(new ContractTuning(ContractsCatalogue.FromText(edit?.Invoke(ContractFixture426.CatalogueText) ?? ContractFixture426.CatalogueText, "")) { DaySeconds = 100.0 });

    private static List<Contract> Draw(ContractGenerator generator, ContractBook book, ContractWorldInfo world, string type, int count)
    {
        var made = new List<Contract>();
        for (var salt = 0; salt < count; salt++)
        {
            if (generator.TryMake(book, world, type, new ContractRandom(7, 1, salt), 0.0, 0.5) is { } c)
                made.Add(c);
        }
        return made;
    }

    private static double Pay(Contract c) => c.Rewards.AdvanceFunds + c.Rewards.RewardFunds;

    private static Contract Active(ContractFixture426 f, Contract c, IReadOnlyList<VesselObservation>? current = null)
    {
        c.Id = f.State.Contracts!.NextId++;
        f.State.Contracts.Contracts.Add(c);
        return f.Accept(c, current);
    }

    // ---- comet detection --------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_comet_detection_needs_a_survey_telescope_asks_one_to_three_comets_by_stars_and_pays_the_installs_base_times_its_multiplier()
    {
        var generator = Generator();
        var book = Book("Launch", "Space", "Orbit:Home");
        Assert.Empty(Draw(generator, book, World(telescope: false), ContractTypes.CometDetection, 40));
        var made = Draw(generator, book, World(telescope: true), ContractTypes.CometDetection, 200);
        Assert.NotEmpty(made);
        Assert.Equal(3, made.Select(c => c.Prestige).Distinct().Count());
        var multiplier = new Dictionary<ContractPrestige, double> { [ContractPrestige.Trivial] = 1, [ContractPrestige.Significant] = 2, [ContractPrestige.Exceptional] = 3 };
        Assert.All(made, c =>
        {
            var p = c.Parameters.Single();
            Assert.Equal(ParameterKind.MapComets, p.Kind);
            Assert.Equal(1 + (int)c.Prestige, p.Count);
            Assert.Equal(ContractTextKeys.CometDetectTitle, c.TitleKey);
            Assert.Equal(44_000.0 * multiplier[c.Prestige], Pay(c), 0);
        });
    }

    [Fact]
    public void Found_comets_complete_a_comet_detection_and_asteroids_do_not_count_for_it_nor_comets_for_a_mapping_contract()
    {
        var f = new ContractFixture426().WithProgress("Launch", "Space", "Orbit:Home");
        var world = World(telescope: true);
        f.Engine.World = () => world;
        var detect = Draw(f.Engine.Generator, f.State.Contracts!, world, ContractTypes.CometDetection, 100).First(c => c.Prestige == ContractPrestige.Significant);
        Active(f, detect);
        f.Engine.OnObjectsMapped(new[] { new MappedObject(2, false, 1.0, 0.1), new MappedObject(2, false, 1.0, 0.1) }, 10.0);
        Assert.Equal(0, detect.Parameters[0].Mapped);
        f.Engine.OnObjectsMapped(new[] { new MappedObject(5, true, 30.0, 0.9) }, 20.0);
        Assert.Equal(1, detect.Parameters[0].Mapped);
        Assert.Equal(ContractState.Active, detect.State);
        f.Engine.OnObjectsMapped(new[] { new MappedObject(6, true, 30.0, 0.9) }, 30.0);
        Assert.Equal(ContractState.Completed, detect.State);

        var f2 = new ContractFixture426().WithProgress("Launch", "Space", "Orbit:Home");
        f2.Engine.World = () => world;
        var scan = Draw(f2.Engine.Generator, f2.State.Contracts!, world, ContractTypes.Sentinel, 100).First(c => c.Parameters[0].RockClass is null && c.Parameters[0].MinInclination is null && c.Parameters[0].MinEccentricity is null);
        Active(f2, scan);
        f2.Engine.OnObjectsMapped(new[] { new MappedObject(5, true, 30.0, 0.9) }, 10.0);
        Assert.Equal(0, scan.Parameters[0].Mapped);
    }

    // ---- comet sample ------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_comet_sample_is_offered_for_a_known_comet_at_the_stars_of_its_orbit_and_pays_the_installs_base_times_the_tier()
    {
        var generator = Generator();
        var book = Book("Launch", "Space", "Orbit:Home");
        Assert.Empty(Draw(generator, book, World(telescope: true), ContractTypes.CometSample, 40));
        var comets = new[] { new ContractComet("Comet A", "short"), new ContractComet("Comet B", "intermediate"), new ContractComet("Comet C", "interstellar") };
        var made = Draw(generator, book, World(telescope: false, comets), ContractTypes.CometSample, 200);
        Assert.Equal(3, made.Select(c => c.Parameters[0].CometType).Distinct().Count());
        Assert.All(made, c =>
        {
            var p = c.Parameters.Single();
            Assert.Equal(ParameterKind.SampleComet, p.Kind);
            Assert.Equal(ContractGenerator.CometSamplePrestige(p.CometType!), c.Prestige);
            Assert.Equal(175_000.0 * (c.Prestige == ContractPrestige.Exceptional ? 2.0 : 1.0), Pay(c), 0);
            Assert.Equal(new List<string> { comets.Single(x => x.Type == p.CometType).Name }, c.TitleArgs);
        });
        // Before an orbit of home only the easy star level is allowed: only the short period comet is offered.
        var early = Draw(generator, Book("Launch"), World(telescope: false, comets), ContractTypes.CometSample, 100);
        Assert.All(early, c => Assert.Equal("short", c.Parameters[0].CometType));
    }

    [Fact]
    public void A_sample_of_a_comet_of_the_asked_orbit_type_completes_it_and_a_sample_of_another_type_or_an_asteroid_does_not()
    {
        var f = new ContractFixture426().WithProgress("Launch", "Space", "Orbit:Home");
        var world = World(telescope: false, new ContractComet("Comet A", "short"));
        f.Engine.World = () => world;
        var offer = Draw(f.Engine.Generator, f.State.Contracts!, world, ContractTypes.CometSample, 20).First();
        // The contract names its comet (merged from A_comet_sample_contract_names_its_comet_and_only_a_sample_of_that_comet_completes_it).
        Assert.Equal("Comet A", offer.Parameters.Single().CometName);
        Active(f, offer);
        f.Engine.OnScience("Sun", null, 10.0, "asteroidSample@SunSpace", "asteroidSample");
        f.Engine.OnScience("Sun", null, 11.0, "cometSample_long@SunSpace", CometRules.SampleExperimentId("long"));
        Assert.Equal(ContractState.Active, offer.State);
        var shortId = CometRules.SampleExperimentId("short");
        f.Engine.OnScience("Sun", null, 11.5, "cometSample_short@SunSpace", shortId, 0.0, "Comet B");
        Assert.Equal(ContractState.Active, offer.State);
        f.Engine.OnScience("Sun", null, 12.0, "cometSample_short@SunSpace", shortId);
        Assert.Equal(ContractState.Completed, offer.State);
    }

    [Fact]
    public void A_sample_result_keeps_the_name_of_the_object_it_came_from_through_the_part_state_text()
    {
        var data = new Periapsis.Sim.Science.ScienceData("s", "cometSample_short", "Sample", 5.0, 0.0, 1.0, "", "Sun", Periapsis.Sim.Science.ScienceSituation.InSpaceHigh, "Comet|A;1");
        var plain = data with { Source = null };
        var text = Periapsis.Sim.Science.ScienceStateCodec.Format(new Periapsis.Sim.Science.PartScienceState(Array.Empty<Periapsis.Sim.Science.ExperimentModuleState>(), new[] { data, plain }, null));
        var back = Periapsis.Sim.Science.ScienceStateCodec.Parse(text)!;
        Assert.Equal("Comet|A;1", back.Stored[0].Source);
        Assert.Null(back.Stored[1].Source);
    }

    [Fact]
    public void An_object_passes_near_a_planet_when_its_orbit_sweeps_the_band_the_spawner_draws_that_planets_group_from()
    {
        const double home = 1.0e10;
        Assert.True(SpaceObjectRules.PassesNear(home * 0.997, 0.0, home));
        Assert.True(SpaceObjectRules.PassesNear(home * 1.25, 0.0, home));
        Assert.False(SpaceObjectRules.PassesNear(home * 1.3, 0.0, home));
        Assert.True(SpaceObjectRules.PassesNear(home * 1.25, 0.2, home * 1.5));
        Assert.False(SpaceObjectRules.PassesNear(home * 1.0, 0.0, home * 2.0));
        Assert.True(SpaceObjectRules.PassesNear(-home * 3.0, 1.5, home * 2.0)); // an open orbit reaches out
    }

    [Fact]
    public void A_mapping_contract_counts_only_objects_that_pass_near_the_body_it_names()
    {
        var f = new ContractFixture426().WithProgress("Launch", "Space", "Orbit:Home");
        var world = World(telescope: true) with { ObjectBodies = () => new[] { "Home" } };
        f.Engine.World = () => world;
        var offer = Draw(f.Engine.Generator, f.State.Contracts!, world, ContractTypes.Sentinel, 60).First(c => c.Parameters[0].RockClass is null && c.Parameters[0].MinInclination is null && c.Parameters[0].MinEccentricity is null);
        var near = offer.Parameters[0].Body!;
        Assert.Equal("Home", near);
        Active(f, offer);
        var count = offer.Parameters[0].Count!.Value;
        f.Engine.OnObjectsMapped(Enumerable.Repeat(new MappedObject(2, false, 1.0, 0.1, new[] { "Duna" }), count).ToList(), 5.0);
        Assert.Equal(ContractState.Active, offer.State);
        Assert.Equal(0, offer.Parameters[0].Mapped);
        f.Engine.OnObjectsMapped(Enumerable.Repeat(new MappedObject(2, false, 1.0, 0.1, new[] { "Home", "Duna" }), count).ToList(), 6.0);
        Assert.Equal(ContractState.Completed, offer.State);
    }

    // ---- Sentinel variants --------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_mapping_contract_can_ask_for_objects_above_an_inclination_or_an_eccentricity_and_counts_only_those()
    {
        var generator = Generator();
        var made = Draw(generator, Book("Launch", "Space", "Orbit:Home"), World(telescope: true), ContractTypes.Sentinel, 400);
        var inclined = made.Where(c => c.Parameters[0].MinInclination is not null).ToList();
        var eccentric = made.Where(c => c.Parameters[0].MinEccentricity is not null).ToList();
        Assert.NotEmpty(inclined);
        Assert.NotEmpty(eccentric);
        Assert.All(inclined, c =>
        {
            Assert.Equal(ContractTextKeys.ScanInclinationTitle, c.TitleKey);
            Assert.Equal(SpaceObjectRules.InclinationMaxDegrees * (1 + (int)c.Prestige) / 6.0, c.Parameters[0].MinInclination!.Value, 2);
            Assert.Equal(generator.Pricing.SentinelPay(c.Parameters[0].Count!.Value, 0.35), Pay(c), 0);
        });
        Assert.All(eccentric, c => Assert.Equal(SpaceObjectRules.EccentricityMax * (1 + (int)c.Prestige) / 6.0, c.Parameters[0].MinEccentricity!.Value, 3));

        var f = new ContractFixture426().WithProgress("Launch", "Space", "Orbit:Home");
        var offer = inclined.First();
        Active(f, offer);
        var limit = offer.Parameters[0].MinInclination!.Value;
        f.Engine.OnObjectsMapped(new[] { new MappedObject(2, false, limit - 0.1, 0.5), new MappedObject(2, false, limit + 0.1, 0.0), new MappedObject(2, true, limit + 5, 0.0) }, 10.0);
        Assert.Equal(1, offer.Parameters[0].Mapped);
    }

    // ---- ARM solar ejection -----------------------------------------------------------------------------------------------------------

    private static string WithEjections(string text)
    {
        text = Regex.Replace(text, @"(?s)(ARM\s*\{)", "$1\nSignificantSolarEjectionChance = 100\nExceptionalSolarEjectionChance = 100\nAllowSolarEjections = True\n");
        text = Regex.Replace(text, @"(?s)(ARM\s*\{.*?Funds\s*\{)", "$1\nSolarEjectionMultiplier = 1.25");
        text = Regex.Replace(text, @"(?s)(ARM\s*\{.*?Science\s*\{)", "$1\nSolarEjectionMultiplier = 1");
        return Regex.Replace(text, @"(?s)(ARM\s*\{.*?Reputation\s*\{)", "$1\nSolarEjectionMultiplier = 1.25");
    }

    [Fact]
    public void A_recovery_can_ask_to_eject_the_rock_from_the_solar_system_and_is_met_by_a_vessel_holding_it_on_a_star_escape()
    {
        var generator = Generator(WithEjections);
        var f = new ContractFixture426().WithProgress("Launch", "Space", "Orbit:Home");
        var world = World(telescope: true);
        f.Engine.World = () => world;
        // The trivial level has no ejection (the install gives it no chance); the harder ones are all ejections here.
        var made = Draw(generator, f.State.Contracts!, world, ContractTypes.Arm, 100);
        Assert.Contains(made, c => c.Prestige == ContractPrestige.Trivial && c.Parameters[0].Ejection is null);
        var eject = made.First(c => c.Parameters[0].Ejection == true);
        Assert.Equal("Sun", eject.Parameters[0].Body);
        Assert.Equal(ContractTextKeys.ArmEjectTitle, eject.TitleKey);
        var plain = generator.Pricing.ArmPay(ContractFixture426.Home, eject.Parameters[0].RockClass!.Value, false);
        Assert.Equal(plain * 1.25, Pay(eject), 0);

        Active(f, eject);
        var wanted = eject.Parameters[0].RockClass!.Value;
        VesselObservation Hold(string body, ContractSituation situation) =>
            ContractFixture426.Obs("Tug", body, situation, 100_000, capabilities: new[] { ContractCapabilities.Asteroid }) with { HeldRockClasses = new[] { wanted } };
        // Escaping the home body is not leaving the solar system; neither is an orbit of the star.
        f.Engine.Observe(10.0, new[] { Hold("Home", ContractSituation.Escaping) });
        f.Engine.Observe(11.0, new[] { Hold("Sun", ContractSituation.Orbiting) });
        Assert.Equal(ContractState.Active, eject.State);
        f.Engine.Observe(12.0, new[] { Hold("Sun", ContractSituation.Escaping) });
        Assert.Equal(ContractState.Completed, eject.State);
    }
}
