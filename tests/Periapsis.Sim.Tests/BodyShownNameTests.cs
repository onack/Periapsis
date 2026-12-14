// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 2351 slice A: a body's player-facing name (the planet pack's display name) wins over its internal name in every readout; identity keeps the internal name.</summary>
public class BodyShownNameTests
{
    [Fact]
    public void ShownName_IsTheDisplayName_WhenSet()
    {
        var body = new BodyRecord(2, 1e12, 1e8, null) { Name = "Kerbin", DisplayName = "Earth" };
        Assert.Equal("Earth", body.ShownName);
        Assert.Equal("Kerbin", body.Name);
    }

    [Fact]
    public void ShownName_FallsBackToName_WhenDisplayNameIsNullOrBlank()
    {
        var plain = new BodyRecord(3, 1e12, 1e8, null) { Name = "Mun" };
        Assert.Equal("Mun", plain.ShownName);

        var blank = new BodyRecord(3, 1e12, 1e8, null) { Name = "Mun", DisplayName = "   " };
        Assert.Equal("Mun", blank.ShownName);
    }

    [Fact]
    public void ShownName_IsNull_WhenNeitherNameIsSet()
    {
        var body = new BodyRecord(4, 1e12, 1e8, null);
        Assert.Null(body.ShownName);
    }

    [Fact]
    public void DebugBodyName_ReturnsTheDisplayName()
    {
        var body = new BodyRecord(2, 1e12, 1e8, null) { Name = "Kerbin", DisplayName = "Earth" };
        Assert.Equal("Earth", DemoFreePlaySession.DebugBodyName(body));
    }

    [Fact]
    public void DebugBodyName_FallsBackToTheIdWhenNoName()
    {
        var body = new BodyRecord(7, 1e12, 1e8, null);
        Assert.Equal("Body 7", DemoFreePlaySession.DebugBodyName(body));
    }
}
