// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System;
using System.IO;
using Periapsis.Data.Content;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Contracts.Config;
using Periapsis.Sim.Contracts.Config.Expressions;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2355 slice C: a config contract's prose (title, row titles) shows a body by its shown name (a planet pack's display name), while
/// the body stays its internal name for identity (<c>targetBody</c>, the parameter's body).
/// </summary>
public class ConfigShownNameTests
{
    private const string Pack = """
        CONTRACT_TYPE
        {
            name = ShownProbe
            title = Orbit @targetBody
            synopsis = Fly over @targetBody
            completedMessage = Done at @targetBody.
            agent = Kerbin Test
            targetBody = Kerbin
            PARAMETER
            {
                name = Reach
                type = ReachState
                targetBody = Kerbin
            }
        }
        """;

    private static ConfigContractSet Load(string text)
    {
        var dir = Path.Combine(TestTemp.Root, "p2355-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "probe.cfg"), text);
        return ConfigContractLoader.Load(ConfigDatabase.Build(dir));
    }

    private static ConfigWorld World(Func<string, string?>? shown)
    {
        var world = ConfigWorld.Fake(3);
        world.BodyShownName = shown;
        return world;
    }

    [Fact]
    public void Prose_shows_the_shown_name_and_identity_keeps_the_internal_name()
    {
        var set = Load(Pack);
        var type = set.Find("ShownProbe")!;
        var f = new ContractFixture();
        var made = ConfigContractMaker.TryMake(type, set, World(name => name == "Kerbin" ? "Earth" : null), f.Engine.Book, f.Ut, 5, "Kerbin", 100.0, out var skip);
        Assert.True(made is not null, skip);
        var texts = ContractTexts.Plain;

        Assert.Equal("Orbit Earth", texts.Render(made!.TitleKey));
        Assert.Equal("Fly over Earth", texts.Render(made.SynopsisKey));
        Assert.Equal("Done at Earth.", texts.Render(made.CompleteKey));
        Assert.Contains("Earth", texts.Render(made.Parameters[0].TitleKey));
        Assert.DoesNotContain("Kerbin", texts.Render(made.Parameters[0].TitleKey));
    }

    [Fact]
    public void Without_a_shown_name_prose_keeps_the_internal_name()
    {
        var set = Load(Pack);
        var type = set.Find("ShownProbe")!;
        var f = new ContractFixture();
        var made = ConfigContractMaker.TryMake(type, set, World(null), f.Engine.Book, f.Ut, 5, "Kerbin", 100.0, out var skip);
        Assert.True(made is not null, skip);
        Assert.Equal("Orbit Kerbin", ContractTexts.Plain.Render(made!.TitleKey));
    }

    [Fact]
    public void Text_keeps_the_identity_reading_of_a_body_and_Display_shows_the_shown_name()
    {
        var body = new ContractBodyInfo("Kerbin", true, false, true, true, 6_371_000, 140_000, 924_000_000, 1.0);
        Func<string, string?> shown = name => name == "Kerbin" ? "Earth" : null;
        Assert.Equal("Kerbin", ExprValues.Text(body));
        Assert.Equal("Earth", ExprValues.Display(body, shown));
        Assert.Equal("Kerbin", ExprValues.Display(body, null));
        // A list shows each item the same way: a body, or a string that names one (a config's targetBody = Kerbin).
        Assert.Equal("Earth, Earth", ExprValues.Display(new System.Collections.Generic.List<object?> { body, "Kerbin" }, shown));
    }
}
