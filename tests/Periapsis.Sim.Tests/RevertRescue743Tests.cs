// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Sim.Config;
using Periapsis.Sim.Contracts;
using Periapsis.Sim.Craft;
using Periapsis.Sim.Resources;
using Periapsis.Sim.Crew;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.Save;
using Periapsis.Sim.World;
using Xunit;

namespace Periapsis.Sim.Tests;

/// <summary>Plan 743: a revert (to the launch or to the building) leaves the stranded person or craft of an accepted rescue where it was, and the contract still points at it.</summary>
public class RevertRescue743Tests
{
    private static (DemoFreePlaySession S, Contract Rescue, string Person) Outside()
    {
        var (s, rescue) = AcceptedOutside();
        return (s, rescue, rescue.SpawnedPerson!);
    }

    private static (DemoFreePlaySession, Contract) AcceptedOutside()
    {
        var (s, _) = ContractsSession421Tests.CareerSession();
        s.Step(1.0);
        s.Step(1.0);
        s.RefreshContractOffers();
        var rescue = s.Contracts!.Offered.First(o => o.TypeName == ContractTypes.Recovery);
        Assert.Null(s.AcceptContract(rescue.Id));
        return (s, rescue);
    }

    private static (DemoFreePlaySession S, Contract Rescue, string Person) Cabin()
    {
        var (s, rescue) = AcceptedOutside();
        // Turn the accepted rescue into the cabin form: the person is seated in a stranded one-part craft.
        Assert.True(s.StrandedVesselIndex(rescue.Id) >= 0);
        s.RemoveStrandedPerson(rescue.SpawnedPerson!);
        var person = rescue.SpawnedPerson!;
        var vessel = "Stranded Cabin (stranded)";
        s.TechParts = Periapsis.Data.Parts.PartCatalogue.FromText(TestCraftHelper.TestPartsText);
        Assert.NotNull(s.SpawnStrandedCabin(vessel, "demo.probeCore", person, "Home", 150_000));
        rescue.SpawnedPartVessel = vessel;
        return (s, rescue, person);
    }

    private static void Launch(DemoFreePlaySession s, out RevertRecord record)
    {
        var dir = Path.Combine(TestTemp.Root, "periapsis-743-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var craftPath = Path.Combine(dir, "launch.craft");
        File.WriteAllText(craftPath, TestCraftHelper.TestCraftText);
        var catalogue = Periapsis.Data.Parts.PartCatalogue.FromText(TestCraftHelper.TestPartsText);
        var densities = CraftResourceBuilder.DensityMap(ResourceDefinitionConfig.ParseAll(TestCraftHelper.TestResourcesText));
        Assert.True(s.TrySpawnCraftOnPad(craftPath, catalogue, densities));
        record = s.RecordLaunch("Craft", craftPath, TestCraftHelper.TestCraftText, "VAB", SpawnSite.Pad, null);
    }

    private static void AssertStillThere(DemoFreePlaySession s, Contract rescue, string person)
    {
        Assert.Equal(ContractState.Active, rescue.State);
        Assert.True(s.StrandedVesselIndex(rescue.Id) >= 0);
        Assert.Contains(s.World.Vessels, v => v.Crew is { } crew && crew.Values.Any(n => n.Contains(person)));
        var member = s.Roster.Find(person);
        Assert.NotNull(member);
        Assert.NotEqual(CrewStatus.Lost, member!.Status);
    }

    [Fact]
    public void A_revert_to_the_building_keeps_the_person_outside_or_in_the_cabin()
    {
        foreach (var cabin in new[] { false, true })
        {
            var (s, rescue, person) = cabin ? Cabin() : Outside();
            Launch(s, out var record);
            s.Step(1.0);
            s.DiscardFlightForEditor(record);
            AssertStillThere(s, rescue, person);
        }
        // Without a launch snapshot (a flight resumed from a save) they are kept too.
        var (resumedSession, resumedRescue, resumedPerson) = Outside();
        Launch(resumedSession, out var resumedRecord);
        var resumed = typeof(DemoFreePlaySession).GetField("_launchStranded", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        resumed.SetValue(resumedSession, null);
        resumedSession.DiscardFlightForEditor(resumedRecord);
        AssertStillThere(resumedSession, resumedRescue, resumedPerson);
    }

    [Fact]
    public void A_revert_to_launch_puts_back_a_person_the_flight_removed_or_the_stranded_craft()
    {
        foreach (var cabin in new[] { false, true })
        {
            var (s, rescue, person) = cabin ? Cabin() : Outside();
            Launch(s, out var record);
            // What the flight did to it: gone from the world (picked up, lost).
            for (var i = s.World.Vessels.Count - 1; i > DemoFreePlaySession.PrimaryVesselIndex; i--)
                s.World.RemoveVessel(i);
            Assert.Equal(-1, s.StrandedVesselIndex(rescue.Id));
            s.RestoreLaunchClock(record);
            AssertStillThere(s, rescue, person);
        }
    }

    [Fact]
    public void A_revert_to_launch_leaves_a_stranded_vessel_that_was_never_touched_once()
    {
        var (s, rescue, person) = Outside();
        Launch(s, out var record);
        s.Step(1.0);
        s.RestoreLaunchClock(record);
        AssertStillThere(s, rescue, person);
        Assert.Single(s.World.Vessels, v => v.Vessel.Name == person);
    }
}
