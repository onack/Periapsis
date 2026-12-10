// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.Linq;
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1586: the Contract Configurator contracts of the install reach the offer list through the session the game builds (<c>FlightSessionBootstrap</c>, a Career game, <c>BindContracts</c>, the session's own world and
/// localizer), not through a hand-made engine. A career like the owner's: home orbit reached, both moons landed on, every part unlocked.
/// </summary>
[Trait("Tier", "Install")]
public class ConfigContractSessionOfferTests
{
    private readonly ITestOutputHelper _output;

    public ConfigContractSessionOfferTests(ITestOutputHelper output) => _output = output;

    private static DemoFreePlaySession? Career(out CareerState state)
    {
        state = new CareerState { Funds = 100_000 };
        var root = Periapsis.Data.Tests.KspCorpus.RealInstallRoot;
        if (root is null)
            return null;
        var s = FlightSessionBootstrap.Create(new FlightSessionRequest { InstallRoot = root, SpaceCentre = true }).Session;
        s.GameMode = GameModeRules.Career;
        s.Difficulty = DifficultyPresets.ForMode(GameModeRules.Career);
        s.Funds = new FundsAccount(state, () => s.Difficulty);
        s.BindContracts(state, 3, null);
        s.UnlockAllTech();
        s.Contracts!.HomeBody = s.HomeBodyName;
        foreach (var m in new[] { "Space", "Orbit:" + s.HomeBodyName, "Land:Mun", "Land:Minmus" })
            state.Contracts!.Milestones.Add(m);
        return s;
    }

    [InstallFact]
    public void Scansat_contracts_are_offered_by_the_session_with_their_texts_filled_in()
    {
        if (Career(out _) is not { } s || s.Contracts!.ConfigContracts?.Value?.Find("SCAN_Trivial") is null)
            return;
        var engine = s.Contracts!;
        var logged = new List<string>();
        engine.ConfigLog = logged.Add;
        var refreshes = 0;
        for (var k = 0; k < 40; k++)
        {
            s.RefreshContractOffers();
            if (engine.Offered.Any(c => c.TypeName.StartsWith("SCAN_", StringComparison.Ordinal)))
                refreshes++;
            foreach (var c in engine.Offered.Where(c => c.TypeName.StartsWith("SCAN_", StringComparison.Ordinal)))
            {
                foreach (var key in new[] { c.TitleKey, c.SynopsisKey, c.CompleteKey })
                    Assert.DoesNotMatch(@"@/?[A-Za-z_]", s.ContractTexts.Render(key));
            }
        }
        _output.WriteLine($"refreshes of 40 that offered a SCANsat contract: {refreshes}; log: " + string.Join(" | ", logged));
        Assert.True(refreshes >= 10, "SCANsat contracts are offered in a career with its parts unlocked");
        Assert.DoesNotContain(logged, l => l.Contains("unresolved value", StringComparison.Ordinal));
        // the sample the owner sees: the offer's title reads as a sentence
        Contract? trivial = null;
        for (var k = 0; k < 40 && trivial is null; k++)
        {
            s.RefreshContractOffers();
            trivial = engine.Offered.FirstOrDefault(c => c.TypeName == "SCAN_Trivial");
        }
        Assert.NotNull(trivial);
        var title = s.ContractTexts.Render(trivial!.TitleKey);
        _output.WriteLine(title);
        Assert.Matches(@"^Conduct .+ SCANsat survey of (Kerbin|Mun|Minmus)\.$", title);

        // A contract type that cannot be offered says why in the log (merged from A_contract_type_that_cannot_be_offered_says_why_in_the_log).
        if (engine.ConfigContracts?.Value?.Find("SCAN_Significant") is null)
            return;
        var reasons = new List<string>();
        engine.ConfigLog = reasons.Add;
        Assert.Null(engine.OfferConfigured("SCAN_Significant", s.World.UniversalTime, out var skip)); // needs an orbit of another planet
        Assert.Contains(reasons, l => l.Contains("SCAN_Significant", StringComparison.Ordinal) && l.Contains(skip!, StringComparison.Ordinal));
    }
}
