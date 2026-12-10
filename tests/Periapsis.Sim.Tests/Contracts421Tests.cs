// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Xunit;
using Xunit.Abstractions;
using static Periapsis.Sim.Tests.ContractFixture;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 421 (career step 09): generation, the state machine, parameter checks on simulated observations and events, deadlines, rewards and the save round trip, on the small catalogue of
/// <see cref="ContractFixture"/> (round numbers, a plain agency, a day of 100 seconds). Expected amounts are worked by hand from those numbers.
/// </summary>
public class Contracts421Tests
{
    private readonly ITestOutputHelper _out;

    public Contracts421Tests(ITestOutputHelper output) => _out = output;

    private static string Describe(IEnumerable<Contract> contracts) => string.Join(" | ", contracts.Select(ContractGenerator.Describe));

    // ---- generation -------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_same_seed_makes_the_same_offers_and_another_seed_makes_other_ones()
    {
        var a = new ContractFixture(seed: 11).WithProgress("Space", "Orbit:Home");
        var b = new ContractFixture(seed: 11).WithProgress("Space", "Orbit:Home");
        var c = new ContractFixture(seed: 12).WithProgress("Space", "Orbit:Home");
        a.Engine.RefreshOffers(a.Ut, false);
        b.Engine.RefreshOffers(b.Ut, false);
        c.Engine.RefreshOffers(c.Ut, false);
        _out.WriteLine(Describe(a.Engine.Offered));
        Assert.Equal(Describe(a.Engine.Offered), Describe(b.Engine.Offered));
        Assert.Equal(a.Engine.Offered.Select(o => o.Seed), b.Engine.Offered.Select(o => o.Seed));
        // Many seeds: at least one differs from seed 11 (one coincidence is possible, all of them is not).
        var different = 0;
        for (var seed = 12; seed < 30; seed++)
        {
            var f = new ContractFixture(seed: seed).WithProgress("Space", "Orbit:Home");
            f.Engine.RefreshOffers(f.Ut, false);
            if (Describe(f.Engine.Offered) != Describe(a.Engine.Offered))
                different++;
        }
        Assert.True(different >= 10, different + " of 18 other seeds differ");
        Assert.NotNull(c.Engine.Offered);
    }

    [Fact]
    public void The_offer_list_is_filled_to_the_target_and_no_further()
    {
        var f = new ContractFixture().WithProgress("Space", "Orbit:Home");
        Assert.Equal(3, f.Engine.RefreshOffers(f.Ut, false));
        Assert.Equal(3, f.Engine.Offered.Count);
        Assert.Equal(0, f.Engine.RefreshOffers(f.Ut, false));
        Assert.Equal(3, f.Notices.Count(n => n.Kind == ContractNoticeKind.Offered));
    }

    [Fact]
    public void A_target_of_zero_still_leaves_the_minimum_when_anything_is_eligible()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 0);
        f.Engine.RefreshOffers(f.Ut, false);
        Assert.Equal(2, f.Engine.Offered.Count);
    }

    [Fact]
    public void Nothing_is_offered_without_a_world_and_a_world_without_anything_eligible_makes_nothing()
    {
        var f = new ContractFixture();
        f.Engine.World = () => null;
        Assert.Equal(0, f.Engine.RefreshOffers(f.Ut, false));
        Assert.Empty(f.Engine.Offered);
    }

    [Fact]
    public void A_new_game_is_offered_only_what_its_progress_allows()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 12);
        f.Engine.RefreshOffers(f.Ut, false);
        var types = f.Engine.Offered.Select(o => o.TypeName).ToHashSet();
        _out.WriteLine(Describe(f.Engine.Offered));
        // No orbit yet: no satellite and no rescue; no other body reached: nothing at the moon; no space: no sub-orbital test.
        Assert.DoesNotContain(ContractTypes.Satellite, types);
        Assert.DoesNotContain(ContractTypes.Recovery, types);
        Assert.DoesNotContain(f.Engine.Offered, o => o.Body == "Moon");
        Assert.All(f.Engine.Offered, o => Assert.Equal(ContractPrestige.Trivial, o.Prestige));
        Assert.All(f.Engine.Offered.Where(o => o.TypeName == ContractTypes.Test), o =>
            Assert.DoesNotContain(o.Parameters, p => p.TestSituation is ContractSituation.SubOrbital or ContractSituation.Orbiting or ContractSituation.Escaping));
    }

    [Fact]
    public void An_orbit_opens_satellites_and_rescues_and_a_reached_moon_opens_the_moon()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 40).WithProgress("Space", "Orbit:Home", "Orbit:Moon", "Land:Moon");
        f.Engine.RefreshOffers(f.Ut, false);
        var types = f.Engine.Offered.Select(o => o.TypeName).ToHashSet();
        _out.WriteLine(Describe(f.Engine.Offered));
        Assert.Contains(ContractTypes.Satellite, types);
        Assert.Contains(ContractTypes.Recovery, types);
        Assert.Contains(f.Engine.Offered, o => o.Body == "Moon");
        Assert.Contains(f.Engine.Offered, o => o.Prestige != ContractPrestige.Trivial);
        Assert.DoesNotContain(f.Engine.Offered, o => o.Body == "Sun");
        // Offers are never duplicates.
        var keys = f.Engine.Offered.Select(o => o.TypeName + "/" + o.Body + "/" + string.Join(",", o.Parameters.Select(p => p.PartName + p.Scope + p.TestSituation))).ToList();
        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Fact]
    public void Offers_carry_an_expiry_inside_the_types_window_and_a_deadline_from_the_data()
    {
        var f = new ContractFixture();
        f.Engine.RefreshOffers(f.Ut, false);
        Assert.All(f.Engine.Offered, o =>
        {
            Assert.InRange(o.ExpireUt!.Value - f.Ut, 1 * 100.0 - 1e-6, 2 * 100.0 + 1e-6);
            Assert.Equal(10 * 100.0, o.DeadlineSeconds!.Value, 9);
            Assert.Equal("Plain Agency", o.Agent);
        });
    }

    // ---- rewards worked by hand -------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_trivial_flag_at_home_pays_the_data_numbers_and_one_at_the_moon_scales_by_prestige_and_body()
    {
        var f = new ContractFixture().WithProgress("Space", "Orbit:Home");
        f.Engine.RefreshOffers(f.Ut, false);
        var home = f.Engine.Offered.FirstOrDefault(o => o.TypeName == ContractTypes.Flag && o.Body == "Home");
        Assert.NotNull(home);
        // Plan 782: a home flag is a quarter of the 40,000 base (10,000 in all: 30 % at acceptance); reputation 10 and 5 as the data says.
        Assert.Equal(3000.0, home!.Rewards.AdvanceFunds, 9);
        Assert.Equal(7000.0, home.Rewards.RewardFunds, 9);
        Assert.Equal(10.0, home.Rewards.RewardReputation, 9);
        Assert.Equal(5.0, home.Rewards.FailureReputation, 9);

        var g = new ContractFixture(tune: t => t.OfferTarget = 40).WithProgress("Space", "Orbit:Home", "Orbit:Moon", "Land:Moon");
        g.Engine.RefreshOffers(g.Ut, false);
        var moon = g.Engine.Offered.First(o => o.TypeName == ContractTypes.Flag && o.Body == "Moon");
        // Plan 782: the moon's flag pays 40,000 x its landing factor (recovery slot 2 stand-in: 2 x e^(400/1800)); the stars no longer scale the funds, they still scale the reputation.
        var land = PricingFixtureNumbers.MoonLand;
        var pay = 40_000 * land;
        var advance = System.Math.Round(pay * 0.3);
        Assert.Equal(advance, moon.Rewards.AdvanceFunds, 9);
        Assert.Equal(System.Math.Round(pay) - advance, moon.Rewards.RewardFunds, 9);
        Assert.Equal(System.Math.Round(10 * (moon.Prestige == ContractPrestige.Significant ? 1.5 : 2.0) * land), moon.Rewards.RewardReputation, 9);
    }

    [Fact]
    public void A_home_satellite_uses_the_types_home_multipliers()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 40).WithProgress("Space", "Orbit:Home");
        f.Engine.RefreshOffers(f.Ut, false);
        var sat = f.Engine.Offered.First(o => o.TypeName == ContractTypes.Satellite && o.Body == "Home");
        var request = sat.Parameters.Any(p => p.Kind == ParameterKind.HasPart);
        // Plan 782: the funds are 40,000 (no home multiplier; 10,000 more with the part request), 70 % at completion; reputation keeps the home x1.25.
        var orbitFactor = sat.TitleKey == ContractTextKeys.SatellitePolarTitle ? 1.3 : sat.TitleKey == ContractTextKeys.SatelliteSpecificTitle ? 1.4 : 1.0;
        var total = 40_000.0 * orbitFactor + (request ? 10_000.0 : 0.0);
        Assert.Equal(System.Math.Round(total) - System.Math.Round(total * 0.3), sat.Rewards.RewardFunds, 9);
        Assert.Equal(System.Math.Round(10 * 1.25 * Scale(sat, rep: true)), sat.Rewards.RewardReputation, 9);
        if (request)
            Assert.True(sat.Rewards.RewardScience >= 7.0 - 1e-9); // the request's minimum science
    }

    private static double Scale(Contract c, bool rep = false) => c.Prestige switch
    {
        ContractPrestige.Trivial => 1.0,
        ContractPrestige.Significant => 1.5,
        _ => 2.0,
    };

    // ---- accept, decline, cancel ------------------------------------------------------------------------------------------------------

    [Fact]
    public void Accepting_pays_the_advance_starts_the_deadline_and_raises_the_types_weight()
    {
        var f = new ContractFixture().WithProgress("Space");
        f.Engine.RefreshOffers(f.Ut, false);
        var flag = f.Offer(ContractTypes.Flag);
        var before = f.State.Funds;
        Assert.Null(f.Engine.Accept(flag.Id, f.Ut));
        Assert.Equal(ContractState.Active, flag.State);
        Assert.Equal(before + 3000.0, f.State.Funds, 9); // plan 782: 30 % of the home flag's 10,000
        Assert.Equal(f.Ut + 1000.0, flag.DeadlineUt!.Value, 9);
        Assert.Equal(42.0, f.Engine.WeightOf(ContractTypes.Flag), 9); // 30 + 12
        Assert.Contains(f.Notices, n => n.Kind == ContractNoticeKind.Accepted && n.Reward!.Funds == 3000.0);
    }

    [Fact]
    public void The_active_limit_refuses_with_text_and_a_finished_contract_makes_room()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 6);
        f.Engine.ActiveLimit = () => 1;
        f.Engine.RefreshOffers(f.Ut, false);
        var first = f.Engine.Offered[0];
        var second = f.Engine.Offered[1];
        Assert.Null(f.Engine.Accept(first.Id, f.Ut));
        var refusal = f.Engine.Accept(second.Id, f.Ut);
        Assert.NotNull(refusal);
        Assert.Contains("1 contract", refusal);
        Assert.Equal(ContractState.Offered, second.State);
        Assert.Null(f.Engine.Cancel(first.Id, f.Ut));
        Assert.Null(f.Engine.Accept(second.Id, f.Ut));
    }

    [Fact]
    public void Declining_lowers_the_weight_and_charges_only_what_the_tuning_and_the_difficulty_say()
    {
        var f = new ContractFixture(tune: t => t.DeclineReputationFraction = 0.4);
        f.Difficulty.DeclinePenaltyMultiplier = 2.0;
        f.Engine.RefreshOffers(f.Ut, false);
        var flag = f.Offer(ContractTypes.Flag);
        var preview = f.Engine.PreviewOf(flag).Decline;
        Assert.Null(f.Engine.Decline(flag.Id, f.Ut));
        // Failure reputation 5 x 0.4 x 2 = 4 lost.
        Assert.Equal(-4.0, preview.Reputation, 9);
        Assert.Equal(-4.0, f.State.Reputation, 9);
        Assert.Equal(22.0, f.Engine.WeightOf(ContractTypes.Flag), 9); // 30 - 8
        Assert.Equal(ContractState.Declined, flag.State);
        Assert.Contains(flag, f.Engine.Archive);
    }

    [Fact]
    public void Declining_costs_nothing_by_default()
    {
        var f = new ContractFixture();
        f.Engine.RefreshOffers(f.Ut, false);
        var flag = f.Offer(ContractTypes.Flag);
        f.Engine.Decline(flag.Id, f.Ut);
        Assert.Equal(0.0, f.State.Reputation, 9);
        Assert.DoesNotContain(f.Notices, n => n.Kind == ContractNoticeKind.Declined && n.Reward is not null);
    }

    [Fact]
    public void The_weight_stays_between_the_data_bounds()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 20);
        f.WithProgress("Space", "Orbit:Home");
        f.Engine.ActiveLimit = () => 100;
        for (var i = 0; i < 8; i++)
        {
            f.Engine.RefreshOffers(f.Ut + i, true);
            foreach (var o in f.Engine.Offered.Where(o => o.TypeName == ContractTypes.Flag).ToList())
                f.Engine.Decline(o.Id, f.Ut);
        }
        Assert.Equal(10.0, f.Engine.WeightOf(ContractTypes.Flag), 9); // never below the minimum
        var g = new ContractFixture().WithProgress("Space");
        g.Engine.ActiveLimit = () => 100;
        for (var i = 0; i < 8; i++)
        {
            g.Engine.RefreshOffers(g.Ut + i, true);
            if (g.Engine.Offered.FirstOrDefault(o => o.TypeName == ContractTypes.Flag) is { } o)
                g.Engine.Accept(o.Id, g.Ut);
        }
        Assert.True(g.Engine.WeightOf(ContractTypes.Flag) <= 90.0 + 1e-9);
    }

    [Fact]
    public void Cancelling_charges_the_failure_penalties_and_takes_the_stranded_person_away()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 40).WithProgress("Space", "Orbit:Home");
        f.Engine.RefreshOffers(f.Ut, false);
        var rescue = f.Offer(ContractTypes.Recovery);
        Assert.Null(f.Engine.Accept(rescue.Id, f.Ut));
        Assert.Single(f.Host.Spawned);
        Assert.Equal(rescue.Parameters[0].PersonName, f.Host.Spawned[0].Person);
        var funds = f.State.Funds;
        var rep = f.State.Reputation;
        Assert.Null(f.Engine.Cancel(rescue.Id, f.Ut));
        // Recovery failure reputation 15 at Trivial x1: 15 lost; failure funds 0.
        Assert.Equal(rep - 15.0, f.State.Reputation, 9);
        Assert.Equal(funds, f.State.Funds, 9);
        Assert.Equal(new[] { f.Host.Spawned[0].Person }, f.Host.Removed);
        Assert.Equal(ContractState.Cancelled, rescue.State);
        Assert.NotNull(f.Engine.Cancel(rescue.Id, f.Ut));
    }

    [Fact]
    public void A_rescue_that_cannot_place_its_person_is_not_accepted()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 40).WithProgress("Space", "Orbit:Home");
        f.Engine.RefreshOffers(f.Ut, false);
        var rescue = f.Offer(ContractTypes.Recovery);
        f.Host.Succeeds = false;
        Assert.NotNull(f.Engine.Accept(rescue.Id, f.Ut));
        Assert.Equal(ContractState.Offered, rescue.State);
        Assert.Equal(0.0, f.State.Funds - 100_000, 9);
    }

    // ---- parameters -------------------------------------------------------------------------------------------------------------------

    private static (ContractFixture F, Contract C) Accepted(string type, Action<ContractFixture>? setup = null, double target = 3, params string[] progress)
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 40).WithProgress(progress.Length == 0 ? new[] { "Space", "Orbit:Home" } : progress);
        setup?.Invoke(f);
        f.Engine.RefreshOffers(f.Ut, false);
        var c = f.Engine.Offered.First(o => o.TypeName == type);
        Assert.Null(f.Engine.Accept(c.Id, f.Ut, Array.Empty<VesselObservation>()));
        return (f, c);
    }

    [Fact]
    public void A_flag_contract_completes_when_a_flag_is_planted_at_its_body_and_pays()
    {
        var (f, c) = Accepted(ContractTypes.Flag);
        // A flag at the moon is not the contract's body (it earns its own first-flag milestone, counted before the real test starts).
        f.Engine.OnFlagPlanted("Moon", f.Ut + 1);
        Assert.Equal(ContractState.Active, c.State);
        var funds = f.State.Funds;
        var rep = f.State.Reputation;
        f.Engine.OnFlagPlanted(c.Body!, f.Ut + 2);
        Assert.Equal(ContractState.Completed, c.State);
        // Plan 782: the completion share of the flag's price (the advance came at acceptance), plus the home first-flag milestone (a flag at the moon was planted, and paid, before).
        var pay = c.Body == "Home" ? 10_000.0 : 40_000 * PricingFixtureNumbers.MoonLand;
        var milestoneFunds = c.Body == "Home" ? System.Math.Round(10_000 * 0.2) : 0.0;
        Assert.Equal(funds + System.Math.Round(pay) - System.Math.Round(pay * 0.3) + milestoneFunds, f.State.Funds, 6);
        Assert.True(f.State.Reputation > rep);
        Assert.Contains(f.Notices, n => n.Kind == ContractNoticeKind.Completed && n.Contract == c);
    }

    [Fact]
    public void A_science_contract_completes_on_science_from_its_body_and_scope_only()
    {
        var (f, c) = Accepted(ContractTypes.Science);
        var p = c.Parameters[0];
        var wrong = p.Scope == ScienceScope.Space ? ScienceScope.Surface : ScienceScope.Space;
        f.Engine.OnScience(p.Body!, wrong, f.Ut + 1);
        f.Engine.OnScience("Elsewhere", p.Scope, f.Ut + 1);
        Assert.Equal(ContractState.Active, c.State);
        var points = f.SciencePoints;
        f.Engine.OnScience(p.Body!, p.Scope, f.Ut + 2);
        Assert.Equal(ContractState.Completed, c.State);
        Assert.True(f.SciencePoints > points); // the contract's 3 (times prestige and body) and the milestone's
    }

    [Fact]
    public void A_science_contract_asks_for_as_many_different_experiments_as_it_has_stars_and_pays_for_each()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 40).WithProgress("Space", "Orbit:Home", "Orbit:Moon", "Land:Moon");
        f.Engine.RefreshOffers(f.Ut, false);
        var science = f.Engine.Offered.Where(o => o.TypeName == ContractTypes.Science).ToList();
        Assert.NotEmpty(science);
        foreach (var o in science)
        {
            var p = o.Parameters[0];
            var results = ContractPricing.ScienceResults(o.Prestige);
            Assert.Equal(results, p.Count);
            var body = o.Body == "Home" ? ContractFixture.Home : ContractFixture.Moon;
            var pay = f.Engine.Generator.Pricing.SciencePay(body, p.Scope!.Value, results);
            Assert.Equal(System.Math.Round(pay), o.Rewards.AdvanceFunds + o.Rewards.RewardFunds, 0);
        }
        // Three stars: the same experiment twice does not count, a third different one completes it; a result with no experiment named counts as one of its own.
        var (g, c) = Accepted(ContractTypes.Science);
        var asked = c.Parameters[0];
        asked.Count = 3;
        g.Engine.OnScience(asked.Body!, asked.Scope, g.Ut + 1, null, "temperatureScan");
        g.Engine.OnScience(asked.Body!, asked.Scope, g.Ut + 2, null, "temperatureScan");
        Assert.Equal(ContractState.Active, c.State);
        Assert.Single(asked.Results);
        g.Engine.OnScience(asked.Body!, asked.Scope, g.Ut + 3, null, "barometerScan");
        Assert.Equal(ContractState.Active, c.State);
        g.Engine.OnScience(asked.Body!, asked.Scope, g.Ut + 4, null, "gravityScan");
        Assert.Equal(ContractState.Completed, c.State);
    }

    [Fact]
    public void A_milestone_at_another_body_is_paid_once_in_all_the_rest_comes_with_the_explore_offer()
    {
        var f = new ContractFixture().WithProgress("Launch", "Space", "Orbit:Home");
        f.Engine.OfferProgressChain = true;
        var pricing = f.Engine.Generator.Pricing;
        var moon = ContractFixture.Moon;
        // The passive part at the moon is PassiveBodyRatio (0.3; the fixture's catalogue names none, so the default) of the step, the offer for the step pays the other 0.7: 1.0 in all, as at home 0.2 + 0.8.
        Assert.Equal(0.3, f.Engine.Tuning.MilestoneFraction(false), 9);
        Assert.Equal(0.2, f.Engine.Tuning.MilestoneFraction(true), 9);
        f.Engine.EnsureProgressOffers(f.Ut);
        var offer = f.Engine.Offered.First(o => o.TypeName == ContractTypes.Explore);
        Assert.Equal("Flyby:Moon", offer.Milestone);
        var total = pricing.MilestonePay("Flyby", moon);
        var funds = f.State.Funds;
        f.Engine.ReachMilestone("Flyby:Moon", "Moon", f.Ut + 1);
        var passive = f.State.Funds - funds;
        Assert.Equal(System.Math.Round(total * 0.3), passive, 6);
        Assert.Equal(System.Math.Round(total * 0.7), offer.Rewards.RewardFunds, 0);
        Assert.Equal(total, passive + offer.Rewards.RewardFunds, 0);
    }

    private static ContractParameter TestParameter(Contract c) => c.Parameters.Single(p => p.Kind == ParameterKind.TestPart);

    /// <summary>Makes the accepted test a flying one at 1000 to 5000 m (the fixture engine's limits), whatever situation the generator drew.</summary>
    private static ContractParameter FlyingTest(Contract c)
    {
        var p = TestParameter(c);
        p.TestSituation = ContractSituation.Flying;
        p.Constraints = ContractGenerator.PlanTest(Engine1Module(Limit("ALTITUDE", "GT", 1000), Limit("ALTITUDE", "LT", 5000, "Trivial")), ContractPrestige.Trivial, Home, ContractSituation.Flying)!;
        return p;
    }

    [Fact]
    public void A_part_test_needs_the_part_activated_in_its_situation_inside_its_limits()
    {
        var (f, c) = Accepted(ContractTypes.Test);
        var p = FlyingTest(c);
        var activated = new[] { new PartRef("p1", "engineX") };
        var parts = activated;
        var situation = p.TestSituation!.Value;
        // Not activated: nothing.
        f.Engine.Observe(f.Ut + 1, new[] { Obs("v", p.Body!, situation, altitude: 2000, parts: parts) });
        Assert.Equal(ContractState.Active, c.State);
        Assert.Equal("not activated", p.Detail);
        // Activated, but below the 1000 m floor: no, and the note says why.
        f.Engine.Observe(f.Ut + 2, new[] { Obs("v", p.Body!, situation, altitude: 500, parts: parts, activated: activated) });
        Assert.Equal(ContractState.Active, c.State);
        Assert.Contains("altitude 500", p.Detail);
        // Wrong body: no.
        f.Engine.Observe(f.Ut + 3, new[] { Obs("v", "Elsewhere", situation, altitude: 2000, parts: parts, activated: activated) });
        Assert.Equal(ContractState.Active, c.State);
        // That part was activated outside the limits, so it does not count now that the vessel is inside them: another one activated there does.
        f.Engine.Observe(f.Ut + 4, new[] { Obs("v", p.Body!, situation, altitude: 2000, parts: parts, activated: activated) });
        Assert.Equal(ContractState.Active, c.State);
        var second = new PartRef("p2", "engineX");
        var both = new[] { activated[0], second };
        f.Engine.Observe(f.Ut + 5, new[] { Obs("v", p.Body!, situation, altitude: 2000, parts: both, activated: both) });
        Assert.Equal(ContractState.Completed, c.State);
        Assert.Equal("v", p.MetBy);
    }

    [Fact]
    public void The_tracker_note_names_the_first_unmet_condition_the_place_then_the_activation_then_the_limit()
    {
        var (f, c) = Accepted(ContractTypes.Test);
        var p = FlyingTest(c);
        p.TestSituation = ContractSituation.Splashed;
        var part = new[] { new PartRef("p1", "engineX") };
        // Flying where a splashdown is asked for: the place, not "not activated", even with the part staged.
        f.Engine.Observe(f.Ut + 1, new[] { Obs("v", p.Body!, ContractSituation.Flying, altitude: 2000, parts: part, activated: part) });
        Assert.Equal("needs: splashed down at " + p.Body + ", now flying at " + p.Body, p.Detail);
        // Another body names it too.
        f.Engine.Observe(f.Ut + 2, new[] { Obs("v", "Elsewhere", ContractSituation.Splashed, parts: part) });
        Assert.Equal("needs: splashed down at " + p.Body + ", now splashed down at Elsewhere", p.Detail);
        // In the right place and not staged: the activation.
        p.Constraints = new List<ParamConstraint>();
        f.Engine.Observe(f.Ut + 3, new[] { Obs("v", p.Body!, ContractSituation.Splashed, parts: part) });
        Assert.Equal("not activated", p.Detail);
        // Staged in the right place with a limit off: the limit.
        p.Constraints = new List<ParamConstraint> { new() { Type = "SPEED", Test = "GT", Number = 50 } };
        f.Engine.Observe(f.Ut + 4, new[] { Obs("v", p.Body!, ContractSituation.Splashed, speed: 3, parts: part, activated: part) });
        Assert.StartsWith("activated, but speed 3 is not above 50", p.Detail);
        Assert.Equal(ContractState.Active, c.State);
    }

    [Fact]
    public void A_part_already_active_when_the_vessel_enters_the_parameters_does_not_count_until_it_is_activated_again()
    {
        var (f, c) = Accepted(ContractTypes.Test);
        var p = FlyingTest(c);
        var part = new[] { new PartRef("p1", "engineX") };
        // Staged on the pad (landed), then the vessel climbs into the window with it still active.
        f.Engine.Observe(f.Ut + 1, new[] { Obs("v", p.Body!, ContractSituation.Landed, parts: part, activated: part) });
        f.Engine.Observe(f.Ut + 2, new[] { Obs("v", p.Body!, ContractSituation.Flying, altitude: 2000, parts: part, activated: part) });
        Assert.Equal(ContractState.Active, c.State);
        Assert.Contains("activated again", p.Detail);
        // It is shut down (no longer active) and lit again inside the window: now it counts.
        f.Engine.Observe(f.Ut + 3, new[] { Obs("v", p.Body!, ContractSituation.Flying, altitude: 2000, parts: part) });
        f.Engine.Observe(f.Ut + 4, new[] { Obs("v", p.Body!, ContractSituation.Flying, altitude: 2000, parts: part, activated: part) });
        Assert.Equal(ContractState.Completed, c.State);
    }

    [Fact]
    public void A_landed_requirement_accepts_the_launch_site_and_a_launch_site_requirement_does_not_accept_landed_elsewhere()
    {
        Assert.True(ContractEngine.SituationMeets(ContractSituation.PreLaunch, ContractSituation.Landed));
        Assert.True(ContractEngine.SituationMeets(ContractSituation.Landed, ContractSituation.Landed));
        Assert.True(ContractEngine.SituationMeets(ContractSituation.PreLaunch, ContractSituation.PreLaunch));
        Assert.False(ContractEngine.SituationMeets(ContractSituation.Landed, ContractSituation.PreLaunch));
        Assert.False(ContractEngine.SituationMeets(ContractSituation.Splashed, ContractSituation.Landed));
        Assert.False(ContractEngine.SituationMeets(ContractSituation.Flying, ContractSituation.Landed));
        Assert.False(ContractEngine.SituationMeets(ContractSituation.Landed, null));
    }

    [Fact]
    public void A_test_asked_landed_is_met_on_the_pad_and_one_asked_at_the_launch_site_is_not_met_landed_elsewhere()
    {
        var (f, c) = Accepted(ContractTypes.Test);
        var p = FlyingTest(c);
        p.UseStaging = false;
        p.Constraints = new List<ParamConstraint>();
        var part = new PartRef("p1", "engineX");
        p.TestSituation = ContractSituation.Landed;
        Assert.Null(ContractEngine.TestRefusal(p, Obs("v", p.Body!, ContractSituation.PreLaunch)));
        Assert.Null(ContractEngine.TestRefusal(p, Obs("v", p.Body!, ContractSituation.Landed)));
        Assert.NotNull(ContractEngine.TestRefusal(p, Obs("v", p.Body!, ContractSituation.Flying, altitude: 2000)));
        p.TestSituation = ContractSituation.PreLaunch;
        Assert.Null(ContractEngine.TestRefusal(p, Obs("v", p.Body!, ContractSituation.PreLaunch)));
        Assert.StartsWith("needs: at the launch site", ContractEngine.TestRefusal(p, Obs("v", p.Body!, ContractSituation.Landed)));
    }

    [Fact]
    public void Plan507_a_decoupler_type_test_part_staged_on_the_pad_is_judged_on_the_vessel_it_left_not_on_the_debris()
    {
        var (f, c) = Accepted(ContractTypes.Test);
        var p = FlyingTest(c);
        p.PartName = "pylonX";
        p.TestSituation = ContractSituation.Landed;
        p.Constraints = new List<ParamConstraint>();
        // The debris the pylon became is airborne for a moment: polling alone never completes it and must not be the judge.
        var pylon = new PartRef("p1", "pylonX");
        f.Engine.Observe(f.Ut + 1, new[] { Obs("debris", p.Body!, ContractSituation.Flying, altitude: 3, parts: new[] { pylon }) });
        Assert.Equal(ContractState.Active, c.State);
        // At the moment of staging the vessel it was on stands on the pad.
        Assert.True(f.Engine.OnPartsActivated(Obs("pod", p.Body!, ContractSituation.PreLaunch, parts: new[] { pylon }), new[] { pylon }, f.Ut + 2));
        Assert.Equal(ContractState.Completed, c.State);
    }

    [Fact]
    public void Plan507_a_decoupler_type_test_part_fired_in_the_wrong_place_does_not_count()
    {
        var (f, c) = Accepted(ContractTypes.Test);
        var p = FlyingTest(c);
        p.PartName = "pylonX";
        p.TestSituation = ContractSituation.Landed;
        p.Constraints = new List<ParamConstraint>();
        var pylon = new PartRef("p1", "pylonX");
        Assert.False(f.Engine.OnPartsActivated(Obs("pod", p.Body!, ContractSituation.Flying, altitude: 2000, parts: new[] { pylon }), new[] { pylon }, f.Ut + 1));
        Assert.Equal(ContractState.Active, c.State);
    }

    [Fact]
    public void Plan507_an_engine_type_test_part_staged_on_the_pad_still_completes_through_the_polled_check()
    {
        var (f, c) = Accepted(ContractTypes.Test);
        var p = FlyingTest(c);
        p.TestSituation = ContractSituation.Landed;
        p.Constraints = new List<ParamConstraint>();
        var part = new[] { new PartRef("p1", "engineX") };
        f.Engine.Observe(f.Ut + 1, new[] { Obs("v", p.Body!, ContractSituation.Landed, parts: part) });
        Assert.Equal(ContractState.Active, c.State);
        f.Engine.Observe(f.Ut + 2, new[] { Obs("v", p.Body!, ContractSituation.PreLaunch, parts: part, activated: part) });
        Assert.Equal(ContractState.Completed, c.State);
    }

    [Fact]
    public void Running_the_test_by_hand_counts_only_inside_the_parameters_and_says_why_not()
    {
        var (f, c) = Accepted(ContractTypes.Test);
        var p = FlyingTest(c);
        p.UseStaging = false;
        var part = new PartRef("p1", "engineX");
        Assert.Same(p, f.Engine.ActiveTestFor("engineX"));
        Assert.Null(f.Engine.ActiveTestFor("other"));
        var low = Obs("v", p.Body!, ContractSituation.Flying, altitude: 500);
        Assert.Contains("altitude 500", ContractEngine.TestRefusal(p, low));
        Assert.Contains("altitude 500", f.Engine.RunTest(low, part, f.Ut + 1));
        Assert.Equal(ContractState.Active, c.State);
        var wrong = Obs("v", p.Body!, ContractSituation.Landed, altitude: 2000);
        Assert.StartsWith("needs: flying", f.Engine.RunTest(wrong, part, f.Ut + 2));
        Assert.Equal("no contract tests this part", f.Engine.RunTest(low, new PartRef("p9", "other"), f.Ut + 3));
        var good = Obs("v", p.Body!, ContractSituation.Flying, altitude: 2000);
        Assert.Null(ContractEngine.TestRefusal(p, good));
        Assert.Null(f.Engine.RunTest(good, part, f.Ut + 4));
        Assert.Equal(ContractState.Completed, c.State);
        Assert.Null(f.Engine.ActiveTestFor("engineX"));
    }

    [Fact]
    public void The_run_test_action_state_is_greyed_with_the_reason_when_not_controlled_or_outside_the_parameters()
    {
        var (_, c) = Accepted(ContractTypes.Test);
        var p = FlyingTest(c);
        var good = Obs("v", p.Body!, ContractSituation.Flying, altitude: 2000);
        Assert.Equal((true, (string?)null), Periapsis.Sim.Presentation.DemoFreePlaySession.ContractRunTestState(p, true, good));
        Assert.Equal((false, (string?)"not controlled"), Periapsis.Sim.Presentation.DemoFreePlaySession.ContractRunTestState(p, false, good));
        var (enabled, reason) = Periapsis.Sim.Presentation.DemoFreePlaySession.ContractRunTestState(p, true, Obs("v", p.Body!, ContractSituation.Landed));
        Assert.False(enabled);
        Assert.StartsWith("needs: flying", reason);
        Assert.False(Periapsis.Sim.Presentation.DemoFreePlaySession.ContractRunTestState(p, true, null).Enabled);
    }

    private static readonly ContractSituation[] AllSituationsForTest =
    {
        ContractSituation.PreLaunch, ContractSituation.Landed, ContractSituation.Splashed, ContractSituation.Flying, ContractSituation.SubOrbital, ContractSituation.Orbiting, ContractSituation.Escaping,
    };

    /// <summary>A witness check that does not share code with the generator: some altitude, speed and density the situation allows that is inside every limit.</summary>
    private static bool HasWitness(IReadOnlyList<ParamConstraint> limits, ContractBodyInfo body, ContractSituation s)
    {
        var ground = s is ContractSituation.PreLaunch or ContractSituation.Landed or ContractSituation.Splashed;
        // The altitudes the situation occurs at (ground: about sea level to a few hundred metres; flying: inside the air; space: above it).
        var (altLow, altHigh) = ground ? (0.0, 100.0) : s == ContractSituation.Flying ? (1.0, body.AtmosphereTop - 1.0) : (body.AtmosphereTop + 1.0, 1e9);
        var (spdLow, spdHigh) = ground ? (0.0, 1.0) : (1.0, 1e5);
        foreach (var limit in limits)
        {
            var n = limit.Number!.Value;
            switch (limit.Type)
            {
                case "ALTITUDE" or "ALTITUDEENV":
                    if (limit.Test == "GT") altLow = System.Math.Max(altLow, n + 1e-6); else altHigh = System.Math.Min(altHigh, n - 1e-6);
                    break;
                case "SPEED" or "SPEEDENV":
                    if (limit.Test == "GT") spdLow = System.Math.Max(spdLow, n + 1e-6); else spdHigh = System.Math.Min(spdHigh, n - 1e-6);
                    break;
            }
        }
        return altLow <= altHigh && spdLow <= spdHigh;
    }

    [Fact]
    public void A_ground_test_carries_no_altitude_or_speed_band_and_the_launch_site_case_is_one_of_them()
    {
        // The reported contracts: a splashed-down test with 4000-8000 m and 100-200 m/s, and an at-the-launch-site test above 4000 m.
        var module = new Periapsis.Data.Contracts.TestSubjectModule("wheesley", true, true, Periapsis.Data.Contracts.TestSituationBits.All, new[]
        {
            Limit("ALTITUDEENV", "GT", 4000), Limit("ALTITUDEENV", "LT", 8000), Limit("SPEEDENV", "GT", 100), Limit("SPEEDENV", "LT", 200),
        });
        foreach (var s in new[] { ContractSituation.Splashed, ContractSituation.Landed, ContractSituation.PreLaunch })
        {
            var plan = ContractGenerator.PlanTest(module, ContractPrestige.Trivial, Home, s);
            Assert.NotNull(plan);
            Assert.Empty(plan!);
        }
        var flying = ContractGenerator.PlanTest(module, ContractPrestige.Trivial, Home, ContractSituation.Flying);
        Assert.Equal(4, flying!.Count);
        // A density limit stays on the ground (the air is there), and a limit set that the situation cannot hold is not offered.
        var air = new Periapsis.Data.Contracts.TestSubjectModule("air", true, false, Periapsis.Data.Contracts.TestSituationBits.All, new[] { Limit("DENSITY", "GT", 0.5) });
        Assert.Single(ContractGenerator.PlanTest(air, ContractPrestige.Trivial, Home, ContractSituation.Landed)!);
        Assert.Null(ContractGenerator.PlanTest(air, ContractPrestige.Trivial, Home, ContractSituation.Orbiting));
        var high = new Periapsis.Data.Contracts.TestSubjectModule("high", true, false, Periapsis.Data.Contracts.TestSituationBits.All, new[] { Limit("ALTITUDE", "GT", 80_000) });
        Assert.Null(ContractGenerator.PlanTest(high, ContractPrestige.Trivial, Home, ContractSituation.Flying)); // the air ends at 70 km
        Assert.NotNull(ContractGenerator.PlanTest(high, ContractPrestige.Trivial, Home, ContractSituation.Orbiting));
        var low = new Periapsis.Data.Contracts.TestSubjectModule("low", true, false, Periapsis.Data.Contracts.TestSituationBits.All, new[] { Limit("ALTITUDE", "LT", 20_000) });
        Assert.Null(ContractGenerator.PlanTest(low, ContractPrestige.Trivial, Home, ContractSituation.Orbiting)); // orbits are above the air
        Assert.NotNull(ContractGenerator.PlanTest(low, ContractPrestige.Trivial, Home, ContractSituation.Flying));
    }

    [Fact]
    public void Every_generated_part_test_can_be_satisfied()
    {
        // Parts with every mix of limits, at both bodies, in every situation and prestige: whatever PlanTest hands back has a vessel state inside it.
        var modules = new[]
        {
            Engine1Module(Limit("ALTITUDE", "GT", 4000), Limit("ALTITUDE", "LT", 8000), Limit("SPEED", "GT", 100), Limit("SPEED", "LT", 200)),
            Engine1Module(Limit("ALTITUDEENV", "GT", 1000, "Trivial"), Limit("ALTITUDEENV", "LT", 2000, "Trivial"), Limit("ALTITUDEENV", "GT", 20_000, "Significant"), Limit("SPEEDENV", "GT", 300, "Exceptional")),
            Engine1Module(Limit("ALTITUDE", "GT", 90_000), Limit("SPEED", "LT", 50)),
            Engine1Module(Limit("ALTITUDE", "LT", 30_000), Limit("DENSITY", "GT", 0.1)),
            Engine1Module(),
        };
        var generated = 0;
        foreach (var module in modules)
        foreach (var body in new[] { Home, Moon })
        foreach (var s in AllSituationsForTest)
        foreach (var prestige in new[] { ContractPrestige.Trivial, ContractPrestige.Significant, ContractPrestige.Exceptional })
        {
            if (ContractGenerator.PlanTest(module, prestige, body, s) is not { } limits)
                continue;
            generated++;
            Assert.True(HasWitness(limits, body, s), module.PartName + " at " + body.Name + " " + s + " " + prestige + ": " + string.Join(", ", limits.Select(l => l.Type + " " + l.Test + " " + l.Number)));
        }
        Assert.True(generated > 50, generated + " test plans were made");
    }

    [Fact]
    public void A_part_that_cannot_work_with_what_is_available_is_not_offered_as_a_test()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 40).WithProgress("Space", "Orbit:Home");
        var working = false;
        f.Engine.World = () => f.BuildWorld() with { PartCanWork = _ => working };
        f.Engine.RefreshOffers(f.Ut, false);
        Assert.DoesNotContain(f.Engine.Offered, o => o.TypeName == ContractTypes.Test);
        working = true;
        f.Engine.RefreshOffers(f.Ut, false);
        Assert.Contains(f.Engine.Offered, o => o.TypeName == ContractTypes.Test);
    }

    [Fact]
    public void A_part_activated_before_the_contract_was_accepted_does_not_count()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 40).WithProgress("Space", "Orbit:Home");
        f.Engine.RefreshOffers(f.Ut, false);
        var c = f.Offer(ContractTypes.Test);
        var p = FlyingTest(c);
        var old = new[] { new PartRef("p1", "engineX") };
        var seen = Obs("old", p.Body!, p.TestSituation!.Value, altitude: 2000, parts: old, activated: old);
        Assert.Null(f.Engine.Accept(c.Id, f.Ut, new[] { seen }));
        f.Engine.Observe(f.Ut + 1, new[] { seen });
        Assert.Equal(ContractState.Active, c.State);
        // A part of the same name activated on another vessel does.
        var fresh = Obs("new", p.Body!, p.TestSituation!.Value, altitude: 2000, parts: old, activated: old);
        f.Engine.Observe(f.Ut + 2, new[] { seen, fresh });
        Assert.Equal(ContractState.Completed, c.State);
    }

    [Fact]
    public void A_completed_test_is_not_offered_again_until_other_tests_have_been_done()
    {
        // The data states a repeatability per prestige: trivial ALWAYS, significant BODYANDSITUATION, exceptional ONCEPERPART (the fairings' lines).
        var module = new Periapsis.Data.Contracts.TestSubjectModule("engineX", true, false, Periapsis.Data.Contracts.TestSituationBits.All, new[]
        {
            new Periapsis.Data.Contracts.TestConstraint("REPEATABILITY", null, "ALWAYS", null, "Trivial", null, null),
            new Periapsis.Data.Contracts.TestConstraint("REPEATABILITY", null, "BODYANDSITUATION", null, "Significant", null, null),
            new Periapsis.Data.Contracts.TestConstraint("REPEATABILITY", null, "ONCEPERPART", null, "Exceptional", null, null),
        });
        Assert.Equal("ALWAYS", ContractGenerator.RepeatabilityOf(module, ContractPrestige.Trivial));
        Assert.Equal("ONCEPERPART", ContractGenerator.RepeatabilityOf(module, ContractPrestige.Exceptional));
        Assert.Equal("ALWAYS", ContractGenerator.RepeatabilityOf(Engine1Module(), ContractPrestige.Significant)); // none stated: repeats always
        Assert.Equal("engineX|Home|Landed", ContractGenerator.SubjectKey("engineX", "Home", ContractSituation.Landed));

        var done = new List<string> { "engineX|Home|Landed" };
        // ALWAYS: only while the same subject is among the last two completions (the window).
        Assert.True(ContractGenerator.RepeatBlocked(module, ContractPrestige.Trivial, "Home", ContractSituation.Landed, done, 2));
        Assert.False(ContractGenerator.RepeatBlocked(module, ContractPrestige.Trivial, "Home", ContractSituation.Flying, done, 2));
        done.Add("other|Home|Landed");
        Assert.True(ContractGenerator.RepeatBlocked(module, ContractPrestige.Trivial, "Home", ContractSituation.Landed, done, 2));
        done.Add("other|Home|Flying");
        Assert.False(ContractGenerator.RepeatBlocked(module, ContractPrestige.Trivial, "Home", ContractSituation.Landed, done, 2));
        // BODYANDSITUATION: the same body and situation is done for good, another is free.
        Assert.True(ContractGenerator.RepeatBlocked(module, ContractPrestige.Significant, "Home", ContractSituation.Landed, done, 2));
        Assert.False(ContractGenerator.RepeatBlocked(module, ContractPrestige.Significant, "Moon", ContractSituation.Landed, done, 2));
        // ONCEPERPART: any completed test of the part ends it.
        Assert.True(ContractGenerator.RepeatBlocked(module, ContractPrestige.Exceptional, "Moon", ContractSituation.Orbiting, done, 2));
        Assert.False(ContractGenerator.RepeatBlocked(module with { PartName = "fresh" }, ContractPrestige.Exceptional, "Moon", ContractSituation.Orbiting, done, 2));
    }

    [Fact]
    public void A_completed_test_is_remembered_and_stops_a_once_per_part_subject_being_offered_again()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 40).WithProgress("Space", "Orbit:Home");
        f.Engine.RefreshOffers(f.Ut, false);
        var c = f.Offer(ContractTypes.Test);
        var p = FlyingTest(c);
        Assert.Null(f.Engine.Accept(c.Id, f.Ut, Array.Empty<VesselObservation>()));
        var activated = new[] { new PartRef("p1", "engineX") };
        f.Engine.Observe(f.Ut + 1, new[] { Obs("v", p.Body!, p.TestSituation!.Value, altitude: 2000, parts: activated, activated: activated) });
        Assert.Equal(ContractState.Completed, c.State);
        Assert.Equal(new[] { "engineX|" + p.Body + "|" + p.TestSituation }, f.State.Contracts!.CompletedTests);
    }

    [Fact]
    public void The_test_plan_reads_the_parts_constraints_for_the_prestige_body_and_situation()
    {
        var module = new Periapsis.Data.Contracts.TestSubjectModule("jet", true, true, 15, new[]
        {
            new Periapsis.Data.Contracts.TestConstraint("OXYGEN", null, "True", null, null, null, null),
            Limit("ALTITUDEENV", "GT", 4000, "Trivial"),
            Limit("ALTITUDEENV", "LT", 8000, "Trivial"),
            Limit("ALTITUDEENV", "GT", 1000, "Significant"),
            Limit("ALTITUDEENV", "LT", 2000, "Significant"),
        });
        var trivial = ContractGenerator.PlanTest(module, ContractPrestige.Trivial, Home, ContractSituation.Flying);
        Assert.NotNull(trivial);
        Assert.Equal(2, trivial!.Count);
        Assert.Contains(trivial, c => c.Test == "GT" && c.Number == 4000);
        var significant = ContractGenerator.PlanTest(module, ContractPrestige.Significant, Home, ContractSituation.Flying);
        Assert.Contains(significant!, c => c.Test == "LT" && c.Number == 2000);
        // Not in the mask (15 has no orbit), and the oxygen constraint rules out the moon.
        Assert.Null(ContractGenerator.PlanTest(module, ContractPrestige.Trivial, Home, ContractSituation.Orbiting));
        Assert.Null(ContractGenerator.PlanTest(module, ContractPrestige.Trivial, Moon, ContractSituation.Flying));
    }

    [Fact]
    public void Contradictory_bounds_and_a_body_filter_rule_a_test_out()
    {
        var contradictory = new Periapsis.Data.Contracts.TestSubjectModule("x", true, false, 127, new[] { Limit("SPEED", "GT", 300), Limit("SPEED", "LT", 200) });
        Assert.Null(ContractGenerator.PlanTest(contradictory, ContractPrestige.Trivial, Home, ContractSituation.Flying));
        var homeOnly = new Periapsis.Data.Contracts.TestSubjectModule("y", true, false, 127, new[]
        {
            new Periapsis.Data.Contracts.TestConstraint("SITUATION", null, "0", 0, null, "_NotHome", null),
        });
        Assert.NotNull(ContractGenerator.PlanTest(homeOnly, ContractPrestige.Trivial, Home, ContractSituation.Landed));
        Assert.Null(ContractGenerator.PlanTest(homeOnly, ContractPrestige.Trivial, Moon, ContractSituation.Landed));
    }

    [Fact]
    public void A_satellite_is_one_vessel_in_the_orbit_within_the_deviation_carrying_the_part()
    {
        var f = new ContractFixture(tune: t => { t.OfferTarget = 60; t.SatellitePartChance = 1.0; }).WithProgress("Space", "Orbit:Home");
        f.Engine.RefreshOffers(f.Ut, false);
        var c = f.Engine.Offered.First(o => o.TypeName == ContractTypes.Satellite && o.Parameters.Any(p => p.Kind == ParameterKind.HasPart));
        Assert.Null(f.Engine.Accept(c.Id, f.Ut, Array.Empty<VesselObservation>()));
        var orbit = c.Parameters.Single(p => p.Kind == ParameterKind.ReachOrbit);
        var inclination = orbit.InclinationDegrees!.Value;
        var pe = orbit.PeriapsisAltitude!.Value;
        var ap = orbit.ApoapsisAltitude!.Value;
        var thermo = new[] { new PartRef("t1", "thermo") };
        // In the orbit but without the part: not yet.
        f.Engine.Observe(f.Ut + 1, new[] { Obs("sat", "Home", ContractSituation.Orbiting, ap: ap, pe: pe, inclination: inclination) });
        Assert.Equal(ContractState.Active, c.State);
        // With the part but 20 percent off: not yet (the trivial window is 7 percent, at least 750 m).
        f.Engine.Observe(f.Ut + 2, new[] { Obs("sat", "Home", ContractSituation.Orbiting, ap: ap * 1.2 + 5000, pe: pe, inclination: inclination, parts: thermo) });
        Assert.Equal(ContractState.Active, c.State);
        // Right orbit and the part: done, both parameters.
        f.Engine.Observe(f.Ut + 3, new[] { Obs("sat", "Home", ContractSituation.Orbiting, ap: ap + 100, pe: pe - 100, inclination: inclination, parts: thermo) });
        Assert.Equal(ContractState.Completed, c.State);
        Assert.All(c.Parameters, p => Assert.Equal(ParameterState.Complete, p.State));
    }

    [Fact]
    public void A_vessel_already_in_orbit_when_the_satellite_is_accepted_does_not_count_until_it_is_gone()
    {
        var f = new ContractFixture(tune: t => { t.OfferTarget = 60; t.SatellitePartChance = 0.0; }).WithProgress("Space", "Orbit:Home");
        f.Engine.RefreshOffers(f.Ut, false);
        var c = f.Engine.Offered.First(o => o.TypeName == ContractTypes.Satellite && o.Parameters.All(p => p.Kind != ParameterKind.HasPart));
        var orbit = c.Parameters[0];
        var old = Obs("old", "Home", ContractSituation.Orbiting, ap: orbit.ApoapsisAltitude, pe: orbit.PeriapsisAltitude, inclination: orbit.InclinationDegrees);
        Assert.Null(f.Engine.Accept(c.Id, f.Ut, new[] { old }));
        f.Engine.Observe(f.Ut + 1, new[] { old });
        Assert.Equal(ContractState.Active, c.State);
        f.Engine.Observe(f.Ut + 2, Array.Empty<VesselObservation>()); // the old vessel is gone: its name is free again
        f.Engine.Observe(f.Ut + 3, new[] { old });
        Assert.Equal(ContractState.Completed, c.State);
    }

    [Fact]
    public void A_rescue_completes_when_the_person_is_recovered_and_fails_when_they_are_lost()
    {
        var (f, c) = Accepted(ContractTypes.Recovery);
        var person = c.Parameters[0].PersonName!;
        f.Engine.OnRecovered(new[] { "Someone Else" }, "ship", f.Ut + 1);
        Assert.Equal(ContractState.Active, c.State);
        f.Engine.OnRecovered(new[] { "Someone Else", person }, "ship", f.Ut + 2);
        Assert.Equal(ContractState.Completed, c.State);

        var (g, d) = Accepted(ContractTypes.Recovery);
        var rep = g.State.Reputation;
        var who = d.Parameters[0].PersonName!;
        g.Engine.OnPersonLost(new[] { who }, g.Ut + 1);
        Assert.Equal(ContractState.Failed, d.State);
        Assert.Equal(rep - 15.0, g.State.Reputation, 9);
        Assert.Contains(who, g.Host.Removed); // a failed rescue takes its stranded person away
        Assert.Contains(g.Notices, n => n.Kind == ContractNoticeKind.Failed && n.Contract == d);
    }

    // ---- deadlines and expiry ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void An_accepted_contract_past_its_deadline_fails_with_the_penalty_and_a_notice()
    {
        var (f, c) = Accepted(ContractTypes.Test);
        var rep = f.State.Reputation;
        var funds = f.State.Funds;
        f.Engine.Tick(f.Ut + 999);
        Assert.Equal(ContractState.Active, c.State);
        f.Engine.Tick(f.Ut + 1000);
        Assert.Equal(ContractState.DeadlineExpired, c.State);
        // Test failure: funds 1800 and reputation 9, times the contract's prestige factor (plan 588: the fixture has orbited, so a harder level can be drawn).
        Assert.Equal(funds - c.Rewards.FailureFunds, f.State.Funds, 6);
        Assert.Equal(rep - c.Rewards.FailureReputation, f.State.Reputation, 9);
        Assert.Contains(f.Notices, n => n.Kind == ContractNoticeKind.DeadlineExpired);
    }

    [Fact]
    public void An_offer_that_is_not_accepted_in_time_is_withdrawn_and_a_read_one_lowers_the_weight_by_two()
    {
        var f = new ContractFixture().WithProgress("Space", "Orbit:Home");
        f.Engine.RefreshOffers(f.Ut, false);
        var read = f.Engine.Offered[0];
        var seen = f.Engine.Offered[1];
        var unseen = f.Engine.Offered[2];
        f.Engine.MarkRead(read.Id);
        f.Engine.MarkSeen(seen.Id);
        f.Engine.Tick(f.Ut + 201);
        Assert.Equal(ContractState.Withdrawn, read.State);
        Assert.Equal(ContractState.Withdrawn, unseen.State);
        var expectRead = 30.0 - 2.0;
        var expectSeen = 30.0 - 1.0;
        if (read.TypeName != seen.TypeName && read.TypeName != unseen.TypeName)
            Assert.Equal(expectRead, f.Engine.WeightOf(read.TypeName), 9);
        if (seen.TypeName != read.TypeName && seen.TypeName != unseen.TypeName)
            Assert.Equal(expectSeen, f.Engine.WeightOf(seen.TypeName), 9);
        Assert.DoesNotContain(f.Notices, n => n.Kind == ContractNoticeKind.Withdrawn);
    }

    [Fact]
    public void The_list_is_topped_up_on_a_tick_after_the_interval_not_before()
    {
        var f = new ContractFixture().WithProgress("Space", "Orbit:Home");
        f.Engine.Tick(f.Ut);
        Assert.Equal(3, f.Engine.Offered.Count);
        var first = f.Engine.Offered[0];
        f.Engine.Decline(first.Id, f.Ut);
        f.Engine.Tick(f.Ut + 50); // before the one-day interval of 100 s
        Assert.Equal(2, f.Engine.Offered.Count);
        f.Engine.Tick(f.Ut + 100);
        Assert.Equal(3, f.Engine.Offered.Count);
    }

    [Fact]
    public void A_big_jump_of_time_expires_everything_due_at_once()
    {
        var (f, c) = Accepted(ContractTypes.Flag);
        f.Engine.Tick(f.Ut + 5_000);
        Assert.Equal(ContractState.DeadlineExpired, c.State);
        Assert.All(f.Engine.Book.Contracts.Where(x => x.State == ContractState.Offered), o => Assert.True(o.ExpireUt > f.Ut + 5_000));
    }

    // ---- difficulty -------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_difficulty_multipliers_apply_to_completion_and_failure()
    {
        var (f, c) = Accepted(ContractTypes.Test);
        f.Difficulty.FundsGainMultiplier = 2.0;
        f.Difficulty.FundsLossMultiplier = 0.5;
        var preview = f.Engine.PreviewOf(c);
        // Plan 782: the pay is the new pricing's; the multipliers still apply to whatever the contract pays and charges.
        Assert.True(c.Rewards.FailureFunds > 0.0);
        Assert.Equal(c.Rewards.RewardFunds * 2.0, preview.Completion.Funds, 9);
        Assert.Equal(-c.Rewards.FailureFunds * 0.5, preview.Failure.Funds, 9);
    }

    // ---- milestones -------------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_milestone_is_paid_once_at_the_home_share_and_listed_in_the_archive()
    {
        var f = new ContractFixture();
        var funds = f.State.Funds;
        var orbit = Obs("v", "Home", ContractSituation.Orbiting, ap: 100_000, pe: 100_000, inclination: 0);
        f.Engine.Observe(f.Ut, new[] { orbit });
        f.Engine.Observe(f.Ut + 1, new[] { orbit });
        // Launch, Space and Orbit:Home, each at the home share 0.2: plan 782 prices them 50,000 x goal (0.15, 0.6, 1.0); science 8 and reputation 16 as the data says.
        Assert.Equal(new[] { "Launch", "Space", "Orbit:Home" }, f.State.Contracts!.Milestones);
        Assert.Equal(funds + 1500.0 + 6000.0 + 10000.0, f.State.Funds, 9);
        Assert.Equal(3 * 1.6, f.SciencePoints, 6);
        Assert.Equal(3 * 3.0, f.State.Reputation, 9); // 16 x 0.2 = 3.2, rounded to 3 each
        Assert.Equal(3, f.Engine.Archive.Count(a => a.IsMilestone));
        Assert.Equal(3, f.Notices.Count(n => n.Kind == ContractNoticeKind.Milestone));
    }

    [Fact]
    public void A_milestone_at_another_body_uses_that_bodys_factor_and_standing_on_the_pad_is_not_a_landing()
    {
        var f = new ContractFixture();
        f.Engine.Observe(f.Ut, new[] { Obs("pad", "Home", ContractSituation.PreLaunch) });
        Assert.Empty(f.State.Contracts!.Milestones);
        var funds = f.State.Funds;
        f.Engine.Observe(f.Ut + 1, new[] { Obs("lander", "Moon", ContractSituation.Landed) });
        Assert.Contains("Flyby:Moon", f.State.Contracts.Milestones);
        Assert.Contains("Land:Moon", f.State.Contracts.Milestones);
        // Plan 782: a fly-by is 0.7 of the moon's reach (factor 2 from the recovery-slot stand-in), a landing 1.5 of its landing factor, of the 50,000 base.
        // Plan 789: the step is paid in two parts (the explore offer pays the rest), so the passive part at another body is PassiveBodyRatio (0.3) of it.
        Assert.Equal(funds + System.Math.Round(50_000 * 0.7 * 2.0 * 0.3) + System.Math.Round(50_000 * 1.5 * PricingFixtureNumbers.MoonLand * 0.3), f.State.Funds, 9);
    }

    [Fact]
    public void A_flag_and_science_milestones_come_from_events()
    {
        var f = new ContractFixture();
        f.Engine.OnFlagPlanted("Moon", f.Ut);
        f.Engine.OnScience("Moon", null, f.Ut);
        Assert.Equal(new[] { "Flag:Moon", "Science:Moon" }, f.State.Contracts!.Milestones);
        f.Engine.OnFlagPlanted("Moon", f.Ut + 1);
        Assert.Equal(2, f.State.Contracts.Milestones.Count);
    }

    // ---- save and revert --------------------------------------------------------------------------------------------------------------

    [Fact]
    public void A_book_in_every_state_round_trips_through_the_career_file()
    {
        var f = new ContractFixture(tune: t => t.OfferTarget = 12).WithProgress("Space", "Orbit:Home");
        f.Engine.ActiveLimit = () => 5;
        f.Engine.RefreshOffers(f.Ut, false);
        var offers = f.Engine.Offered;
        f.Engine.Accept(offers[0].Id, f.Ut, Array.Empty<VesselObservation>());
        f.Engine.Accept(offers[1].Id, f.Ut, Array.Empty<VesselObservation>());
        f.Engine.Decline(offers[2].Id, f.Ut);
        f.Engine.Cancel(offers[1].Id, f.Ut);
        f.Engine.Observe(f.Ut, new[] { Obs("v", "Home", ContractSituation.Orbiting, ap: 1, pe: 1, inclination: 0) });
        var dir = Path.Combine(TestTemp.Root, "periapsis-book-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        CareerStore.Save(dir, f.State);
        var back = CareerStore.Load(dir);
        Assert.NotNull(back.Contracts);
        Assert.Equal(f.State.Contracts!.ToJson(), back.Contracts!.ToJson());
        Assert.Contains(back.Contracts.Contracts, c => c.State == ContractState.Active);
        Assert.Contains(back.Contracts.Contracts, c => c.State == ContractState.Cancelled);
        Assert.Contains(back.Contracts.Contracts, c => c.State == ContractState.Declined);
        Assert.Contains(back.Contracts.Contracts, c => c.State == ContractState.Offered);
        Assert.Contains(back.Contracts.Contracts, c => c.IsMilestone);
        Assert.Equal(f.Engine.WeightOf(offers[0].TypeName), back.Contracts.Weights[offers[0].TypeName], 9);
    }

    [Fact]
    public void An_old_career_file_without_contracts_reads_and_gets_a_book_when_the_engine_starts()
    {
        var state = Newtonsoft.Json.JsonConvert.DeserializeObject<CareerState>("{\"funds\": 5, \"reputation\": 2}")!;
        Assert.Null(state.Contracts);
        var fixture = new ContractFixture();
        var engine = new ContractEngine(state, fixture.Catalogue, fixture.Rewards, () => fixture.Difficulty, 3);
        Assert.NotNull(state.Contracts);
        Assert.Equal(3, state.Contracts!.Seed);
        Assert.Empty(engine.Offered);
    }

    [Fact]
    public void A_revert_puts_the_contracts_back_as_they_were_at_the_launch()
    {
        var f = new ContractFixture().WithProgress("Space");
        f.Engine.RefreshOffers(f.Ut, false);
        var flag = f.Offer(ContractTypes.Flag);
        f.Engine.MarkLaunch();
        f.Reputation.MarkLaunch();
        var snapshot = f.State.Contracts!.ToJson();
        Assert.Null(f.Engine.Accept(flag.Id, f.Ut, Array.Empty<VesselObservation>()));
        f.Engine.OnFlagPlanted(flag.Body!, f.Ut + 1);
        Assert.NotEqual(snapshot, f.State.Contracts.ToJson());
        Assert.True(f.State.Reputation > 0);
        f.Engine.RestoreLaunch();
        f.Reputation.RestoreLaunch();
        Assert.Equal(snapshot, f.State.Contracts.ToJson());
        Assert.Equal(0.0, f.State.Reputation, 9);
        Assert.Same(f.State.Contracts, f.Engine.Book); // the engine's reference is still the saved book
        Assert.Equal(ContractState.Offered, f.Engine.Book.Find(flag.Id)!.State);
    }
}
