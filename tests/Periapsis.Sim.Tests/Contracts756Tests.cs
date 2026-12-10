// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Data.Localization;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 756: a station or outpost contract is a line for every requirement with its own mark, read live against the vessel the player flies; renaming and retyping a vessel in flight.</summary>
public class Contracts756Tests
{
    private static ContractParameter Build() => new()
    {
        Id = 1, Kind = ParameterKind.BuildVessel, Body = "Home", VesselType = "Station", Goal = SituationGoal.Orbit, Count = 2,
        Capabilities = new List<string> { ContractCapabilities.DockingPort, ContractCapabilities.Power },
        TitleKey = ContractTextKeys.BuildParameter, TitleArgs = new List<string> { "orbital", "station", ContractGenerator.CapabilitiesPhrase(new[] { ContractCapabilities.DockingPort, ContractCapabilities.Power }) },
    };

    [Fact]
    public void Generated_station_and_base_parent_lines_have_no_empty_argument()
    {
        // The install's text is "Build a new <<1>> <<2>> that <<3>>."; the arguments are the place word, the vessel word and the capabilities phrase (plan 767).
        var texts = new ContractTexts(LocalizationDictionary.Load("""
            Localization
            {
                en-us
                {
                    #autoLOC_7001085 = Build a new <<1>> <<2>> that <<3>>.
                    #autoLOC_7001017 = station
                    #autoLOC_7001078 = outpost
                    #autoLOC_7001075 = has an antenna
                    #autoLOC_7001076 = has a docking port
                    #autoLOC_7001077 = can generate power
                    #autoLOC_7001081 = <<1>>
                    #autoLOC_7001082 = <<1>> and <<2>>
                    #autoLOC_7001083 = <<1>>, <<2>> and <<3>>
                }
            }
            """));
        var f = new ContractFixture426(7, null).WithProgress("Launch", "Space", "Orbit:Home", "Orbit:Moon", "Land:Moon");
        foreach (var type in new[] { ContractTypes.Station, ContractTypes.Base })
        {
            var c = f.Offer(type, x => x.Body == "Moon");
            Assert.NotNull(c);
            var line = texts.Render(c!.Parameters[0].TitleKey, c.Parameters[0].TitleArgs);
            Assert.StartsWith("Build a new ", line);
            Assert.DoesNotContain(" .", line);
            Assert.DoesNotContain("  ", line);
            Assert.Matches(@"that (has|can) ", line);
        }
    }

    private static MissionControlModel Model() => ContractsSession421Tests.CareerSession().Item1.MissionControl;

    private static VesselObservation Obs(ContractSituation situation, string type, int seats, params string[] capabilities) =>
        ContractFixture426.Obs("Hub", "Home", situation, 0.0, type, seats, capabilities);

    [Fact]
    public void On_the_pad_the_craft_lines_tick_and_only_the_orbit_line_waits()
    {
        var rows = Model().ParameterOf(Build(), Obs(ContractSituation.PreLaunch, "Station", 2, ContractCapabilities.DockingPort, ContractCapabilities.Power)).ConditionRows;
        Assert.Equal(5, rows.Count); // type, seats, two capabilities, the orbit
        Assert.StartsWith("Vessel type: station", rows[0].Text);
        Assert.StartsWith("In orbit of Home", rows[^1].Text);
        Assert.All(rows.Take(4), r => Assert.True(r.Met, r.Text));
        Assert.False(rows[^1].Met);
        // In orbit, the place line ticks too.
        Assert.All(Model().ParameterOf(Build(), Obs(ContractSituation.Orbiting, "Station", 2, ContractCapabilities.DockingPort, ContractCapabilities.Power)).ConditionRows, r => Assert.True(r.Met, r.Text));
    }

    [Fact]
    public void Each_line_ticks_on_its_own_and_the_type_is_a_line_of_its_own()
    {
        var shown = Model().ParameterOf(Build(), Obs(ContractSituation.Orbiting, "Ship", 1, ContractCapabilities.Power)).ConditionRows;
        Assert.False(shown[0].Met);  // a ship, not a station
        Assert.False(shown[1].Met);  // 1 of 2 seats
        Assert.False(shown[2].Met);  // no docking port (the capabilities are in the contract's order)
        Assert.True(shown[3].Met);   // power
        Assert.True(shown[4].Met);   // in orbit
        // Nothing is read without a vessel.
        Assert.All(Model().ParameterOf(Build()).ConditionRows, r => Assert.False(r.Met));
        // A completed build keeps every line ticked.
        var done = Build();
        done.State = ParameterState.Complete;
        Assert.All(Model().ParameterOf(done).ConditionRows, r => Assert.True(r.Met));
    }

    [Fact]
    public void A_vessel_that_was_flying_at_the_accept_still_ticks_its_lines_with_a_note_and_the_save_keeps_it()
    {
        // Plan 771 (owner): the craft in orbit when the contract was accepted showed no green line at all.
        var f = new ContractFixture426(7, null).WithProgress("Launch", "Space", "Orbit:Home", "Orbit:Moon", "Land:Moon");
        var offered = f.Offer(ContractTypes.Station, x => x.Body == "Home") ?? f.Offer(ContractTypes.Station);
        Assert.NotNull(offered);
        var hub = ContractFixture426.Obs("Hub", "Home", ContractSituation.Orbiting, 0.0, "Station", 9, ContractCapabilities.All);
        f.Accept(offered!, new[] { hub });
        var saved = Newtonsoft.Json.JsonConvert.DeserializeObject<Contract>(Newtonsoft.Json.JsonConvert.SerializeObject(offered))!;
        var build = saved.Parameters.First(p => p.Kind == ParameterKind.BuildVessel);
        Assert.Contains("Hub", build.Excluded);
        var shown = Model().ParameterOf(build, hub);
        Assert.Contains(shown.Lines, l => l.StartsWith("This vessel was flying", StringComparison.Ordinal));
        Assert.Contains(shown.ConditionRows, r => r.Met);
    }

    [Fact]
    public void A_resource_part_and_crew_trait_lines_tick_from_what_is_aboard_whatever_the_vessel_type()
    {
        var fuel = new ContractParameter { Id = 2, Kind = ParameterKind.HasResource, ResourceName = "LiquidFuel", Amount = 4000.0, TitleKey = ContractTextKeys.ResourceParameter, TitleArgs = new List<string> { "4,000", "Liquid fuel", "station" } };
        var ship = ContractFixture426.Obs("Hub", "Home", ContractSituation.Orbiting, 0.0, "Ship", 2, null, resources: new Dictionary<string, double> { ["LiquidFuel"] = 4200.0 });
        var model = Model();
        var fuelLine = model.ParameterOf(fuel, ship);
        Assert.True(fuelLine.LiveMet);
        Assert.Equal("[x]", fuelLine.Mark);
        // The build's type line, for the same ship, is what does not tick.
        Assert.False(model.ParameterOf(Build(), ship).ConditionRows[0].Met);
        // Short of fuel: not ticked.
        var dry = ContractFixture426.Obs("Hub", "Home", ContractSituation.Orbiting, 0.0, "Station", 2, null, resources: new Dictionary<string, double> { ["LiquidFuel"] = 3999.0 });
        Assert.False(model.ParameterOf(fuel, dry).LiveMet);
        Assert.Equal("[ ]", model.ParameterOf(fuel, dry).Mark);
        // A part line and a crew trait line tick live as well.
        var part = new ContractParameter { Id = 2, Kind = ParameterKind.HasPart, PartName = "dockingPort2", TitleKey = ContractTextKeys.SatellitePartParameter, TitleArgs = new List<string> { "Port", "station" } };
        var with = ContractFixture426.Obs("Hub", "Home", ContractSituation.PreLaunch, 0.0, "Ship", parts: new[] { new PartRef("a", "dockingPort2") });
        Assert.True(model.ParameterOf(part, with).LiveMet);
        Assert.False(model.ParameterOf(part, ContractFixture426.Obs("Hub", "Home", ContractSituation.PreLaunch)).LiveMet);
        var trait = new ContractParameter { Id = 3, Kind = ParameterKind.HasCrewTrait, Trait = "Engineer", Count = 1, TitleKey = ContractTextKeys.SatellitePartParameter, TitleArgs = new List<string> { "x", "y" } };
        Assert.True(model.ParameterOf(trait, ContractFixture426.Obs("Hub", "Home", ContractSituation.PreLaunch, crew: new[] { "A" }, traits: new[] { "Engineer" })).LiveMet);
    }


    [Fact]
    public void Renaming_and_retyping_in_flight_saves_and_completes_the_contract()
    {
        var (s, state) = ContractsSession421Tests.CareerSession();
        s.ContractCatalogue = ContractsCatalogue.FromText(ContractFixture426.CatalogueText, ContractFixture.AgentsText);
        var c = new Contract
        {
            Id = state.Contracts!.NextId++, State = ContractState.Active, AcceptedUt = 0.0, TypeName = ContractTypes.Station, Body = "Home", TitleKey = ContractTextKeys.StationTitle,
            Parameters = { new ContractParameter { Id = 1, Kind = ParameterKind.BuildVessel, Body = "Home", VesselType = "Station", Goal = SituationGoal.Orbit, Count = 0, TitleKey = ContractTextKeys.BuildParameter } },
            Rewards = new ContractRewards { RewardFunds = 1000 },
        };
        state.Contracts.Contracts.Add(c);
        s.Step(1.0);
        s.Step(1.0);
        Assert.Equal(ContractState.Active, c.State); // a ship
        Assert.Contains(s.MissionControl.ParameterOf(c, c.Parameters[0], s.ContractObservationOfPrimary()).ConditionRows, r => r.Text.StartsWith("In orbit", StringComparison.Ordinal) && r.Met);
        Assert.Equal("a vessel needs a name", s.RenameAndRetype(0, "  ", "Station"));
        Assert.Equal("not a vessel type", s.RenameAndRetype(0, "Hub One", "Starship"));
        Assert.Null(s.RenameAndRetype(0, "Hub One", "Station"));
        Assert.Equal("Hub One", s.World.Vessels[0].Vessel.Name);
        Assert.Equal("Station", s.World.Vessels[0].TypeName);
        s.Step(1.0);
        s.Step(1.0);
        Assert.Equal(ContractState.Completed, c.State);

        var root = Path.Combine(TestTemp.Root, "periapsis-756-" + Guid.NewGuid().ToString("N"));
        try
        {
            var folder = new GameFolder(root);
            var slug = folder.CreateGame("rename");
            Assert.True(FlightSaveService.Autosave(folder, slug, createSandboxIfNone: false, skipWhenNoVessels: false, s, null).Saved);
            var text = folder.ReadSavePointSfs(slug, GameFolder.PersistentName)!;
            Assert.Contains("type = Station", text);
            Assert.Contains("Hub One", text);
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, true);
        }
    }

    [Fact]
    public void A_renamed_vessel_that_was_there_at_the_accept_stays_old()
    {
        var f = new ContractFixture426(7, null);
        var p = Build();
        p.Excluded.Add("Old");
        p.Excluded.Add("Old|part1");
        var c = new Contract { Id = 1, State = ContractState.Active, Parameters = { p } };
        f.State.Contracts!.Contracts.Add(c);
        f.Engine.VesselRenamed("Old", "Renamed");
        Assert.Equal(new[] { "Renamed", "Renamed|part1" }, p.Excluded);
    }
}
