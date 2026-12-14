// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Sim.Bodies;
using Periapsis.Sim.Career;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.Science;

namespace Periapsis.Sim.Tests;

/// <summary>
/// Plan 2353: a body's shown name (a planet pack's displayName) is what the player reads; the internal name is identity. A pack that renames the home
/// body (internal Kerbin, shown Earth) must leave no "Kerbin" in the text these readouts build.
/// </summary>
public class BodyShownNameTextTests
{
    // The home body (id 2) keeps its internal name Kerbin and is shown as Earth.
    private const string RenamedHomeBodiesText = """
        BODY
        {
            id = 2
            name = Kerbin
            displayName = Earth
            mu = 3.5316e12
            radius = 600000
            soi = 84159286
            parent = 0
        }
        """;

    private static DemoFreePlaySession Session(bool spawnOnPad) =>
        TestCraftHelper.CreateSession(spawnOnPad: spawnOnPad, bodiesConfigText: RenamedHomeBodiesText);

    [Fact]
    public void ShownBody_MapsTheInternalNameAndKeepsUnmappedNames()
    {
        var s = Session(spawnOnPad: true);
        Assert.Equal("Earth", s.ShownBody("Kerbin"));
        Assert.Equal("Mun", s.ShownBody("Mun"));
        Assert.Equal("", s.ShownBody(null));
    }

    [Fact]
    public void BuildShownNames_OnlyListsBodiesWhoseShownNameDiffers()
    {
        var names = BodyShownNames.Build(new[]
        {
            new BodyRecord(1, 1e12, 1e8, null) { Name = "Sun" },
            new BodyRecord(2, 1e12, 1e8, null) { Name = "Kerbin", DisplayName = "Earth" },
            new BodyRecord(3, 1e12, 1e8, null) { Name = "Mun", DisplayName = "Mun" },
        });
        Assert.Single(names);
        Assert.Equal("Earth", names["Kerbin"]);
    }

    [Fact]
    public void VesselList_ShowsTheShownBodyName()
    {
        var rows = Session(spawnOnPad: true).VesselList();
        Assert.NotEmpty(rows);
        Assert.Equal("Earth", rows[0].BodyName);
        Assert.DoesNotContain(rows, r => r.BodyName.Contains("Kerbin", StringComparison.Ordinal));
    }

    [Fact]
    public void Hud_ShowsTheShownBodyName_AndNotTheInternalOne()
    {
        var hud = Session(spawnOnPad: false).BuildFlightHudSnapshot();
        Assert.NotNull(hud);
        Assert.Equal("Earth", hud!.Value.BodyName);
        Assert.DoesNotContain("Kerbin", HudText.SituationLine(hud.Value), StringComparison.Ordinal);
    }

    [Fact]
    public void ContractOrbitTarget_CarriesTheShownBodyNameBesideTheInternalOne()
    {
        // A career with an active orbit contract about the renamed home body (the same setup as ContractTargets426Tests).
        var s = TestCraftHelper.CreateSession(bodyId: 2, bodiesConfigText: RenamedHomeBodiesText);
        s.GameMode = GameModeRules.Career;
        s.Difficulty = DifficultyPresets.ForMode(GameModeRules.Career);
        s.ContractCatalogue = ContractsCatalogue.FromText(ContractFixture426.CatalogueText, ContractFixture.AgentsText);
        var state = new CareerState { Funds = 50_000 };
        s.Funds = new FundsAccount(state, () => s.Difficulty);
        s.BindContracts(state, 5, null);
        var contract = new Contract
        {
            Id = state.Contracts!.NextId++,
            TypeName = ContractTypes.Satellite,
            Body = "Kerbin",
            State = ContractState.Active,
            TitleKey = ContractTextKeys.SatelliteSpecificTitle,
            TitleArgs = new List<string> { "Kerbin" },
        };
        contract.Parameters.Add(new ContractParameter
        {
            Id = 1,
            Kind = ParameterKind.ReachOrbit,
            Body = "Kerbin",
            PeriapsisAltitude = 160_000,
            ApoapsisAltitude = 280_000,
            InclinationDegrees = 0.0,
            AltitudeTolerance = 5.0,
            AngleTolerance = 9.0,
            TitleKey = ContractTextKeys.SatelliteOrbitParameter,
            TitleArgs = new List<string> { "Kerbin", ContractTextKeys.DeviationReasonable },
        });
        state.Contracts.Contracts.Add(contract);
        var orbit = Assert.Single(s.ContractTargets(false).Orbits);
        Assert.Equal("Kerbin", orbit.Body);
        Assert.Equal("Earth", orbit.ShownBody);
    }

    [Fact]
    public void ParameterPlace_NamesTheBodyByItsShownName_AndKeepsTheInternalNameWithoutAMap()
    {
        // "At Kerbin" was the Mission Control place of a landed or test parameter (the owner's realism run).
        var p = new ContractParameter { Kind = ParameterKind.TestPart, Body = "Kerbin", TestSituation = ContractSituation.Landed };
        var shown = ContractEngine.TestPlaceText(p, name => name == "Kerbin" ? "Earth" : name);
        Assert.Contains("Earth", shown, StringComparison.Ordinal);
        Assert.DoesNotContain("Kerbin", shown, StringComparison.Ordinal);
        Assert.Contains("Kerbin", ContractEngine.TestPlaceText(p), StringComparison.Ordinal);
    }

    [Fact]
    public void ScienceArchiveGroupTitle_ShowsTheShownBodyName()
    {
        var row = new ScienceArchiveRow("id", "Kerbin", ScienceSituation.InSpaceLow, "", "crewReport", "Crew report", 1.0, 2.0, "");
        var model = new ScienceArchiveModel(true, 0, new[] { row }, new[] { row }) { ShownBodyName = name => name == "Kerbin" ? "Earth" : name };
        Assert.StartsWith("Earth, ", model.GroupTitle(row), StringComparison.Ordinal);
        Assert.Equal(new[] { "Earth" }, model.Bodies.Select(model.BodyText));
        Assert.Equal(new[] { "Kerbin" }, model.Bodies);
    }
}
