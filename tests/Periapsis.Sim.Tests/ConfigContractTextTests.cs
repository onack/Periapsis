// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Periapsis.Data.Content;
using Periapsis.Data.Localization;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Contracts.Config;
using Periapsis.Sim.Contracts.Config.Expressions;
using Xunit.Abstractions;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 1579: a contract's title, synopsis, completed message and parameter titles show their <c>@/name</c> values (DATA, DATA_EXPAND), not the raw placeholder; a text that cannot be filled in keeps the contract from
/// being offered.
/// </summary>
public class ConfigContractTextTests
{
    private readonly ITestOutputHelper _output;

    public ConfigContractTextTests(ITestOutputHelper output) => _output = output;

    private static readonly Regex Placeholder = new(@"@/?[A-Za-z_]");

    private const string Pack = """
        CONTRACT_TYPE
        {
            name = TextProbe
            title = #autoLOC_probe_title
            synopsis = #autoLOC_probe_synopsis
            completedMessage = Done with @/pickedBody.
            agent = Kerbin Test
            targetBody = @/pickedBody
            DATA_EXPAND
            {
                type = CelestialBody
                pickedBody = [ "Mun", "Minmus" ]
            }
            DATA
            {
                type = string
                scanWord = @/pickedBody == "Mun" ? "a Low Resolution" : "a Visual"
            }
            PARAMETER
            {
                name = Reach
                type = ReachState
                targetBody = @/pickedBody
                title = Reach @/pickedBody and #autoLOC_probe_plain
            }
        }
        """;

    private static ConfigContractSet Load(string text)
    {
        var dir = Path.Combine(TestTemp.Root, "p1579-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "probe.cfg"), text);
        return ConfigContractLoader.Load(ConfigDatabase.Build(dir));
    }

    private static ConfigWorld World(Func<string, string?>? localize)
    {
        var world = ConfigWorld.Fake(3);
        world.Localize = localize;
        return world;
    }

    private static string? Lookup(string key) => key switch
    {
        "#autoLOC_probe_title" => "Conduct @/scanWord survey of @/pickedBody.",
        "#autoLOC_probe_synopsis" => "Fly to @pickedBody now",
        _ => null,
    };

    [Fact]
    public void Title_synopsis_and_completed_message_show_the_data_values()
    {
        var set = Load(Pack);
        var type = set.Find("TextProbe")!;
        var f = new ContractFixture();
        var made = ConfigContractMaker.TryMake(type, set, World(Lookup), f.Engine.Book, f.Ut, 5, "Kerbin", 100.0, out var skip);
        Assert.True(made is not null, skip);
        var texts = ContractTexts.Plain;
        foreach (var shown in new[] { texts.Render(made!.TitleKey), texts.Render(made.SynopsisKey), texts.Render(made.CompleteKey), texts.Render(made.Parameters[0].TitleKey) })
        {
            _output.WriteLine(shown);
            Assert.DoesNotMatch(Placeholder, shown);
        }
        Assert.Matches(@"^Conduct (a Low Resolution|a Visual) survey of (Mun|Minmus)\.$", texts.Render(made.TitleKey));
        Assert.Matches(@"^Fly to (Mun|Minmus) now$", texts.Render(made.SynopsisKey));

        // A text that cannot be filled in is still offered without its marks and is reported (merged from
        // A_text_that_cannot_be_filled_in_is_still_offered_without_its_marks_and_is_reported).
        var warnings = new List<string>();
        var world = World(key => key == "#autoLOC_probe_title" ? "Survey of @/noSuchValue." : Lookup(key));
        world.Warn = warnings.Add;
        var reported = ConfigContractMaker.TryMake(type, set, world, f.Engine.Book, f.Ut, 5, "Kerbin", 100.0, out var reportedSkip);
        Assert.True(reported is not null, reportedSkip);
        Assert.Equal("Survey of noSuchValue.", ContractTexts.Plain.Render(reported!.TitleKey));
        Assert.Single(warnings);
        _output.WriteLine(warnings[0]);
    }

    /// <summary>The owner's corpus (mods install): every contract that can be made shows no placeholder in any text; the number of texts that held one in the dictionary is what the old code showed.</summary>
    [InstallFact]
    public void The_corpus_shows_no_unresolved_placeholder()
    {
        var root = Periapsis.Data.Tests.KspCorpus.RealInstallRoot;
        if (ConfigContractCorpusTests.Read() is not { } set || root is null)
            return;
        var dictionary = LocalizationDictionary.FromDatabase(ConfigDatabase.Build(Path.Combine(root, "GameData")));
        var texts = new ContractTexts(dictionary);
        string? Localize(string key) => texts.Template(key);

        // before: the raw texts of every type (a key looked up, then read as it was written)
        var before = 0;
        var fields = 0;
        foreach (var type in set.Types)
        {
            foreach (var key in new[] { "title", "synopsis", "completedMessage", "description", "notes" })
            {
                if (type.Root.Value(key) is not { Length: > 0 } raw)
                    continue;
                fields++;
                var shown = raw.StartsWith("#", StringComparison.Ordinal) ? Localize(raw) ?? raw : raw;
                if (Placeholder.IsMatch(shown))
                    before++;
            }
        }

        var made = 0;
        var refused = new List<string>();
        var after = 0;
        var checkedTexts = 0;
        foreach (var type in set.Types.Where(t => !t.IsGroup))
        {
            // a career like the owner's: home orbit reached, both moons landed on, every part unlocked
            var f = new ContractFixture(tune: t => { t.OfferTarget = 40; t.MinimumOffers = 3; }).WithProgress("Space", "Orbit:Kerbin", "Land:Mun", "Land:Minmus");
            f.Engine.HomeBody = "Kerbin";
            f.Engine.World = () => new ContractWorldInfo(ConfigWorld.Fake().Bodies, Array.Empty<ContractTestPart>(), _ => true, n => n, null);
            f.Engine.ConfigContracts = new Lazy<ConfigContractSet?>(() => set);
            f.Engine.ConfigWorldProvider = () =>
            {
                var world = ConfigWorld.Fake(3);
                world.Localize = Localize;
                world.PartUnlocked = _ => true;
                world.ScanCoverage = (body, bits) => 10.0;
                return world;
            };
            var contract = f.Engine.OfferConfigured(type.Name, f.Ut, out var skip);
            if (contract is null)
            {
                _output.WriteLine(type.Name + " not made: " + skip);
                if (skip is not null && skip.Contains("unresolved placeholder", StringComparison.Ordinal))
                    refused.Add(type.Name + ": " + skip);
                continue;
            }
            made++;
            _output.WriteLine(type.Name + ": " + texts.Render(contract.TitleKey) + " | " + texts.Render(contract.SynopsisKey));
            foreach (var key in new[] { contract.TitleKey, contract.SynopsisKey, contract.CompleteKey }.Concat(contract.Parameters.Select(p => p.TitleKey)))
            {
                checkedTexts++;
                var shown = texts.Render(key);
                if (Placeholder.IsMatch(shown))
                {
                    after++;
                    _output.WriteLine(type.Name + ": " + shown);
                }
            }
        }
        _output.WriteLine($"before: {before} of {fields} contract texts of {set.Types.Count} types held a placeholder; after: {after} of {checkedTexts} texts of {made} makeable contracts; refused for a placeholder: {refused.Count}");
        foreach (var r in refused)
            _output.WriteLine(r);
        Assert.Equal(0, after);
        if (set.Find("SCAN_Trivial") is not null)
            Assert.True(made >= 2, "the SCANsat types this career can take are made");
    }
}
