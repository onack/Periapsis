// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Data.Parts;
using Periapsis.Data.Tests;
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 588: a career at three stages (fresh, after the first launch, after the first orbit) over many offer refreshes with the real catalogue,
/// tallying the pool by type and star level, and the progress chain (launch, space, orbit, the next body) offered one step at a time.
/// </summary>
[Trait("Tier", "Install")]
public class Contracts588Tests
{
    private readonly ITestOutputHelper _out;

    public Contracts588Tests(ITestOutputHelper output) => _out = output;

    private static ContractWorldInfo World(IReadOnlyList<ContractTestPart> parts) => new(
        new[]
        {
            new ContractBodyInfo("Home", true, false, true, true, 600_000, 70_000, 84_159_286, 1.0, (-0.1, -74.5)),
            new ContractBodyInfo("Moon", false, false, false, false, 200_000, 0, 2_429_559, 2.0),
            new ContractBodyInfo("Minor", false, false, false, false, 60_000, 0, 2_247_428, 2.5),
            new ContractBodyInfo("Sun", false, true, false, false, 261_600_000, 0, 1e15, 1.0),
        },
        parts,
        name => name is "thermometer" or "sensorThermometer" or "GooExperiment",
        n => n,
        seed => "Person " + seed);

    private static readonly string[] LaunchStage = { "Launch" };

    private static readonly string[] OrbitStage = { "Launch", "Space", "Orbit:Home" };

    private (Dictionary<string, int[]> Table, int Offers) Tally(string[] milestones, int seeds, int rounds, bool chain = true)
    {
        var root = KspCorpus.InstallRoot!;
        var catalogue = ContractsCatalogue.FromInstall(root);
        var difficulty = DifficultyPresets.ForMode("Career");
        var parts = InstallCache.PartCatalogueFrom(Path.Combine(root, "GameData", "Squad", "Parts")).Item1.Parts;
        var testParts = parts.Where(p => TestSubjectData.ReadPart(p) is not null).Select(p => new ContractTestPart(p.Name, p.Name, TestSubjectData.ReadPart(p)!)).ToList();
        var table = new Dictionary<string, int[]>();
        var offers = 0;
        for (var seed = 1; seed <= seeds; seed++)
        {
            var state = new CareerState { Funds = 25_000 };
            var rewards = new CareerRewards(new FundsAccount(state, () => difficulty), new ReputationAccount(state, () => difficulty), null, () => difficulty);
            var engine = new ContractEngine(state, catalogue, rewards, () => difficulty, seed) { HomeBody = "Home", OfferProgressChain = chain };
            engine.World = () => World(testParts);
            state.Contracts!.Milestones.AddRange(milestones);
            for (var round = 0; round < rounds; round++)
            {
                engine.RefreshOffers(1000.0 + round * 86400.0, true);
                foreach (var o in engine.Offered)
                {
                    if (!table.TryGetValue(o.TypeName, out var row))
                        table[o.TypeName] = row = new int[3];
                    row[(int)o.Prestige]++;
                    offers++;
                }
            }
        }
        return (table, offers);
    }

    private static VesselObservation Ship(string body, ContractSituation situation) =>
        new("Probe", body, situation, 100_000, 2000, 0, null, null, null, false, new[] { "Jeb" }, System.Array.Empty<PartRef>(), System.Array.Empty<PartRef>());

    private static ContractEngine NewEngine(int seed)
    {
        var root = KspCorpus.InstallRoot!;
        var catalogue = ContractsCatalogue.FromInstall(root);
        var difficulty = DifficultyPresets.ForMode("Career");
        var state = new CareerState { Funds = 25_000 };
        var rewards = new CareerRewards(new FundsAccount(state, () => difficulty), new ReputationAccount(state, () => difficulty), null, () => difficulty);
        var engine = new ContractEngine(state, catalogue, rewards, () => difficulty, seed) { HomeBody = "Home", OfferProgressChain = true };
        engine.World = () => World(System.Array.Empty<ContractTestPart>());
        return engine;
    }

    private static string? ExploreOffer(ContractEngine engine) => engine.Offered.SingleOrDefault(c => c.TypeName == ContractTypes.Explore)?.Milestone;

    [InstallFact]
    public void The_explore_chain_is_offered_one_step_at_a_time_from_the_start()
    {
        if (KspCorpus.InstallRoot == null)
            return;
        var engine = NewEngine(3);
        engine.RefreshOffers(1000.0, false);
        Assert.Equal("Launch", ExploreOffer(engine));
        var launch = engine.Offered.Single(c => c.TypeName == ContractTypes.Explore);
        Assert.Null(launch.ExpireUt);
        // A refresh that throws the offers away puts the step straight back.
        engine.RefreshOffers(2000.0, true);
        Assert.Equal("Launch", ExploreOffer(engine));
        Assert.Null(engine.Accept(engine.Offered.Single(c => c.TypeName == ContractTypes.Explore).Id, 2000.0));
        engine.Observe(2005.0, new[] { Ship("Home", ContractSituation.PreLaunch) }); // plan 640: the launch is the vessel leaving the ground
        engine.Observe(2010.0, new[] { Ship("Home", ContractSituation.Flying) });
        Assert.Contains(engine.Archive, c => c.TypeName == ContractTypes.Explore && c.State == ContractState.Completed && c.Milestone == "Launch");
        Assert.Equal("Space", ExploreOffer(engine));
        engine.Observe(2020.0, new[] { Ship("Home", ContractSituation.SubOrbital) });
        Assert.Equal("Orbit:Home", ExploreOffer(engine));
        // An offer nobody accepted goes away when the step is done anyway, and the next one follows.
        engine.Observe(2030.0, new[] { Ship("Home", ContractSituation.Orbiting) });
        Assert.Equal("Flyby:Moon", ExploreOffer(engine));
        engine.Observe(2040.0, new[] { Ship("Moon", ContractSituation.Escaping) });
        Assert.Equal("Orbit:Moon", ExploreOffer(engine));
        engine.Observe(2050.0, new[] { Ship("Moon", ContractSituation.Orbiting) });
        Assert.Equal("Land:Moon", ExploreOffer(engine));
        engine.Observe(2060.0, new[] { Ship("Moon", ContractSituation.Landed) });
        Assert.Equal("Flyby:Minor", ExploreOffer(engine));
        Assert.Equal(1, engine.Offered.Count(c => c.TypeName == ContractTypes.Explore));
        engine.Tick(5_000_000.0);
        Assert.Equal(1, engine.Offered.Count(c => c.TypeName == ContractTypes.Explore));
    }

    [InstallFact]
    public void After_an_orbit_reached_through_observation_a_pool_of_eight_holds_two_2_star_and_one_3_star()
    {
        if (KspCorpus.InstallRoot == null)
            return;
        var mixes = new Dictionary<string, int>();
        for (var seed = 1; seed <= 20; seed++)
        {
            var engine = NewEngine(seed);
            engine.Tuning.OfferTarget = 8;
            engine.Observe(5.0, new[] { Ship("Home", ContractSituation.PreLaunch) });
            engine.Observe(10.0, new[] { Ship("Home", ContractSituation.Flying) });
            engine.Observe(20.0, new[] { Ship("Home", ContractSituation.Orbiting) });
            Assert.True(engine.Book.Has("Orbit:Home"));
            engine.RefreshOffers(1000.0, true);
            var generated = engine.Offered.Where(c => c.TypeName != ContractTypes.Explore).ToList();
            var mix = string.Join("/", new[] { ContractPrestige.Trivial, ContractPrestige.Significant, ContractPrestige.Exceptional }.Select(p => generated.Count(c => c.Prestige == p)));
            mixes[mix] = mixes.GetValueOrDefault(mix) + 1;
            Assert.True(generated.Count(c => c.Prestige == ContractPrestige.Significant) >= 2, mix);
            Assert.True(generated.Count(c => c.Prestige == ContractPrestige.Exceptional) >= 1, mix);
        }
        _out.WriteLine("pool of 8 (1 explore + generated) after orbit, 1/2/3-star counts over 20 seeds: " + string.Join(", ", mixes.Select(kv => kv.Key + " x" + kv.Value)));
    }

    [InstallFact]
    public void After_the_first_orbit_the_easy_prestige_is_no_longer_the_majority()
    {
        if (KspCorpus.InstallRoot == null)
            return;
        var launched = Tally(LaunchStage, 20, 10);
        var orbit = Tally(OrbitStage, 20, 10);
        // The types that choose their prestige (a flag, a science return and a rescue at the home body are easy by rule).
        var chooses = new[] { ContractTypes.Survey, ContractTypes.Test, ContractTypes.Satellite, ContractTypes.Tour, ContractTypes.Station, ContractTypes.Base };
        double Easy((Dictionary<string, int[]> Table, int Offers) r) => (double)r.Table.Where(kv => chooses.Contains(kv.Key)).Sum(kv => kv.Value[0]) / r.Table.Where(kv => chooses.Contains(kv.Key)).Sum(kv => kv.Value.Sum());
        Assert.True(Easy(orbit) < 0.45, "easy share after orbit " + Easy(orbit));
        Assert.True(Easy(launched) > 0.99);
    }

}
