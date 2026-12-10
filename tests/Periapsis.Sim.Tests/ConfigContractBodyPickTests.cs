// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Data.Config;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Contracts.Config;
using Periapsis.Sim.Contracts.Config.Expressions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1670: which body a configured contract expanded over a list of bodies is offered for. Every combination that can be made is equally likely, and a pack's types of each prestige level compete only with each
/// other, so SCANsat's home-system surveys stay on offer beside the next unreached planet's.
/// </summary>
[Trait("Tier", "Slow")]
public class ConfigContractBodyPickTests
{
    private static ConfigContractSet Load(string text)
    {
        var file = ConfigParser.Parse(text).File!;
        return ConfigContractLoader.Load(file.Nodes.Select(n => (n, "ContractPacks/Test/Test.cfg", n.Name == "CONTRACT_GROUP")));
    }
    // Plan 1670: the shape of SCANsat's own pack (a group whose DATA lists the home system, the other bodies with a surface, the reached ones and the next two unreached; a Trivial type expanded over the home
    // system and an Exceptional type expanded over the rest, limited to the reached and next unreached bodies), written here, not copied from the mod.
    private const string SurveyPack = @"
CONTRACT_GROUP
{
    name = Surveys
    maxSimultaneous = 10
    DATA
    {
        type = List<CelestialBody>
        requiredValue = false
        homeBodies = AllBodies().Where(cb => ((cb.IsHomeWorld() || cb.Parent().IsHomeWorld()) && cb.HasSurface()))
        otherBodies = AllBodies().Where(cb => cb.HasSurface() && cb != HomeWorld() && cb.Parent() != HomeWorld())
        reachedBodies = ReachedBodies().Where(cb => cb.HasSurface() && cb != HomeWorld() && cb.Parent() != HomeWorld())
        nextBodies = NextUnreachedBodies(2).Where(cb => cb.HasSurface() && cb != HomeWorld() && cb.Parent() != HomeWorld())
    }
}
CONTRACT_TYPE
{
    name = SurveyNear
    group = Surveys
    title = Survey @/near
    prestige = Trivial
    minExpiry = 1
    maxExpiry = 7
    targetBody = @/near
    rewardFunds = 40000
    DATA_EXPAND
    {
        type = CelestialBody
        near = @Surveys:homeBodies
    }
    DATA
    {
        type = CelestialBody
        uniquenessCheck = CONTRACT_ALL
        nearValid = @/near
    }
    PARAMETER
    {
        name = Cover
        type = SCANsatCoverage
        targetBody = @/near
        coverage = 75
        scanType = AltimetryLoRes
    }
}
CONTRACT_TYPE
{
    name = SurveyFar
    group = Surveys
    title = Survey @/far
    prestige = Exceptional
    minExpiry = 1
    maxExpiry = 7
    targetBody = @/far
    rewardFunds = 90000
    DATA_EXPAND
    {
        type = CelestialBody
        far = @Surveys:otherBodies
    }
    DATA
    {
        type = CelestialBody
        uniquenessCheck = CONTRACT_ALL
        farValid = @/far
    }
    DATA
    {
        type = List<CelestialBody>
        requiredValue = false
        reached = @Surveys:reachedBodies
        next = @Surveys:nextBodies
    }
    REQUIREMENT
    {
        name = Allowed
        type = Expression
        expression = (@/reached.Contains(@/far) || @/next.Contains(@/far)) == true
    }
    PARAMETER
    {
        name = Cover
        type = SCANsatCoverage
        targetBody = @/far
        coverage = 95
        scanType = AltimetryHiRes
    }
}
";

    private static ContractFixture SurveyCareer(params string[] milestones)
    {
        var set = Load(SurveyPack);
        var f = new ContractFixture().WithProgress(milestones);
        f.Engine.HomeBody = "Kerbin";
        f.Engine.World = () => new ContractWorldInfo(ConfigWorld.Fake().Bodies, Array.Empty<ContractTestPart>(), _ => true, n => n, null);
        f.Engine.ConfigContracts = new Lazy<ConfigContractSet?>(() => set);
        f.Engine.ConfigWorldProvider = () =>
        {
            var world = ConfigWorld.Fake(3);
            world.ScanCoverage = (body, bits) => 10.0;
            return world;
        };
        return f;
    }

    /// <summary>How often each body's survey contract was on the offer list, checked every half day for 60 days (offers expire and are replaced).</summary>
    private static Dictionary<string, int> SurveyBodiesOffered(ContractFixture f)
    {
        var seen = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var step = 0; step < 120; step++)
        {
            f.Engine.Tick(f.Ut + step * 43200.0);
            foreach (var c in f.Engine.Offered.Where(c => c.TypeName.StartsWith("Survey", StringComparison.Ordinal)))
            {
                var body = c.Body ?? "?";
                seen[body] = seen.GetValueOrDefault(body) + 1;
            }
        }
        return seen;
    }

    [Theory]
    [InlineData("Land:Mun|Land:Minmus", "Kerbin,Mun,Minmus,Moho")] // the moons reached: the next unreached planet is Moho
    [InlineData("Land:Mun|Land:Minmus|Orbit:Moho|Flyby:Eve|Flyby:Gilly", "Kerbin,Mun,Minmus,Moho,Eve,Duna")] // further out: the earlier bodies stay on offer
    public void Survey_contracts_are_offered_for_every_qualifying_body_not_only_the_next_milestone(string milestones, string expected)
    {
        var f = SurveyCareer(new[] { "Space", "Orbit:Kerbin" }.Concat(milestones.Split('|')).ToArray());
        var seen = SurveyBodiesOffered(f);
        var total = seen.Values.Sum();
        foreach (var body in expected.Split(','))
        {
            // each qualifying body is on the list for a fair share of the time, not left out behind the milestone body
            Assert.True(seen.GetValueOrDefault(body) >= total / 20, $"{body}: {seen.GetValueOrDefault(body)} of {total} ({string.Join(", ", seen.Select(kv => kv.Key + " " + kv.Value))})");
        }
    }

    [Fact]
    public void The_combination_is_picked_evenly_among_those_that_can_be_made()
    {
        // the far type with the moons and the inner planet reached: Moho (reached), Eve and Gilly (next unreached) qualify; Moho follows four bodies that fail, Eve and Gilly follow Moho
        var f = SurveyCareer("Space", "Orbit:Kerbin", "Land:Mun", "Land:Minmus", "Flyby:Moho");
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < 90; i++)
        {
            f.Engine.Book.NextId += 5;
            var offer = f.Engine.OfferConfigured("SurveyFar", f.Ut, out var skip);
            Assert.True(offer is not null, skip);
            counts[offer!.Body!] = counts.GetValueOrDefault(offer.Body!) + 1;
            f.Engine.Book.Contracts.Remove(offer);
        }
        Assert.Equal(new[] { "Eve", "Gilly", "Moho" }, counts.Keys.OrderBy(k => k, StringComparer.Ordinal));
        Assert.All(counts.Values, n => Assert.InRange(n, 15, 50)); // 30 each when even; counting on from a random start gave Moho about 80 %
    }

}

