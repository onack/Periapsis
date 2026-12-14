// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Presentation;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 2351 slice B: a contract's text shows a body by its shown name; the argument stays the internal name.</summary>
public class ContractTextsBodyNameTests
{
    private static ContractTexts WithEarth() => new(null)
    {
        BodyShownName = name => name == "Kerbin" ? "Earth" : null,
    };

    [Fact]
    public void Argument_NamingAnInternalBody_ShowsTheShownName()
    {
        Assert.Equal("Earth", WithEarth().Text("Kerbin"));
    }

    [Fact]
    public void Argument_InsideAKeyedText_ShowsTheShownName()
    {
        // With no dictionary a key renders as "key (args)": the argument is what changed.
        Assert.Equal("#PERI_ct_surface (Earth)", WithEarth().Render("#PERI_ct_surface", new[] { "Kerbin" }));
    }

    [Fact]
    public void Argument_NotABody_IsUnchanged()
    {
        Assert.Equal("Mun", WithEarth().Text("Mun"));
        Assert.Equal("#PERI_ct_surface (Mun)", WithEarth().Render("#PERI_ct_surface", new[] { "Mun" }));
    }

    [Fact]
    public void NoMap_KeepsTheInternalName()
    {
        Assert.Equal("Kerbin", ContractTexts.Plain.Text("Kerbin"));
        Assert.Equal("#PERI_ct_surface (Kerbin)", ContractTexts.Plain.Render("#PERI_ct_surface", new[] { "Kerbin" }));
    }

    [Fact]
    public void ShownNames_OnlyListBodiesWhoseShownNameDiffers()
    {
        var bodies = new[]
        {
            new BodyRecord(1, 1e12, 1e8, null) { Name = "Sun" },
            new BodyRecord(2, 1e12, 1e8, null) { Name = "Kerbin", DisplayName = "Earth" },
            new BodyRecord(3, 1e12, 1e8, null) { Name = "Mun", DisplayName = "Mun" },
        };
        var names = FlightSessionBootstrap.ContractBodyShownNames(bodies);
        Assert.Single(names);
        Assert.Equal("Earth", names["Kerbin"]);
    }
}
