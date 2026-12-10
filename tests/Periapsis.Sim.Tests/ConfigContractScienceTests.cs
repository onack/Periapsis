// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Linq;
using Periapsis.Data.Config;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Contracts.Config;
using Periapsis.Sim.Contracts.Config.Expressions;
using Periapsis.Sim.Science;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 1420: the <c>CollectScience</c> parameter counts the results of the science system by how they came home.</summary>
public class ConfigContractScienceTests
{
    private static string Text(string keys) => @"
CONTRACT_TYPE
{
    name = Sci
    title = Collect
    targetBody = Moon
    rewardFunds = 1000
    PARAMETER
    {
        name = Collect
        type = CollectScience
" + keys + @"
    }
}
";

    private static (ContractFixture F, Contract Offer) Accept(string keys, System.Collections.Generic.IReadOnlyList<ResearchSubjectOption>? subjects = null)
    {
        subjects ??= Array.Empty<ResearchSubjectOption>();
        var file = ConfigParser.Parse(Text(keys)).File!;
        var set = ConfigContractLoader.Load(file.Nodes.Select(n => (n, "ContractPacks/Test/Test.cfg", false)));
        var f = new ContractFixture(tune: t => { t.OfferTarget = 6; t.MinimumOffers = 3; });
        f.Engine.ConfigContracts = new Lazy<ConfigContractSet?>(() => set);
        f.Engine.ConfigWorldProvider = () =>
        {
            var world = ConfigWorld.From(f.BuildWorld());
            world.Bodies = new[] { ContractFixture.Home with { ParentName = "Sun" }, ContractFixture.Moon with { ParentName = "Home" }, ContractFixture.Sun };
            world.Subjects = subjects;
            return world;
        };
        f.Engine.RefreshOffers(f.Ut, replace: true);
        var offer = f.Engine.Offered.First(c => c.TypeName == "Sci");
        Assert.Null(f.Engine.Accept(offer.Id, f.Ut, Array.Empty<VesselObservation>()));
        return (f, offer);
    }

    private static ConfigScienceResult Result(ConfigScienceWay way, string body = "Moon", ScienceSituation s = ScienceSituation.Landed, string experiment = "surfaceSample", string biome = "Highlands", double factor = 1.0) =>
        new(way, experiment + "@" + body + s.Token() + biome, experiment, body, s, factor);

    private static ParameterState StateAfter(string keys, params ConfigScienceResult[] results) => StateAfter(keys, null, results);

    private static ParameterState StateAfter(string keys, System.Collections.Generic.IReadOnlyList<ResearchSubjectOption>? subjects, params ConfigScienceResult[] results)
    {
        var (f, offer) = Accept(keys, subjects);
        foreach (var r in results)
            f.Engine.OnScienceResult(r, f.Ut + 1);
        f.Engine.Observe(f.Ut + 2, Array.Empty<VesselObservation>());
        return offer.Parameters.Single(p => p.TitleKey.Contains("Collect", StringComparison.Ordinal)).State;
    }

    [Fact]
    public void Recover_wants_the_data_home_and_ignores_a_transmission()
    {
        const string keys = "        recoveryMethod = Recover\n        situation = SrfLanded";
        Assert.Equal(ParameterState.Incomplete, StateAfter(keys, Result(ConfigScienceWay.Transmitted), Result(ConfigScienceWay.Collected)));
        Assert.Equal(ParameterState.Complete, StateAfter(keys, Result(ConfigScienceWay.Recovered)));
    }

    [Fact]
    public void None_counts_an_experiment_that_ran_and_the_default_wants_it_sent_or_recovered_and_ideal_takes_a_transmission_only_when_it_loses_nothing()
    {
        Assert.Equal(ParameterState.Complete, StateAfter("        recoveryMethod = None", Result(ConfigScienceWay.Collected)));
        Assert.Equal(ParameterState.Incomplete, StateAfter("        situation = SrfLanded", Result(ConfigScienceWay.Collected)));
        Assert.Equal(ParameterState.Complete, StateAfter("        situation = SrfLanded", Result(ConfigScienceWay.Transmitted)));

        // Merged from Ideal_takes_a_transmission_only_when_it_loses_nothing.
        const string keys = "        recoveryMethod = Ideal";
        Assert.Equal(ParameterState.Incomplete, StateAfter(keys, Result(ConfigScienceWay.Transmitted, factor: 0.5)));
        Assert.Equal(ParameterState.Complete, StateAfter(keys, Result(ConfigScienceWay.Transmitted)));
    }

    [Fact]
    public void The_filters_name_the_body_situation_biome_experiment_and_location()
    {
        const string keys = "        recoveryMethod = None\n        situation = SrfLanded\n        biome = Highlands\n        experiment = surfaceSample";
        Assert.Equal(ParameterState.Incomplete, StateAfter(keys, Result(ConfigScienceWay.Collected, body: "Home")));
        Assert.Equal(ParameterState.Incomplete, StateAfter(keys, Result(ConfigScienceWay.Collected, s: ScienceSituation.InSpaceLow)));
        Assert.Equal(ParameterState.Incomplete, StateAfter(keys, Result(ConfigScienceWay.Collected, biome: "Shores")));
        Assert.Equal(ParameterState.Incomplete, StateAfter(keys, Result(ConfigScienceWay.Collected, experiment: "crewReport")));
        Assert.Equal(ParameterState.Complete, StateAfter(keys, Result(ConfigScienceWay.Collected)));
        const string space = "        recoveryMethod = None\n        location = Space";
        Assert.Equal(ParameterState.Incomplete, StateAfter(space, Result(ConfigScienceWay.Collected)));
        Assert.Equal(ParameterState.Complete, StateAfter(space, Result(ConfigScienceWay.Collected, s: ScienceSituation.InSpaceHigh)));
    }

    [Fact]
    public void A_list_of_subjects_needs_every_one()
    {
        const string keys = "        recoveryMethod = None\n        subject = AllScienceSubjects()";
        var subjects = new[] { "surfaceSample", "crewReport" }.Select(e => new ResearchSubjectOption(e, e, "Moon", ScienceSituation.Landed, "Highlands", "Highlands", e + "@MoonSrfLandedHighlands", 10)).ToList();
        Assert.Equal(ParameterState.Incomplete, StateAfter(keys, subjects, Result(ConfigScienceWay.Collected)));
        Assert.Equal(ParameterState.Complete, StateAfter(keys, subjects, Result(ConfigScienceWay.Collected), Result(ConfigScienceWay.Collected, experiment: "crewReport")));
    }

    [Fact]
    public void A_result_counts_from_the_acceptance_on_and_survives_a_save_and_a_recovery_method_nobody_defined_counts_nothing()
    {
        var (f, offer) = Accept("        recoveryMethod = None");
        f.Engine.OnScienceResult(Result(ConfigScienceWay.Collected), f.Ut + 1);
        var saved = ContractBook.FromJson(f.Engine.Book.ToJson()).Contracts.First(c => c.Id == offer.Id);
        Assert.Contains(saved.Config!.Nodes.Values, n => n.Done?.Any(k => k.StartsWith("sci:", StringComparison.Ordinal)) == true);

        // Merged from A_recovery_method_nobody_defined_counts_nothing.
        Assert.Equal(ParameterState.Incomplete, StateAfter("        recoveryMethod = Revover", Result(ConfigScienceWay.Recovered)));
    }
}
