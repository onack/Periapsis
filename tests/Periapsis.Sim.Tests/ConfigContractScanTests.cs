// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Data.Config;
using Periapsis.Data.Parts.Modules;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Contracts.Config;
using Periapsis.Sim.Contracts.Config.Expressions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1405 (S2 of plan 1400): SCANsat's coverage in the contract layer: the <c>SCANsatCoverage()</c> method of a body, the <c>SCANsatCoverage</c> parameter, the <c>SCANsatCoverage</c> and
/// <c>SCANsatLocationCoverage</c> requirements, answered from the scan coverage hooks of the world (the session fills them from plan 1402's <c>ScanPercent</c> and <c>ScanIsScanned</c>).
/// </summary>
public class ConfigContractScanTests
{
    private const string Scan = @"
CONTRACT_TYPE
{
    name = Survey
    title = Scan @targetBody
    targetBody = Moon
    rewardFunds = 40000
    REQUIREMENT
    {
        name = NotYet
        type = SCANsatCoverage
        targetBody = Moon
        minCoverage = 0.0
        maxCoverage = 70
        scanType = AltimetryLoRes
        title = Must have less than 70% altimetry coverage
    }
    REQUIREMENT
    {
        name = Spot
        type = SCANsatLocationCoverage
        invertRequirement = true
        targetBody = Moon
        latitude = 10
        longitude = 20
        scanType = Anomaly
    }
    PARAMETER
    {
        name = Cover
        type = SCANsatCoverage
        targetBody = Moon
        coverage = 75
        scanType = AltimetryLoRes
    }
}
";

    private static ConfigContractSet Load(string text)
    {
        var file = ConfigParser.Parse(text).File!;
        return ConfigContractLoader.Load(file.Nodes.Select(n => (n, "ContractPacks/Test/Test.cfg", n.Name == "CONTRACT_GROUP")));
    }

    private sealed class Rig
    {
        public ContractFixture F { get; } = new(tune: t => { t.OfferTarget = 6; t.MinimumOffers = 3; });

        public double Percent { get; set; }

        public bool SpotScanned { get; set; }

        public List<(string Body, int Bits)> Asked { get; } = new();

        public Rig(string config)
        {
            var set = Load(config);
            F.Engine.ConfigContracts = new Lazy<ConfigContractSet?>(() => set);
            F.Engine.ConfigWorldProvider = () =>
            {
                var world = ConfigWorld.From(F.BuildWorld());
                world.Bodies = new[] { ContractFixture.Home with { ParentName = "Sun" }, ContractFixture.Moon with { ParentName = "Home" }, ContractFixture.Sun };
                world.ScanCoverage = (body, bits) =>
                {
                    Asked.Add((body, bits));
                    return Percent;
                };
                world.ScanLocationCovered = (body, bits, lat, lon) => SpotScanned;
                return world;
            };
        }

        public Contract? Offered()
        {
            F.Engine.RefreshOffers(F.Ut, replace: true);
            return F.Engine.Offered.FirstOrDefault(c => c.TypeName == "Survey");
        }
    }

    [Fact]
    public void A_contract_is_offered_only_while_coverage_is_between_the_requirements_limits_and_the_place_is_not_scanned()
    {
        var rig = new Rig(Scan) { Percent = 90 };
        Assert.Null(rig.Offered());
        rig.Percent = 50;
        rig.SpotScanned = true; // the inverted location requirement: the place must not be scanned yet
        Assert.Null(rig.Offered());
        rig.SpotScanned = false;
        Assert.NotNull(rig.Offered());
        Assert.Contains(rig.Asked, a => a.Body == "Moon" && a.Bits == ScanTypes.AltimetryLoRes);

        // A pqsCity the game does not know makes the contract unmakeable (merged from A_pqs_city_the_game_does_not_know_makes_the_contract_unmakeable).
        const string unknownCity = "CONTRACT_TYPE\n{\n name = City\n title = t\n targetBody = Moon\n REQUIREMENT\n {\n  name = R\n  type = SCANsatLocationCoverage\n  pqsCity = Monolith00\n }\n PARAMETER\n {\n  name = P\n  type = ReturnHome\n }\n}\n";
        var city = new Rig(unknownCity);
        city.F.Engine.RefreshOffers(city.F.Ut, replace: true);
        Assert.DoesNotContain(city.F.Engine.Offered, c => c.TypeName == "City");
    }

    [Fact]
    public void The_parameter_is_met_when_the_coverage_reaches_the_percent_and_the_contract_pays()
    {
        var rig = new Rig(Scan) { Percent = 50 };
        var offer = rig.Offered()!;
        Assert.Contains("AltimetryLoRes of Moon: 75%", offer.Parameters.Single().TitleKey, StringComparison.Ordinal);
        Assert.Null(rig.F.Engine.Accept(offer.Id, rig.F.Ut, Array.Empty<VesselObservation>()));
        rig.Percent = 74.9;
        rig.F.Engine.Observe(rig.F.Ut + 1, Array.Empty<VesselObservation>());
        Assert.Equal(ContractState.Active, offer.State);
        var funds = rig.F.State.Funds;
        rig.Percent = 75;
        rig.F.Engine.Observe(rig.F.Ut + 2, Array.Empty<VesselObservation>());
        Assert.Equal(ContractState.Completed, offer.State);
        Assert.True(rig.F.State.Funds > funds);
    }

    [Fact]
    public void The_method_answers_a_percent_and_an_unknown_scan_type_is_an_error()
    {
        var world = ConfigWorld.Fake();
        world.ScanCoverage = (body, bits) => bits == ScanTypes.Biome ? 81.5 : 10.0;
        Assert.Equal(81.5, ExprEvaluator.Eval("HomeWorld().SCANsatCoverage(\"Biome\")", new ExprContext(world)));
        Assert.Equal(true, ExprEvaluator.Eval("HomeWorld().SCANsatCoverage(\"AltimetryHiRes\") < 80", new ExprContext(world)));
        Assert.Contains("unknown scan type", Assert.Throws<ExprException>(() => ExprEvaluator.Eval("HomeWorld().SCANsatCoverage(\"Nope\")", new ExprContext(world))).Message);
        Assert.Equal(LibrarySupport.Implemented, ExprLibrary.MethodSupport("SCANsatCoverage", out _));
    }

}
