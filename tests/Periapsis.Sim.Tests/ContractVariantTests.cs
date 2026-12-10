// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Text.RegularExpressions;
using Periapsis.Data.Contracts;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Science;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// The contract variants of the install that were not offered before (expanding a station or an outpost, a mobile outpost, an asteroid station) and field research (our own design). The install's own chances are
/// put into the fixture's catalogue as its Contracts.cfg states them (75 % / 2 assets, mobile and asteroid 0 / 10 / 30 and 0 / 10 / 20 percent); the expected numbers are worked by hand.
/// </summary>
public class ContractVariantTests
{
    private const string StationChances = "ContextualChance = 75\nContextualAssets = 2\nTrivialAsteroidChance = 0\nSignificantAsteroidChance = 100\nExceptionalAsteroidChance = 100\nAllowAsteroid = True\n";

    private const string BaseChances = "ContextualChance = 75\nContextualAssets = 2\nTrivialMobileChance = 0\nSignificantMobileChance = 100\nExceptionalMobileChance = 100\nAllowMobile = True\n";

    /// <summary>A generator over the fixture's catalogue with the install's variant chances added to its station and outpost blocks and a 20 % / 50 % multiplier pair, no agents (so the pay is not scaled by one).</summary>
    private static ContractGenerator Generator(string stationChances = StationChances, string baseChances = BaseChances, double requestChance = 0.0)
    {
        var text = Regex.Replace(ContractFixture426.CatalogueText, @"(?m)^\s*Station\s*\{", m => m.Value + "\n" + stationChances);
        text = Regex.Replace(text, @"(?m)^\s*Base\s*\{", m => m.Value + "\n" + baseChances);
        text = Regex.Replace(text, @"(?s)(Station\s*\{.*?Funds\s*\{)", "$1\nAsteroidMultiplier = 1.2");
        text = Regex.Replace(text, @"(?s)(Base\s*\{.*?Funds\s*\{)", "$1\nMobileMultiplier = 1.5");
        // Field research reads the science type's rewards and expiry, which the fixture's catalogue has no block for.
        text = text.Replace("AverageAvailableContracts = 3", "AverageAvailableContracts = 3\nScience\n{\nExpiration\n{\nMinimumExpireDays = 1\nMaximumExpireDays = 2\nDeadlineDays = 10\n}\nFunds\n{\nBaseAdvance = 1000\nBaseReward = 3000\nBaseFailure = 0\n}\nScience\n{\nBaseReward = 5\n}\nReputation\n{\nBaseReward = 10\nBaseFailure = 5\n}\n}\n");
        var catalogue = ContractsCatalogue.FromText(text, "");
        return new ContractGenerator(new ContractTuning(catalogue) { DaySeconds = 100.0, BuildRequestChance = requestChance });
    }

    private static ContractBook Book(params string[] milestones)
    {
        var book = new ContractBook();
        book.Milestones.AddRange(milestones);
        return book;
    }

    private static VesselObservation Station(string name, int seats, params string[] capabilities) =>
        ContractFixture426.Obs(name, "Home", ContractSituation.Orbiting, 100_000, "Station", seats, capabilities.Append(ContractCapabilities.DockingPort).Distinct().ToArray());

    [Fact]
    public void A_station_without_a_docking_port_is_never_asked_to_be_enlarged()
    {
        var generator = Generator();
        var book = Book("Launch", "Space", "Orbit:Home");
        var portless = ContractFixture426.Obs("Closed", "Home", ContractSituation.Orbiting, 100_000, "Station", 4);
        var withPort = Station("Open", 4);
        var made = Draw(generator, book, World(portless, withPort, Station("Open 2", 2)), ContractTypes.Station, 300).Where(Expands).ToList();
        Assert.NotEmpty(made);
        Assert.DoesNotContain(made, c => c.Parameters[0].ExpandKey == "Closed");
        Assert.DoesNotContain(Draw(generator, book, World(portless, ContractFixture426.Obs("Closed 2", "Home", ContractSituation.Orbiting, 100_000, "Station", 2)), ContractTypes.Station, 200), Expands);
    }

    private static VesselObservation Outpost(string name, int seats, params string[] capabilities) =>
        ContractFixture426.Obs(name, "Moon", ContractSituation.Landed, 0, "Base", seats, capabilities);

    private static ContractWorldInfo World(params VesselObservation[] fleet) => new ContractFixture426().BuildWorld() with { Fleet = () => fleet };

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

    private static bool Expands(Contract c) => c.Parameters.Any(p => p.ExpandKey is not null);

    // ---- expansion --------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void Two_stations_around_a_body_give_the_installs_full_chance_of_an_expansion_and_one_gives_half()
    {
        var generator = Generator();
        var book = Book("Launch", "Space", "Orbit:Home");
        var none = Draw(generator, book, World(), ContractTypes.Station, 400);
        var one = Draw(generator, book, World(Station("Alpha", 4)), ContractTypes.Station, 400);
        var two = Draw(generator, book, World(Station("Alpha", 4), Station("Beta", 2)), ContractTypes.Station, 400);
        Assert.DoesNotContain(none, Expands);
        // 400 draws at 37.5 % and 75 %: well inside a binomial's spread.
        Assert.InRange(one.Count(Expands), 110, 190);
        Assert.InRange(two.Count(Expands), 250, 350);
        Assert.True(two.Count(Expands) > one.Count(Expands));
    }

    [Fact]
    public void An_expansion_asks_one_station_for_more_seats_and_a_capability_it_lacks_and_pays_for_what_it_adds()
    {
        var generator = Generator();
        var book = Book("Launch", "Space", "Orbit:Home");
        var world = World(Station("Alpha", 4, ContractCapabilities.Antenna), Station("Beta", 2, ContractCapabilities.Antenna));
        var made = Draw(generator, book, world, ContractTypes.Station, 100).Where(Expands).ToList();
        Assert.NotEmpty(made);
        Assert.All(made, c =>
        {
            var p = c.Parameters.Single();
            Assert.Equal(ParameterKind.BuildVessel, p.Kind);
            Assert.Equal("Home", p.Body);
            var vessel = p.ExpandKey == "Alpha" ? 4 : 2;
            var added = new ContractTuning(new ContractFixture426().Catalogue).ExpandCrew[c.Prestige];
            Assert.Equal(vessel + added, p.Count);
            // It already has an antenna: only a capability it lacks can be asked for, none on one star, one on two, two on three.
            Assert.DoesNotContain(ContractCapabilities.Antenna, p.Capabilities);
            // It has antenna and port: only power is left to ask for (none on one star, one otherwise).
            Assert.Equal(System.Math.Min((int)c.Prestige, 1), p.Capabilities.Count);
            Assert.Equal(ContractTextKeys.ExpandStationTitle, c.TitleKey);
            Assert.Equal(new List<string> { p.ExpandKey! }, c.TitleArgs);
            Assert.Equal(generator.Pricing.ExpansionPay(ContractFixture426.Home, true, added, generator.Pricing.CapabilityUnits(p.Capabilities)), c.Rewards.AdvanceFunds + c.Rewards.RewardFunds, 0);
        });
        // The pay is a share of the new build's base plus its per-seat price: 0.4 x 60,000 + 2 x 10,000 for the two seats of one star.
        Assert.Equal(44_000.0, generator.Pricing.ExpansionPay(ContractFixture426.Home, true, 2, 0), 6);
    }

    [Fact]
    public void An_expansion_can_carry_the_installs_request_rows_as_more_than_the_vessel_holds_and_is_met_by_that_vessel_alone()
    {
        var generator = Generator(requestChance: 1.0);
        var book = Book("Launch", "Space", "Orbit:Home");
        var alpha = ContractFixture426.Obs("Alpha", "Home", ContractSituation.Orbiting, 100_000, "Station", 4, new[] { ContractCapabilities.DockingPort }) with
        {
            Resources = new Dictionary<string, double> { ["LiquidFuel"] = 300.0, ["Oxidizer"] = 100.0 },
            CrewTraits = new[] { "Pilot" },
        };
        var world = World(alpha);
        var made = Draw(generator, book, world, ContractTypes.Station, 200).Where(Expands).ToList();
        var kinds = new HashSet<ParameterKind>();
        foreach (var c in made)
        {
            Assert.All(c.Parameters.Skip(1), p => kinds.Add(p.Kind));
            foreach (var p in c.Parameters.Skip(1))
            {
                if (p.Kind == ParameterKind.HasResource)
                    Assert.True(p.Amount > alpha.ResourceAmount(p.ResourceName!), "asks for more than the vessel holds: " + p.ResourceName);
                if (p.Kind == ParameterKind.HasCrewTrait)
                    Assert.True(p.Count > 1, "one pilot is aboard already, so the request is more than one");
                // The request alone does not complete it; the named vessel with the seats and the rest does.
                Assert.False(ContractEngine.CompanionMetFor(p, alpha));
            }
        }
        Assert.Equal(3, kinds.Count);
        // A request is priced as in a new build, so an expansion with one pays more than the same expansion without.
        var withRequest = made.First(c => c.Parameters.Count > 1 && c.Parameters[1].Kind == ParameterKind.HasPart);
        var plain = generator.Pricing.ExpansionPay(ContractFixture426.Home, true, new ContractTuning(new ContractFixture426().Catalogue).ExpandCrew[withRequest.Prestige], generator.Pricing.CapabilityUnits(withRequest.Parameters[0].Capabilities));
        Assert.True(withRequest.Rewards.AdvanceFunds + withRequest.Rewards.RewardFunds > plain);
    }

    [Fact]
    public void An_expansion_is_not_offered_twice_for_one_vessel_and_does_not_hold_the_body_s_new_build_slot()
    {
        var generator = Generator();
        var book = Book("Launch", "Space", "Orbit:Home");
        var world = World(Station("Alpha", 4), Station("Beta", 2));
        var first = Draw(generator, book, world, ContractTypes.Station, 100).First(Expands);
        first.State = ContractState.Offered;
        book.Contracts.Add(first);
        var again = Draw(generator, book, world, ContractTypes.Station, 200);
        Assert.All(again.Where(Expands), c => Assert.NotEqual(first.Parameters[0].ExpandKey, c.Parameters[0].ExpandKey));
        // A new station is still offered around Home beside the expansion.
        Assert.Contains(again, c => !Expands(c) && c.Body == "Home");
    }

    [Fact]
    public void An_outpost_expansion_uses_the_outpost_texts_and_never_the_home_body()
    {
        var generator = Generator();
        var book = Book("Launch", "Space", "Orbit:Home", "Land:Moon");
        var world = World(Outpost("Camp", 4), Outpost("Camp 2", 2), ContractFixture426.Obs("Pad", "Home", ContractSituation.Landed, 0, "Base", 4), ContractFixture426.Obs("Pad 2", "Home", ContractSituation.Landed, 0, "Base", 4));
        var made = Draw(generator, book, world, ContractTypes.Base, 200).Where(Expands).ToList();
        Assert.NotEmpty(made);
        Assert.All(made, c =>
        {
            Assert.Equal("Moon", c.Body);
            Assert.Equal(SituationGoal.Landed, c.Parameters[0].Goal);
            Assert.Equal(ContractTextKeys.ExpandBaseTitle, c.TitleKey);
            Assert.Equal(ContractTextKeys.ExpandBaseSynopsis, c.SynopsisKey);
        });
    }

    [Fact]
    public void An_expansion_completes_when_the_named_vessel_has_the_seats_and_no_other_vessel_counts()
    {
        var f = new ContractFixture426().WithProgress("Launch", "Space", "Orbit:Home");
        var generator = Generator();
        var world = World(Station("Alpha", 4), Station("Beta", 4));
        var c = Draw(generator, f.State.Contracts!, world, ContractTypes.Station, 100).First(c => Expands(c) && c.Prestige == ContractPrestige.Trivial);
        var key = c.Parameters[0].ExpandKey!;
        c.Id = f.State.Contracts!.NextId++;
        c.State = ContractState.Offered;
        f.State.Contracts.Contracts.Add(c);
        var before = new[] { Station("Alpha", 4), Station("Beta", 4) };
        Assert.Null(f.Engine.Accept(c.Id, f.Ut, before));
        // The vessels that were there are not excluded: an expansion is about one of them.
        Assert.Empty(c.Parameters[0].Excluded);
        var target = c.Parameters[0].Count!.Value;
        var other = key == "Alpha" ? "Beta" : "Alpha";
        // Not enough seats on the named vessel, and plenty on the other one: nothing.
        f.Engine.Observe(f.Ut + 1, new[] { Station(key, target - 1), Station(other, 99) });
        Assert.Equal(ContractState.Active, c.State);
        // A new vessel with the seats does not count either.
        f.Engine.Observe(f.Ut + 2, new[] { Station(key, target - 1), Station("Gamma", 99) });
        Assert.Equal(ContractState.Active, c.State);
        f.Engine.Observe(f.Ut + 3, new[] { Station(key, target), Station(other, 4) });
        Assert.Equal(ContractState.Completed, c.State);
    }

    [Fact]
    public void An_expansion_takes_its_seats_resources_and_crew_again_from_the_vessel_as_it_is_at_the_accept()
    {
        var f = new ContractFixture426().WithProgress("Launch", "Space", "Orbit:Home");
        var generator = Generator(requestChance: 1.0);
        var offered = ContractFixture426.Obs("Alpha", "Home", ContractSituation.Orbiting, 100_000, "Station", 4, new[] { ContractCapabilities.DockingPort }) with
        {
            Resources = new Dictionary<string, double> { ["LiquidFuel"] = 300.0, ["Oxidizer"] = 100.0 },
            CrewTraits = new[] { "Pilot" },
        };
        var c = Draw(generator, f.State.Contracts!, World(offered), ContractTypes.Station, 200).First(x => Expands(x) && x.Parameters.Any(p => p.Kind is ParameterKind.HasResource or ParameterKind.HasCrewTrait));
        var anchor = c.Parameters[0];
        var added = anchor.AddedSeats!.Value;
        Assert.Equal(4 + added, anchor.Count);
        c.Id = f.State.Contracts!.NextId++;
        c.State = ContractState.Offered;
        f.State.Contracts.Contracts.Add(c);
        // Before the accept the player enlarged the station and filled it: six seats, more fuel, two pilots.
        var grown = offered with
        {
            CrewCapacity = 6,
            Resources = new Dictionary<string, double> { ["LiquidFuel"] = 700.0, ["Oxidizer"] = 500.0 },
            CrewTraits = new[] { "Pilot", "Pilot" },
        };
        var askedFuel = c.Parameters.Where(p => p.Kind == ParameterKind.HasResource).ToDictionary(p => p.ResourceName!, p => p.Asked!.Value);
        var askedPilots = c.Parameters.FirstOrDefault(p => p.Kind == ParameterKind.HasCrewTrait)?.Asked;
        Assert.Null(f.Engine.Accept(c.Id, f.Ut, new[] { grown }));
        Assert.Equal(6 + added, anchor.Count);
        Assert.Contains("kerbals", anchor.TitleArgs[1]);
        Assert.Contains((6 + added).ToString(), anchor.TitleArgs[1]);
        foreach (var p in c.Parameters.Where(p => p.Kind == ParameterKind.HasResource))
            Assert.Equal(System.Math.Round(grown.ResourceAmount(p.ResourceName!)) + askedFuel[p.ResourceName!], p.Amount!.Value, 6);
        if (askedPilots is double pilots)
            Assert.Equal(2 + (int)pilots, c.Parameters.First(p => p.Kind == ParameterKind.HasCrewTrait).Count);
        // The vessel as it stood at the offer no longer completes it.
        f.Engine.Observe(f.Ut + 1, new[] { grown with { CrewCapacity = 4 + added } });
        Assert.Equal(ContractState.Active, c.State);
    }

    // ---- mobile outposts and asteroid stations ----------------------------------------------------------------------------------------

    [Fact]
    public void A_mobile_outpost_is_drawn_at_the_installs_chance_for_the_prestige_and_asks_for_motorized_wheels()
    {
        var generator = Generator();
        var book = Book("Launch", "Space", "Orbit:Home", "Land:Moon");
        var made = Draw(generator, book, World(), ContractTypes.Base, 300);
        Assert.NotEmpty(made);
        foreach (var c in made)
        {
            var isMobile = c.Parameters[0].Capabilities.Contains(ContractCapabilities.Motorized);
            // Trivial 0 %, significant and exceptional 100 % in this fixture.
            Assert.Equal(c.Prestige != ContractPrestige.Trivial, isMobile);
        }
        Assert.Contains(made, c => c.Prestige == ContractPrestige.Trivial);
        // Outposts only: a station never asks for wheels.
        Assert.DoesNotContain(Draw(generator, Book("Launch", "Space", "Orbit:Home"), World(), ContractTypes.Station, 100), c => c.Parameters[0].Capabilities.Contains(ContractCapabilities.Motorized));
        // The mobile outpost pays the install's multiplier (1.5) on the standard build price, and is not offered without a motorized wheel to build from.
        var pricing = generator.Pricing;
        var mobile = made.First(c => c.Parameters[0].Capabilities.Contains(ContractCapabilities.Motorized));
        var p = mobile.Parameters[0];
        var standard = p.Capabilities.Count(x => ContractCapabilities.All.Contains(x));
        Assert.Equal(1.5 * pricing.BuildPay(ContractFixture426.Moon, station: false, p.Count!.Value, standard, 0, 0, 0), mobile.Rewards.AdvanceFunds + mobile.Rewards.RewardFunds, 0);
        var noWheels = World() with { HasUnlockedCapability = c => c != ContractCapabilities.Motorized };
        Assert.DoesNotContain(Draw(generator, book, noWheels, ContractTypes.Base, 200), c => c.Parameters[0].Capabilities.Contains(ContractCapabilities.Motorized));
    }


    [Fact]
    public void An_asteroid_station_needs_a_part_that_grabs_a_rock_and_asks_for_a_captured_asteroid()
    {
        var generator = Generator();
        var book = Book("Launch", "Space", "Orbit:Home");
        var withClaw = World() with { UnlockedPartHasModule = m => m == "ModuleGrappleNode" };
        var made = Draw(generator, book, withClaw, ContractTypes.Station, 300);
        Assert.All(made, c => Assert.Equal(c.Prestige != ContractPrestige.Trivial, c.Parameters[0].Capabilities.Contains(ContractCapabilities.Asteroid)));
        var asteroid = made.First(c => c.Parameters[0].Capabilities.Contains(ContractCapabilities.Asteroid));
        var p = asteroid.Parameters[0];
        var standard = p.Capabilities.Count(x => ContractCapabilities.All.Contains(x));
        Assert.Equal(1.2 * generator.Pricing.BuildPay(ContractFixture426.Home, station: true, p.Count!.Value, standard, 0, 0, 0), asteroid.Rewards.AdvanceFunds + asteroid.Rewards.RewardFunds, 0);
        // The fixture world has no claw unlocked: no asteroid station.
        Assert.DoesNotContain(Draw(generator, book, World(), ContractTypes.Station, 200), c => c.Parameters[0].Capabilities.Contains(ContractCapabilities.Asteroid));
    }

    [Fact]
    public void The_build_asks_for_the_wheels_or_the_asteroid_through_the_vessels_capabilities()
    {
        var wheels = new ContractParameter { Kind = ParameterKind.BuildVessel, Body = "Moon", VesselType = "Base", Goal = SituationGoal.Landed, Count = 2, Capabilities = new List<string> { ContractCapabilities.Motorized } };
        var rover = ContractFixture426.Obs("Rover", "Moon", ContractSituation.Landed, 0, "Base", 2, new[] { ContractCapabilities.Motorized });
        var fixedBase = ContractFixture426.Obs("Camp", "Moon", ContractSituation.Landed, 0, "Base", 2, System.Array.Empty<string>());
        Assert.True(ContractEngine.BuildMet(wheels, rover, out _));
        Assert.False(ContractEngine.BuildMet(wheels, fixedBase, out var note));
        Assert.Contains(ContractCapabilities.Motorized, note);
        var rock = new ContractParameter { Kind = ParameterKind.BuildVessel, Body = "Home", VesselType = "Station", Goal = SituationGoal.Orbit, Count = 1, Capabilities = new List<string> { ContractCapabilities.Asteroid } };
        Assert.True(ContractEngine.BuildMet(rock, ContractFixture426.Obs("Hub", "Home", ContractSituation.Orbiting, 100_000, "Station", 1, new[] { ContractCapabilities.Asteroid }), out _));
        Assert.False(ContractEngine.BuildMet(rock, ContractFixture426.Obs("Hub", "Home", ContractSituation.Orbiting, 100_000, "Station", 1, System.Array.Empty<string>()), out _));
    }

    [Fact]
    public void A_part_with_a_motor_for_its_wheel_gives_a_vessel_the_motorized_capability_and_a_plain_wheel_does_not()
    {
        var motor = Periapsis.Data.Parts.PartDefinition.Parse("PART\n{\n name = roverWheelM1\n MODULE\n {\n  name = ModuleWheelBase\n }\n MODULE\n {\n  name = ModuleWheelMotor\n }\n}");
        var plain = Periapsis.Data.Parts.PartDefinition.Parse("PART\n{\n name = wheelPlain\n MODULE\n {\n  name = ModuleWheelBase\n }\n}");
        Assert.Contains(ContractCapabilities.Motorized, ContractModules.CapabilitiesOf(motor));
        Assert.DoesNotContain(ContractCapabilities.Motorized, ContractModules.CapabilitiesOf(plain));
    }

    // ---- field research ---------------------------------------------------------------------------------------------------------------

    private static ResearchSubjectOption Subject(string experiment, string body, ScienceSituation situation, string? biome, double remaining = 10.0)
    {
        var id = experiment + "@" + body + situation + biome;
        return new ResearchSubjectOption(experiment, experiment.ToUpperInvariant(), body, situation, biome, biome, id, remaining);
    }

    private static ContractWorldInfo ResearchWorld(List<(string Body, int Situations)>? asked = null, Func<ResearchSubjectOption, bool>? collected = null) =>
        new ContractFixture426().BuildWorld() with
        {
            ResearchSubjectsAt = (body, situations) =>
            {
                asked?.Add((body, situations.Count));
                var list = new List<ResearchSubjectOption>();
                foreach (var situation in situations)
                {
                    foreach (var experiment in new[] { "temperature", "pressure", "gravity" })
                        list.Add(Subject(experiment, body, situation, situation == ScienceSituation.Landed ? "Shores" : null));
                }
                return list.Where(o => collected is null || !collected(o)).ToList();
            },
        };

    [Fact]
    public void Field_research_asks_one_two_or_three_experiments_by_stars_at_one_place()
    {
        var generator = Generator();
        var book = Book("Launch", "Space", "Orbit:Home");
        var made = Draw(generator, book, ResearchWorld(), ContractTypes.FieldResearch, 200);
        Assert.NotEmpty(made);
        Assert.All(made, c =>
        {
            Assert.Equal(1 + (int)c.Prestige, c.Parameters.Count);
            Assert.All(c.Parameters, p => Assert.Equal(ParameterKind.ResearchSubject, p.Kind));
            Assert.Single(c.Parameters.Select(p => p.SiteName + "|" + p.BiomeName).Distinct());
            Assert.Equal(c.Parameters.Count, c.Parameters.Select(p => p.ExperimentId).Distinct().Count());
            Assert.All(c.Parameters, p => Assert.Equal(8.0, p.Amount)); // 0.8 of the 10 science still to gain
        });
        Assert.Contains(made, c => c.Prestige == ContractPrestige.Exceptional);
    }

    [Fact]
    public void Field_research_is_priced_by_the_science_base_the_place_and_the_situation()
    {
        var pricing = Generator().Pricing;
        var home = ContractFixture426.Home;
        var moon = ContractFixture426.Moon;
        // Plan 801: 22,000 x 0.7 = 15,400 per experiment times the unit: home landed 0.2 (x1 near the site, x3 far), flying low 0.3, high 0.5, space low 0.8, high 1.0.
        Assert.Equal(15_400.0 * 0.2, pricing.FieldResearchPay(home, ScienceSituation.Landed, 1, 5_000.0), 6);
        Assert.Equal(15_400.0 * 0.2 * 3.0, pricing.FieldResearchPay(home, ScienceSituation.Landed, 1, 1_500_000.0), 6);
        Assert.Equal(15_400.0 * 0.8 * 2, pricing.FieldResearchPay(home, ScienceSituation.InSpaceLow, 2), 6);
        Assert.Equal(15_400.0 * 1.0, pricing.FieldResearchPay(home, ScienceSituation.InSpaceHigh, 1), 6);
        Assert.Equal(15_400.0 * 0.3, pricing.FieldResearchPay(home, ScienceSituation.FlyingLow, 1), 6);
        // Home: space pays more than the ground, even the farthest ground.
        var farGround = pricing.FieldResearchPay(home, ScienceSituation.Landed, 1, 2_000_000.0);
        Assert.True(pricing.FieldResearchPay(home, ScienceSituation.FlyingHigh, 1) > pricing.FieldResearchPay(home, ScienceSituation.Landed, 1, 5_000.0));
        Assert.True(pricing.FieldResearchPay(home, ScienceSituation.InSpaceLow, 1) > farGround);
        Assert.True(pricing.FieldResearchPay(home, ScienceSituation.InSpaceHigh, 1) > pricing.FieldResearchPay(home, ScienceSituation.InSpaceLow, 1));
        // Away from home the surface pays more than the space around it, and at least its landing's factor.
        var moonSurface = pricing.FieldResearchPay(moon, ScienceSituation.Landed, 1);
        Assert.True(moonSurface >= 15_400.0 * PricingFixtureNumbers.MoonLand - 1e-6);
        Assert.Equal(15_400.0 * 2.0, pricing.FieldResearchPay(moon, ScienceSituation.InSpaceLow, 1), 6);
        Assert.True(moonSurface > pricing.FieldResearchPay(moon, ScienceSituation.InSpaceHigh, 1));
        Assert.True(pricing.FieldResearchPay(moon, ScienceSituation.InSpaceHigh, 1) > pricing.FieldResearchPay(moon, ScienceSituation.InSpaceLow, 1));
    }

    [Fact]
    public void Field_research_asks_only_where_the_player_has_been_and_only_for_subjects_not_collected_yet()
    {
        var generator = Generator();
        var book = Book("Launch", "Space", "Orbit:Home");
        var asked = new List<(string Body, int Situations)>();
        // Everything at the surface is already collected: nothing asked of it.
        var world = ResearchWorld(asked, collected: o => o.Situation is ScienceSituation.Landed or ScienceSituation.Splashed);
        var made = Draw(generator, book, world, ContractTypes.FieldResearch, 100);
        Assert.NotEmpty(made);
        Assert.All(made, c => Assert.All(c.Parameters, p => Assert.DoesNotContain("Landed", p.SubjectId!)));
        // The moon was never reached: the game is not even asked about it.
        Assert.DoesNotContain(asked, a => a.Body == "Moon");
        // A subject worth too little is not asked for.
        var poor = new ContractFixture426().BuildWorld() with { ResearchSubjectsAt = (body, _) => new[] { Subject("temperature", body, ScienceSituation.InSpaceLow, null, 0.2) } };
        Assert.Empty(Draw(generator, book, poor, ContractTypes.FieldResearch, 50));
        // A game that cannot say offers none.
        Assert.Empty(Draw(generator, book, new ContractFixture426().BuildWorld(), ContractTypes.FieldResearch, 50));
    }

    [Fact]
    public void At_most_two_field_research_offers_stand_at_once_one_per_star_level_and_a_subject_is_asked_once()
    {
        var generator = Generator();
        var book = Book("Launch", "Space", "Orbit:Home");
        var world = ResearchWorld();
        for (var salt = 0; salt < 60; salt++)
        {
            if (generator.TryMake(book, world, ContractTypes.FieldResearch, new ContractRandom(7, 1, salt), 0.0, 0.5) is { } c)
            {
                c.Id = book.NextId++;
                book.Contracts.Add(c);
            }
        }
        var offers = book.OfferedContracts.Where(c => c.TypeName == ContractTypes.FieldResearch).ToList();
        Assert.Equal(2, offers.Count);
        Assert.Equal(2, offers.Select(c => c.Prestige).Distinct().Count());
        var subjects = offers.SelectMany(c => c.Parameters).Select(p => p.SubjectId).ToList();
        Assert.Equal(subjects.Count, subjects.Distinct().Count());
    }

    [Fact]
    public void A_research_line_is_done_when_a_result_of_its_subject_reaches_the_ledger()
    {
        var f = new ContractFixture426().WithProgress("Launch", "Space", "Orbit:Home");
        var generator = Generator();
        var c = Draw(generator, f.State.Contracts!, ResearchWorld(), ContractTypes.FieldResearch, 100).First(x => x.Prestige == ContractPrestige.Significant);
        c.Id = f.State.Contracts!.NextId++;
        c.State = ContractState.Active;
        c.AcceptedUt = f.Ut;
        f.State.Contracts.Contracts.Add(c);
        var first = c.Parameters[0];
        var second = c.Parameters[1];
        // A result of another subject at the same body, or of this one's experiment elsewhere, does nothing.
        f.Engine.OnScience("Home", ScienceScope.Space, f.Ut + 1, "unrelated@HomeSpace");
        f.Engine.OnScience("Home", null, f.Ut + 1, first.ExperimentId + "@MoonLanded");
        Assert.Equal(ParameterState.Incomplete, first.State);
        // The subject's own result counts whatever the scope (flying has none).
        f.Engine.OnScience("Home", null, f.Ut + 2, first.SubjectId, null, 10.0);
        Assert.Equal(ParameterState.Complete, first.State);
        Assert.Equal(ContractState.Active, c.State);
        f.Engine.OnScience("Home", ScienceScope.Space, f.Ut + 3, second.SubjectId, null, 10.0);
        Assert.Equal(ContractState.Completed, c.State);
    }

    [Fact]
    public void A_research_line_counts_the_science_the_results_gain_and_a_transmission_at_a_loss_alone_is_not_enough()
    {
        var f = new ContractFixture426().WithProgress("Launch", "Space", "Orbit:Home");
        var c = Draw(Generator(), f.State.Contracts!, ResearchWorld(), ContractTypes.FieldResearch, 100).First(x => x.Prestige == ContractPrestige.Trivial);
        c.Id = f.State.Contracts!.NextId++;
        c.State = ContractState.Active;
        c.AcceptedUt = f.Ut;
        f.State.Contracts.Contracts.Add(c);
        var line = c.Parameters.Single();
        Assert.True(line.MeasuresGain);
        Assert.Equal(8.0, line.Amount); // 0.8 of the 10 still to gain
        // A transmission worth 3 (30 % of the 10), then another of 3: 6 of 8.
        f.Engine.OnScience("Home", null, f.Ut + 1, line.SubjectId, null, 3.0);
        f.Engine.OnScience("Home", null, f.Ut + 2, line.SubjectId, null, 3.0);
        Assert.Equal(ParameterState.Incomplete, line.State);
        Assert.Equal(6.0, line.Gained, 6);
        // The recovery worth 10 brings it past 8.
        f.Engine.OnScience("Home", null, f.Ut + 3, line.SubjectId, null, 10.0);
        Assert.Equal(ContractState.Completed, c.State);
        // A line saved before (no measuring flag) is still done by any result.
        var old = new ContractParameter { Kind = ParameterKind.ResearchSubject, SubjectId = "x@y", Amount = 8.0, State = ParameterState.Incomplete };
        Assert.False(old.MeasuresGain);
    }
}
