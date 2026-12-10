// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using System.Collections.Generic;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Hand-value cases for the shared flight message texts and the event feed (plan 268).</summary>
public class FlightMessageTextTests
{
    [Fact]
    public void Message_and_body_role_texts_by_hand()
    {
        Assert.Equal("Gear: no landing legs", HudText.GearMessage("no landing legs"));
        Assert.Equal("Impact 12.5 m/s: Mk1 Pod destroyed", HudText.ImpactMessage(12.46, "Mk1 Pod destroyed"));
        Assert.Equal("Crew lost: Jebediah, Bill", HudText.CrewLostMessage(new[] { "Jebediah", "Bill" }));
        Assert.Equal("Quicksave failed: disk full", HudText.QuicksaveFailedMessage("disk full"));
        Assert.Equal("Quicksaved", HudText.QuicksavedMessage);
        Assert.Equal("No quicksave yet", HudText.NoQuicksaveMessage);
        Assert.Equal("Quickloaded", HudText.QuickloadedMessage);
        Assert.Equal(2.0, HudText.MessageSeconds, 1e-9);
        Assert.Equal("the home body", BodyRoleNames.Of(5));
        Assert.Equal("the star", BodyRoleNames.Of(1));
        Assert.Equal("the polar moon", BodyRoleNames.Of(15));
        Assert.Equal("body 99", BodyRoleNames.Of(99));
    }

    [Trait("Tier", "Install")]
    [InstallFact]
    public void Feed_says_nothing_for_a_session_with_no_events()
    {
        var corpus = Periapsis.Data.Tests.KspCorpus.InstallRootRequired;
        var craft = System.IO.Path.Combine(corpus, "Ships", "VAB", "Kerbal X.craft");
        if (!System.IO.File.Exists(craft)) return;
        var boot = FlightSessionBootstrap.Create(new FlightSessionRequest
        {
            InstallRoot = corpus, Data = Periapsis.Sim.Tests.SharedElevation.Data(corpus), ElevationCatalog = Periapsis.Sim.Tests.SharedElevation.Get(corpus), CraftPath = craft, BodyId = FlightSessionBootstrap.HomeBodyId, SpawnOnPad = true,
        });
        var feed = new FlightMessageFeed();
        var messages = new List<string>();
        feed.Poll(boot.Session, messages);
        feed.Poll(boot.Session, messages);
        Assert.Empty(messages);
    }
}
