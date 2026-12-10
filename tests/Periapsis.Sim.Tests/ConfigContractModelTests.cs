// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using System.Linq;
using Periapsis.Data.Config;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Contracts.Config;
using Periapsis.Sim.Contracts.Config.Expressions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1396: the typed model, the reference scopes, the evaluator and the validator of the contract-config layer, on small invented configs (the corpus run is <c>ConfigContractCorpusTests</c>).
/// </summary>
public class ConfigContractModelTests
{
    private const string Text = @"
CONTRACT_GROUP
{
    name = Tours
    DATA
    {
        type = int
        touristCount = 3
    }
}

CONTRACT_TYPE
{
    name = Tours_Moons
    group = Tours
    title = Fly @targetBody with @Tours:touristCount.Print() tourists
    targetBody = @parentBody.Children().Random()
    rewardFunds = 1000 + @Tours:touristCount * 100
    prestige = Significant

    DATA
    {
        type = CelestialBody
        parentBody = HomeWorld()
    }

    DATA
    {
        type = List<CelestialBody>
        moons = @/parentBody.Children()
    }

    PARAMETER
    {
        name = Group
        type = VesselParameterGroup
        title = Do it near @/targetBody

        PARAMETER
        {
            name = ReachState
            type = ReachState
            maxAltitude = @/targetBody.Radius() / 2.0
            maxSpeed = @../duration
        }

        duration = 7
    }

    BEHAVIOUR
    {
        name = Expression
        type = Expression

        CONTRACT_COMPLETED_SUCCESS
        {
            TouristCount = TouristCount + @Tours:touristCount
        }
    }

    REQUIREMENT
    {
        name = Expression
        type = Expression
        expression = TouristCount >= 0
    }
}
";

    private static ConfigContractSet Load(string text)
    {
        var file = ConfigParser.Parse(text).File!;
        return ConfigContractLoader.Load(file.Nodes.Select(n => (n, "ContractPacks/Test/Test.cfg", n.Name == "CONTRACT_GROUP")));
    }

    private static ConfigContractEvaluator Evaluator(ConfigContractSet set, string name, ConfigWorld? world = null) =>
        new(set.Find(name)!, set, world ?? ConfigWorld.Fake());

    [Fact]
    public void The_model_keeps_every_key_node_and_line()
    {
        var set = Load(Text);
        var type = Assert.Single(set.Types);
        Assert.Equal("Tours_Moons", type.Name);
        Assert.Equal("Tours", type.Group);
        Assert.Equal("Test", type.Pack);
        Assert.Equal(2, type.DataNodes.Count());
        Assert.Equal("VesselParameterGroup", Assert.Single(type.Parameters).Type);
        Assert.Equal("ReachState", type.Parameters.Single().Of(ConfigNodeKind.Parameter).Single().Type);
        Assert.Single(type.Behaviours);
        Assert.Equal("CONTRACT_COMPLETED_SUCCESS", type.Behaviours.Single().Children.Single().NodeName);
        Assert.Equal(ConfigNodeKind.Other, type.Behaviours.Single().Children.Single().Kind);
        Assert.Equal(new[] { "Tours" }, set.GroupChain(type).Select(g => g.Name));
        Assert.Empty(set.Problems);
        Assert.True(type.Root.Entry("title")!.Line > 0);
    }

    [Fact]
    public void References_resolve_by_scope_and_values_are_remembered()
    {
        var set = Load(Text);
        var e = Evaluator(set, "Tours_Moons");
        Assert.Equal("Kerbin", Assert.IsType<ContractBodyInfo>(e.Value("parentBody")).Name);
        var body = Assert.IsType<ContractBodyInfo>(e.Value("targetBody"));
        Assert.Contains(body.Name, new[] { "Mun", "Minmus" });
        Assert.Same(body, e.Value("targetBody"));
        Assert.Equal(1000 + 3 * 100.0, Assert.IsType<double>(e.Value("rewardFunds")));
        Assert.Equal("Fly " + body.Name + " with 3 tourists", e.Value("title"));
        var results = e.EvaluateAll();
        Assert.All(results, r => Assert.Null(r.Error));
        var reach = set.Find("Tours_Moons")!.Parameters.Single().Of(ConfigNodeKind.Parameter).Single();
        Assert.Equal(body.Radius / 2.0, Assert.IsType<double>(results.Single(r => r.Node == reach && r.Entry.Key == "maxAltitude").Value));
        Assert.Equal(7.0, Assert.IsType<double>(results.Single(r => r.Node == reach && r.Entry.Key == "maxSpeed").Value), 3);

        // Expression behaviours and requirements read the store by bare name (merged from
        // Expression_behaviours_and_requirements_read_the_store_by_bare_name).
        var storeWorld = ConfigWorld.Fake();
        storeWorld.Store["TouristCount"] = 5.0;
        var withStore = Evaluator(set, "Tours_Moons", storeWorld).EvaluateAll();
        Assert.Equal(true, withStore.Single(r => r.Entry.Key == "expression").Value);
        Assert.Equal(8.0, Assert.IsType<double>(withStore.Single(r => r.Entry.Key == "TouristCount").Value));
    }

    [Fact]
    public void A_reference_that_leads_back_to_itself_is_a_cycle_not_a_hang()
    {
        var set = Load("CONTRACT_TYPE\n{\n name = C\n group = G\n DATA\n {\n  type = int\n  a = @b + 1\n  b = @a + 1\n }\n}\nCONTRACT_GROUP\n{\n name = G\n}\n");
        var e = Evaluator(set, "C");
        Assert.Throws<ExprCycleException>(() => e.Value("a"));
        var report = ConfigContractValidator.Validate(set);
        Assert.Contains(report.Contracts.Single().Problems, p => p.Kind == ConfigProblemKind.ReferenceCycle);
    }

    [Fact]
    public void The_validator_lists_what_a_loader_does_not_know_with_file_and_line()
    {
        var set = Load(@"
CONTRACT_GROUP
{
    name = G
}
CONTRACT_TYPE
{
    name = Bad
    group = G
    title = Fly @nowhere
    mystery = 1
    rewardFunds = Nope(1) + HomeWorld().Whatever() + HomeWorld().RemoteTechCoverage(""x"")
    DATA
    {
        type = Gizmo
        g = 1
    }
    PARAMETER
    {
        name = P
        type = Teleport
    }
    PARAMETER
    {
        name = Q
        type = ReachState
        wobble = 1
    }
    REQUIREMENT
    {
        name = R
        type = Quantum
    }
    BEHAVIOUR
    {
        name = B
        type = Conjure
    }
    BEHAVIOUR
    {
        name = W
        type = WaypointGenerator
        BOGUS
        {
        }
    }
    PARAMETER
    {
        name = N
    }
    DATA
    {
        g2 = 1
    }
}");
        var report = ConfigContractValidator.Validate(set);
        var problems = report.Contracts.Single().Problems;
        void Has(ConfigProblemKind kind, string detail) => Assert.Contains(problems, p => p.Kind == kind && p.Detail == detail && p.Line > 0 && p.File.EndsWith("Test.cfg"));
        Has(ConfigProblemKind.UnresolvedReference, "@nowhere");
        Has(ConfigProblemKind.UnknownKey, "CONTRACT_TYPE.mystery");
        Has(ConfigProblemKind.UnknownFunction, "Nope()");
        Has(ConfigProblemKind.UnknownMethod, ".Whatever()");
        Has(ConfigProblemKind.UnsupportedMethod, ".RemoteTechCoverage()");
        Has(ConfigProblemKind.UnknownDataType, "Gizmo");
        Has(ConfigProblemKind.UnknownParameterType, "Teleport");
        Has(ConfigProblemKind.UnknownKey, "PARAMETER ReachState.wobble");
        Has(ConfigProblemKind.UnknownRequirementType, "Quantum");
        Has(ConfigProblemKind.UnknownBehaviourType, "Conjure");
        Has(ConfigProblemKind.UnknownNode, "BEHAVIOUR WaypointGenerator/BOGUS");
        Has(ConfigProblemKind.MissingKey, "PARAMETER.type");
        Has(ConfigProblemKind.MissingKey, "DATA.type");
        Assert.False(report.Contracts.Single().Ready);
        Assert.Contains(("Teleport", 1, (string?)null), report.Names(ConfigProblemKind.UnknownParameterType));
        Assert.Contains("UnknownParameterType: 1 contracts", report.Summary());
    }

    [Fact]
    public void A_clean_contract_is_ready_and_playable_only_when_its_types_have_bodies()
    {
        var report = ConfigContractValidator.Validate(Load(Text), ConfigWorld.Fake());
        var c = report.Contracts.Single();
        Assert.Empty(c.Problems);
        Assert.True(c.Ready);
        // plan 1399: the group, ReachState and Expression types it uses all have runtime bodies
        Assert.True(c.Playable);
        Assert.Empty(c.Pending);
        Assert.Equal(1, report.Ready);
        Assert.Equal(1, report.Playable);
        var withWaypoints = ConfigContractValidator.Validate(Load("CONTRACT_TYPE\n{\n name = W\n PARAMETER\n {\n  name = V\n  type = PerformOrbitalSurvey\n }\n}\n"), ConfigWorld.Fake()).Contracts.Single();
        Assert.False(withWaypoints.Playable);
        Assert.Contains(new PendingType(ConfigNodeKind.Parameter, "PerformOrbitalSurvey", 5), withWaypoints.Pending);
    }

    [Fact]
    public void The_reader_reports_a_duplicate_name_a_missing_group_and_a_group_that_contains_itself()
    {
        var set = Load("CONTRACT_TYPE\n{\n name = A\n group = Missing\n}\nCONTRACT_TYPE\n{\n name = A\n}\nCONTRACT_TYPE\n{\n group = X\n}\nCONTRACT_GROUP\n{\n name = X\n group = X\n}\n");
        Assert.Contains(set.Problems, p => p.Kind == ConfigProblemKind.DuplicateName);
        Assert.Contains(set.Problems, p => p.Kind == ConfigProblemKind.GroupMissing && p.Contract == "A");
        Assert.Contains(set.Problems, p => p.Kind == ConfigProblemKind.NoName);
        Assert.Contains(set.Problems, p => p.Kind == ConfigProblemKind.GroupCycle);
    }

    [Fact]
    public void Text_keys_with_a_dash_or_a_path_are_text_not_arithmetic()
    {
        var set = Load("CONTRACT_TYPE\n{\n name = Pack-Part\n WAYPOINT\n {\n  icon = ContractPacks/X/Icons/a\n  name = Mun-Rock\n }\n}\n");
        var results = Evaluator(set, "Pack-Part").EvaluateAll();
        Assert.All(results, r => Assert.Null(r.Error));
        Assert.Equal("ContractPacks/X/Icons/a", results.Single(r => r.Entry.Key == "icon").Value);
    }

    [Fact]
    public void The_registry_knows_the_corpus_types_and_slices_one_and_two_have_bodies()
    {
        // plan 1405 adds the SCANsat parameter (27), the requirements All, SCANsatCoverage and SCANsatLocationCoverage (26)
        Assert.Equal(27, ConfigTypeRegistry.All.Count(t => t.Kind == ConfigNodeKind.Parameter));
        Assert.Equal(26, ConfigTypeRegistry.All.Count(t => t.Kind == ConfigNodeKind.Requirement));
        Assert.Equal(11, ConfigTypeRegistry.All.Count(t => t.Kind == ConfigNodeKind.Behaviour));
        // plan 1399: 19 parameter types (slice 1); plan 1405: HasPassengers, RecoverKerbal (slice 4) and SCANsatCoverage (slice 7); every requirement type; the Expression behaviour and the four people behaviours
        // plan 1415 adds VisitWaypoint (slice 3) and the WaypointGenerator behaviour
        Assert.Equal(26, ConfigTypeRegistry.All.Count(t => t.Kind == ConfigNodeKind.Parameter && t.Implemented));
        Assert.Equal(26, ConfigTypeRegistry.All.Count(t => t.Kind == ConfigNodeKind.Requirement && t.Implemented));
        // plan 1417 adds the DialogBox behaviour, plan 1441 SpawnVessel and the Monolith parameter
        Assert.Equal(new[] { "AwardExperience", "ChangeKerbalType", "ChangeVesselOwnership", "DialogBox", "Expression", "OrbitGenerator", "RemoveKerbal", "SpawnKerbal", "SpawnPassengers", "SpawnVessel", "WaypointGenerator" }, ConfigTypeRegistry.All.Where(t => t.Kind == ConfigNodeKind.Behaviour && t.Implemented).Select(t => t.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.All(ConfigTypeRegistry.All.Where(t => t.Kind == ConfigNodeKind.Parameter && t.Implemented), t => Assert.Contains(t.Slice, new[] { 1, 3, 4, 5, 7 }));
    }
}
