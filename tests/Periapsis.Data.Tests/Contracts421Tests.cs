// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Linq;
using Periapsis.Data.Contracts;
using Xunit;
using Xunit.Abstractions;

namespace Periapsis.Data.Tests;

/// <summary>Plan 421 (career step 09): the contract definitions read from the install's <c>Contracts.cfg</c>, <c>Agents.cfg</c> and <c>constructionContractParts.cfg</c> (<c>docs/34-contracts.md</c>).</summary>
public class Contracts421Tests
{
    private readonly ITestOutputHelper _out;

    public Contracts421Tests(ITestOutputHelper output) => _out = output;

    private const string Sample = @"Contracts // c
{
	WeightDefault = 30 // the default
	Flag
	{
		MaximumExistent = 9999
		Expiration
		{
			MinimumExpireDays = 1
			MaximumExpireDays = 7
			DeadlineDays = 2130
		}
		Funds
		{
			BaseAdvance = 23000
			BaseReward = 58000
			BaseFailure = 0
		}
		PART_REQUEST
		{
			Part = a
			Part = b
			Trivial
			{
				Weight = 20
				FundsMultiplier = 1.5
			}
		}
	}
}";

    [Fact]
    public void A_small_file_reads_its_settings_blocks_and_requests()
    {
        var c = ContractsCatalogue.FromText(Sample);
        Assert.Empty(c.Problems);
        Assert.Equal(30.0, c.Setting("WeightDefault"), 9);
        var flag = c.Find("Flag")!;
        Assert.Equal(9999.0, flag.Number("MaximumExistent"), 9);
        Assert.Equal(58000.0, flag.Block("Funds", "BaseReward"), 9);
        Assert.Equal(2130.0, flag.Block("Expiration", "DeadlineDays"), 9);
        var request = Assert.Single(flag.Requests);
        Assert.Equal(new[] { "a", "b" }, request.All("Part"));
        Assert.Equal(1.5, request.TierNumber("Trivial", "FundsMultiplier"), 9);
        Assert.Equal(0.0, request.TierNumber("Significant", "Weight"), 9);

        // A bad number is reported, not swallowed.
        var bad = ContractsCatalogue.FromText("Contracts\n{\n\tTest\n\t{\n\t\tFunds\n\t\t{\n\t\t\tBaseReward = lots\n\t\t}\n\t}\n}");
        Assert.Contains(bad.Problems, p => p.Contains("BaseReward") && p.Contains("lots"));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_install_test_subjects_use_only_known_constraint_types()
    {
        var root = KspCorpus.InstallRootRequired;
        var parts = InstallCache.PartCatalogueFrom(System.IO.Path.Combine(root, "GameData", "Squad", "Parts")).Item1.Parts.ToList();
        var byName = TestSubjectData.BuildByPartName(parts);
        var constraints = byName.Values.SelectMany(m => m.Constraints).ToList();
        _out.WriteLine("parts " + parts.Count + ", with a test subject " + byName.Count + ", constraints " + constraints.Count);
        foreach (var g in constraints.GroupBy(c => c.Type).OrderBy(g => g.Key))
            _out.WriteLine(g.Key + ": " + g.Count());
        foreach (var g in byName.Values.GroupBy(m => m.SituationMask).OrderBy(g => g.Key))
            _out.WriteLine("mask " + g.Key + ": " + g.Count() + " [" + string.Join(", ", g.Select(m => m.PartName).Take(6)) + "]");
        _out.WriteLine("staging " + byName.Values.Count(m => m.UseStaging) + ", event " + byName.Values.Count(m => m.UseEvent));
        foreach (var g in constraints.GroupBy(c => c.Prestige ?? "(none)").OrderBy(g => g.Key))
            _out.WriteLine("prestige " + g.Key + ": " + g.Count());
        foreach (var g in constraints.GroupBy(c => c.Body ?? "(none)").OrderBy(g => g.Key))
            _out.WriteLine("body " + g.Key + ": " + g.Count());
        _out.WriteLine("with a constraint situation mask " + constraints.Count(c => c.SituationMask is not null) + ", LT " + constraints.Count(c => c.Test == "LT") + ", GT " + constraints.Count(c => c.Test == "GT"));
        _out.WriteLine("repeatability " + string.Join(", ", constraints.Where(c => c.Type == "REPEATABILITY").GroupBy(c => c.Value).Select(g => g.Key + " " + g.Count())));
        _out.WriteLine("parts with a repeatability constraint " + byName.Values.Count(m => m.Constraints.Any(c => c.Type == "REPEATABILITY")));
        Assert.DoesNotContain(constraints, c => !TestSubjectData.KnownTypes.Contains(c.Type));
        Assert.DoesNotContain(byName.Values, m => (m.SituationMask & ~TestSituationBits.All) != 0);
        // 66 of the 358 parts (the 66 cfg files that name the module as a MODULE, not in a comment) and 1206 constraints.
        Assert.Equal(358, parts.Count);
        Assert.Equal(66, byName.Count);
        Assert.Equal(1206, constraints.Count);
        Assert.Equal(338, constraints.Count(c => c.Prestige == "Trivial"));
        Assert.Equal(338, constraints.Count(c => c.Prestige == "Significant"));
        Assert.Equal(332, constraints.Count(c => c.Prestige == "Exceptional"));
        Assert.Equal(198, constraints.Count(c => c.Prestige is null));
        Assert.Equal(58, constraints.Count(c => c.Type == "REPEATABILITY" && c.Value == "ALWAYS"));
        Assert.Equal(58, constraints.Count(c => c.Type == "REPEATABILITY" && c.Value == "ONCEPERPART"));
        Assert.Equal(57, constraints.Count(c => c.Type == "REPEATABILITY" && c.Value == "BODYANDSITUATION"));
        Assert.Equal(54, byName.Values.Count(m => m.UseStaging));
        Assert.Equal(43, byName.Values.Count(m => m.UseEvent));
        // The decode of the mask (docs/36 section 4.2): the clamp is prelaunch only, the parachutes flying only, the ion engine space only, the air-breathers 15.
        Assert.Equal(TestSituationBits.PreLaunch, byName["launchClamp1"].SituationMask);
        Assert.Equal(TestSituationBits.Flying, byName["parachuteSingle"].SituationMask);
        Assert.Equal(TestSituationBits.SubOrbital | TestSituationBits.Orbiting | TestSituationBits.Escaping, byName["ionEngine"].SituationMask);
        Assert.Equal(TestSituationBits.Landed | TestSituationBits.Splashed | TestSituationBits.PreLaunch | TestSituationBits.Flying, byName["turboJet"].SituationMask);
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void The_install_catalogue_reads_with_no_problems_and_these_counts()
    {
        var root = KspCorpus.InstallRootRequired;
        var c = ContractsCatalogue.FromInstall(root);
        _out.WriteLine("settings " + c.Settings.Count + ", types " + c.Types.Count + " [" + string.Join(", ", c.Types.Select(t => t.Name)) + "]");
        foreach (var kind in new[] { "PART_REQUEST", "RESOURCE_REQUEST", "CREW_REQUEST", "SURVEY_DEFINITION" })
            _out.WriteLine(kind + ": " + c.Types.Sum(t => t.RequestsOf(kind).Count()));
        _out.WriteLine("agents " + c.Agents.Count + ", construction parts " + c.ConstructionParts.Count);
        foreach (var t in c.Types)
            _out.WriteLine(t.Name + ": scalars " + t.Scalars.Count + ", blocks " + string.Join("/", t.Blocks.Keys) + ", requests " + t.Requests.Count + ", tiers " + t.Tiers.Count);
        Assert.Empty(c.Problems);
        Assert.Equal(20, c.Settings.Count);
        Assert.Equal(22, c.Types.Count); // plan 629: 19 base types + ROCScienceArm, ROCScienceRetrieval, DeployedScience from the expansion
        Assert.Equal(13, c.Types.Sum(t => t.RequestsOf("PART_REQUEST").Count()));
        Assert.Equal(11, c.Types.Sum(t => t.RequestsOf("RESOURCE_REQUEST").Count()));
        Assert.Equal(8, c.Types.Sum(t => t.RequestsOf("CREW_REQUEST").Count()));
        Assert.Equal(5, c.Types.Sum(t => t.RequestsOf("SURVEY_DEFINITION").Count()));
        Assert.Equal(27, c.Agents.Count);
        Assert.Equal(17, c.ConstructionParts.Count);
        // Every type has its base numbers except Progression, which has no expiry (a milestone is issued and done at once).
        Assert.All(c.Types.Where(t => t.Name != "Progression"), t => Assert.True(t.Blocks.ContainsKey("Expiration") && t.Blocks.ContainsKey("Funds"), t.Name));
        Assert.Equal(30.0, c.Setting("WeightDefault"), 9);
        Assert.Equal(10.0, c.Setting("AverageAvailableContracts"), 9);
        Assert.Equal(58000.0, c.Find("Flag")!.Block("Funds", "BaseReward"), 9);
        Assert.Equal(45000.0, c.Find("Test")!.Block("Funds", "BaseReward"), 9);
        Assert.Equal(80000.0, c.Find("Progression")!.Block("Funds", "BaseReward"), 9);
    }
}
