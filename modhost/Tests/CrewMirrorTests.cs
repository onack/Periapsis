// SPDX-License-Identifier: Apache-2.0
// Copyright 2026 Onack and the Periapsis contributors
using Periapsis.Data.Parts;
using Periapsis.Sim.Presentation;
using Periapsis.Sim.World;
using Xunit.Abstractions;

namespace Periapsis.ModHost.Native.Tests;

/// <summary>
/// Plan 2311 (slice B): a loaded craft's people sit in its stand-in parts (the mod counts them as the original's parts), a person a mod removes or kills is
/// reported to the session once and not put back, and a mod's change to an unloaded craft's resource comes back as the difference. The fixture mod
/// (<c>TestMod/TestModules.cs</c>, <c>CrewModule</c>) is loaded from a copied DLL, as a compiled mod is; no install is read.
/// </summary>
[Collection("NativeWorld")]
[Trait("Tier", "Install")]
public sealed class CrewMirrorTests : IDisposable
{
    private readonly ITestOutputHelper _out;

    public CrewMirrorTests(ITestOutputHelper output) => _out = output;

    public void Dispose() => ExternalModules.Provider = null;

    private const string PartText = """
        PART
        {
            name = tc.part
            title = Crew test part
            MODULE
            {
                name = CrewModule
            }
        }
        """;

    /// <summary>
    /// A provider whose install holds the fixture mod under <c>GameData/TestMod</c>, with the stock bodies read from the reference install; null without one
    /// (the tests then return at once, as the other install tests do).
    /// </summary>
    private static NativeModuleProvider? Provider()
    {
        if (StockInstall.Root is null)
            return null;
        var install = Path.Combine(CorpusCopy.RunRoot, "periapsis-2311b-" + Guid.NewGuid().ToString("N"));
        var plugins = Path.Combine(install, "GameData", "TestMod", "Plugins");
        Directory.CreateDirectory(plugins);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Periapsis.ModHost.TestMod.dll"), Path.Combine(plugins, "Periapsis.ModHost.TestMod.dll"));
        return new NativeModuleProvider(install, new[] { "TestMod" }) { StockDataInstallRoot = StockInstall.Root };
    }

    private static PartDefinition Definition() => PartCatalogue.FromText(PartText).ByName["tc_part"];

    private static ExternalPartRequest Request(PartDefinition def, string partId) =>
        new(def, partId, 1, null, false, null, null, null, Array.Empty<Periapsis.Data.Science.ScienceExperimentModule>(), "v1", "Crew craft");

    private static ExternalVesselState State(params ExternalCrewMember[] crew) =>
        new("Kerbin", false, 0, VesselSituation.Orbiting, false, 100000, 0, 0, "", "")
        {
            VesselKey = "v1",
            VesselName = "Crew craft",
            Active = true,
            UniversalTime = 100,
            Crew = crew,
        };

    private static string[] CrewNamesOf(Vessel vessel) => vessel.GetVesselCrew().Select(c => c.name).ToArray();

    [Fact]
    public void A_loaded_craft_crew_sits_in_its_stand_in_part_and_the_vessel_counts_it()
    {
        var p = Provider();
        if (p is null)
            return; // the provider reads the stock bodies from the reference install (PERIAPSIS_KSP_INSTALL)
        var part = p.CreatePart(Request(Definition(), "pod1"));
        Assert.NotNull(part);
        p.Step(0.02, new[] { State(new ExternalCrewMember("Jeb", "Pilot", "pod1"), new ExternalCrewMember("Val", "Engineer", "pod1")) });
        var vessel = FlightGlobals.Vessels.Single(v => v.vesselName == "Crew craft");
        Assert.Equal(new[] { "Jeb", "Val" }, CrewNamesOf(vessel));
        Assert.Equal(ProtoCrewMember.RosterStatus.Assigned, vessel.GetVesselCrew()[0].rosterStatus);
        Assert.Equal("Engineer", vessel.GetVesselCrew()[1].trait);
        Assert.Empty(p.TakeCrewLosses());
    }

    [Fact]
    public void A_person_the_mod_kills_is_reported_once_and_not_put_back_while_the_sim_still_lists_them()
    {
        var p = Provider();
        if (p is null)
            return; // the provider reads the stock bodies from the reference install (PERIAPSIS_KSP_INSTALL)
        Assert.NotNull(p.CreatePart(Request(Definition(), "pod1")));
        var both = State(new ExternalCrewMember("Jeb", "Pilot", "pod1"), new ExternalCrewMember("Val", "Engineer", "pod1"));
        p.Step(0.02, new[] { both });
        var vessel = FlightGlobals.Vessels.Single(v => v.vesselName == "Crew craft");

        // The mod's death: the seat is removed and the record is Dead (what Die() and RemoveCrewmember do).
        var jeb = vessel.GetVesselCrew().First(c => c.name == "Jeb");
        vessel.parts[0].RemoveCrewmember(jeb);
        jeb.rosterStatus = ProtoCrewMember.RosterStatus.Dead;

        p.Step(0.02, new[] { both });
        var losses = p.TakeCrewLosses();
        _out.WriteLine($"losses after the death: {string.Join(", ", losses.Select(l => l.VesselKey + "/" + l.Name))}");
        Assert.Equal(new[] { ("v1", "Jeb") }, losses.Select(l => (l.VesselKey, l.Name)).ToArray());
        Assert.Equal(new[] { "Val" }, CrewNamesOf(vessel));

        // The session has not yet taken Jeb off: a further step reports nothing new and does not seat them again.
        p.Step(0.02, new[] { both });
        Assert.Empty(p.TakeCrewLosses());
        Assert.Equal(new[] { "Val" }, CrewNamesOf(vessel));

        // The session took them off: the craft lists Val only, and the report is forgotten.
        p.Step(0.02, new[] { State(new ExternalCrewMember("Val", "Engineer", "pod1")) });
        Assert.Empty(p.TakeCrewLosses());
        Assert.Equal(new[] { "Val" }, CrewNamesOf(vessel));
    }

    [Fact]
    public void A_person_the_mod_removes_from_every_seat_while_the_sim_lists_them_aboard_is_a_loss()
    {
        var p = Provider();
        if (p is null)
            return; // the provider reads the stock bodies from the reference install (PERIAPSIS_KSP_INSTALL)
        Assert.NotNull(p.CreatePart(Request(Definition(), "pod1")));
        var both = State(new ExternalCrewMember("Jeb", "Pilot", "pod1"), new ExternalCrewMember("Val", "Engineer", "pod1"));
        p.Step(0.02, new[] { both });
        var vessel = FlightGlobals.Vessels.Single(v => v.vesselName == "Crew craft");
        var val = vessel.GetVesselCrew().First(c => c.name == "Val");
        vessel.parts[0].RemoveCrewmember(val); // no death: the seat is simply left

        p.Step(0.02, new[] { both });
        var losses = p.TakeCrewLosses();
        Assert.Equal(new[] { ("v1", "Val") }, losses.Select(l => (l.VesselKey, l.Name)).ToArray());
        Assert.Equal(new[] { "Jeb" }, CrewNamesOf(vessel));
    }

    [Fact]
    public void A_person_who_boards_again_after_a_death_is_alive_and_seated()
    {
        var p = Provider();
        if (p is null)
            return; // the provider reads the stock bodies from the reference install (PERIAPSIS_KSP_INSTALL)
        Assert.NotNull(p.CreatePart(Request(Definition(), "pod1")));
        var jebOnly = State(new ExternalCrewMember("Jeb", "Pilot", "pod1"));
        p.Step(0.02, new[] { jebOnly });
        var vessel = FlightGlobals.Vessels.Single(v => v.vesselName == "Crew craft");
        var jeb = vessel.GetVesselCrew()[0];
        vessel.parts[0].RemoveCrewmember(jeb);
        jeb.rosterStatus = ProtoCrewMember.RosterStatus.Dead;
        p.Step(0.02, new[] { jebOnly });
        Assert.Single(p.TakeCrewLosses());

        // The session took them off, and a later boarding (a new craft's crew list) seats them again with a clean status.
        p.Step(0.02, new[] { State() });
        Assert.Empty(p.TakeCrewLosses());
        p.Step(0.02, new[] { jebOnly });
        Assert.Empty(p.TakeCrewLosses());
        Assert.Equal(new[] { "Jeb" }, CrewNamesOf(vessel));
        Assert.Equal(ProtoCrewMember.RosterStatus.Assigned, vessel.GetVesselCrew()[0].rosterStatus);
    }

    [Fact]
    public void The_fixture_module_sees_the_craft_crew_and_its_part_crew_in_the_mods_own_step()
    {
        var p = Provider();
        if (p is null)
            return; // the provider reads the stock bodies from the reference install (PERIAPSIS_KSP_INSTALL)
        Assert.NotNull(p.CreatePart(Request(Definition(), "pod1")));
        var module = p.Loader!.Modules["CrewModule"];
        p.Step(0.02, new[] { State(new ExternalCrewMember("Jeb", "Pilot", "pod1"), new ExternalCrewMember("Val", "Engineer", "pod1")) });
        var seen = module.GetField("SeenPartCrew")!.GetValue(null) as string;
        var craft = (int)module.GetField("SeenCraftCrew")!.GetValue(null)!;
        _out.WriteLine($"module saw part crew '{seen}', craft crew {craft}");
        Assert.Equal(2, craft);
        Assert.Equal("Jeb,Val", seen);
    }

    [Fact]
    public void A_kill_by_the_fixture_modules_own_step_reaches_the_sim_as_a_loss()
    {
        var p = Provider();
        if (p is null)
            return; // the provider reads the stock bodies from the reference install (PERIAPSIS_KSP_INSTALL)
        Assert.NotNull(p.CreatePart(Request(Definition(), "pod1")));
        var module = p.Loader!.Modules["CrewModule"];
        var both = State(new ExternalCrewMember("Jeb", "Pilot", "pod1"), new ExternalCrewMember("Val", "Engineer", "pod1"));
        p.Step(0.02, new[] { both });

        // The mod's FixedUpdate kills the part's first person (a step after the mirror, as the mod runs in the step).
        module.GetField("KillFirst")!.SetValue(null, true);
        p.Step(0.02, new[] { both });
        Assert.Equal("Jeb", module.GetField("KilledName")!.GetValue(null) as string);

        // The next mirror reports the loss once; the craft does not seat the person again.
        p.Step(0.02, new[] { both });
        Assert.Equal(new[] { ("v1", "Jeb") }, p.TakeCrewLosses().Select(l => (l.VesselKey, l.Name)).ToArray());
        var vessel = FlightGlobals.Vessels.Single(v => v.vesselName == "Crew craft");
        Assert.Equal(new[] { "Val" }, CrewNamesOf(vessel));
    }

    [Fact]
    public void An_unloaded_craft_crew_is_in_its_proto_parts_and_a_mods_change_to_a_resource_comes_back_as_the_difference()
    {
        var p = Provider();
        if (p is null)
            return; // the provider reads the stock bodies from the reference install (PERIAPSIS_KSP_INSTALL)
        p.EnterScene(ExternalScene.SpaceCentre); // the world exists (an unloaded craft is mirrored into it)
        var part = new ExternalUnloadedPart("pod9", Definition(), null)
        {
            Resources = new[] { new ExternalResource("pod9", "ElectricCharge", 50, 100) },
            Crew = new[] { new ExternalCrewMember("Bob", "Scientist", "pod9") },
        };
        var craft = new ExternalUnloadedVessel("u1", "Far Away", "Kerbin", VesselSituation.Orbiting, 0, 0, 100000, new[] { part });
        p.MirrorUnloaded(new[] { craft });
        var vessel = FlightGlobals.Vessels.Single(v => v.vesselName == "Far Away");
        var snap = vessel.protoVessel.protoPartSnapshots[0];
        Assert.Equal(new[] { "Bob" }, snap.protoCrewNames);
        Assert.Equal("Bob", snap.protoModuleCrew[0].name);
        Assert.Equal(50, snap.resources.Single(r => r.resourceName == "ElectricCharge").amount, 9);
        Assert.Empty(p.TakeUnloadedResourceChanges());

        // The mod drains 5 units from the snapshot between two mirrors; the sim's amount is still 50.
        snap.resources.Single(r => r.resourceName == "ElectricCharge").amount = 45;
        p.MirrorUnloaded(new[] { craft });
        var changes = p.TakeUnloadedResourceChanges();
        _out.WriteLine($"unloaded changes: {string.Join(", ", changes.Select(c => c.PartId + "/" + c.Name + " " + c.Delta.ToString("G17")))}");
        var change = Assert.Single(changes);
        Assert.Equal("u1", change.VesselKey);
        Assert.Equal("pod9", change.PartId);
        Assert.Equal("ElectricCharge", change.Name);
        Assert.Equal(-5.0, change.Delta, 9);

        // The next mirror writes the sim's amount again (50), and no change is reported while nothing moves.
        p.MirrorUnloaded(new[] { craft });
        Assert.Equal(50, snap.resources.Single(r => r.resourceName == "ElectricCharge").amount, 9);
        Assert.Empty(p.TakeUnloadedResourceChanges());
    }
}
