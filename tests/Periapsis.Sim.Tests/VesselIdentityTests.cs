// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Contracts;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Save;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 777: a vessel is told apart by its own id, never by its name. A contract's list of vessels that were there at the accept holds ids; a new vessel that has the same default name completes it.</summary>
public class VesselIdentityTests
{
    private static ContractParameter Build() => new()
    {
        Id = 1, Kind = ParameterKind.BuildVessel, Body = "Home", VesselType = "Station", Goal = SituationGoal.Orbit, Count = 0,
        TitleKey = ContractTextKeys.BuildParameter, TitleArgs = new List<string> { "orbital", "station", "" },
    };

    private static VesselObservation Station(string name, string? pid) =>
        ContractFixture426.Obs(name, "Home", ContractSituation.Orbiting, 100_000.0, "Station", 0, Array.Empty<string>()) with { Pid = pid };

    [Fact]
    public void A_new_vessel_with_the_name_of_one_that_was_there_at_the_accept_completes_the_contract()
    {
        var f = new ContractFixture426(7, null);
        var c = new Contract { Id = 1, State = ContractState.Offered, Parameters = { Build() } };
        f.State.Contracts!.Contracts.Add(c);
        var old = Station("Launch Vehicle", "pid-old");
        Assert.Null(f.Engine.Accept(c.Id, f.Ut, new[] { old }));
        Assert.Equal(new[] { "pid-old" }, c.Parameters[0].Excluded);

        // The old vessel flies on, in orbit, with the right type: it was there at the accept, so it never completes the contract.
        f.Engine.Observe(f.Ut + 1.0, new[] { old });
        Assert.Equal(ContractState.Active, c.State);

        // A second vessel with the very same name (the craft's default) is a new vessel.
        f.Engine.Observe(f.Ut + 2.0, new[] { old, Station("Launch Vehicle", "pid-new") });
        Assert.Equal(ContractState.Completed, c.State);
    }

    [Fact]
    public void The_old_vessel_gone_does_not_exclude_a_new_one_of_the_same_name()
    {
        var f = new ContractFixture426(7, null);
        var c = new Contract { Id = 1, State = ContractState.Offered, Parameters = { Build() } };
        f.State.Contracts!.Contracts.Add(c);
        Assert.Null(f.Engine.Accept(c.Id, f.Ut, new[] { Station("Launch Vehicle", "pid-old") }));
        f.Engine.Observe(f.Ut + 1.0, new[] { Station("Launch Vehicle", "pid-new") });
        Assert.Equal(ContractState.Completed, c.State);
    }

    [Fact]
    public void An_exclusion_saved_by_name_before_the_ids_is_dropped_so_a_vessel_of_that_name_is_not_barred()
    {
        var f = new ContractFixture426(7, null);
        var p = Build();
        p.Excluded.Add("Launch Vehicle");
        var c = new Contract { Id = 1, State = ContractState.Active, Parameters = { p } };
        f.State.Contracts!.Contracts.Add(c);
        f.Engine.Observe(f.Ut + 1.0, new[] { Station("Launch Vehicle", "pid-new") });
        Assert.Equal(ContractState.Completed, c.State);
    }

    [Fact]
    public void The_world_gives_every_vessel_its_own_id_also_to_two_of_one_name()
    {
        var world = ContractsSession421Tests.CareerSession().Item1.World;
        var rails = world.Vessels[0].Vessel;
        world.AddVessel(rails);
        world.AddVessel(rails);
        var ids = world.Vessels.Select(v => v.Pid).ToList();
        Assert.All(ids, id => Assert.False(string.IsNullOrEmpty(id)));
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.True(world.Vessels.Count >= 3);
        Assert.Equal(world.Vessels[1].Vessel.Name, world.Vessels[2].Vessel.Name);

        // A vessel's id is written to the save and read back.
        var pid = world.Vessels[0].Pid;
        Assert.False(string.IsNullOrEmpty(pid));
        var text = world.ToFlightSaveText();
        Assert.Contains("pid = " + pid, text);
        Assert.Equal(pid, FlightSave.FindVessels(text)[0].Pid);
    }
}
